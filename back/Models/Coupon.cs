using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using ERental.Data;
using ERental.Services;

namespace ERental.Models;

[Table("coupon")]
public class Coupon
{
    private static readonly string[] LegalStatuses = ["启用", "停用"];

    [Key]
    [Column("coupon_id")]
    public int CouponId { get; init; }

    [Required, MaxLength(40)]
    [Column("name")]
    public string Name { get; private set; } = string.Empty;

    [Column("amount", TypeName = "decimal(10,2)")]
    public decimal Amount { get; private set; }

    [Column("min_amount", TypeName = "decimal(10,2)")]
    public decimal MinAmount { get; private set; }

    [Column("valid_from")]
    public DateTime ValidFrom { get; private set; }

    [Column("valid_to")]
    public DateTime ValidTo { get; private set; }

    [Column("total_qty")]
    public int TotalQty { get; private set; }

    [Column("issued_qty")]
    public int IssuedQty { get; private set; }

    [Column("per_limit")]
    public int PerLimit { get; private set; } = 1;

    [MaxLength(10)]
    [Column("status")]
    public string Status { get; private set; } = "启用";

    [MaxLength(20)]
    [Column("redeem_code")]
    public string? RedeemCode { get; private set; }

    [Column("redeem_open")]
    public bool RedeemOpen { get; private set; }

    [MaxLength(255)]
    [Column("image_url")]
    public string? ImageUrl { get; private set; }

    [Column("create_time")]
    public DateTime CreateTime { get; init; } = AppClock.Now;

    [NotMapped]
    public bool IsActive => Status == "启用";

    public static Coupon Create(string name, decimal amount, decimal minAmount,
        DateTime validFrom, DateTime validTo, int totalQty, int perLimit,
        string? redeemCode = null, bool redeemOpen = false)
    {
        Validate(name, amount, minAmount, validFrom, validTo, totalQty, perLimit);
        return new Coupon
        {
            Name = name.Trim(),
            Amount = amount,
            MinAmount = minAmount,
            ValidFrom = validFrom,
            ValidTo = validTo,
            TotalQty = totalQty,
            PerLimit = perLimit,
            Status = "启用",
            RedeemCode = NormalizeCode(redeemCode),
            RedeemOpen = redeemOpen && !string.IsNullOrWhiteSpace(redeemCode),
        };
    }

    public void Update(string name, decimal amount, decimal minAmount,
        DateTime validFrom, DateTime validTo, int totalQty, int perLimit,
        string? redeemCode = null, bool redeemOpen = false)
    {
        Validate(name, amount, minAmount, validFrom, validTo, totalQty, perLimit);
        Name = name.Trim();
        Amount = amount;
        MinAmount = minAmount;
        ValidFrom = validFrom;
        ValidTo = validTo;
        TotalQty = totalQty;
        PerLimit = perLimit;
        RedeemCode = NormalizeCode(redeemCode);
        RedeemOpen = redeemOpen && RedeemCode != null;
    }

    public void SetRedeemOpen(bool open)
    {
        if (open && RedeemCode == null) throw new BusinessException("请先为该券设置兑换码，再开放领取");
        RedeemOpen = open;
    }

    public void SetImage(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            ImageUrl = null;
            return;
        }
        var trimmed = url.Trim();
        if (!ImageStorage.IsOwnedUrl(trimmed, "coupon"))
            throw new BusinessException("券图片只支持本站上传的 /uploads/coupon/ 地址");
        ImageUrl = trimmed;
    }

    public static string? NormalizeCode(string? code)
    {
        var c = (code ?? string.Empty).Trim().ToUpperInvariant();
        if (c.Length == 0) return null;
        if (c.Length is < 4 or > 20) throw new BusinessException("兑换码需为 4~20 位字母或数字");
        if (!c.All(char.IsAsciiLetterOrDigit)) throw new BusinessException("兑换码只能包含字母和数字");
        return c;
    }

    public void SetStatus(string status)
    {
        if (Array.IndexOf(LegalStatuses, status) < 0) throw new BusinessException("券状态只能是「启用/停用」");
        Status = status;
    }

    public void MarkIssued() => IssuedQty++;

    public bool ValidAt(DateTime at) => at >= ValidFrom && at <= ValidTo;

    public bool HasStock => TotalQty == 0 || IssuedQty < TotalQty;

    private static void Validate(string name, decimal amount, decimal minAmount,
        DateTime validFrom, DateTime validTo, int totalQty, int perLimit)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new BusinessException("券名称不能为空");
        if (amount <= 0) throw new BusinessException("券面额必须大于 0");
        if (minAmount < 0) throw new BusinessException("使用门槛不能为负数");
        if (validTo <= validFrom) throw new BusinessException("失效时间必须晚于生效时间");
        if (totalQty < 0) throw new BusinessException("发放总量不能为负数");
        if (perLimit < 1) throw new BusinessException("每人限领至少 1 张");
    }
}
