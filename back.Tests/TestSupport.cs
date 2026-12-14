using System.Data.Common;
using ERental.Data;
using ERental.Models;
using ERental.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace ERental.Tests;

internal static class TestRedis
{
    public static RedisState Disabled() => new(new ConfigurationBuilder().Build(), NullLogger<RedisState>.Instance);
}

public sealed class MySqlFactAttribute : FactAttribute
{
    public MySqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ERENTAL_TEST_CONNECTION")))
            Skip = "未设置 ERENTAL_TEST_CONNECTION，跳过 MySQL 集成测试";
    }
}

internal sealed class TestDatabase : IDisposable
{
    public AppDbContext Db { get; }

    private readonly string _databaseName;
    private readonly string _serverConnectionString;

    private TestDatabase(AppDbContext db, string databaseName, string serverConnectionString)
    {
        Db = db;
        _databaseName = databaseName;
        _serverConnectionString = serverConnectionString;
    }

    public static TestDatabase Create()
    {
        var server = Environment.GetEnvironmentVariable("ERENTAL_TEST_CONNECTION")
            ?? throw new InvalidOperationException("未设置 ERENTAL_TEST_CONNECTION");

        var name = $"erental_test_{Guid.NewGuid():N}"[..30];
        ExecuteOnServer(server, $"CREATE DATABASE `{name}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci");

        var connectionString = WithDatabase(server, name);
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseMySQL(connectionString)
            .AddInterceptors(new MySqlSessionTimeZoneInterceptor())
            .Options;
        var db = new AppDbContext(options);
        db.Database.EnsureCreated();
        db.MemberRights.Add(MemberRights.Create("普通会员", 1.00m, null, null, "会员专享活动"));
        db.SaveChanges();
        SchemaObjects.EnsureInstalled(db);

        return new TestDatabase(db, name, server);
    }

    public void Dispose()
    {
        Db.Dispose();
        ExecuteOnServer(_serverConnectionString, $"DROP DATABASE IF EXISTS `{_databaseName}`");
    }

    private static void ExecuteOnServer(string serverConnectionString, string sql)
    {
        var adminConnectionString = WithDatabase(serverConnectionString, "mysql");
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseMySQL(adminConnectionString)
            .Options;
        using var adminDb = new AppDbContext(options);
        using var connection = DbConnectionFactory.CreateDedicated(adminDb);
        connection.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static string WithDatabase(string connectionString, string database)
    {
        var builder = new DbConnectionStringBuilder { ConnectionString = connectionString };
        builder["Database"] = database;
        return builder.ConnectionString;
    }
}
