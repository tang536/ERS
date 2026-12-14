using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using ERental.Data;
using ERental.Services;

namespace ERental.Models;

[Table("customer_coupon")]
public class CustomerCoupon
{
    public const string StatusUnused = "未使用";
    public const string StatusUsed = "已使用";
    public const string StatusExpired = "已过期";

    [Key]
    [Column("id")]
    public int Id { get; init; }

    [Column("coupon_id")]
    public int CouponId { get; private set; }

    [ForeignKey(nameof(CouponId))]
    public Coupon? Coupon { get; init; }

    [Column("customer_id")]
    public int CustomerId { get; private set; }

    [ForeignKey(nameof(CustomerId))]
    public Customer? Customer { get; init; }

    [MaxLength(10)]
    [Column("status")]
    public string Status { get; private set; } = StatusUnused;

    [Column("receive_time")]
    public DateTime ReceiveTime { get; init; } = AppClock.Now;

    [Column("expire_time")]
    public DateTime ExpireTime { get; private set; }

    [Column("use_time")]
    public DateTime? UseTime { get; private set; }

    [Column("order_id")]
    public int? OrderId { get; private set; }

    [MaxLength(24)]
    [Column("code")]
    public string? Code { get; private set; }

    public static CustomerCoupon Issue(int couponId, int customerId, DateTime expireTime, string? code = null) => new()
    {
        CouponId = couponId,
        CustomerId = customerId,
        ExpireTime = expireTime,
        Status = StatusUnused,
        Code = code,
    };

    public void AssignCode(string code) => Code = code;

    public void Use(int orderId, DateTime now)
    {
        if (Status != StatusUnused) throw new BusinessException("该券已使用或已过期");
        Status = StatusUsed;
        OrderId = orderId;
        UseTime = now;
    }

    public void Release()
    {
        if (Status != StatusUsed) return;
        Status = StatusUnused;
        OrderId = null;
        UseTime = null;
    }

    public void ExpireIfNeeded(DateTime now)
    {
        if (Status == StatusUnused && ExpireTime < now) Status = StatusExpired;
    }
}
