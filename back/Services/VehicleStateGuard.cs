using ERental.Data;
using Microsoft.EntityFrameworkCore;

namespace ERental.Services;

internal static class VehicleStateGuard
{
    public static async Task<bool> TryEnterMaintenanceAsync(AppDbContext db, int vehicleId)
    {
        FormattableString sql = $@"
            UPDATE vehicle
               SET vehicle_status = {VehicleStatuses.Maintenance}
             WHERE vehicle_id = {vehicleId}
               AND vehicle_status IN({VehicleStatuses.Idle},{VehicleStatuses.Maintenance})";
        return await db.Database.ExecuteSqlAsync(sql) > 0;
    }

    public static async Task<bool> TryReleaseAfterMaintenanceAsync(AppDbContext db, int vehicleId, int workOrderId)
    {
        FormattableString sql = $@"
            UPDATE vehicle
               SET vehicle_status = {VehicleStatuses.Idle}
             WHERE vehicle_id = {vehicleId}
               AND vehicle_status = {VehicleStatuses.Maintenance}
               AND NOT EXISTS(
                     SELECT 1 FROM maintenance_order
                      WHERE vehicle_id = {vehicleId}
                        AND work_order_id <> {workOrderId}
                        AND status <> '已完成'
                   )";
        return await db.Database.ExecuteSqlAsync(sql) > 0;
    }

    public static async Task<bool> TryScrapAsync(AppDbContext db, int vehicleId)
    {
        FormattableString sql = $@"
            UPDATE vehicle
               SET vehicle_status = {VehicleStatuses.Scrapped}
             WHERE vehicle_id = {vehicleId}
               AND vehicle_status IN({VehicleStatuses.Idle},{VehicleStatuses.Maintenance})";
        return await db.Database.ExecuteSqlAsync(sql) > 0;
    }

    public static async Task<bool> TryForceIdleAsync(AppDbContext db, int vehicleId)
    {
        FormattableString sql = $@"
            UPDATE vehicle
               SET vehicle_status = {VehicleStatuses.Idle}
             WHERE vehicle_id = {vehicleId}
               AND vehicle_status IN({VehicleStatuses.Idle},{VehicleStatuses.Maintenance})";
        return await db.Database.ExecuteSqlAsync(sql) > 0;
    }
}
