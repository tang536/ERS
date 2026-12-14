using System.Diagnostics;
using System.Globalization;
using ERental.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace ERental.Services;

public sealed record HealthItem(string Name, string Status, string Detail);

public sealed record HealthReport(string Status, DateTime CheckedAt, IReadOnlyList<HealthItem> Checks);

public sealed class HealthService(AppDbContext db, BackupService backups, PayConfigService payConfig, IConfiguration config, IMemoryCache cache, ILogger<HealthService> logger)
{
    public const string Healthy = "Healthy";
    public const string Degraded = "Degraded";
    public const string Unhealthy = "Unhealthy";

    private const string CacheKey = "erental:health:report";
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(10);

    private const int DefaultBackupMaxAgeHours = 48;

    private const int DefaultVerifyMaxAgeHours = 72;

    private const int DefaultReconcileMaxAgeHours = 48;

    private const int CallbackWindowHours = 24;

    private const int WarnIntervalMinutes = 60;

    private static long _lastWarnTicks;

    private static readonly string[] ElectronicPayTypes = ["支付宝", "微信", "银行卡"];

    public async Task<HealthReport> CheckAsync(CancellationToken ct = default)
    {
        if (cache.TryGetValue(CacheKey, out HealthReport? cached) && cached is not null)
            return cached;

        IReadOnlyList<HealthItem> checks =
        [
            await CheckDatabaseAsync(ct),
            CheckBackups(),
            CheckBackupVerify(),
            await CheckPayCallbacksAsync(ct),
            await CheckPayReconcileAsync(ct)
        ];

        var status = CombineStatus(checks);

        WarnIfNeeded(status, checks);
        var report = new HealthReport(status, AppClock.Now, checks);
        cache.Set(CacheKey, report, CacheTtl);
        return report;
    }

    public static string CombineStatus(IReadOnlyCollection<HealthItem> checks) =>
        checks.Any(c => c.Status == Unhealthy) ? Unhealthy
        : checks.Any(c => c.Status == Degraded) ? Degraded
        : Healthy;

    private async Task<HealthItem> CheckDatabaseAsync(CancellationToken ct)
    {
        try
        {
            var sw = Stopwatch.StartNew();
            var ok = await db.Database.CanConnectAsync(ct);
            sw.Stop();
            return ok
                ? new HealthItem("database", Healthy, $"连接正常（{sw.ElapsedMilliseconds} ms）")
                : new HealthItem("database", Unhealthy, "数据库连接不可用，请检查服务状态与连接配置");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "健康检查：数据库连接失败");
            return new HealthItem("database", Unhealthy, "数据库连接不可用，请检查服务状态与连接配置");
        }
    }

    private HealthItem CheckBackups()
    {
        try
        {
            var files = backups.ListFiles();
            if (files.Count == 0)
                return new HealthItem("backup", Degraded, "尚未生成任何备份，请检查自动备份配置与备份目录权限");

            var latest = files.Max(f => f.CreatedAt);
            var maxHours = BackupMaxAgeHours();
            var maxAge = TimeSpan.FromHours(maxHours);
            var age = AppClock.Now - latest;
            return age <= maxAge
                ? new HealthItem("backup", Healthy, $"最近备份 {latest:yyyy-MM-dd HH:mm}，共 {files.Count} 份")
                : new HealthItem("backup", Degraded, $"最近备份已超过 {maxHours} 小时（{latest:yyyy-MM-dd HH:mm}），请检查备份任务");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "健康检查：读取备份目录失败");
            return new HealthItem("backup", Unhealthy, "备份目录不可读，请检查目录权限");
        }
    }

    private async Task<HealthItem> CheckPayCallbacksAsync(CancellationToken ct)
    {
        try
        {
            var mode = (await payConfig.ResolveAsync()).Mode;
            if (mode is PayConfigService.ModeMock)
                return new HealthItem("pay-callback", Healthy, "当前为模拟支付模式，不校验真实渠道回调");

            var since = AppClock.Now.AddHours(-CallbackWindowHours);
            var callbacks = await db.Database
                .SqlQueryRaw<int>("SELECT COUNT(*) AS `Value` FROM `pay_notify_log` WHERE `created_at` >= {0}", since)
                .SingleAsync(ct);

            var electronic = await db.PaymentRecords.AsNoTracking().CountAsync(p =>
                PayStatuses.MoneyArrived.Contains(p.PayStatus)
                && p.PayTime.HasValue && p.PayTime >= since
                && ElectronicPayTypes.Contains(p.PayType), ct);

            if (electronic > 0 && callbacks == 0)
                return new HealthItem("pay-callback", Degraded, $"近 {CallbackWindowHours} 小时有 {electronic} 笔线上到账，但没有任何回调记录，请检查回调地址与验签配置");

            return new HealthItem("pay-callback", Healthy, $"近 {CallbackWindowHours} 小时回调 {callbacks} 条，线上到账 {electronic} 笔");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "健康检查：统计支付回调失败");
            return new HealthItem("pay-callback", Unhealthy, "回调统计失败，请检查数据库与支付配置");
        }
    }

    private HealthItem CheckBackupVerify()
    {
        try
        {
            var state = backups.ReadVerifyState();
            if (state is null)
                return new HealthItem("backup-verify", Degraded, "尚未完成备份可恢复性校验，请确认后台校验任务已启用");

            if (!state.Ok)
                return new HealthItem("backup-verify", Degraded,
                    $"最近一次备份校验失败（{state.Error ?? "未知原因"}），请检查备份文件与密钥是否匹配");

            var maxHours = ConfigHours("Backup:VerifyMaxAgeHours", DefaultVerifyMaxAgeHours);
            var age = AppClock.Now - state.VerifiedAt;
            return age <= TimeSpan.FromHours(maxHours)
                ? new HealthItem("backup-verify", Healthy,
                    $"最近校验 {state.FileName}（{state.TableCount} 张表 / {state.RowCount} 行，{state.VerifiedAt:yyyy-MM-dd HH:mm}）")
                : new HealthItem("backup-verify", Degraded,
                    $"备份已 {age.TotalHours:0} 小时未校验（{state.VerifiedAt:yyyy-MM-dd HH:mm}），请检查校验任务");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "健康检查：读取备份校验快照失败");
            return new HealthItem("backup-verify", Degraded, "备份校验快照不可读，请检查文件权限");
        }
    }

    private async Task<HealthItem> CheckPayReconcileAsync(CancellationToken ct)
    {
        try
        {
            var mode = (await payConfig.ResolveAsync()).Mode;
            if (mode is PayConfigService.ModeMock)
                return new HealthItem("pay-reconcile", Healthy, "当前为模拟支付模式，不校验真实渠道对账");

            var last = await db.PayReconcileLogs.AsNoTracking()
                .Where(l => l.Action == PayReconcileActions.Run)
                .OrderByDescending(l => l.CreatedAt)
                .Select(l => (DateTime?)l.CreatedAt)
                .FirstOrDefaultAsync(ct);

            if (last is null)
                return new HealthItem("pay-reconcile", Degraded, "尚未执行支付渠道对账，请检查对账任务配置");

            var maxHours = ConfigHours("Payment:ReconcileMaxAgeHours", DefaultReconcileMaxAgeHours);
            var age = AppClock.Now - last.Value;
            if (age > TimeSpan.FromHours(maxHours))
                return new HealthItem("pay-reconcile", Degraded,
                    $"最近对账已超过 {maxHours} 小时（{last.Value:yyyy-MM-dd HH:mm}），请检查对账任务");

            var differences = await db.PayReconcileLogs.AsNoTracking()
                .CountAsync(l => l.Action != PayReconcileActions.Run && l.CreatedAt >= AppClock.Now.AddDays(-7), ct);
            return new HealthItem("pay-reconcile", Healthy,
                $"最近对账 {last.Value:yyyy-MM-dd HH:mm}，近 7 天差异 {differences} 条");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "健康检查：统计支付渠道对账失败");
            return new HealthItem("pay-reconcile", Unhealthy, "支付对账统计失败，请检查数据库与对账配置");
        }
    }

    private int BackupMaxAgeHours() => ConfigHours("Backup:HealthMaxAgeHours", DefaultBackupMaxAgeHours);

    private int ConfigHours(string key, int fallback) =>
        int.TryParse(config[key], NumberStyles.Integer, CultureInfo.InvariantCulture, out var hours) && hours > 0
            ? hours
            : fallback;

    private void WarnIfNeeded(string status, IReadOnlyList<HealthItem> checks)
    {
        if (status == Healthy) return;

        var now = AppClock.Now.Ticks;
        var last = Interlocked.Read(ref _lastWarnTicks);
        if (now - last < TimeSpan.FromMinutes(WarnIntervalMinutes).Ticks) return;
        if (Interlocked.CompareExchange(ref _lastWarnTicks, now, last) != last) return;

        var problems = string.Join("；", checks
            .Where(c => c.Status != Healthy)
            .Select(c => $"{c.Name}={c.Detail}"));
        logger.LogWarning("健康检查异常（{Status}）：{Problems}", status, problems);
    }
}
