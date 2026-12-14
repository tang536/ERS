using ERental.DTOs;
using ERental.Models;
using ERental.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace ERental.Tests;

public class RefreshTokenRotationTests
{
    private static AuthService CreateAuth(ERental.Data.AppDbContext db)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Key"] = new string('k', 48),
                ["Jwt:Issuer"] = "ERentalTests",
                ["Jwt:Audience"] = "ERentalTests",
            })
            .Build();

        return new AuthService(
            db, config,
            new SessionRegistry(db, new MemoryCache(new MemoryCacheOptions()), TestRedis.Disabled(), NullLogger<SessionRegistry>.Instance),
            new LoginIpGuard(),
            new HttpContextAccessor());
    }

    [MySqlFact]
    public async Task RefreshRotatesTokenAndRejectsReplay()
    {
        using var testDb = TestDatabase.Create();
        var db = testDb.Db;

        const string account = "cust_refresh";
        const string password = "Correct#123";
        db.Customers.Add(Customer.Register(account, null, BCrypt.Net.BCrypt.HashPassword(password)));
        await db.SaveChangesAsync();

        var auth = CreateAuth(db);
        var login = await auth.CustomerLogin(new CustomerLoginDto { Account = account, Password = password }, "203.0.113.20");
        Assert.False(string.IsNullOrEmpty(login.RefreshToken));

        var rotated = await auth.RefreshAsync(login.RefreshToken);
        Assert.False(string.IsNullOrEmpty(rotated.RefreshToken));
        Assert.NotEqual(login.RefreshToken, rotated.RefreshToken);
        Assert.Equal(account, rotated.LoginAccount);

        await Assert.ThrowsAsync<BusinessException>(() => auth.RefreshAsync(login.RefreshToken));

        var again = await auth.RefreshAsync(rotated.RefreshToken);
        Assert.False(string.IsNullOrEmpty(again.Token));
    }
}
