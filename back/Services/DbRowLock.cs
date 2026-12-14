using System.Data;
using System.Data.Common;
using ERental.Data;
using ERental.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

// 行级悲观锁（SELECT ... FOR UPDATE）的统一入口，必须在事务内调用才有效。
namespace ERental.Services;

internal static class DbRowLock
{
    public const int LockWaitTimeoutSeconds = 5;

    private const string PendingPayStatus = "待支付";

    public static async Task PrepareAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync("SET SESSION innodb_lock_wait_timeout = {0}", [LockWaitTimeoutSeconds], ct);
    }

    public static async Task<RentalOrder?> LockOrderAsync(AppDbContext db, int orderId, CancellationToken ct = default)
    {
        var hit = await LockScalarAsync(db, "SELECT `order_id` FROM `rental_order` WHERE `order_id` = @id FOR UPDATE", ("@id", orderId), ct);
        if (hit is null) return null;
        var order = await db.RentalOrders.FirstOrDefaultAsync(o => o.OrderId == orderId, ct);
        if (order is null) return null;
        await db.Entry(order).ReloadAsync(ct);
        return order;
    }

    public static async Task<RentalOrder?> LockOrderByNoAsync(AppDbContext db, string orderNo, CancellationToken ct = default)
    {
        var hit = await LockScalarAsync(db, "SELECT `order_id` FROM `rental_order` WHERE `order_no` = @no FOR UPDATE", ("@no", orderNo), ct);
        var id = hit is null ? 0 : Convert.ToInt32(hit);
        return id == 0 ? null : await LockOrderAsync(db, id, ct);
    }

    public static async Task<PaymentRecord?> LockPaymentAsync(AppDbContext db, int payId, CancellationToken ct = default)
    {
        var hit = await LockScalarAsync(db, "SELECT `pay_id` FROM `payment_record` WHERE `pay_id` = @id FOR UPDATE", ("@id", payId), ct);
        if (hit is null) return null;
        var pay = await db.PaymentRecords.FirstOrDefaultAsync(p => p.PayId == payId, ct);
        if (pay is null) return null;
        await db.Entry(pay).ReloadAsync(ct);
        return pay;
    }

    public static async Task<Customer?> LockCustomerAsync(AppDbContext db, int customerId, CancellationToken ct = default)
    {
        var hit = await LockScalarAsync(db, "SELECT `customer_id` FROM `customer` WHERE `customer_id` = @id FOR UPDATE", ("@id", customerId), ct);
        if (hit is null) return null;
        var c = await db.Customers.FirstOrDefaultAsync(x => x.CustomerId == customerId, ct);
        if (c is null) return null;
        await db.Entry(c).ReloadAsync(ct);
        return c;
    }

    public static async Task<SystemConfig?> LockConfigAsync(AppDbContext db, string key, CancellationToken ct = default)
    {
        var hit = await LockScalarAsync(db, "SELECT `config_id` FROM `system_config` WHERE `config_key` = @k FOR UPDATE", ("@k", key), ct);
        if (hit is null) return null;
        var cfg = await db.SystemConfigs.FirstOrDefaultAsync(c => c.ConfigKey == key, ct);
        if (cfg is null) return null;
        await db.Entry(cfg).ReloadAsync(ct);
        return cfg;
    }

    public static async Task<MaintenanceOrder?> LockWorkOrderAsync(AppDbContext db, int workOrderId, CancellationToken ct = default)
    {
        var hit = await LockScalarAsync(db, "SELECT `work_order_id` FROM `maintenance_order` WHERE `work_order_id` = @id FOR UPDATE", ("@id", workOrderId), ct);
        if (hit is null) return null;
        var m = await db.MaintenanceOrders.FirstOrDefaultAsync(x => x.WorkOrderId == workOrderId, ct);
        if (m is null) return null;
        await db.Entry(m).ReloadAsync(ct);
        return m;
    }

    public static async Task<List<RentalOrder>> LockExpiredPendingAsync(AppDbContext db, DateTime deadline, int batch, DateTime? paidGraceDeadline = null, CancellationToken ct = default)
    {
        var sql = paidGraceDeadline is null
            ? "SELECT `order_id` FROM `rental_order` " +
              "WHERE `order_status` = @s AND `create_time` < @d " +
              "ORDER BY `order_id` LIMIT @n FOR UPDATE SKIP LOCKED"
            : "SELECT o.`order_id` FROM `rental_order` o " +
              "WHERE o.`order_status` = @s AND o.`create_time` < @d " +
              "  AND (o.`create_time` < @dg " +
              "       OR NOT EXISTS (SELECT 1 FROM `payment_record` p " +
              "                      WHERE p.`order_id` = o.`order_id` " +
              "                        AND p.`pay_status` = '待支付' " +
              "                        AND p.`pay_type` <> '待定')) " +
              "ORDER BY o.`order_id` LIMIT @n FOR UPDATE SKIP LOCKED";

        (string Name, object? Value)[] args;
        if (paidGraceDeadline is null) args = [("@s", PendingPayStatus), ("@d", deadline), ("@n", batch)];
        else args = [("@s", PendingPayStatus), ("@d", deadline), ("@dg", paidGraceDeadline.Value), ("@n", batch)];

        var ids = await QueryScalarsAsync(db, sql, args, ct);

        if (ids.Count == 0) return [];
        var orders = await db.RentalOrders.Where(o => ids.Contains(o.OrderId)).ToListAsync(ct);
        foreach (var o in orders) await db.Entry(o).ReloadAsync(ct);
        return [.. orders.OrderBy(o => o.OrderId)];
    }

    private static async Task<object?> LockScalarAsync(AppDbContext db, string sql, (string Name, object? Value) arg, CancellationToken ct) => await ExecuteScalarAsync(db, sql, [arg], ct);

    private static async Task<object?> ExecuteScalarAsync(AppDbContext db, string sql, (string Name, object? Value)[] args, CancellationToken ct)
    {
        await using var cmd = await CreateCommandAsync(db, sql, args, ct);
        var value = await cmd.ExecuteScalarAsync(ct);
        return value is DBNull ? null : value;
    }

    private static async Task<List<int>> QueryScalarsAsync(AppDbContext db, string sql, (string Name, object? Value)[] args, CancellationToken ct)
    {
        await using var cmd = await CreateCommandAsync(db, sql, args, ct);
        var list = new List<int>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            if (!reader.IsDBNull(0)) list.Add(reader.GetInt32(0));
        }
        return list;
    }

    private static async Task<DbCommand> CreateCommandAsync(AppDbContext db, string sql, (string Name, object? Value)[] args, CancellationToken ct)
    {
        var conn = db.Database.GetDbConnection();
        if (conn.State != ConnectionState.Open) await db.Database.OpenConnectionAsync(ct);

        var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        foreach (var (name, value) in args)
        {
            var p = cmd.CreateParameter();
            p.ParameterName = name;
            p.Value = value ?? DBNull.Value;
            cmd.Parameters.Add(p);
        }
        return cmd;
    }
}
