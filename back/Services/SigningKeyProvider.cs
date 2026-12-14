using System.Security.Cryptography;
using System.Text;

namespace ERental.Services;

internal static class SigningKeyProvider
{
    public const int MinLength = 32;

    private const int SecretBytes = 48;

    private static readonly string[] InsecureMarkers = { "ChangeMe", "DoNotUseInProduction", "your-secret", "<" };

    public static string Resolve(IConfiguration cfg, IHostEnvironment env, out string source)
    {
        var configured = cfg["Jwt:Key"];
        if (IsAcceptable(configured))
        {
            source = "配置项 Jwt:Key";
            return configured!.Trim();
        }

        var path = cfg["Jwt:KeyFile"];
        if (string.IsNullOrWhiteSpace(path)) path = Path.Combine(env.ContentRootPath, "App_Data", "signing.key");
        path = Path.GetFullPath(path);

        if (File.Exists(path))
        {
            var existing = ReadKeyFile(path);
            if (IsAcceptable(existing))
            {
                source = "密钥文件 " + path;
                return existing!;
            }
        }

        var generated = Convert.ToBase64String(RandomNumberGenerator.GetBytes(SecretBytes));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            using var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var writer = new StreamWriter(fs, new UTF8Encoding(false));
            writer.Write(generated);

            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);

            source = "新生成的密钥文件 " + path;
        }
        catch (IOException)
        {
            generated = ReadKeyFile(path) ?? throw new InvalidOperationException($"密钥文件 {path} 已存在但内容不可用（长度不足 {MinLength}）。请删除它后重启，或显式配置 Jwt:Key。");
            source = "密钥文件 " + path;
        }

        return generated;
    }

    private static string? ReadKeyFile(string path)
    {
        try
        {
            return File.ReadAllText(path).Trim();
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static bool IsAcceptable(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        value = value.Trim();
        if (value.Length < MinLength) return false;
        return !InsecureMarkers.Any(m => value.Contains(m, StringComparison.OrdinalIgnoreCase));
    }
}
