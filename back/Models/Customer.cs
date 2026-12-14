using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;
using ERental.Data;

namespace ERental.Models;

[Table("customer")]
public class Customer
{
    [Key]
    [Column("customer_id")]
    public int CustomerId { get; init; }

    [MaxLength(20)]
    [Column("login_account")]
    public string? LoginAccount { get; private set; }

    [MaxLength(18)]
    [Column("id_card")]
    public string? IdCard { get; private set; }

    [Required, MaxLength(20)]
    [Column("full_name")]
    public string FullName { get; private set; } = string.Empty;

    [MaxLength(11)]
    [Column("contact_phone")]
    public string? ContactPhone { get; private set; }

    [MaxLength(255)]
    [Column("avatar_url")]
    public string? AvatarUrl { get; private set; }

    public void SetAvatar(string? url) =>
        AvatarUrl = string.IsNullOrWhiteSpace(url) ? null : url.Trim();

    [JsonIgnore]
    [MaxLength(100)]
    [Column("login_password")]
    public string? LoginPassword { get; private set; }

    [MaxLength(20)]
    [Column("member_level")]
    public string MemberLevel { get; private set; } = "普通会员";

    [ForeignKey(nameof(MemberLevel))]
    public MemberRights? MemberRights { get; private init; }

    [NotMapped]
    public decimal MemberDiscount { get; private set; } = 1.00m;

    [MaxLength(10)]
    [Column("account_status")]
    public string AccountStatus { get; private set; } = "正常";

    [Column("create_time")]
    public DateTime CreateTime { get; init; } = AppClock.Now;

    [Column("points")]
    public int Points { get; private set; }

    [Column("version")]
    [ConcurrencyCheck]
    public int Version { get; private set; } = 1;

    private readonly List<RentalOrder> _rentalOrders = [];
    [JsonIgnore] public IReadOnlyCollection<RentalOrder> RentalOrders => _rentalOrders;
    [NotMapped]
    public bool ProfileCompleted => !string.IsNullOrWhiteSpace(IdCard) && !string.IsNullOrWhiteSpace(ContactPhone);

    public static Customer Register(string loginAccount, string? fullName, string? passwordHash) => new()
    {
        LoginAccount = loginAccount.Trim(),
        FullName = string.IsNullOrWhiteSpace(fullName) ? loginAccount.Trim() : fullName.Trim(),
        LoginPassword = string.IsNullOrWhiteSpace(passwordHash) ? null : passwordHash,
        MemberLevel = "普通会员",
        AccountStatus = "正常",
        Version = 1,
    };

    public static Customer WalkIn(string fullName, string idCard, string? contactPhone) => new()
    {
        LoginAccount = null,
        LoginPassword = null,
        FullName = fullName.Trim(),
        IdCard = idCard.Trim(),
        ContactPhone = string.IsNullOrWhiteSpace(contactPhone) ? null : contactPhone.Trim(),
        MemberLevel = "普通会员",
        AccountStatus = "正常",
        Version = 1,
    };

    public void UpdateProfile(string? fullName, string? idCard, string? contactPhone)
    {
        if (!string.IsNullOrWhiteSpace(fullName)) FullName = fullName.Trim();
        if (!string.IsNullOrWhiteSpace(idCard)) IdCard = idCard.Trim();
        if (!string.IsNullOrWhiteSpace(contactPhone)) ContactPhone = contactPhone.Trim();
    }

    public void AssignLoginAccount(string? account) =>
        LoginAccount = string.IsNullOrWhiteSpace(account) ? null : account.Trim();

    public void SetPasswordHash(string? hash) =>
        LoginPassword = string.IsNullOrWhiteSpace(hash) ? null : hash;

    public void ChangeMemberLevel(string level)
    {
        if (string.IsNullOrWhiteSpace(level)) return;
        MemberLevel = level.Trim();
    }

    public void ChangeMemberLevel(MemberRights rights)
    {
        ArgumentNullException.ThrowIfNull(rights);
        MemberLevel = rights.MemberLevel;
        SetMemberDiscount(rights.Discount);
    }

    public void SetMemberDiscount(decimal discount) =>
        MemberDiscount = discount is >= 0.5m and <= 1m ? discount : 1.00m;

    public void AddPoints(int delta) => Points = Math.Max(0, Points + delta);

    public void BumpVersion() => Version++;

    public void BumpVersion(int submittedVersion) => Version = submittedVersion + 1;

    public void DeactivateAccount()
    {
        AccountStatus = "已注销";
        LoginAccount = null;
        LoginPassword = null;
        IdCard = null;
        ContactPhone = null;
        FullName = $"已注销用户#{CustomerId}";
    }
}
