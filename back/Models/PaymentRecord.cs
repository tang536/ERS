using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using ERental.Services;

namespace ERental.Models;

[Table("payment_record")]
public class PaymentRecord
{
    [Key]
    [Column("pay_id")]
    public int PayId { get; init; }

    [Column("order_id")]
    public int OrderId { get; private set; }

    [ForeignKey("OrderId")]
    public RentalOrder? RentalOrder { get; init; }

    [Column("pay_amount", TypeName = "decimal(10,2)")]
    public decimal PayAmount { get; private set; }

    [MaxLength(10)]
    [Column("pay_type")]
    public string? PayType { get; private set; }

    [MaxLength(10)]
    [Column("pay_status")]
    public string PayStatus { get; private set; } = "待支付";

    [Column("pay_time")]
    public DateTime? PayTime { get; private set; }

    [Column("refund_amount", TypeName = "decimal(10,2)")]
    public decimal RefundAmount { get; private set; }

    [MaxLength(50)]
    [Column("transaction_no")]
    public string? TransactionNo { get; private set; }

    [MaxLength(10)]
    [Column("biz_type")]
    public string BizType { get; private set; } = "order";

    [MaxLength(64)]
    [Column("out_trade_no")]
    public string? OutTradeNo { get; private set; }

    private const string BizTypeOrder = "order";
    private const string BizTypeSupplement = "supplement";

    private static readonly string[] LegalPayStatuses = ["待支付", "已支付", "部分退款", "已退款", "已取消"];

    public static PaymentRecord Create(int orderId, decimal payAmount, string? payType,
        string bizType = BizTypeOrder, string? outTradeNo = null, string payStatus = "待支付")
    {
        if (orderId <= 0) throw new BusinessException("支付流水必须关联有效订单");
        if (payAmount < 0) throw new BusinessException("支付金额不能为负数");
        if (bizType is not (BizTypeOrder or BizTypeSupplement))
            throw new BusinessException("支付流水业务类型非法：" + bizType);
        if (Array.IndexOf(LegalPayStatuses, payStatus) < 0)
            throw new BusinessException("支付流水状态值非法：" + payStatus);
        if ((outTradeNo?.Length ?? 0) > 64) throw new BusinessException("商户订单号不能超过 64 个字符");

        return new PaymentRecord
        {
            OrderId = orderId,
            PayAmount = payAmount,
            PayType = string.IsNullOrWhiteSpace(payType) ? null : payType.Trim(),
            BizType = bizType,
            OutTradeNo = string.IsNullOrWhiteSpace(outTradeNo) ? null : outTradeNo,
            PayStatus = payStatus,
        };
    }

    public void MarkPaid(string payType, DateTime payTime, string? transactionNo, decimal? actualAmount = null)
    {
        PayStatus = "已支付";
        PayType = string.IsNullOrWhiteSpace(payType) ? PayType : payType.Trim();
        PayTime = payTime;
        TransactionNo = string.IsNullOrWhiteSpace(transactionNo) ? TransactionNo : transactionNo.Trim();
        if (actualAmount.HasValue) PayAmount = actualAmount.Value;
    }

    public void Cancel() => PayStatus = "已取消";

    public void SetChannel(string channel) => PayType = channel.Trim();

    public void PreparePayment(string channel, decimal amount)
    {
        PayType = channel.Trim();
        PayAmount = amount;
    }

    public void ApplyRefund(decimal refundedTotal)
    {
        RefundAmount = refundedTotal;
        PayStatus = refundedTotal >= PayAmount ? "已退款" : "部分退款";
    }
}
