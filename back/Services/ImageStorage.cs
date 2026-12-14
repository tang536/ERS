using ERental.Data;

namespace ERental.Services;

public class ImageStorage(IWebHostEnvironment env)
{
    private readonly IWebHostEnvironment _env = env;

    private static readonly string[] AllowedImageExt = [".jpg", ".jpeg", ".png", ".webp", ".gif"];

    private static readonly Dictionary<string, string> ExtAlias = new(StringComparer.OrdinalIgnoreCase)
    {
        [".jpg"] = ".jpg",
        [".jpeg"] = ".jpg",
        [".png"] = ".png",
        [".webp"] = ".webp",
        [".gif"] = ".gif"
    };

    private const long MaxImageBytes = 5 * 1024 * 1024;

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static string? DetectImageFormat(ReadOnlySpan<byte> header)
    {
        if (header.Length >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF) return ".jpg";
        if (header.Length >= 8 && header[..8].SequenceEqual(PngSignature)) return ".png";
        if (header.Length >= 6 && (header[..6].SequenceEqual("GIF87a"u8) || header[..6].SequenceEqual("GIF89a"u8))) return ".gif";
        if (header.Length >= 12 && header[..4].SequenceEqual("RIFF"u8) && header[8..12].SequenceEqual("WEBP"u8)) return ".webp";
        return null;
    }

    public static async Task<string> ValidateImageAsync(IFormFile file, IReadOnlyCollection<string> allowedExt, CancellationToken ct = default)
    {
        await using var stream = file.OpenReadStream();
        var header = new byte[12];
        var read = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, ct);
        return ValidateImage(file.FileName, header.AsSpan(0, read), allowedExt);
    }

    public static string ValidateImage(string fileName, ReadOnlySpan<byte> header, IReadOnlyCollection<string> allowedExt)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (!allowedExt.Contains(ext)) throw new BusinessException("仅支持 jpg / jpeg / png / webp / gif 格式的图片");

        var actual = DetectImageFormat(header)
            ?? throw new BusinessException("文件内容不是可识别的图片，请重新选择原始图片");

        if (!string.Equals(ExtAlias.GetValueOrDefault(ext), actual, StringComparison.Ordinal))
            throw new BusinessException("图片内容与扩展名不一致，请改用原始图片文件");

        return ext;
    }

    private string RootUploadsPath
    {
        get
        {
            var root = _env.WebRootPath;
            if (root.Length == 0) root = Path.Combine(_env.ContentRootPath, "wwwroot");
            return Path.Combine(root, "uploads");
        }
    }

    public async Task<string> SaveAsync(IFormFile? file, string subDir) => await SaveAsync(file, subDir, null, MaxImageBytes);

    public static bool IsOwnedUrl(string? url, string subDir)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        var prefix = $"/uploads/{subDir.Trim().Trim('/')}/";
        return url.Trim().StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    public async Task<string> SaveAsync(IFormFile? file, string subDir, string? namePrefix, long maxBytes = MaxImageBytes)
    {
        if (file == null || file.Length == 0) throw new BusinessException("请选择要上传的图片");
        if (file.Length > maxBytes)
        {
            var limitMb = Math.Max(1, maxBytes / (1024 * 1024));
            throw new BusinessException($"图片不能超过 {limitMb}MB，请压缩后再上传");
        }

        var ext = await ValidateImageAsync(file, AllowedImageExt);

        var bucket = AppClock.Now.ToString("yyyy-MM");
        var rel = $"{subDir}/{bucket}";
        var dir = Path.Combine(RootUploadsPath, subDir, bucket);
        Directory.CreateDirectory(dir);

        var prefix = SanitizePrefix(namePrefix);
        var name = $"{prefix}{AppClock.Now:yyyyMMddHHmmss}_{Guid.NewGuid().ToString("N")[..8]}{ext}";
        await using (var fs = new FileStream(Path.Combine(dir, name), FileMode.Create))
        {
            await file.CopyToAsync(fs);
        }
        return $"/uploads/{rel}/{name}";
    }

    private static string SanitizePrefix(string? prefix)
    {
        if (string.IsNullOrWhiteSpace(prefix)) return string.Empty;
        var sb = new System.Text.StringBuilder(prefix.Length + 1);
        foreach (var ch in prefix.Trim())
        {
            if (char.IsLetterOrDigit(ch) || ch is '_' or '-') sb.Append(ch);
        }
        return sb.Length == 0 ? string.Empty : sb.ToString() + "_";
    }

    public async Task<string> SaveStreamAsync(Stream content, string subDir, string ext)
    {
        if (!AllowedImageExt.Contains(ext.ToLowerInvariant())) throw new BusinessException("仅支持 jpg / jpeg / png / webp / gif 格式的图片");

        await using var buffered = new MemoryStream();
        await content.CopyToAsync(buffered);
        if (buffered.Length == 0) throw new BusinessException("图片内容为空，请重新生成");
        if (buffered.Length > MaxImageBytes) throw new BusinessException("图片不能超过 5MB，请压缩后再上传");

        buffered.Seek(0, SeekOrigin.Begin);
        var header = new byte[12];
        var read = await buffered.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, CancellationToken.None);
        var actual = DetectImageFormat(header.AsSpan(0, read))
            ?? throw new BusinessException("文件内容不是可识别的图片，请重新生成");

        var normalizedExt = ext.ToLowerInvariant();
        if (!string.Equals(ExtAlias.GetValueOrDefault(normalizedExt), actual, StringComparison.Ordinal))
            throw new BusinessException("图片内容与扩展名不一致，请重新生成");

        var dir = Path.Combine(RootUploadsPath, subDir, AppClock.Now.ToString("yyyy-MM"));
        Directory.CreateDirectory(dir);

        var name = $"{AppClock.Now:yyyyMMddHHmmss}_{Guid.NewGuid().ToString("N")[..8]}{normalizedExt}";
        var path = Path.Combine(dir, name);
        await using (var fs = new FileStream(path, FileMode.Create))
        {
            buffered.Seek(0, SeekOrigin.Begin);
            await buffered.CopyToAsync(fs);
        }
        return $"/uploads/{subDir}/{AppClock.Now:yyyy-MM}/{name}";
    }

    public void Delete(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        if (!url.StartsWith("/uploads/", StringComparison.OrdinalIgnoreCase)) return;
        var rel = url["/uploads/".Length..].Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
        if (rel.Length == 0) return;
        var root = Path.GetFullPath(RootUploadsPath);
        if (!root.EndsWith(Path.DirectorySeparatorChar)) root += Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(root, rel));
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return;
        if (File.Exists(full))
        {
            try { File.Delete(full); } catch {}
        }
    }
}
