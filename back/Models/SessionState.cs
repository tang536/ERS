using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using ERental.Data;
using ERental.Services;

namespace ERental.Models;

[Table("session_state")]
public class SessionState
{
    private const int MaxSessionKey = 64;
    private const int MaxToken = 64;
    private const int MaxRevokedReason = 100;

    [Key]
    [Column("session_id")]
    public int SessionId { get; init; }

    [Required, MaxLength(MaxSessionKey)]
    [Column("session_key")]
    public string SessionKey { get; init; } = string.Empty;

    [MaxLength(MaxToken)]
    [Column("session_token")]
    public string? SessionToken { get; private set; }

    [MaxLength(MaxToken)]
    [Column("refresh_jti")]
    public string? RefreshJti { get; private set; }

    [MaxLength(MaxRevokedReason)]
    [Column("revoked_reason")]
    public string? RevokedReason { get; private set; }

    [Column("update_time")]
    public DateTime UpdateTime { get; private set; } = AppClock.Now;

    public static SessionState Create(string key, string? token, string? refreshJti, string? revokedReason)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > MaxSessionKey)
            throw new BusinessException("会话键无效");
        return new SessionState
        {
            SessionKey = key.Trim(),
            SessionToken = Clip(token, MaxToken),
            RefreshJti = Clip(refreshJti, MaxToken),
            RevokedReason = Clip(revokedReason, MaxRevokedReason),
            UpdateTime = AppClock.Now,
        };
    }

    public void Update(string? token, string? refreshJti, string? revokedReason)
    {
        SessionToken = Clip(token, MaxToken);
        RefreshJti = Clip(refreshJti, MaxToken);
        RevokedReason = Clip(revokedReason, MaxRevokedReason);
        UpdateTime = AppClock.Now;
    }

    private static string? Clip(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        return trimmed.Length <= max ? trimmed : trimmed[..max];
    }
}
