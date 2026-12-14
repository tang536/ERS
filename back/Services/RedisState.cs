using StackExchange.Redis;

namespace ERental.Services;

public sealed class RedisState : IDisposable
{
    private const string KeyPrefix = "erental:";
    private readonly ConnectionMultiplexer? _connection;
    private readonly ILogger<RedisState> _logger;

    public RedisState(IConfiguration configuration, ILogger<RedisState> logger)
    {
        _logger = logger;

        var connectionString = configuration.GetConnectionString("Redis");
        if (string.IsNullOrWhiteSpace(connectionString))
            connectionString = configuration["Redis:Connection"];

        if (string.IsNullOrWhiteSpace(connectionString)) return;

        try
        {
            var options = ConfigurationOptions.Parse(connectionString);
            options.AbortOnConnectFail = false;
            options.ConnectTimeout = 2000;
            options.SyncTimeout = 2000;
            options.AsyncTimeout = 2000;
            _connection = ConnectionMultiplexer.Connect(options);
            _logger.LogInformation("Redis 已接入：{Endpoint}", _connection.GetEndPoints().FirstOrDefault());
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Redis 连接失败，分布式状态将回落到数据库/进程内实现（{ExType}）", ex.GetType().Name);
        }
    }

    public bool Enabled => _connection is { IsConnected: true };

    public async Task<string?> GetStringAsync(string key, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (_connection is not { IsConnected: true }) return null;

        try
        {
            var db = _connection.GetDatabase();
            var value = await db.StringGetAsync(Prefixed(key));
            return value.HasValue ? value.ToString() : null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Redis 读取失败（{Key}），回落（{ExType}）", key, ex.GetType().Name);
            return null;
        }
    }

    public async Task SetStringAsync(string key, string value, TimeSpan ttl, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (_connection is not { IsConnected: true }) return;

        try
        {
            var db = _connection.GetDatabase();
            await db.StringSetAsync(Prefixed(key), value, ttl);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Redis 写入失败（{Key}），忽略（{ExType}）", key, ex.GetType().Name);
        }
    }

    public async Task RemoveAsync(string key, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (_connection is not { IsConnected: true }) return;

        try
        {
            await _connection.GetDatabase().KeyDeleteAsync(Prefixed(key));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Redis 删除失败（{Key}），忽略（{ExType}）", key, ex.GetType().Name);
        }
    }

    public async Task<long?> IncrementAsync(string key, TimeSpan window, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (_connection is not { IsConnected: true }) return null;

        try
        {
            var db = _connection.GetDatabase();
            var prefixed = Prefixed(key);
            var count = await db.StringIncrementAsync(prefixed);
            if (count == 1) await db.KeyExpireAsync(prefixed, window);
            return count;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Redis 计数失败（{Key}），回落（{ExType}）", key, ex.GetType().Name);
            return null;
        }
    }

    private static string Prefixed(string key) => key.StartsWith(KeyPrefix, StringComparison.Ordinal) ? key : KeyPrefix + key;

    public void Dispose() => _connection?.Dispose();
}
