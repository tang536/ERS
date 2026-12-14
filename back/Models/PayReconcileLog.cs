using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using ERental.Data;

namespace ERental.Models;

[Table("pay_reconcile_log")]
public class PayReconcileLog
{
    private const int DetailMaxLength = 200;
    private const int ChannelMaxLength = 10;
    private const int OrderNoMaxLength = 64;
    private const int StatusMaxLength = 20;
    private const int ActionMaxLength = 20;

    [Key]
    [Column("id")]
    public long Id { get; init; }

    [MaxLength(ChannelMaxLength)]
    [Column("channel")]
    public string Channel { get; private set; } = string.Empty;

    [MaxLength(OrderNoMaxLength)]
    [Column("order_no")]
    public string OrderNo { get; private set; } = string.Empty;

    [Column("pay_id")]
    public int? PayId { get; private set; }

    [MaxLength(StatusMaxLength)]
    [Column("local_status")]
    public string LocalStatus { get; private set; } = string.Empty;

    [MaxLength(StatusMaxLength)]
    [Column("channel_status")]
    public string? ChannelStatus { get; private set; }

    [Column("local_amount", TypeName = "decimal(10,2)")]
    public decimal LocalAmount { get; private set; }

    [Column("channel_amount", TypeName = "decimal(10,2)")]
    public decimal? ChannelAmount { get; private set; }

    [MaxLength(ActionMaxLength)]
    [Column("action")]
    public string Action { get; private set; } = string.Empty;

    [MaxLength(DetailMaxLength)]
    [Column("detail")]
    public string Detail { get; private set; } = string.Empty;

    [Column("created_at")]
    public DateTime CreatedAt { get; private set; } = AppClock.Now;

    public static PayReconcileLog Create(string channel, string? orderNo, int? payId, string? localStatus,
        string? channelStatus, decimal localAmount, decimal? channelAmount, string action, string? detail) => new()
        {
            Channel = Cut(channel, ChannelMaxLength),
            OrderNo = Cut(orderNo, OrderNoMaxLength),
            PayId = payId,
            LocalStatus = Cut(localStatus, StatusMaxLength),
            ChannelStatus = string.IsNullOrWhiteSpace(channelStatus) ? null : Cut(channelStatus, StatusMaxLength),
            LocalAmount = localAmount,
            ChannelAmount = channelAmount,
            Action = Cut(action, ActionMaxLength),
            Detail = Cut(detail, DetailMaxLength),
            CreatedAt = AppClock.Now
        };

    private static string Cut(string? value, int max) =>
        string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim()[..Math.Min(value.Trim().Length, max)];
}
