using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace ERental.Data;

public sealed class MySqlSessionTimeZoneInterceptor : DbConnectionInterceptor
{
    public static string CurrentOffset() => FormatOffset(TimeZoneInfo.Local.GetUtcOffset(DateTimeOffset.Now));

    public static string FormatOffset(TimeSpan offset)
    {
        var minutes = (int)offset.TotalMinutes;
        var sign = minutes < 0 ? '-' : '+';
        minutes = Math.Abs(minutes);
        return $"{sign}{minutes / 60:00}:{minutes % 60:00}";
    }

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
        => ApplySessionTimeZone(connection);

    public override Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
        => ApplySessionTimeZoneAsync(connection, cancellationToken);

    internal static void ApplySessionTimeZone(DbConnection connection)
    {
        using var cmd = CreateCommand(connection);
        cmd.ExecuteNonQuery();
    }

    private static async Task ApplySessionTimeZoneAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        await using var cmd = CreateCommand(connection);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private static DbCommand CreateCommand(DbConnection connection)
    {
        var cmd = connection.CreateCommand();
        cmd.CommandText = "SET time_zone = @tz";
        var p = cmd.CreateParameter();
        p.ParameterName = "@tz";
        p.Value = CurrentOffset();
        cmd.Parameters.Add(p);
        return cmd;
    }
}
