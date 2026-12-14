using ERental.Data;
using Microsoft.EntityFrameworkCore;

namespace ERental.Services;

public sealed class EvidenceArchiveService(AppDbContext db, IWebHostEnvironment env, ILogger<EvidenceArchiveService> logger)
{
    private const string KeyArchiveDays = "upload_archive_days";

    private static readonly string[] EvidenceDirs = ["handover", "maintenance"];

    private readonly AppDbContext _db = db;
    private readonly IWebHostEnvironment _env = env;
    private readonly ILogger<EvidenceArchiveService> _logger = logger;

    private string RootUploadsPath
    {
        get
        {
            var root = _env.WebRootPath;
            if (root.Length == 0) root = Path.Combine(_env.ContentRootPath, "wwwroot");
            return Path.Combine(root, "uploads");
        }
    }

    public int ArchiveOnce()
    {
        var days = int.TryParse(
            _db.SystemConfigs.FirstOrDefault(c => c.ConfigKey == KeyArchiveDays)?.ConfigValue, out var v) ? v : 180;
        if (days <= 0) return 0;

        var cutoff = AppClock.Now.AddDays(-days);
        var moved = 0;

        foreach (var sub in EvidenceDirs)
        {
            var srcRoot = Path.Combine(RootUploadsPath, sub);
            if (!Directory.Exists(srcRoot)) continue;

            foreach (var file in Directory.EnumerateFiles(srcRoot, "*", SearchOption.AllDirectories))
            {
                var info = new FileInfo(file);
                if (info.LastWriteTime >= cutoff) continue;

                var month = info.LastWriteTime.ToString("yyyy-MM");
                var destDir = Path.Combine(RootUploadsPath, "_archive", month, sub);
                Directory.CreateDirectory(destDir);

                var relOld = RelativeUrl(file);
                var destName = info.Name;
                var dest = Path.Combine(destDir, destName);
                var n = 1;
                while (File.Exists(dest))
                {
                    destName = $"{Path.GetFileNameWithoutExtension(info.Name)}_{n}{info.Extension}";
                    dest = Path.Combine(destDir, destName);
                    n++;
                }

                try
                {
                    File.Move(file, dest);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "照片归档跳过 {File}", info.FullName);
                    continue;
                }

                var relNew = $"/uploads/_archive/{month}/{sub}/{destName}";
                RewritePaths(relOld, relNew);
                moved++;
            }
        }

        if (moved > 0) _logger.LogInformation("证据照片归档：移动 {Count} 张（保留 {Days} 天）", moved, days);
        return moved;
    }

    private string RelativeUrl(string fullPath)
    {
        var rel = Path.GetRelativePath(RootUploadsPath, fullPath).Replace('\\', '/');
        return $"/uploads/{rel}";
    }

    private void RewritePaths(string oldUrl, string newUrl)
    {
        _db.Database.ExecuteSqlRaw(
            "UPDATE order_handover SET photo_paths = REPLACE(photo_paths, {0}, {1}) WHERE photo_paths LIKE {2}",
            oldUrl, newUrl, $"%{oldUrl}%");
        _db.Database.ExecuteSqlRaw(
            "UPDATE maintenance_order SET fault_image = REPLACE(fault_image, {0}, {1}) WHERE fault_image LIKE {2}",
            oldUrl, newUrl, $"%{oldUrl}%");
    }
}
