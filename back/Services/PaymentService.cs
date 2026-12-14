using System.Data;
using ERental.Data;
using ERental.DTOs;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ERental.Services;

public class PaymentService(AppDbContext db, AlipayService alipay, PayConfigService payConfig, WechatPayService wechat, BankPayService bank, ILogger<PaymentService> logger)
{
    private readonly AppDbContext _db = db;
    private readonly AlipayService _alipay = alipay;
    private readonly PayConfigService _payConfig = payConfig;
    private readonly WechatPayService _wechat = wechat;
    private readonly BankPayService _bank = bank;
    private readonly ILogger<PaymentService> _logger = logger;

    public async Task<PagedResult<PaymentDto>> GetAll(string? status = null, DateTime? from = null, DateTime? to = null, int page = 1, int size = 50)
    {
        var q = _db.PaymentRecords.AsNoTracking().AsQueryable();
        if (!string.IsNullOrEmpty(status)) q = q.Where(p => p.PayStatus == status);

        if (from.HasValue) q = q.Where(p => p.PayTime.HasValue && p.PayTime >= from.Value.Date);
        if (to.HasValue) q = q.Where(p => p.PayTime.HasValue && p.PayTime < to.Value.Date.AddDays(1));

        var total = await q.CountAsync();
        var (pageNo, pageSize, skip, take) = Paging.Normalize(page, size > 0 ? size : 50);
        var rows = await q.OrderByDescending(p => p.PayTime)
            .ThenByDescending(p => p.PayId)
            .Skip(skip)
            .Take(take)
            .Select(p => new PaymentDto
            {
                PayId = p.PayId,
                OrderId = p.OrderId,
                OrderNo = p.RentalOrder != null ? p.RentalOrder.OrderNo : "",
                CustomerName = p.RentalOrder != null && p.RentalOrder.Customer != null ? p.RentalOrder.Customer.FullName : "",
                VehicleNo = p.RentalOrder != null && p.RentalOrder.Vehicle != null ? p.RentalOrder.Vehicle.VehicleNo : "",
                PayAmount = p.PayAmount,
                PayType = p.PayType ?? "",
                PayStatus = p.PayStatus,
                RefundAmount = p.RefundAmount,
                TransactionNo = p.TransactionNo ?? "",
                PayTime = p.PayTime
            })
            .ToListAsync();

        return new PagedResult<PaymentDto>(rows, total, pageNo, pageSize);
    }

    public sealed record RefundResult(string Message, bool RealMoney, decimal RefundedTotal, string PayStatus);

    public async Task<RefundResult> Refund(int payId, decimal amount, string? reason = null)
    {
        var ownsTx = _db.Database.CurrentTransaction == null;
        IDbContextTransaction? tx = null;
        try
        {
            if (ownsTx)
            {
                tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
                await DbRowLock.PrepareAsync(_db);
            }
            var result = await RefundCoreAsync(payId, amount, reason);
            if (tx != null) await tx.CommitAsync();
            return result;
        }
        catch (DbUpdateException ex) when (DbConcurrency.IsDuplicateKey(ex))
        {
            if (tx != null) await tx.RollbackAsync();
            _logger.LogWarning(ex, "支付记录 {PayId} 退款时发生唯一键冲突", payId);
            throw new BusinessException("该笔退款正在被其他操作处理，请稍后刷新后重试");
        }
        catch
        {
            if (tx != null) await tx.RollbackAsync();
            throw;
        }
        finally
        {
            if (tx != null) await tx.DisposeAsync();
        }
    }

    private async Task<RefundResult> RefundCoreAsync(int payId, decimal amount, string? reason)
    {
        var p = await DbRowLock.LockPaymentAsync(_db, payId) ?? throw new BusinessException("支付记录不存在");

        if (p.PayStatus is "待支付" or "已取消") throw new BusinessException("该笔支付尚未成功，不能退款");
        if (amount <= 0) throw new BusinessException("退款金额必须大于 0");
        if (p.RefundAmount > p.PayAmount) throw new BusinessException("支付记录金额异常，请联系管理员核账");

        var refundable = Math.Round(p.PayAmount - p.RefundAmount, 2);
        if (refundable <= 0) throw new BusinessException("该笔支付已全额退款，不能重复退款");
        if (amount > refundable) throw new BusinessException($"退款金额不能超过可退金额 ¥{refundable:0.00}");

        var newTotal = Math.Round(p.RefundAmount + amount, 2);
        var requestNo = RefundKey.For(p.PayId, newTotal);
        var payType = p.PayType ?? "";

        var merchantOutTradeNo = !string.IsNullOrWhiteSpace(p.OutTradeNo) ? p.OutTradeNo : await OrderNoOfAsync(p.OrderId);

        var viaAlipay = await TryRefundByAlipayAsync(p, payType, merchantOutTradeNo, requestNo, amount, reason, newTotal);
        if (viaAlipay != null) return viaAlipay;

        var viaWechat = await TryRefundByWechatAsync(p, payType, merchantOutTradeNo, requestNo, amount, reason, newTotal);
        if (viaWechat != null) return viaWechat;

        var viaBank = await TryRefundByBankAsync(p, payType, merchantOutTradeNo, requestNo, amount, reason, newTotal);
        if (viaBank != null) return viaBank;

        var why = string.IsNullOrEmpty(payType) || payType == "支付宝" ? "当前为模拟支付模式，没有真实资金流" : $"{payType}通道未配置真实凭证（收款走的是模拟收银台）";
        return await LedgerRefundAsync(p, newTotal, amount, payType, why);
    }

    private async Task<RefundResult?> TryRefundByAlipayAsync(Models.PaymentRecord p, string payType, string merchantOutTradeNo,
        string requestNo, decimal amount, string? reason, decimal newTotal)
    {
        if (!string.Equals(payType, "支付宝", StringComparison.Ordinal)) return null;

        var rt = await _payConfig.ResolveAsync();
        if (!rt.IsReal || !rt.CredentialsComplete) return null;

        if (string.IsNullOrWhiteSpace(merchantOutTradeNo)) throw new BusinessException("该笔支付宝支付缺少商户订单号，无法原路退款；请到支付宝商户后台按交易号手工退款。");

        var (ok, msg) = await _alipay.RefundAsync(merchantOutTradeNo, p.TransactionNo, requestNo, amount, reason);
        if (ok) return await ApplyRefundedAsync(p, newTotal, amount, "支付宝", requestNo);
        if (IsTradeNotFound(msg)) return await LedgerRefundAsync(p, newTotal, amount, "支付宝", "该笔支付宝收款在网关侧未找到对应交易（可能为模拟支付或订单号不匹配）");
        throw new BusinessException(msg);
    }

    private async Task<RefundResult?> TryRefundByWechatAsync(Models.PaymentRecord p, string payType, string merchantOutTradeNo,
        string requestNo, decimal amount, string? reason, decimal newTotal)
    {
        if (!string.Equals(payType, "微信", StringComparison.Ordinal)) return null;

        var (_, real) = await _wechat.ResolveAsync();
        if (!real) return null;

        if (string.IsNullOrWhiteSpace(merchantOutTradeNo)) throw new BusinessException("该笔微信支付缺少商户订单号，无法原路退款；请到微信商户平台按订单号手工退款。");

        var (ok, msg) = await _wechat.RefundAsync(merchantOutTradeNo, requestNo, amount, p.PayAmount, reason);
        if (ok) return await ApplyRefundedAsync(p, newTotal, amount, "微信", requestNo);
        if (IsTradeNotFound(msg)) return await LedgerRefundAsync(p, newTotal, amount, "微信", "该笔微信收款在网关侧未找到对应交易（可能为模拟支付或订单号不匹配）");
        throw new BusinessException(msg);
    }

    private async Task<RefundResult?> TryRefundByBankAsync(Models.PaymentRecord p, string payType, string merchantOutTradeNo,
        string requestNo, decimal amount, string? reason, decimal newTotal)
    {
        if (!string.Equals(payType, "银行卡", StringComparison.Ordinal)) return null;

        var (_, real) = await _bank.ResolveAsync();
        if (!real) return null;

        if (string.IsNullOrWhiteSpace(merchantOutTradeNo)) throw new BusinessException("该笔银行卡支付缺少商户订单号，无法原路退款；请在收单机构后台手工退款。");

        var (ok, msg) = await _bank.RefundAsync(merchantOutTradeNo, requestNo, amount, p.PayAmount, reason);
        if (ok) return await ApplyRefundedAsync(p, newTotal, amount, "银行卡", requestNo);
        if (IsTradeNotFound(msg)) return await LedgerRefundAsync(p, newTotal, amount, "银行卡", "该笔银行卡收款在网关侧未找到对应交易（可能为模拟支付或订单号不匹配）");
        throw new BusinessException(msg);
    }

    private static bool IsTradeNotFound(string msg)
    {
        if (string.IsNullOrWhiteSpace(msg)) return false;
        return msg.Contains("不存在") || msg.Contains("未找到")
            || msg.Contains("not exist", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("not_found", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("TRADE_NOT_EXIST", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("ORDER_NOT_EXIST", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("NO_SUCH", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("RESOURCE_NOT_EXISTS", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("INVALID_TRANSACTION", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<RefundResult> LedgerRefundAsync(Models.PaymentRecord p, decimal newTotal, decimal amount, string channel, string cause)
    {
        p.ApplyRefund(newTotal);
        await _db.SaveChangesAsync();
        var name = string.IsNullOrWhiteSpace(channel) ? "支付宝" : channel;
        return new RefundResult($"{cause}，已对{name}作账面退款 ¥{amount:0.00}（累计 ¥{newTotal:0.00}）；未发生真实资金划转，请线下退还现金并留存凭证。", false, newTotal, p.PayStatus);
    }

    private async Task<RefundResult> ApplyRefundedAsync(Models.PaymentRecord p, decimal newTotal, decimal amount, string channel, string requestNo)
    {
        p.ApplyRefund(newTotal);
        await _db.SaveChangesAsync();
        return new RefundResult($"{channel}原路退款 ¥{amount:0.00} 已受理（累计 ¥{newTotal:0.00}，请求号 {requestNo}）", true, newTotal, p.PayStatus);
    }

    private async Task<string> OrderNoOfAsync(int orderId) => await _db.RentalOrders.Where(o => o.OrderId == orderId).Select(o => o.OrderNo).FirstOrDefaultAsync() ?? string.Empty;

    public async Task<Models.RentalOrder?> FindOrderAsync(string orderNo) =>
        await _db.RentalOrders.FirstOrDefaultAsync(o => o.OrderNo == orderNo);

    public async Task<int?> FindSupplementPayIdAsync(string outTradeNo) =>
        await _db.PaymentRecords.AsNoTracking()
            .Where(p => p.OutTradeNo == outTradeNo && p.BizType == "supplement")
            .Select(p => (int?)p.PayId)
            .FirstOrDefaultAsync();

    public async Task<string> LatestPayTypeAsync(int orderId) =>
        await _db.PaymentRecords.AsNoTracking()
            .Where(p => p.OrderId == orderId)
            .OrderByDescending(p => p.PayId)
            .Select(p => p.PayType ?? "")
            .FirstOrDefaultAsync() ?? "";

    public async Task ReloadAsync(Models.RentalOrder order) => await _db.Entry(order).ReloadAsync();

    public async Task<Models.PaymentRecord?> LatestArrivedAsync(int orderId) =>
        await _db.PaymentRecords.AsNoTracking()
            .Where(p => p.OrderId == orderId && PayStatuses.MoneyArrived.Contains(p.PayStatus))
            .OrderByDescending(p => p.PayId)
            .FirstOrDefaultAsync();

    public async Task<Models.PaymentRecord?> FindPayRecordAsync(int payId, string? bizType = null)
    {
        var q = _db.PaymentRecords.AsNoTracking().Where(p => p.PayId == payId);
        if (!string.IsNullOrWhiteSpace(bizType)) q = q.Where(p => p.BizType == bizType);
        return await q.FirstOrDefaultAsync();
    }

    public async Task<bool> IsOrderOwnedByAsync(int orderId, int customerId) =>
        await _db.RentalOrders.AnyAsync(o => o.OrderId == orderId && o.CustomerId == customerId);

    public async Task SetPendingChannelAsync(int orderId, string payType)
    {
        var pending = await _db.PaymentRecords
            .Where(p => p.OrderId == orderId && p.PayStatus == "待支付")
            .ToListAsync();
        if (pending.Count == 0) return;
        foreach (var record in pending) record.SetChannel(payType);
        await _db.SaveChangesAsync();
    }
}
