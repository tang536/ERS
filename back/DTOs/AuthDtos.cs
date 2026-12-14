using System.Text.Json.Serialization;

namespace ERental.DTOs;

public class StaffLoginDto
{
    public string LoginAccount { get; init; } = string.Empty;
    public string Password { get; init; } = string.Empty;
    public string RoleType { get; init; } = string.Empty;
    public string SliderTicket { get; init; } = string.Empty;
}

public class CustomerLoginDto
{
    public string Account { get; init; } = string.Empty;
    public string Password { get; init; } = string.Empty;
    public string SliderTicket { get; init; } = string.Empty;
}

public class SliderVerifyDto
{
    public string Id { get; init; } = string.Empty;
    public int Offset { get; init; }
}

public class RefreshTokenDto
{
    public string RefreshToken { get; init; } = string.Empty;
}

public class CustomerRegisterDto
{
    public string LoginAccount { get; init; } = string.Empty;
    public string Password { get; init; } = string.Empty;
    public string? ReferralCode { get; init; }
}

public class CustomerProfileDto
{
    public string? FullName { get; init; }
    public string? IdCard { get; init; }
    public string? ContactPhone { get; init; }
}

public class DeactivateAccountDto
{
    public string Password { get; init; } = string.Empty;
}

public class ChangePasswordDto
{
    public string OldPassword { get; init; } = string.Empty;
    public string NewPassword { get; init; } = string.Empty;
}

public class LoginResponseDto
{
    public string Token { get; init; } = string.Empty;
    public string LoginAccount { get; init; } = string.Empty;
    public string UserType { get; init; } = string.Empty;
    public string RoleName { get; init; } = string.Empty;
    public string? MemberLevel { get; init; }
    public IReadOnlyList<string> PermissionCodes { get; init; } = [];
    public string UserName { get; init; } = string.Empty;
    public int UserId { get; init; }
    public string? AvatarUrl { get; init; }
    public bool ProfileCompleted { get; init; } = true;
    public bool MustChangePassword { get; init; }
    public DateTime? PasswordResetExpire { get; init; }
    [JsonIgnore]
    public string RefreshToken { get; init; } = string.Empty;
}
