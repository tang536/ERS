using System.Data;
using ERental.Data;
using ERental.DTOs;
using ERental.Models;
using Microsoft.EntityFrameworkCore;

namespace ERental.Services;

public class SupplementService(AppDbContext db, MessageService messages, AlipayService alipay, WechatPayService wechat, BankPayService bank, PayConfigService payConfig, IHttpContextAccessor http, ILogger<SupplementService> logger)
{
    private const string BizTypeSupplement = "supplement";

    private const string ReceiverCustomer = "customer";

    private readonly AppDbContext _db = db;
    private readonly MessageService _messages = messages;
    private readonly AlipayService _alipay = alipay;
    private readonly WechatPayService _wechat = wechat;
    private readonly BankPayService _bank = bank;
    private readonly PayConfigService _payConfig = payConfig;
    private readonly IHttpContextAccessor _http = http;
    private readonly ILogger<SupplementService> _logger = logger;

    public async Task<CreatePayResultDto> PayAsync(int payId, int userId, string? payTypeRaw)
    {
        var snap = await DbConcurrency.RunAsync(() => PayCoreAsync(payId, userId, payTypeRaw), _logger, "补缴发起支付", reset: () => _db.ChangeTracker.Clear());

        var rt = await _payConfig.ResolveAsync();
        var real = rt is { IsReal: true, CredentialsComplete: true };

        string payUrl = "", qrCode = "", payMode = "";
        bool realPay;
        switch (snap.PayType)
        {
            case "支付宝":
                payUrl = await _alipay.CreatePagePayAsync(snap.OutTradeNo!, $"电动车租赁补缴 {snap.OrderNo}", snap.Amount, await BuildReturnUrl(), await _payConfig.BuildNotifyUrlAsync("api/payment/alipay/notify"));
                realPay = real;
                break;
            case "微信":
                {
                    var wx = await _wechat.CreatePayAsync(snap.OutTradeNo!, $"电动车租赁补缴 {snap.OrderNo}", snap.Amount, await BuildReturnUrl());
                    payUrl = wx.PayUrl;
                    qrCode = wx.QrCode;
                    payMode = wx.PayMode;
                    realPay = wx.Real;
                    break;
                }
            case "银行卡":
                (payUrl, realPay) = await _bank.CreatePayAsync(snap.OutTradeNo!, $"电动车租赁补缴 {snap.OrderNo}", snap.Amount);
                break;
            default:
                throw new BusinessException($"不支持的支付方式「{snap.PayType}」");
        }

        return new CreatePayResultDto
        {
            PayId = snap.PayId,
            OrderNo = snap.OrderNo,
            PayType = snap.PayType,
            Amount = snap.Amount,
            PayUrl = payUrl,
            QrCode = qrCode,
            PayMode = payMode,
            RealPay = realPay
        };
    }

    private async Task<PaySnap> PayCoreAsync(int payId, int userId, string? payTypeRaw)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            await DbRowLock.PrepareAsync(_db);
            var rec = await DbRowLock.LockPaymentAsync(_db, payId) ?? throw new BusinessException("补缴单不存在");
            if (rec.BizType != BizTypeSupplement) throw new BusinessException("补缴单不存在");
            var order = await _db.RentalOrders.FirstOrDefaultAsync(o => o.OrderId == rec.OrderId) ?? throw new BusinessException("关联订单不存在");
            if (order.CustomerId != userId) throw new BusinessException("无权操作该补缴单");
            if (rec.PayStatus != "待支付") throw new BusinessException("该补缴单已支付，无需重复支付");

            var payType = string.IsNullOrWhiteSpace(payTypeRaw) ? "支付宝" : payTypeRaw.Trim();
            rec.SetChannel(payType);
            await _db.SaveChangesAsync();
            await tx.CommitAsync();
            return new PaySnap(rec.PayId, rec.OutTradeNo, rec.PayAmount, order.OrderNo, payType);
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }
    }

    public async Task<object> GetMineAsync(int userId)
    {
        var items = await _db.PaymentRecords.Where(p => p.BizType == BizTypeSupplement && _db.RentalOrders.Any(o => o.OrderId == p.OrderId && o.CustomerId == userId)).OrderByDescending(p => p.PayId).Select(p => new
        {
            p.PayId,
            p.OrderId,
            OrderNo = _db.RentalOrders.Where(o => o.OrderId == p.OrderId).Select(o => o.OrderNo).FirstOrDefault() ?? "",
            p.PayAmount,
            p.PayType,
            p.PayStatus,
            p.PayTime,
            p.TransactionNo
        })
            .ToListAsync();
        return items;
    }

    public async Task<object> GetStatusAsync(int payId, int userId)
    {
        var rec = await _db.PaymentRecords.FirstOrDefaultAsync(p => p.PayId == payId && p.BizType == BizTypeSupplement) ?? throw new BusinessException("补缴单不存在");
        var order = await _db.RentalOrders.FirstOrDefaultAsync(o => o.OrderId == rec.OrderId) ?? throw new BusinessException("关联订单不存在");
        if (order.CustomerId != userId) throw new BusinessException("无权查看该补缴单");

        if (rec.PayStatus == "待支付")
        {
            var type = rec.PayType ?? "支付宝";
            try
            {
                if (type == "微信") await _wechat.QueryTradeStatusAsync(rec.OutTradeNo!);
                else if (type == "银行卡") await _bank.QueryTradeStatusAsync(rec.OutTradeNo!);
                else await _alipay.QueryTradeStatusAsync(rec.OutTradeNo!);
                await _db.Entry(rec).ReloadAsync();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "补缴单 {PayId} 查单兜底失败，回退本地状态", payId);
            }
        }

        return new
        {
            rec.PayId,
            order.OrderNo,
            rec.PayAmount,
            rec.PayType,
            rec.PayStatus,
            Paid = rec.PayStatus == "已支付"
        };
    }

    public async Task<List<SupplementBillDto>> GetBillsAsync(bool onlyOutstanding = true)
    {
        var settles = await _db.SettleRecords
            .Where(s => s.SupplementAmount > 0)
            .Include(s => s.RentalOrder).ThenInclude(o => o!.Customer)
            .Include(s => s.RentalOrder).ThenInclude(o => o!.Vehicle)
            .OrderByDescending(s => s.SettleTime)
            .Take(Paging.MaxUnpagedRows)
            .ToListAsync();

        if (settles.Count == 0) return new List<SupplementBillDto>();

        var orderIds = settles.Select(s => s.OrderId).Distinct().ToList();
        var pays = await _db.PaymentRecords
            .Where(p => orderIds.Contains(p.OrderId) && p.BizType == BizTypeSupplement)
            .OrderBy(p => p.PayId)
            .ToListAsync();

        var bills = settles.Select(s => BuildBill(s, pays.Where(p => p.OrderId == s.OrderId).ToList())).ToList();
        return onlyOutstanding ? bills.Where(b => !b.Collected).ToList() : bills;
    }

    public async Task<SupplementCollectResultDto> CollectAsync(int settleId, string channelRaw)
    {
        var channel = NormalizeChannel(channelRaw);
        if (channel is "线上" or "" or null) throw new BusinessException("请选择收款方式（现金 / 支付宝 / 微信 / 银行卡）");

        return channel == "现金" ? await CollectCashAsync(settleId) : await CollectOnlineAsync(settleId, channel);
    }

    public async Task<SupplementBillDto> GetStatusBySettleAsync(int settleId)
    {
        var bill = await BuildBillAsync(settleId);
        if (bill.Collected || bill.PendingPayId == null) return bill;

        var pending = await _db.PaymentRecords.FirstOrDefaultAsync(p => p.PayId == bill.PendingPayId);
        if (pending?.OutTradeNo == null) return bill;

        try
        {
            if (pending.PayType == "微信") await _wechat.QueryTradeStatusAsync(pending.OutTradeNo);
            else if (pending.PayType == "支付宝") await _alipay.QueryTradeStatusAsync(pending.OutTradeNo);
            else if (pending.PayType == "银行卡") await _bank.QueryTradeStatusAsync(pending.OutTradeNo);
            else return bill;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "补缴单 {PayId} 查单兜底失败，回退本地状态", bill.PendingPayId);
            return bill;
        }

        return await BuildBillAsync(settleId);
    }

    public async Task<decimal> RemindAsync(int settleId)
    {
        var bill = await BuildBillAsync(settleId);
        if (bill.Amount <= 0) throw new BusinessException("该结算单没有补缴款，无需催缴");
        if (bill.Collected) throw new BusinessException("该结算单的补缴款已收清，无需再催缴");

        var order = await _db.RentalOrders.Where(o => o.OrderId == bill.OrderId).Select(o => new { o.OrderNo, o.CustomerId }).FirstOrDefaultAsync() ?? throw new BusinessException("结算记录未关联租赁订单");

        var online = bill.PendingPayId != null;
        await _messages.SendAsync(
            (ReceiverCustomer, order.CustomerId),
            (BizTypeSupplement, order.OrderNo),
            ("补缴催缴提醒", $"门店提醒：订单 {order.OrderNo} 尚有 ¥{bill.Amount - bill.PaidAmount:0.00} 未缴清（逾期/损坏费用）。" + (online ? "请登录顾客端「我的订单 → 待补缴费用」在线支付，或到店缴纳。" : "请到店缴纳，或联系门店获取在线支付链接。")));

        return bill.Amount - bill.PaidAmount;
    }

    public async Task<string> NotifySupplementChoiceAsync(RentalOrder order, decimal amount)
    {
        await _messages.SendAsync(
            (ReceiverCustomer, order.CustomerId),
            (BizTypeSupplement, order.OrderNo),
            ("结算单已生成", $"订单 {order.OrderNo} 已完成归还结算，尚有余款 ¥{amount:0.00} 需补缴（逾期/损坏费用）。" + "您可在顾客端「我的订单 → 结算单」选择在线支付，或直接到店缴纳现金。"));

        return $"结算完成 · 顾客需补缴 ¥{amount:0.00}，可在顾客端在线支付或到店缴纳";
    }

    public async Task<int> EnsurePendingSupplementAsync(int settleId, int customerId) => await DbConcurrency.RunAsync(() => EnsurePendingSupplementCoreAsync(settleId, customerId), _logger, "确保补缴待支付单", reset: () => _db.ChangeTracker.Clear());

    private async Task<int> EnsurePendingSupplementCoreAsync(int settleId, int customerId)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            await DbRowLock.PrepareAsync(_db);
            var settle = await _db.SettleRecords.FirstOrDefaultAsync(s => s.SettleId == settleId) ?? throw new BusinessException("结算单不存在");
            var order = await DbRowLock.LockOrderAsync(_db, settle.OrderId) ?? throw new BusinessException("结算单未关联租赁订单");
            if (order.CustomerId != customerId) throw new BusinessException("无权操作该结算单");
            if (settle.SupplementAmount <= 0) throw new BusinessException("该结算单没有需要补缴的款项");

            var pays = await _db.PaymentRecords.Where(p => p.OrderId == settle.OrderId && p.BizType == BizTypeSupplement).OrderBy(p => p.PayId).ToListAsync();

            var paid = pays.Where(p => p.PayStatus == "已支付").Sum(p => p.PayAmount);
            var remaining = Math.Round(settle.SupplementAmount - paid, 2);
            if (remaining <= 0.01m) throw new BusinessException("该结算单的补缴款已缴清，无需重复支付");

            var pending = pays.FirstOrDefault(p => p.PayStatus == "待支付");
            if (pending == null)
            {
                pending = PaymentRecord.Create(settle.OrderId, remaining, null, BizTypeSupplement, BuildSupplementOutTradeNo(order.OrderNo));
                _db.PaymentRecords.Add(pending);
            }
            else if (pending.PayAmount != remaining)
            {
                pending.PreparePayment(pending.PayType ?? "支付宝", remaining);
            }
            await _db.SaveChangesAsync();
            await tx.CommitAsync();
            return pending.PayId;
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }
    }

    public async Task<string> CreateOnlineSupplementAsync(RentalOrder order, decimal amount, string channel)
    {
        var outTradeNo = BuildSupplementOutTradeNo(order.OrderNo);
        _db.PaymentRecords.Add(PaymentRecord.Create(order.OrderId, amount, channel == "线上" ? null : channel, BizTypeSupplement, outTradeNo));
        await _db.SaveChangesAsync();

        await _messages.SendAsync(
            (ReceiverCustomer, order.CustomerId),
            (BizTypeSupplement, order.OrderNo),
            ("逾期补缴通知", $"订单 {order.OrderNo} 已结算，您尚有余款 ¥{amount:0.00} 待补缴（逾期/损坏费用）。" + "请登录顾客端「我的订单 → 待补缴」在线支付，或到店缴纳；逾期可能影响后续租车。"));

        return $"结算完成；已生成线上补缴单 ¥{amount:0.00} 并通知顾客在线支付（顾客回到顾客端即可缴款）。";
    }

    private sealed record PaySnap(int PayId, string? OutTradeNo, decimal Amount, string OrderNo, string PayType);

    private sealed record CollectOnlineSnap(
        SupplementCollectResultDto? EarlyResult,
        int PayId,
        string? OutTradeNo,
        decimal Amount,
        string OrderNo,
        int CustomerId,
        bool FirstTime);

    private async Task<SupplementBillDto> BuildBillAsync(int settleId)
    {
        var settle = await _db.SettleRecords.Include(s => s.RentalOrder).ThenInclude(o => o!.Customer).Include(s => s.RentalOrder).ThenInclude(o => o!.Vehicle).FirstOrDefaultAsync(s => s.SettleId == settleId) ?? throw new BusinessException("结算记录不存在");

        var pays = await _db.PaymentRecords.Where(p => p.OrderId == settle.OrderId && p.BizType == BizTypeSupplement).OrderBy(p => p.PayId).ToListAsync();

        return BuildBill(settle, pays);
    }

    private static SupplementBillDto BuildBill(SettleRecord s, List<PaymentRecord> pays)
    {
        var paid = pays.Where(p => p.PayStatus == "已支付").ToList();
        var paidAmount = paid.Sum(p => p.PayAmount);
        var pending = pays.Where(p => p.PayStatus == "待支付").OrderByDescending(p => p.PayId).FirstOrDefault();
        var order = s.RentalOrder;

        var overdueHours = order?.ActualReturn is DateTime actual && actual > order.LeaseEnd ? PricingResolver.CalcHours(order.LeaseEnd, actual) : 0;

        return new SupplementBillDto
        {
            SettleId = s.SettleId,
            OrderId = s.OrderId,
            OrderNo = order?.OrderNo ?? "",
            CustomerName = order?.Customer?.FullName ?? "",
            VehicleNo = order?.Vehicle?.VehicleNo ?? "",
            Amount = s.SupplementAmount,
            PaidAmount = paidAmount,
            Collected = s.SupplementAmount <= 0 || paidAmount >= s.SupplementAmount - 0.01m,
            Channel = paid.OrderByDescending(p => p.PayId).FirstOrDefault()?.PayType,
            PendingPayId = pending?.PayId,
            PendingChannel = pending?.PayType,
            OverdueFee = s.OverdueFee,
            OverdueHours = overdueHours,
            SettleTime = s.SettleTime,
            PaidTime = paid.OrderByDescending(p => p.PayId).FirstOrDefault()?.PayTime
        };
    }

    private async Task<SupplementCollectResultDto> CollectCashAsync(int settleId)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            await DbRowLock.PrepareAsync(_db);
            var settle = await _db.SettleRecords.FirstOrDefaultAsync(s => s.SettleId == settleId) ?? throw new BusinessException("结算记录不存在");
            await DbRowLock.LockOrderAsync(_db, settle.OrderId);

            var pays = await _db.PaymentRecords.Where(p => p.OrderId == settle.OrderId && p.BizType == BizTypeSupplement).ToListAsync();
            var paid = pays.Where(p => p.PayStatus == "已支付").Sum(p => p.PayAmount);
            var remaining = Math.Round(settle.SupplementAmount - paid, 2);
            if (remaining <= 0.01m)
            {
                await tx.CommitAsync();
                return new SupplementCollectResultDto
                {
                    SettleId = settleId,
                    Channel = "现金",
                    Amount = 0m,
                    Paid = true,
                    Message = "该结算单的补缴款已收清，无需重复收款"
                };
            }

            var now = AppClock.Now;
            var cashPay = PaymentRecord.Create(settle.OrderId, remaining, "现金", BizTypeSupplement, BuildSupplementOutTradeNo($"JS{settleId}"));
            cashPay.MarkPaid("现金", now, $"CASH-{settleId}-{now:yyyyMMddHHmmss}");
            _db.PaymentRecords.Add(cashPay);
            foreach (var stale in pays.Where(p => p.PayStatus == "待支付"))
                stale.Cancel();
            await _db.SaveChangesAsync();
            await tx.CommitAsync();

            var orderNo = await _db.RentalOrders.Where(o => o.OrderId == settle.OrderId).Select(o => o.OrderNo).FirstOrDefaultAsync() ?? "";
            var customerId = await _db.RentalOrders.Where(o => o.OrderId == settle.OrderId).Select(o => o.CustomerId).FirstOrDefaultAsync();
            if (customerId > 0) await _messages.SendAsync(
                (ReceiverCustomer, customerId),
                ("supplement_paid", orderNo),
                ("补缴成功通知", $"订单 {orderNo} 的补缴 ¥{remaining:0.00} 已在门店以现金收讫，感谢您的配合。"));

            return new SupplementCollectResultDto
            {
                SettleId = settleId,
                Channel = "现金",
                Amount = remaining,
                Paid = true,
                Message = $"已确认收取现金 ¥{remaining:0.00}，该结算单补缴款已收清"
            };
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }
    }

    private async Task<SupplementCollectResultDto> CollectOnlineAsync(int settleId, string channel)
    {
        var snap = await DbConcurrency.RunAsync(() => CollectOnlineCoreAsync(settleId, channel), _logger, "门店线上补缴收款", reset: () => _db.ChangeTracker.Clear());
        if (snap.EarlyResult is { } early) return early;

        string payUrl = "", qrCode = "", payMode = "";
        bool realPay;
        var subject = $"电动车租赁补缴 {snap.OrderNo}";
        var returnUrl = await _payConfig.BuildReturnUrlAsync(ClientOrigin, "pay-result");
        var notifyUrl = await _payConfig.BuildNotifyUrlAsync("api/payment/alipay/notify");
        switch (channel)
        {
            case "支付宝":
                payUrl = await _alipay.CreatePagePayAsync(snap.OutTradeNo!, subject, snap.Amount, returnUrl, notifyUrl);
                var cfg = await _payConfig.ResolveAsync();
                realPay = cfg is { IsReal: true, CredentialsComplete: true };
                payMode = "page";
                break;
            case "微信":
                {
                    var wx = await _wechat.CreatePayAsync(snap.OutTradeNo!, subject, snap.Amount, returnUrl);
                    payUrl = wx.PayUrl;
                    qrCode = wx.QrCode;
                    payMode = wx.PayMode;
                    realPay = wx.Real;
                    break;
                }
            case "银行卡":
                (payUrl, realPay) = await _bank.CreatePayAsync(snap.OutTradeNo!, subject, snap.Amount);
                payMode = "page";
                break;
            default:
                throw new BusinessException($"不支持的收款方式「{channel}」");
        }

        if (snap.FirstTime)
        {
            await _messages.SendAsync(
                (ReceiverCustomer, snap.CustomerId),
                (BizTypeSupplement, snap.OrderNo),
                ("逾期补缴通知", $"订单 {snap.OrderNo} 已结算，您尚有余款 ¥{snap.Amount:0.00} 待补缴（逾期/损坏费用）。" + $"可用{channel}在线支付，或到店缴纳；逾期可能影响后续租车。"));
        }

        return new SupplementCollectResultDto
        {
            SettleId = settleId,
            PayId = snap.PayId,
            Channel = channel,
            Amount = snap.Amount,
            Paid = false,
            PayUrl = payUrl,
            QrCode = qrCode,
            PayMode = payMode,
            RealPay = realPay,
            Message = realPay ? $"已发起{channel}收款 ¥{snap.Amount:0.00}，请引导顾客扫码/打开收银台" : $"已生成模拟{channel}收银台 ¥{snap.Amount:0.00}（未配置真实凭证，不会真实扣款）"
        };
    }

    private async Task<CollectOnlineSnap> CollectOnlineCoreAsync(int settleId, string channel)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            await DbRowLock.PrepareAsync(_db);
            var settle = await _db.SettleRecords.FirstOrDefaultAsync(s => s.SettleId == settleId) ?? throw new BusinessException("结算记录不存在");
            var order = await DbRowLock.LockOrderAsync(_db, settle.OrderId) ?? throw new BusinessException("结算记录未关联租赁订单");

            var pays = await _db.PaymentRecords.Where(p => p.OrderId == settle.OrderId && p.BizType == BizTypeSupplement).OrderBy(p => p.PayId).ToListAsync();
            var paidSum = pays.Where(p => p.PayStatus == "已支付").Sum(p => p.PayAmount);
            var remaining = Math.Round(settle.SupplementAmount - paidSum, 2);
            if (remaining <= 0.01m)
            {
                await tx.CommitAsync();
                return new CollectOnlineSnap(new SupplementCollectResultDto
                {
                    SettleId = settleId,
                    Channel = channel,
                    Amount = 0m,
                    Paid = true,
                    Message = "该结算单的补缴款已收清，无需重复收款"
                }, 0, null, 0m, "", 0, false);
            }

            var pending = pays.FirstOrDefault(p => p.PayStatus == "待支付");
            var firstTime = pending == null;
            if (pending == null)
            {
                pending = PaymentRecord.Create(settle.OrderId, remaining, channel, BizTypeSupplement, BuildSupplementOutTradeNo(order.OrderNo));
                _db.PaymentRecords.Add(pending);
            }
            else if (pending.PayType != channel || pending.PayAmount != remaining)
            {
                pending.PreparePayment(channel, remaining);
            }
            await _db.SaveChangesAsync();
            await tx.CommitAsync();
            return new CollectOnlineSnap(null, pending.PayId, pending.OutTradeNo, pending.PayAmount, order.OrderNo, order.CustomerId, firstTime);
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }
    }

    private static string NormalizeChannel(string? raw)
    {
        var s = (raw ?? "").Trim();
        return s switch
        {
            "现金" or "线下" or "cash" or "CASH" => "现金",
            "支付宝" or "alipay" or "Alipay" => "支付宝",
            "微信" or "微信支付" or "wechat" or "Wechat" or "WECHAT" => "微信",
            "银行卡" or "银联" or "bank" or "Bank" => "银行卡",
            "线上" => "线上",
            _ => "现金"
        };
    }

    private static string BuildSupplementOutTradeNo(string orderNo) =>
        BusinessNumber.NewComposite("SP", orderNo, "-");

    private string? ClientOrigin => PayConfigService.ResolveClientOrigin(_http.HttpContext?.Request.Headers["X-Client-Origin"].ToString(), _http.HttpContext?.Request.Headers.Referer.ToString());

    private Task<string> BuildReturnUrl() => _payConfig.BuildReturnUrlAsync(ClientOrigin, "pay-result");
}
