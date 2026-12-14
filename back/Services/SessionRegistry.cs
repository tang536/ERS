using System.Text.Json;
using ERental.Data;
using ERental.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

// 单点登录会话：一个账号只保留一个有效 token，签发/轮换/撤销都经过这里，Redis 只做缓存。
namespace ERental.Services;

public sealed class SessionRegistry(AppDbContext db, IMemoryCache cache, RedisState redis, ILogger<SessionRegistry> logger)
{
    public const string Prefix = "sess.";

    private const int CacheSeconds = 5;

    private readonly AppDbContext _db = db;
    private readonly IMemoryCache _cache = cache;
    private readonly RedisState _redis = redis;
    private readonly ILogger<SessionRegistry> _logger = logger;

    private sealed record Payload(string Token, string? Revoked = null, string? RefreshJti = null);

    private static string KeyOf(string userType, int userId) => $"{Prefix}{userType}.{userId}";

    private static string CacheKeyOf(string key) => "sess-cache:" + key;

    public async Task<string> IssueAsync(string userType, int userId, string? refreshJti = null)
    {
        var token = Guid.NewGuid().ToString("N");
        await SaveAsync(KeyOf(userType, userId), new Payload(token, null, refreshJti));
        return token;
    }

    public async Task<(bool Current, string? RevokedReason)> CheckAsync(string userType, int userId, string? sessionToken)
    {
        var entry = await LoadAsync(KeyOf(userType, userId));
        if (entry is null) return (false, null);
        var current = !string.IsNullOrEmpty(sessionToken) && string.Equals(entry.Token, sessionToken, StringComparison.Ordinal);
        return (current, entry.Revoked);
    }

    public async Task<(bool Current, string? RevokedReason)> CheckRefreshAsync(string userType, int userId, string? sessionToken, string? refreshJti)
    {
        var entry = await LoadAsync(KeyOf(userType, userId), useCache: false);
        if (entry is null) return (false, null);
        var current = !string.IsNullOrEmpty(sessionToken)
            && string.Equals(entry.Token, sessionToken, StringComparison.Ordinal)
            && !string.IsNullOrEmpty(refreshJti)
            && string.Equals(entry.RefreshJti, refreshJti, StringComparison.Ordinal);
        return (current, entry.Revoked);
    }

    public async Task RotateRefreshAsync(string userType, int userId, string sessionToken, string oldJti, string newJti)
    {
        var key = KeyOf(userType, userId);
        var affected = await _db.Sessions
            .Where(s => s.SessionKey == key
                && s.SessionToken == sessionToken
                && s.RefreshJti == oldJti)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.RefreshJti, newJti)
                .SetProperty(x => x.UpdateTime, AppClock.Now));

        if (affected != 1) throw new BusinessException("登录状态已失效，请重新登录");

        _cache.Remove(CacheKeyOf(key));
        await _redis.RemoveAsync(CacheKeyOf(key));
    }

    public async Task RevokeAsync(string userType, int userId, string? sessionToken)
    {
        if (string.IsNullOrEmpty(sessionToken)) return;
        var key = KeyOf(userType, userId);
        var affected = await _db.Sessions
            .Where(s => s.SessionKey == key && s.SessionToken == sessionToken)
            .ExecuteDeleteAsync();

        if (affected == 0) return;
        _cache.Remove(CacheKeyOf(key));
        await _redis.RemoveAsync(CacheKeyOf(key));
    }

    public async Task RevokeAllAsync(string userType, int userId, string reason) =>
        await SaveAsync(KeyOf(userType, userId), new Payload(string.Empty, reason));

    private async Task<Payload?> LoadAsync(string key, bool useCache = true)
    {
        var cacheKey = CacheKeyOf(key);
        if (useCache && _cache.TryGetValue(cacheKey, out Payload? cached)) return cached;

        if (useCache)
        {
            var redisValue = await _redis.GetStringAsync(cacheKey);
            var redisPayload = Deserialize(redisValue);
            if (redisPayload is not null)
            {
                _cache.Set(cacheKey, redisPayload, TimeSpan.FromSeconds(CacheSeconds));
                return redisPayload;
            }
        }

        var payload = await DbConcurrency.RetryTransientAsync(
            async () => await _db.Sessions.AsNoTracking()
                .Where(s => s.SessionKey == key)
                .Select(s => new Payload(s.SessionToken ?? string.Empty, s.RevokedReason, s.RefreshJti))
                .FirstOrDefaultAsync(),
            _logger, "会话校验");

        if (payload is not null)
        {
            _cache.Set(cacheKey, payload, TimeSpan.FromSeconds(CacheSeconds));
            await _redis.SetStringAsync(cacheKey, Serialize(payload), TimeSpan.FromSeconds(CacheSeconds));
        }
        return payload;
    }

    private async Task SaveAsync(string key, Payload payload)
    {
        var row = await _db.Sessions.FirstOrDefaultAsync(s => s.SessionKey == key);
        if (row is null)
        {
            row = SessionState.Create(key, payload.Token, payload.RefreshJti, payload.Revoked);
            _db.Sessions.Add(row);
            try
            {
                await _db.SaveChangesAsync();
                await InvalidateAsync(key);
                return;
            }
            catch (DbUpdateException)
            {
                _db.Entry(row).State = EntityState.Detached;
            }
        }

        await _db.Sessions
            .Where(s => s.SessionKey == key)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.SessionToken, payload.Token)
                .SetProperty(x => x.RefreshJti, payload.RefreshJti)
                .SetProperty(x => x.RevokedReason, payload.Revoked)
                .SetProperty(x => x.UpdateTime, AppClock.Now));
        await InvalidateAsync(key);
    }

    private async Task InvalidateAsync(string key)
    {
        _cache.Remove(CacheKeyOf(key));
        await _redis.RemoveAsync(CacheKeyOf(key));
    }

    private static string Serialize(Payload p) => JsonSerializer.Serialize(p);

    private static Payload? Deserialize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        try { return JsonSerializer.Deserialize<Payload>(raw); }
        catch (JsonException) { return null; }
    }
}
