namespace ERental.DTOs;

public class CreateUserDto
{
    public string LoginAccount { get; init; } = string.Empty;
    public string Password { get; init; } = string.Empty;
    public string UserName { get; init; } = string.Empty;
    public string RoleType { get; init; } = string.Empty;
}

public class UpdateUserDto
{
    public string? UserName { get; init; }
    public string? Password { get; init; }
    public int? UserStatus { get; init; }
}

public class UserDto
{
    public int UserId { get; init; }
    public string LoginAccount { get; init; } = string.Empty;
    public string UserName { get; init; } = string.Empty;
    public string RoleName { get; init; } = string.Empty;
    public int UserStatus { get; init; }
    public int LoginFailCount { get; init; }
    public string? AvatarUrl { get; init; }
    public bool MustChangePassword { get; init; }
}

public class ResetPasswordResultDto
{
    public string TemporaryPassword { get; init; } = string.Empty;
    public DateTime ExpiresAt { get; init; }
}
