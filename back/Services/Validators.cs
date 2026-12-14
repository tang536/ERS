using System.Text.RegularExpressions;

namespace ERental.Services;

internal static partial class Validators
{
    [GeneratedRegex(@"^\d{17}[\dXx]$")]
    private static partial Regex IdCardPattern();

    [GeneratedRegex(@"^1[3-9]\d{9}$")]
    private static partial Regex PhonePattern();

    [GeneratedRegex(@"^[A-Za-z0-9_\u4e00-\u9fa5]{3,20}$")]
    private static partial Regex LoginAccountPattern();

    public static bool IsIdCard(string? value) => !string.IsNullOrEmpty(value) && IdCardPattern().IsMatch(value);

    public static bool IsPhoneOrEmpty(string? value) => string.IsNullOrWhiteSpace(value) || PhonePattern().IsMatch(value);

    public static bool IsPhone(string? value) => !string.IsNullOrEmpty(value) && PhonePattern().IsMatch(value);

    public static bool IsLoginAccount(string? value) => !string.IsNullOrEmpty(value) && LoginAccountPattern().IsMatch(value);

    public static bool IsStrongPassword(string? value) => !string.IsNullOrEmpty(value) && value.Length >= 8 && value.Any(char.IsLetter) && value.Any(char.IsDigit);

    public const string PasswordRuleHint = "密码至少 8 位，且需同时包含字母和数字";
}
