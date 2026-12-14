using System.Security.Cryptography;
using System.Text;

namespace ERental.Services;

internal static class AdminCredentialProvider
{
    public const string Account = "trq";

    private static readonly HashSet<string> WeakPasswords = new(StringComparer.Ordinal)
    {
        "123456", "12345678", "admin", "password", "admin123", "erental"
    };

    private const int MinLength = 8;

    private const string Letters = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz";
    private const string Digits = "23456789";

    public sealed record Credential(string Password, string Source, string? GeneratedFilePath);

    public static Credential Resolve(IConfiguration? config, IHostEnvironment? env)
    {
        var configured = (config?["Admin:InitialPassword"] ?? "").Trim();
        if (IsStrong(configured)) return new Credential(configured, "配置项 Admin:InitialPassword", null);

        var path = (config?["Admin:InitialPasswordFile"] ?? "").Trim();
        if (path.Length == 0 && env is not null)
            path = Path.Combine(env.ContentRootPath, "App_Data", "admin-initial-password.txt");
        if (path.Length > 0)
        {
            path = Path.GetFullPath(path);
            if (File.Exists(path))
            {
                var fromFile = File.ReadAllText(path).Trim();
                if (IsStrong(fromFile)) return new Credential(fromFile, $"口令文件 {path}", null);
            }
        }

        var password = string.Concat(
            RandomNumberGenerator.GetString(Letters, 2),
            RandomNumberGenerator.GetString(Digits, 2),
            RandomNumberGenerator.GetString(Letters + Digits, 8));

        if (path.Length == 0) return new Credential(password, "系统随机生成（未启用文件，口令仅在控制台输出）", null);

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, password + Environment.NewLine, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return new Credential(password, $"系统随机生成（已写入 {path}）", path);
    }

    public static bool IsLegacyDefaultHash(string? passwordHash)
    {
        if (string.IsNullOrWhiteSpace(passwordHash)) return false;
        try { return BCrypt.Net.BCrypt.Verify("123456", passwordHash); }
        catch { return false; }
    }

    public static bool IsStrong(string? value)
        => !string.IsNullOrWhiteSpace(value)
           && value.Trim().Length >= MinLength
           && !WeakPasswords.Contains(value.Trim());
}
