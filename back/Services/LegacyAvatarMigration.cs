using ERental.Data;

namespace ERental.Services;

public static class LegacyAvatarMigration
{
    private static readonly string[] LegacyExts = [".jpg", ".jpeg", ".png", ".webp"];

    public static int Backfill(AppDbContext db, string contentRoot)
    {
        var dir = Path.Combine(contentRoot, "wwwroot", "uploads", "avatars");
        if (!Directory.Exists(dir)) return 0;

        var migrated = 0;

        foreach (var user in db.SystemUsers.Where(u => u.AvatarUrl == null).ToList())
        {
            var file = FindLegacyFile(dir, $"staff_{user.UserId}");
            if (file == null) continue;
            user.SetAvatar($"/uploads/avatars/{file}");
            migrated++;
        }

        foreach (var customer in db.Customers.Where(c => c.AvatarUrl == null).ToList())
        {
            var file = FindLegacyFile(dir, $"cust_{customer.CustomerId}");
            if (file == null) continue;
            customer.SetAvatar($"/uploads/avatars/{file}");
            migrated++;
        }

        if (migrated > 0) db.SaveChanges();
        return migrated;
    }

    private static string? FindLegacyFile(string dir, string nameWithoutExt)
    {
        foreach (var ext in LegacyExts)
        {
            var name = nameWithoutExt + ext;
            if (File.Exists(Path.Combine(dir, name))) return name;
        }
        return null;
    }
}
