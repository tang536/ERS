using System.Data;
using Microsoft.EntityFrameworkCore;

namespace ERental.Data;

internal static class DatabaseClock
{
    internal const int ToleranceSeconds = 60;

    public static void EnsureSessionMatchesLocalTime(AppDbContext db)
    {
        var connection = db.Database.GetDbConnection();
        var openedHere = connection.State != ConnectionState.Open;
        if (openedHere) connection.Open();

        try
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT TIMESTAMPDIFF(SECOND, UTC_TIMESTAMP(), NOW())";
            var value = cmd.ExecuteScalar();
            if (value is null or DBNull)
                throw new InvalidOperationException("数据库未返回会话时区偏移，无法校验时间口径");

            var databaseOffsetSeconds = Convert.ToInt32(value);
            var appOffsetSeconds = (int)TimeZoneInfo.Local.GetUtcOffset(DateTimeOffset.Now).TotalSeconds;

            if (!IsAligned(appOffsetSeconds, databaseOffsetSeconds))
                throw new InvalidOperationException(
                    $"数据库会话时区与应用时区不一致（应用 UTC{FormatOffset(appOffsetSeconds)} / 数据库 UTC{FormatOffset(databaseOffsetSeconds)}）。" +
                    "请确认 MySqlSessionTimeZoneInterceptor 已注册到 DbContext，且连接串没有被会固定时区的代理接管；" +
                    "应用不会依赖 MySQL 的全局 time_zone 设置。");

            Console.WriteLine($"[时间口径] 数据库会话时区与应用一致：UTC{FormatOffset(appOffsetSeconds)}");
        }
        finally
        {
            if (openedHere) connection.Close();
        }
    }

    internal static bool IsAligned(int appOffsetSeconds, int databaseOffsetSeconds, int toleranceSeconds = ToleranceSeconds)
        => Math.Abs(appOffsetSeconds - databaseOffsetSeconds) <= toleranceSeconds;

    private static string FormatOffset(int seconds)
    {
        var minutes = seconds / 60;
        var sign = minutes < 0 ? '-' : '+';
        minutes = Math.Abs(minutes);
        return $"{sign}{minutes / 60:00}:{minutes % 60:00}";
    }
}
