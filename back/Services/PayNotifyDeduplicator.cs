using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ERental.Data;
using Microsoft.EntityFrameworkCore;
using MySql.Data.MySqlClient;

// 支付回调幂等：渠道 + 订单号 + 回调指纹拼成唯一键，重复回调直接短路。
namespace ERental.Services;

public sealed class PayNotifyDeduplicator(AppDbContext db, ILogger<PayNotifyDeduplicator> logger)
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan Retention = TimeSpan.FromDays(7);

    private static readonly TimeSpan CleanupInterval = TimeSpan.FromMinutes(10);

    private static long _lastCleanupTicks = AppClock.Now.Ticks;

    public static bool TryParseAmount(string? text, out decimal value)
    {
        value = 0m;
        return !string.IsNullOrWhiteSpace(text) && decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
    }

    public static string BuildKey(string channel, params string?[] parts)
    {
        var raw = channel + "\u001f" + string.Join("\u001f", parts.Select(p => p ?? ""));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
    }

    public async Task<bool> TryRegisterAsync(string channel, string? orderNo, string replayKey, CancellationToken ct = default)
    {
        var now = AppClock.Now;
        var expires = now.Add(Window);

        object[] refreshArgs = [replayKey, now, now, expires];
        var refreshed = await db.Database.ExecuteSqlRawAsync("""
            UPDATE `pay_notify_log` SET `created_at` = {2}, `expires_at` = {3}
            WHERE `replay_key` = {0} AND `expires_at` < {1}
            """, refreshArgs, ct);
        if (refreshed > 0)
        {
            await MaybeCleanupAsync(now, ct);
            return true;
        }

        try
        {
            var orderNoParam = new MySqlParameter("@orderNo", MySqlDbType.VarChar) { Value = (object?)orderNo ?? DBNull.Value };
            object[] insertArgs =
            [
                new MySqlParameter("@replayKey", replayKey),
                new MySqlParameter("@channel", channel),
                orderNoParam,
                new MySqlParameter("@createdAt", now),
                new MySqlParameter("@expiresAt", expires)
            ];
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO `pay_notify_log` (`replay_key`, `channel`, `order_no`, `created_at`, `expires_at`)
                VALUES (@replayKey, @channel, @orderNo, @createdAt, @expiresAt)
                """, insertArgs, ct);
            await MaybeCleanupAsync(now, ct);
            return true;
        }
        catch (Exception ex) when (ex.Message.Contains("Duplicate entry", StringComparison.OrdinalIgnoreCase))
        {
            logger.LogInformation("支付回调重复投递已忽略（通道 {Channel}，订单 {OrderNo}）", channel, orderNo ?? "(无)");
            return false;
        }
    }

    private async Task MaybeCleanupAsync(DateTime now, CancellationToken ct)
    {
        var last = Interlocked.Read(ref _lastCleanupTicks);
        if (now.Ticks - last < CleanupInterval.Ticks) return;
        if (Interlocked.CompareExchange(ref _lastCleanupTicks, now.Ticks, last) != last) return;

        try
        {
            object[] cleanupArgs = [now - Retention];
            await db.Database.ExecuteSqlRawAsync(
                "DELETE FROM `pay_notify_log` WHERE `expires_at` < {0} LIMIT 1000", cleanupArgs, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "清理支付回调去重记录失败（不影响本次回调处理）");
        }
    }
}
