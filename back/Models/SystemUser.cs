using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;
using ERental.Services;

namespace ERental.Models;

[Table("system_user")]
public class SystemUser
{
    [Key]
    [Column("user_id")]
    public int UserId { get; init; }

    [Required, MaxLength(20)]
    [Column("login_account")]
    public string LoginAccount { get; private set; } = string.Empty;

    [JsonIgnore]
    [Required, MaxLength(100)]
    [Column("login_pwd")]
    public string LoginPwd { get; private set; } = string.Empty;

    [Column("role_id")]
    public int RoleId { get; private set; }

    [ForeignKey("RoleId")]
    public Role? Role { get; init; }

    [MaxLength(20)]
    [Column("user_name")]
    public string? UserName { get; private set; }

    [MaxLength(255)]
    [Column("avatar_url")]
    public string? AvatarUrl { get; private set; }

    [Column("user_status")]
    public int UserStatus { get; private set; } = 1;

    [Column("login_fail_count")]
    public int LoginFailCount { get; private set; }

    [Column("lock_until")]
    public DateTime? LockUntil { get; private set; }

    [Column("must_change_password")]
    public bool MustChangePassword { get; private set; }

    [Column("pwd_reset_expire")]
    public DateTime? PwdResetExpire { get; private set; }

    [NotMapped]
    public virtual string UserType => "staff";

    public static T CreateStaff<T>(string loginAccount, string passwordHash, int roleId, string? userName = null)
        where T : SystemUser, new()
    {
        if (string.IsNullOrWhiteSpace(loginAccount)) throw new BusinessException("登录账号不能为空");
        if (string.IsNullOrWhiteSpace(passwordHash)) throw new BusinessException("密码哈希不能为空");
        if (roleId <= 0) throw new BusinessException("员工必须关联有效角色");

        var user = new T
        {
            LoginAccount = loginAccount.Trim(),
            LoginPwd = passwordHash,
            RoleId = roleId,
            UserName = string.IsNullOrWhiteSpace(userName) ? loginAccount.Trim() : userName.Trim(),
            UserStatus = 1,
            LoginFailCount = 0,
            LockUntil = null,
        };
        return user;
    }

    public void Rename(string? userName)
    {
        if (!string.IsNullOrWhiteSpace(userName)) UserName = userName.Trim();
    }

    public void SetAvatar(string? url) =>
        AvatarUrl = string.IsNullOrWhiteSpace(url) ? null : url.Trim();

    public void SetPasswordHash(string passwordHash, bool requireChange = false, DateTime? expire = null)
    {
        LoginPwd = passwordHash;
        LoginFailCount = 0;
        LockUntil = null;
        MustChangePassword = requireChange;
        PwdResetExpire = requireChange ? expire : null;
    }

    public void CompletePasswordChange(string passwordHash)
    {
        LoginPwd = passwordHash;
        LoginFailCount = 0;
        LockUntil = null;
        MustChangePassword = false;
        PwdResetExpire = null;
    }

    public void ChangeStatus(int status) => UserStatus = status;

    public void Deactivate() => UserStatus = 0;

    public void RecordLoginFailure() => LoginFailCount++;

    public void RecordLoginSuccess()
    {
        LoginFailCount = 0;
        LockUntil = null;
    }
}
