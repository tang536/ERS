using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using ERental.Data;
using Microsoft.EntityFrameworkCore;

namespace ERental.Services;

public sealed record LogArchiveResult(string FileName, int Archived, int Deleted, long SizeBytes);

public sealed class LogArchiveService(AppDbContext db, IConfiguration config, IHostEnvironment env, ILogger<LogArchiveService> logger)
{
    private const int DefaultRetentionDays = 365;
    private const int MinRetentionDays = 30;
    private const int MaxRetentionDays = 3650;
    private const int BatchSize = 1000;

    private readonly AppDbContext _db = db;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false
    };

    public string ArchiveDirectory
    {
        get
        {
            var configured = config["Log:ArchiveDirectory"];
            var dir = string.IsNullOrWhiteSpace(configured)
                ? Path.Combine(env.ContentRootPath, "App_Data", "log-archive")
                : configured.Trim();
            return Path.GetFullPath(dir);
        }
    }

    public int RetentionDays => ClampRetention(int.TryParse(config["Log:RetentionDays"], out var days) ? days : DefaultRetentionDays);

    public async Task<LogArchiveResult> ArchiveAsync(int? retentionDays = null, CancellationToken ct = default)
    {
        var days = ClampRetention(retentionDays ?? RetentionDays);
        var cutoff = AppClock.Now.AddDays(-days);

        var maxId = await _db.SystemLogs.Where(l => l.OperateTime < cutoff).Select(l => (int?)l.LogId).MaxAsync(ct) ?? 0;
        var total = await _db.SystemLogs.CountAsync(l => l.LogId <= maxId && l.OperateTime < cutoff, ct);
        if (total == 0) return new LogArchiveResult("", 0, 0, 0);

        Directory.CreateDirectory(ArchiveDirectory);
        var baseName = $"system-log-{AppClock.Now:yyyyMMdd_HHmmss}";
        var fileName = baseName + ".jsonl";
        for (var i = 2; File.Exists(Path.Combine(ArchiveDirectory, fileName)); i++)
            fileName = $"{baseName}-{i}.jsonl";
        var path = Path.Combine(ArchiveDirectory, fileName);
        var tmp = path + ".tmp";

        long size;
        try
        {
            await using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024, useAsync: true))
            await using (var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
            {
                var meta = new
                {
                    type = "meta",
                    format = "erental-log-archive",
                    version = 1,
                    archivedAt = AppClock.Now,
                    cutoff,
                    count = total
                };
                await writer.WriteLineAsync(JsonSerializer.Serialize(meta, JsonOpts));

                var lastId = 0;
                while (true)
                {
                    var batch = await _db.SystemLogs.AsNoTracking()
                        .Where(l => l.LogId > lastId && l.LogId <= maxId && l.OperateTime < cutoff)
                        .OrderBy(l => l.LogId)
                        .Take(BatchSize)
                        .ToListAsync(ct);
                    if (batch.Count == 0) break;

                    foreach (var log in batch)
                    {
                        var line = JsonSerializer.Serialize(new
                        {
                            logId = log.LogId,
                            userId = log.UserId,
                            customerId = log.CustomerId,
                            operateContent = log.OperateContent,
                            operateModule = log.OperateModule,
                            operateResult = log.OperateResult,
                            ipAddress = log.IpAddress,
                            operateTime = log.OperateTime
                        }, JsonOpts);
                        await writer.WriteLineAsync(line);
                    }
                    lastId = batch[^1].LogId;
                }

                await writer.FlushAsync(ct);
                await stream.FlushAsync(ct);
            }

            File.Move(tmp, path, overwrite: true);
            size = new FileInfo(path).Length;
        }
        catch
        {
            try { File.Delete(tmp); } catch {  }
            throw;
        }

        var deleted = 0;
        while (true)
        {
            var affected = await _db.Database.ExecuteSqlRawAsync(
                "DELETE FROM `system_log` WHERE `log_id` <= {0} AND `operate_time` < {1} LIMIT 5000",
                [maxId, cutoff], ct);
            deleted += affected;
            if (affected == 0) break;
        }

        logger.LogInformation("日志归档完成：{File}（{Archived} 条 / {Size} KB），已清理库内 {Deleted} 条（保留 {Days} 天）",
            fileName, total, size / 1024, deleted, days);
        return new LogArchiveResult(fileName, total, deleted, size);
    }

    private static int ClampRetention(int days) => Math.Clamp(days, MinRetentionDays, MaxRetentionDays);
}

public class LogRetentionSchedulerService(
    IServiceScopeFactory scopeFactory,
    IConfiguration config,
    ILogger<LogRetentionSchedulerService> logger) : BackgroundService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(TimeSpan.FromMinutes(4), stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            var failed = false;
            try
            {
                await ArchiveOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                failed = true;
                logger.LogError(ex, "日志归档失败，{Minutes} 分钟后重试", RetryDelay.TotalMinutes);
            }

            var wait = failed
                ? RetryDelay
                : DailySchedule.NextRun(AppClock.Now, config["Log:DailyAt"], new TimeOnly(3, 10)) - AppClock.Now;

            try { await Task.Delay(wait, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task ArchiveOnceAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();

        var locks = scope.ServiceProvider.GetRequiredService<DbLockService>();
        await using var handle = await locks.TryAcquireAsync("erental_log_archive", TimeSpan.Zero, ct);
        if (handle is null)
        {
            logger.LogInformation("日志归档已由其他实例执行，本实例跳过");
            return;
        }

        var archive = scope.ServiceProvider.GetRequiredService<LogArchiveService>();
        var result = await archive.ArchiveAsync(ct: ct);
        if (result.Archived == 0)
            logger.LogInformation("日志归档任务：没有超过 {Days} 天的记录", archive.RetentionDays);
    }
}
