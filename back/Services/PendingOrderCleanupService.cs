namespace ERental.Services;

public class PendingOrderCleanupService(IServiceScopeFactory scopeFactory, ILogger<PendingOrderCleanupService> logger) : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory = scopeFactory;
    private readonly ILogger<PendingOrderCleanupService> _logger = logger;

    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await SweepOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "超时订单清理任务执行失败，将在下一周期重试");
            }

            try { await Task.Delay(Interval, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task SweepOnceAsync(CancellationToken stoppingToken)
    {
        using var scope = _scopeFactory.CreateScope();

        var locks = scope.ServiceProvider.GetRequiredService<DbLockService>();
        await using var handle = await locks.TryAcquireAsync("erental_pending_cleanup", TimeSpan.Zero, stoppingToken);
        if (handle is null) return;

        if (!await handle.IsHeldAsync())
        {
            _logger.LogWarning("命名锁 erental_pending_cleanup 在清理前自检失败（连接可能已失效），本轮跳过");
            return;
        }

        var orders = scope.ServiceProvider.GetRequiredService<OrderService>();
        var released = await orders.ReleaseExpiredPendingOrders().WaitAsync(stoppingToken);
        if (released > 0)
            _logger.LogInformation("已自动取消 {Count} 笔超时未支付订单并释放对应车辆", released);

        if (!await handle.IsHeldAsync())
        {
            _logger.LogError("命名锁 erental_pending_cleanup 在清理后自检失败：本轮可能与另一实例重叠，" + "请核对是否存在重复取消的订单（释放逻辑幂等，重复执行本身不会多退少补）");
        }
    }
}
