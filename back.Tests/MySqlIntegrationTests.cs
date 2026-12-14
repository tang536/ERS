using ERental.Data;
using ERental.DTOs;
using ERental.Models;
using ERental.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace ERental.Tests;

public class MySqlIntegrationTests
{
    [MySqlFact]
    public void DatabaseClock_SessionMatchesLocalTimeZone()
    {
        using var testDb = TestDatabase.Create();
        DatabaseClock.EnsureSessionMatchesLocalTime(testDb.Db);
    }

    [MySqlFact]
    public void SchemaObjects_IsIdempotentAndReleasesItsOwnLock()
    {
        using var testDb = TestDatabase.Create();

        SchemaObjects.EnsureInstalled(testDb.Db);
        SchemaObjects.EnsureInstalled(testDb.Db);

        using var connection = DbConnectionFactory.CreateDedicated(testDb.Db);
        connection.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT GET_LOCK('erental:schema_objects', 0)";
        Assert.Equal(1, Convert.ToInt32(cmd.ExecuteScalar()));
        cmd.CommandText = "SELECT RELEASE_LOCK('erental:schema_objects')";
        cmd.ExecuteScalar();
    }

    [MySqlFact]
    public async Task SchemaObjects_RefusesToInstallInsideTransaction()
    {
        using var testDb = TestDatabase.Create();
        await using var tx = await testDb.Db.Database.BeginTransactionAsync();

        var ex = Assert.Throws<InvalidOperationException>(() => SchemaObjects.EnsureInstalled(testDb.Db));
        Assert.Contains("事务", ex.Message, StringComparison.Ordinal);
        await tx.RollbackAsync();
    }

    [MySqlFact]
    public async Task CheckService_GenerateReport_PersistsReportAndBackfillsEveryDetail()
    {
        using var testDb = TestDatabase.Create();
        var db = testDb.Db;

        var vehicle = Vehicle.Create(
            ("TEST-PD-001", null, "测试品牌"),
            (null, 3000m),
            (60m, 500m),
            (VehicleStatuses.Idle, null));
        db.Vehicles.Add(vehicle);
        await db.SaveChangesAsync();

        var service = new CheckService(db);
        var matching = await service.AddCheck(vehicle.VehicleId, VehicleStatuses.Idle, null);
        var difference = await service.AddCheck(vehicle.VehicleId, VehicleStatuses.Maintenance, "现场发现车辆在维保");

        var report = await service.GenerateReport(DateTime.Now.Date);

        Assert.Equal(2, report.TotalCount);
        Assert.Equal(1, report.MatchCount);
        Assert.Equal(1, report.DiffCount);
        Assert.True(report.ReportId > 0);
        Assert.StartsWith("RPT", report.ReportNo, StringComparison.Ordinal);

        var details = await db.CarCheckLists.AsNoTracking().OrderBy(c => c.CheckId).ToListAsync();
        Assert.Equal(2, details.Count);
        Assert.All(details, d => Assert.Equal(report.ReportId, d.ReportId));
        Assert.Equal(matching.CheckId, details[0].CheckId);
        Assert.Equal(difference.CheckId, details[1].CheckId);
        Assert.NotEqual(details[0].ActualStatus, details[1].ActualStatus);
    }

    [MySqlFact]
    public async Task SettlementService_GetAll_ReadsViewAndMapsSupplementState()
    {
        using var testDb = TestDatabase.Create();
        var db = testDb.Db;

        var vehicle = Vehicle.Create(
            ("TEST-JS-001", null, "测试品牌"),
            (null, 3000m),
            (60m, 500m),
            (VehicleStatuses.Idle, null));
        var customer = Customer.WalkIn("测试顾客", "110101199001011234", "13800000000");
        db.Vehicles.Add(vehicle);
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var order = RentalOrder.Create(
            ("TEST-JS-ORDER-001", customer.CustomerId, vehicle.VehicleId, null),
            (DateTime.Now.AddDays(-1), DateTime.Now),
            (60m, 500m),
            "已完结");
        db.RentalOrders.Add(order);
        await db.SaveChangesAsync();

        var settle = SettleRecord.Create(
            (order.OrderId, null),
            (60m, 20m, 0m),
            (480m, 0m, "集成测试结算"),
            DateTime.Now);
        db.SettleRecords.Add(settle);
        await db.SaveChangesAsync();

        var service = new SettlementService(
            db, null!, null!, null!, null!, new PointService(db, NullLogger<PointService>.Instance), null!, NullLogger<SettlementService>.Instance);
        var page = await service.GetPaged(null, null, 1, 50);
        var rows = page.Items;

        Assert.Equal(1, page.Page);
        Assert.Equal(50, page.PageSize);

        var row = Assert.Single(rows);
        Assert.Equal(order.OrderNo, row.RentalOrder!.OrderNo);
        Assert.Equal(vehicle.VehicleNo, row.RentalOrder.VehicleNo);
        Assert.Equal(customer.FullName, row.RentalOrder.CustomerName);
        Assert.Equal(60m, row.ActualRent);
        Assert.Equal(20m, row.OverdueFee);
        Assert.Equal(480m, row.RefundAmount);
        Assert.Equal(0m, row.SupplementAmount);
        Assert.True(row.SupplementCollected);
        Assert.Equal("集成测试结算", row.Remark);

        var clamped = await service.GetPaged(null, null, 0, 500);
        Assert.Equal(1, clamped.Page);
        Assert.Equal(Paging.MaxPageSize, clamped.PageSize);
    }

    [MySqlFact]
    public void SchemaUpgrades_AreVersionGatedAndReplayOnVersionMismatch()
    {
        using var testDb = TestDatabase.Create();
        var db = testDb.Db;

        DbInitializer.EnsureSchemaUpgrades(db);
        Assert.Equal(DbInitializer.SchemaVersion, ReadSchemaVersion(db));
        Assert.True(IndexExists(db, "idx_msg_inbox"));

        db.Database.ExecuteSqlRaw("DROP INDEX `idx_msg_inbox` ON `message`;");
        DbInitializer.EnsureSchemaUpgrades(db);
        Assert.False(IndexExists(db, "idx_msg_inbox"));

        db.Database.ExecuteSqlRaw("DELETE FROM `schema_migration`");
        DbInitializer.EnsureSchemaUpgrades(db);
        Assert.True(IndexExists(db, "idx_msg_inbox"));
        Assert.Equal(DbInitializer.SchemaVersion, ReadSchemaVersion(db));
    }

    private static int ReadSchemaVersion(AppDbContext db) =>
        db.Database.SqlQueryRaw<int>("SELECT `schema_version` AS `Value` FROM `schema_migration` WHERE `id` = 1").Single();

    private static bool IndexExists(AppDbContext db, string indexName) =>
        db.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS `Value` FROM information_schema.statistics " +
            "WHERE table_schema = DATABASE() AND table_name = 'message' AND index_name = {0}",
            indexName).Single() > 0;

    [MySqlFact]
    public async Task OrderOverviewView_IsOverdueUsesDatabaseNowWithSessionTimeZone()
    {
        using var testDb = TestDatabase.Create();
        var db = testDb.Db;

        var vehicle = Vehicle.Create(
            ("TEST-YQ-001", null, "测试品牌"),
            (null, 3000m),
            (60m, 500m),
            (VehicleStatuses.Rented, null));
        var customer = Customer.WalkIn("逾期顾客", "110101199001011234", "13800000000");
        db.Vehicles.Add(vehicle);
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var order = RentalOrder.Create(
            ("TEST-YQ-ORDER-001", customer.CustomerId, vehicle.VehicleId, null),
            (DateTime.Now.AddHours(-26), DateTime.Now.AddHours(-2)),
            (60m, 500m),
            "租赁中");
        db.RentalOrders.Add(order);
        await db.SaveChangesAsync();

        var view = await db.OrderOverviews.AsNoTracking()
            .SingleAsync(o => o.OrderId == order.OrderId);

        Assert.Equal(1, view.IsOverdue);
        Assert.True(view.BillableHours >= 25);
    }

    [MySqlFact]
    public async Task PaymentReconcile_RealModeWithoutCandidates_WritesHeartbeat()
    {
        using var testDb = TestDatabase.Create();
        var db = testDb.Db;

        db.SystemConfigs.AddRange(
            SystemConfig.Create(PayConfigService.KeySandboxAppId, "test-app", "测试"),
            SystemConfig.Create(PayConfigService.KeySandboxPrivateKey, "dummy-private-key", "测试"),
            SystemConfig.Create(PayConfigService.KeySandboxAlipayPublicKey, "dummy-public-key", "测试"));
        await db.SaveChangesAsync();

        var payConfig = new PayConfigService(
            db,
            Microsoft.Extensions.Options.Options.Create(new ERental.Options.LanOptions()),
            new SecretProvider(new ConfigurationBuilder().Build()),
            new ConfigurationBuilder().Build(),
            new Microsoft.AspNetCore.Http.HttpContextAccessor());
        var service = new PaymentReconcileService(db, null!, null!, null!, payConfig,
            NullLogger<PaymentReconcileService>.Instance);

        var result = await service.RunAsync();

        Assert.Equal(0, result.Scanned);
        Assert.Contains("扫描 0 笔", result.Message, StringComparison.Ordinal);

        var heartbeat = await db.PayReconcileLogs.AsNoTracking().SingleAsync();
        Assert.Equal(PayReconcileActions.Run, heartbeat.Action);
    }

    [MySqlFact]
    public async Task UserService_AdminPasswordGuard_TranslatesOnRealDatabase()
    {
        using var testDb = TestDatabase.Create();
        var db = testDb.Db;

        db.Roles.AddRange(Role.Create("管理员", null), Role.Create("前台", null), Role.Create("财务", null));
        await db.SaveChangesAsync();
        var adminRole = await db.Roles.SingleAsync(r => r.RoleName == "管理员");

        var hash = BCrypt.Net.BCrypt.HashPassword("Guard12345");
        var admin = SystemUser.CreateStaff<AdminUser>("guard_admin", hash, adminRole.RoleId, "守卫管理员");
        db.SystemUsers.Add(admin);
        await db.SaveChangesAsync();

        var service = new UserService(db, null!);

        await service.VerifyAdminPassword(admin.UserId, "Guard12345");
        await Assert.ThrowsAsync<BusinessException>(() => service.VerifyAdminPassword(admin.UserId, "wrong-password"));

        var created = await service.CreateStaff(new CreateUserDto
        {
            LoginAccount = "guard_qt",
            Password = "Guard12345",
            UserName = "守卫前台",
            RoleType = "reception"
        });
        var row = await db.SystemUsers.AsNoTracking().SingleAsync(u => u.UserId == created.UserId);
        Assert.IsType<ReceptionUser>(row);
        Assert.Equal("reception", row.UserType);
    }

    [MySqlFact]
    public async Task LogArchive_WritesJsonlThenDeletesOnlyExpiredRows()
    {
        using var testDb = TestDatabase.Create();
        var db = testDb.Db;

        db.SystemLogs.AddRange(
            SystemLog.Create(null, null, "归档测试日志", "集成测试", "成功", null, AppClock.Now.AddDays(-400)),
            SystemLog.Create(null, null, "保留中的新日志", "集成测试", "成功"));
        await db.SaveChangesAsync();

        var dir = Path.Combine(Path.GetTempPath(), "erental-log-archive-" + Guid.NewGuid().ToString("N"));
        try
        {
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Log:ArchiveDirectory"] = dir,
                ["Log:RetentionDays"] = "365"
            }).Build();
            var service = new LogArchiveService(db, config, null!, NullLogger<LogArchiveService>.Instance);

            var result = await service.ArchiveAsync();

            Assert.Equal(1, result.Archived);
            Assert.Equal(1, result.Deleted);
            var jsonl = await File.ReadAllTextAsync(Path.Combine(dir, result.FileName));
            Assert.Contains("归档测试日志", jsonl, StringComparison.Ordinal);

            var left = await db.SystemLogs.AsNoTracking().Select(l => l.OperateContent).ToListAsync();
            Assert.Equal("保留中的新日志", Assert.Single(left));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}
