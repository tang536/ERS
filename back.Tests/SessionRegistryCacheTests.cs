using ERental.Services;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;

namespace ERental.Tests;

public class SessionRegistryCacheTests
{
    [MySqlFact]
    public async Task WritesInvalidateCachedSessionState()
    {
        using var testDb = TestDatabase.Create();
        var registry = new SessionRegistry(
            testDb.Db,
            new MemoryCache(new MemoryCacheOptions()),
            TestRedis.Disabled(),
            NullLogger<SessionRegistry>.Instance);

        var first = await registry.IssueAsync("customer", 7);
        Assert.True((await registry.CheckAsync("customer", 7, first)).Current);

        Assert.Contains(testDb.Db.Sessions, s => s.SessionKey == "sess.customer.7");
        Assert.DoesNotContain(testDb.Db.SystemConfigs, c => c.ConfigKey.StartsWith("sess."));
        Assert.True((await registry.CheckAsync("customer", 7, first)).Current);

        var second = await registry.IssueAsync("customer", 7);
        Assert.False((await registry.CheckAsync("customer", 7, first)).Current);
        Assert.True((await registry.CheckAsync("customer", 7, second)).Current);

        await registry.RevokeAllAsync("customer", 7, "账号被停用");
        var (online, reason) = await registry.CheckAsync("customer", 7, second);
        Assert.False(online);
        Assert.Equal("账号被停用", reason);

        var third = await registry.IssueAsync("customer", 7);
        await registry.RevokeAsync("customer", 7, third);
        Assert.False((await registry.CheckAsync("customer", 7, third)).Current);
    }
}
