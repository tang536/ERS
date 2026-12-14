using ERental.Data;

namespace ERental.Services;

public sealed class SystemStartupService(AppDbContext db, IConfiguration config, IHostEnvironment env, EvidenceArchiveService archive, ILogger<SystemStartupService> logger)
{
    public StartupReport Startup()
    {
        var tableCount = db.Model.GetEntityTypes().Count();

        DbInitializer.EnsureDatabase(db);
        DatabaseClock.EnsureSessionMatchesLocalTime(db);
        DbInitializer.EnsureSchemaUpgrades(db);
        try
        {
            var migrated = LegacyAvatarMigration.Backfill(db, env.ContentRootPath);
            if (migrated > 0) logger.LogInformation("已回填 {Count} 个存量头像地址", migrated);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "存量头像回填失败，已跳过");
        }
        DbInitializer.Seed(db, config, env, logger);

        try
        {
            archive.ArchiveOnce();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "证据照片归档失败，已跳过（不影响启动）");
        }

        var report = new StartupReport(
            TableCount: tableCount,
            ConfigCount: db.SystemConfigs.Count(),
            AccountCount: db.SystemUsers.Count(),
            MemberLevelCount: db.MemberRights.Count());

        logger.LogInformation("startup() 完成：{Tables} 个实体映射就绪，配置项 {Configs} 条，账号 {Accounts} 个，会员等级 {Levels} 档", report.TableCount, report.ConfigCount, report.AccountCount, report.MemberLevelCount);

        return report;
    }
}

public sealed record StartupReport(int TableCount, int ConfigCount, int AccountCount, int MemberLevelCount);
