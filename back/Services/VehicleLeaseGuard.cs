using ERental.Data;

namespace ERental.Services;

internal static class VehicleLeaseGuard
{
    public static Task<bool> TryClaimAsync(AppDbContext db, int vehicleId)
        => StoredProcedures.ClaimVehicleAsync(db, vehicleId);

    public static Task<bool> TryReleaseAsync(AppDbContext db, int vehicleId, int excludeOrderId)
        => StoredProcedures.ReleaseVehicleAsync(db, vehicleId, excludeOrderId);
}
