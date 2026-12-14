using System.Data;
using System.Globalization;
using System.Text.RegularExpressions;
using ERental.Data;
using ERental.DTOs;
using ERental.Models;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace ERental.Services;

public partial class MemberService(AppDbContext db, LogService log, ILogger<MemberService> logger)
{
    private readonly AppDbContext _db = db;
    private readonly LogService _log = log;
    private readonly ILogger<MemberService> _logger = logger;

    private const string PayPrefix = "memberpay.";

    public const int PendingExpireHours = 24;

    public async Task<MemberCenterDto> GetCenter(int customerId)
    {
        var c = await _db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.CustomerId == customerId) ?? throw new BusinessException("客户不存在");

        var rights = await _db.MemberRights.AsNoTracking().OrderBy(m => m.Discount).ToListAsync();

        var currentDiscount = await MemberDiscountLookup.OfLevelAsync(_db, c.MemberLevel);
        var options = rights.Select(m => new MemberOptionDto
        {
            MemberLevel = m.MemberLevel,
            Discount = m.Discount,
            Price = m.PurchasePrice ?? 0m,
            RightsDesc = m.RightsDesc,
            IsCurrent = m.MemberLevel == c.MemberLevel,
            CanBuy = m.MemberLevel != c.MemberLevel && m.Discount < currentDiscount
        }).ToList();

        var history = await _db.SystemLogs.AsNoTracking().Where(l => l.CustomerId == customerId && l.OperateModule == "会员购买" && (l.OperateContent ?? string.Empty).Contains("购买会员")).OrderByDescending(l => l.OperateTime).Take(10).Select(l => new MemberPurchaseDto
        {
            Action = l.OperateContent ?? string.Empty,
            LogTime = l.OperateTime
        })
            .ToListAsync();

        return new MemberCenterDto
        {
            MemberLevel = c.MemberLevel,
            MemberDiscount = currentDiscount,
            Options = options,
            History = history
        };
    }

    public async Task<(string TradeNo, decimal Price)> CreatePurchase(int customerId, string level, string? payType)
    {
        var c = await _db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.CustomerId == customerId) ?? throw new BusinessException("客户不存在");
        if (c.AccountStatus == "已注销") throw new BusinessException("该账号已注销，无法购买会员");

        var right = await _db.MemberRights.AsNoTracking().FirstOrDefaultAsync(m => m.MemberLevel == level) ?? throw new BusinessException($"会员等级「{level}」不存在");

        if (c.MemberLevel == level) throw new BusinessException($"您已是{level}，无需重复购买");

        var current = await MemberDiscountLookup.OfLevelAsync(_db, c.MemberLevel);
        if (right.Discount >= current) throw new BusinessException($"不能降级：{level}的折扣不如您当前的{c.MemberLevel}");

        var price = right.PurchasePrice ?? 0m;
        if (price <= 0) throw new BusinessException($"「{level}」暂未开放购买，请联系管理员定价");

        var pay = string.IsNullOrWhiteSpace(payType) ? "支付宝" : payType.Trim();
        var no = BusinessNumber.New("HY");

        var stale = await _db.SystemConfigs.Where(x => x.ConfigKey.StartsWith(PayPrefix) && x.UpdateTime < AppClock.Now.AddHours(-PendingExpireHours)).ToListAsync();
        _db.SystemConfigs.RemoveRange(stale);

        var json = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["c"] = customerId.ToString(),
            ["l"] = right.MemberLevel,
            ["p"] = price.ToString("0.00", CultureInfo.InvariantCulture),
            ["t"] = pay,
            ["old"] = c.MemberLevel,
            ["ts"] = AppClock.Now.ToString("yyyy-MM-dd HH:mm:ss")
        });
        _db.SystemConfigs.Add(SystemConfig.Create(PayPrefix + no, json, "会员购买待支付意向（勿在参数页维护）"));
        await _db.SaveChangesAsync();

        await _log.WriteLog(null, $"发起会员购买：{c.MemberLevel} → {right.MemberLevel}，应付 ¥{price:0.##}（{pay}），交易号 {no}（待支付）", "会员购买", "待支付", customerId: customerId);

        return (no, price);
    }

    public async Task<(bool Ok, string Message, decimal Amount, string AlipayTradeNo)> ApplyPaidPurchaseAsync(string tradeNo, string alipayTradeNo, string payType, decimal paidAmount) => await DbConcurrency.RunAsync(async () =>
        {
            await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
            try
            {
                await DbRowLock.PrepareAsync(_db);
                var r = await ApplyPaidPurchaseCoreAsync(tradeNo, alipayTradeNo, payType, paidAmount);
                await tx.CommitAsync();
                return r;
            }
            catch
            {
                await tx.RollbackAsync();
                throw;
            }
        }, _logger, "会员购买入账", reset: () => _db.ChangeTracker.Clear());

    private static bool IsIntentExpired(Dictionary<string, string> intent)
    {
        if (!intent.TryGetValue("ts", out var ts)) return false;
        if (!DateTime.TryParse(ts, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) return false;
        return AppClock.Now - t > TimeSpan.FromHours(PendingExpireHours);
    }

    private async Task<(bool Ok, string Message, decimal Amount, string AlipayTradeNo)> ApplyPaidPurchaseCoreAsync(string tradeNo, string alipayTradeNo, string payType, decimal paidAmount)
    {
        var cfg = await DbRowLock.LockConfigAsync(_db, PayPrefix + tradeNo);
        if (cfg == null) return (false, "会员购买记录不存在或已过期。", 0m, "");

        Dictionary<string, string> intent;
        try { intent = JsonSerializer.Deserialize<Dictionary<string, string>>(cfg.ConfigValue ?? "{}") ?? new Dictionary<string, string>(); }
        catch { return (false, "会员购买意向数据损坏，请联系管理员。", 0m, ""); }

        if (intent.TryGetValue("done", out _)) return (true, "该笔会员购买已完成。", decimal.Parse(intent.GetValueOrDefault("p", "0"), CultureInfo.InvariantCulture), intent.GetValueOrDefault("alipay", ""));

        if (IsIntentExpired(intent)) return (false, "会员购买意向已过期，请联系管理员人工核对退款。", 0m, "");
        var customerId = int.Parse(intent.GetValueOrDefault("c", "0"));
        var level = intent.GetValueOrDefault("l", "");
        var price = decimal.Parse(intent.GetValueOrDefault("p", "0"), CultureInfo.InvariantCulture);

        if (Math.Abs(paidAmount - price) > 0.01m) return (false, $"支付金额不符：实付 ¥{paidAmount:0.00}，应付 ¥{price:0.00}。", 0m, "");

        var c = await DbRowLock.LockCustomerAsync(_db, customerId);
        if (c == null) return (false, "购买客户不存在，入账失败。", 0m, "");

        if (c.AccountStatus == "已注销")
        {
            await _log.WriteLog(null, $"会员购买 {tradeNo} 入账失败：账号已注销（实付 ¥{price:0.##}，收款交易号 {alipayTradeNo}），需人工退款", "会员购买", "失败", customerId: customerId);
            return (true, "该客户账号已注销，款项需人工退款处理。", price, alipayTradeNo);
        }
        var right = await _db.MemberRights.AsNoTracking().FirstOrDefaultAsync(m => m.MemberLevel == level);
        if (right == null) return (false, $"会员等级「{level}」已被删除，入账失败，需人工处理。", 0m, "");
        if (c.MemberLevel == level)
        {
            MarkDone(cfg, price, alipayTradeNo);
            await _db.SaveChangesAsync();
            return (true, "该客户已是目标等级。", price, alipayTradeNo);
        }

        var oldLevel = c.MemberLevel;
        c.ChangeMemberLevel(right.MemberLevel);
        c.BumpVersion();
        try
        {
            MarkDone(cfg, price, alipayTradeNo);
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return (false, "客户档案正在被其他操作修改，稍后将随下次查单自动重试入账。", 0m, "");
        }

        await _log.WriteLog(null, $"购买会员：{oldLevel} → {right.MemberLevel}，支付 ¥{price:0.##}（{payType}），交易号 {tradeNo}，收款交易号 {alipayTradeNo}", "会员购买", "成功", customerId: customerId);

        return (true, $"会员已升级为{right.MemberLevel}。", price, alipayTradeNo);
    }

    private static void MarkDone(SystemConfig cfg, decimal price, string alipayTradeNo)
    {
        cfg.SetValue(JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["done"] = "1",
            ["p"] = price.ToString("0.00", CultureInfo.InvariantCulture),
            ["alipay"] = alipayTradeNo,
            ["ts"] = AppClock.Now.ToString("yyyy-MM-dd HH:mm:ss")
        }));
    }

    public async Task<(bool Done, decimal Amount, string AlipayTradeNo, DateTime CreateTime, bool Exists, int CustomerId)> GetPurchaseView(string tradeNo)
    {
        var cfg = await _db.SystemConfigs.AsNoTracking().FirstOrDefaultAsync(x => x.ConfigKey == PayPrefix + tradeNo);
        if (cfg == null) return (false, 0m, "", default, false, 0);
        try
        {
            var intent = JsonSerializer.Deserialize<Dictionary<string, string>>(cfg.ConfigValue ?? "{}") ?? new Dictionary<string, string>();
            var done = intent.ContainsKey("done");
            var price = decimal.Parse(intent.GetValueOrDefault("p", "0"), CultureInfo.InvariantCulture);
            _ = DateTime.TryParse(intent.GetValueOrDefault("ts", ""), CultureInfo.InvariantCulture, DateTimeStyles.None, out var ts);
            var customerId = int.TryParse(intent.GetValueOrDefault("c", "0"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var cid) ? cid : 0;
            return (done, price, intent.GetValueOrDefault("alipay", ""), ts, true, customerId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "会员购买意向 {TradeNo} 数据解析失败，按未完成状态返回", tradeNo);
            return (false, 0m, "", default, true, 0);
        }
    }

    public async Task<List<MemberRightsDto>> GetRights()
    {
        var rights = await _db.MemberRights.AsNoTracking().OrderBy(m => m.Discount).ToListAsync();
        var counts = await _db.Customers.AsNoTracking().GroupBy(c => c.MemberLevel).Select(g => new { Level = g.Key, Count = g.Count() }).ToListAsync();
        return [.. rights.Select(m=>new MemberRightsDto
        {
            RightsId=m.RightsId,
            MemberLevel=m.MemberLevel,
            Discount=m.Discount,
            MinRentCount=m.MinRentCount,
            PurchasePrice=m.PurchasePrice,
            RightsDesc=m.RightsDesc,
            MemberCount=counts.FirstOrDefault(x=>x.Level==m.MemberLevel)?.Count??0
        })];
    }

    public async Task<MemberRightsDto> CreateRight(MemberRightSaveRequest dto, int operatorId)
    {
        var level = (dto.MemberLevel ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(level)) throw new BusinessException("请填写会员等级名称");
        if (level.Length > 20) throw new BusinessException("等级名称不能超过 20 个字");
        ValidateDiscount(dto.Discount);
        ValidatePrice(dto.PurchasePrice);
        ValidateRightsDesc(dto.RightsDesc);
        if (await _db.MemberRights.AnyAsync(m => m.MemberLevel == level)) throw new BusinessException($"会员等级「{level}」已存在");

        var r = MemberRights.Create(level, dto.Discount, dto.MinRentCount, dto.PurchasePrice, dto.RightsDesc);
        _db.MemberRights.Add(r);
        await _db.SaveChangesAsync();

        await _log.WriteLog(operatorId, $"新增会员类型：「{level}」，折扣 {dto.Discount * 10:0.#} 折" + PriceSuffix(dto.PurchasePrice), "会员管理", "成功");
        return new MemberRightsDto
        {
            RightsId = r.RightsId,
            MemberLevel = r.MemberLevel,
            Discount = r.Discount,
            MinRentCount = r.MinRentCount,
            PurchasePrice = r.PurchasePrice,
            RightsDesc = r.RightsDesc,
            MemberCount = 0
        };
    }

    public async Task UpdateRight(int id, MemberRightSaveRequest dto, int operatorId)
    {
        ValidateDiscount(dto.Discount);
        ValidatePrice(dto.PurchasePrice);
        ValidateRightsDesc(dto.RightsDesc);
        var r = await _db.MemberRights.FirstOrDefaultAsync(x => x.RightsId == id) ?? throw new BusinessException("会员类型不存在");
        var oldDiscount = r.Discount;
        var oldPrice = r.PurchasePrice;
        r.UpdateRights(dto.Discount, dto.MinRentCount, dto.PurchasePrice, dto.RightsDesc);

        await _db.SaveChangesAsync();

        await _log.WriteLog(operatorId,
            $"编辑会员类型：「{r.MemberLevel}」折扣 {oldDiscount * 10:0.#} 折 → {r.Discount * 10:0.#} 折" +
            (oldPrice != r.PurchasePrice ? $"，购买价 {PriceText(oldPrice)} → {PriceText(r.PurchasePrice)}" : ""),
            "会员管理", "成功");
    }

    private static void ValidateDiscount(decimal d)
    {
        if (d is < 0.5m or > 1m) throw new BusinessException("折扣需在 0.5 ~ 1 之间（5 折 ~ 不打折）");
    }

    private static void ValidateRightsDesc(string? desc)
    {
        var text = (desc ?? string.Empty).Replace(" ", string.Empty).Trim();
        if (text.Length == 0) return;
        if (DiscountOnlyRegex().IsMatch(text))
            throw new BusinessException("权益说明不要重复写折扣，请填写折扣以外的权益（如免费保养、优先取车）");
    }

    [GeneratedRegex(@"^无折扣$|^\d+(\.\d+)?折$")]
    private static partial Regex DiscountOnlyRegex();

    private static void ValidatePrice(decimal? p)
    {
        if (p is < 0) throw new BusinessException("购买价不能为负数");
    }

    private static string PriceText(decimal? p) => p.HasValue ? $"¥{p.Value:0.##}" : "未开放购买";

    private static string PriceSuffix(decimal? p) => p.HasValue ? $"，购买价 ¥{p.Value:0.##}" : "（未开放购买）";

    public async Task<List<MemberPurchaseDto>> GetMemberHistory(int customerId)
    {
        return await _db.SystemLogs.AsNoTracking().Where(l => l.CustomerId == customerId && (l.OperateModule == "会员购买" || l.OperateModule == "会员管理")).OrderByDescending(l => l.OperateTime).Take(20).Select(l => new MemberPurchaseDto
        {
            Action = l.OperateContent ?? string.Empty,
            LogTime = l.OperateTime
        })
            .ToListAsync();
    }
}
