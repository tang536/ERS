using System.Data;
using System.Data.Common;
using System.Text.RegularExpressions;
using ERental.Data;
using Microsoft.EntityFrameworkCore;

// 基于 MySQL GET_LOCK 的命名锁，用于跨请求互斥；锁与连接同生命周期，断连即释放。
namespace ERental.Services;

public partial class DbLockService(AppDbContext db, ILogger<DbLockService> logger)
{
    private readonly AppDbContext _db = db;
    private readonly ILogger<DbLockService> _logger = logger;

    [GeneratedRegex("^[A-Za-z0-9_]{1,64}$")]
    private static partial Regex LockNamePattern();

    public async Task<DbLockHandle?> TryAcquireAsync(string name, TimeSpan wait, CancellationToken ct = default)
    {
        if (!LockNamePattern().IsMatch(name)) throw new ArgumentException($"锁名不合法：{name}", nameof(name));

        var conn = CreateLockConnection();
        var opened = false;
        try
        {
            await conn.OpenAsync(ct);
            opened = true;

            await ScalarAsync(conn, $"SELECT RELEASE_LOCK('{name}')", ct);

            var seconds = (int)Math.Clamp(Math.Ceiling(wait.TotalSeconds), 0, 3600);
            var got = await ScalarAsync(conn, $"SELECT GET_LOCK('{name}', {seconds})", ct);

            if (got is null or DBNull || Convert.ToInt64(got) != 1)
            {
                if (got is null or DBNull) _logger.LogWarning("获取数据库锁 {Name} 返回 NULL（锁名非法或权限不足），本轮跳过", name);
                await SafeCloseAsync(conn);
                return null;
            }

            return new DbLockHandle(this, conn, name);
        }
        catch
        {
            if (opened) await SafeCloseAsync(conn); else await conn.DisposeAsync();
            throw;
        }
    }

    private DbConnection CreateLockConnection()
    {
        try
        {
            return DbConnectionFactory.CreateDedicated(_db);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "无法创建独立的锁连接，退回使用 EF 连接（释放后仍被持有将强制断连）");
            var fallback = _db.Database.GetDbConnection();
            if (fallback.State != ConnectionState.Open)
            {
                var builder = new DbConnectionStringBuilder { ConnectionString = fallback.ConnectionString };
                builder["Pooling"] = false;
                fallback.ConnectionString = builder.ConnectionString;
            }
            return fallback;
        }
    }

    private static async Task<object?> ScalarAsync(DbConnection conn, string sql, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return await cmd.ExecuteScalarAsync(ct);
    }

    private static async Task SafeCloseAsync(DbConnection conn)
    {
        try { await conn.CloseAsync(); } catch {}
        try { await conn.DisposeAsync(); } catch {}
    }

    internal async Task<bool> StillHeldAsync(DbConnection conn, string name)
    {
        try
        {
            if (conn.State != ConnectionState.Open) return false;
            var owner = await ScalarAsync(conn, $"SELECT IS_USED_LOCK('{name}')", CancellationToken.None);
            if (owner is null or DBNull) return false;
            var self = await ScalarAsync(conn, "SELECT CONNECTION_ID()", CancellationToken.None);
            return self is not null and not DBNull && Convert.ToInt64(owner) == Convert.ToInt64(self);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "自检数据库锁 {Name} 状态失败，按未持有处理", name);
            return false;
        }
    }

    internal async Task ReleaseAsync(DbConnection conn, string name)
    {
        try
        {
            if (conn.State != ConnectionState.Open) await conn.OpenAsync();

            for (var i = 0; i < 8; i++)
            {
                var r = await ScalarAsync(conn, $"SELECT RELEASE_LOCK('{name}')", CancellationToken.None);
                if (r is null or DBNull) break;
                if (Convert.ToInt32(r) == 0) break;
            }

            var owner = await ScalarAsync(conn, $"SELECT IS_USED_LOCK('{name}')", CancellationToken.None);
            if (owner is not null and not DBNull) _logger.LogError("数据库锁 {Name} 释放后仍被连接 {Owner} 持有，将断开连接强制回收", name, owner);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "释放数据库锁 {Name} 失败，将断开连接强制回收", name);
        }
        finally
        {
            await SafeCloseAsync(conn);
        }
    }
}

public sealed class DbLockHandle(DbLockService owner, DbConnection conn, string name) : IAsyncDisposable, IDisposable
{
    private readonly DbLockService _owner = owner;
    private readonly DbConnection _conn = conn;
    private bool _released;

    public string Name { get; } = name;

    public async Task<bool> IsHeldAsync()
    {
        if (_released) return false;
        return await _owner.StillHeldAsync(_conn, Name);
    }

    public async ValueTask DisposeAsync()
    {
        if (_released) return;
        _released = true;
        await _owner.ReleaseAsync(_conn, Name);
    }

    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();
}
