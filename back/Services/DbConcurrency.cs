using System.Net.Sockets;
using System.Reflection;

// MySQL 死锁 / 锁等待超时的识别与有限重试，写路径统一用它包一层。
namespace ERental.Services;

public sealed class ConcurrentOperationException(string message) : Exception(message);

internal static class DbConcurrency
{
    private const int ErDeadlock = 1213;

    private const int ErLockWaitTimeout = 1205;

    private const int ErDuplicateEntry = 1062;

    private const int DefaultAttempts = 3;

    private const string BusyMessage = "该单据正在被其他同事处理，请稍后刷新后重试";

    public static bool IsDeadlock(Exception ex)
    {
        foreach (var e in Walk(ex))
        {
            if (ReadNumber(e) is ErDeadlock) return true;
            if (e.Message.Contains("Deadlock found", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    public static bool IsLockWaitTimeout(Exception ex)
    {
        foreach (var e in Walk(ex))
        {
            if (ReadNumber(e) is ErLockWaitTimeout) return true;
            if (e.Message.Contains("Lock wait timeout exceeded", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    public static bool IsRetryable(Exception ex) => IsDeadlock(ex);

    public static bool IsDuplicateKey(Exception ex)
    {
        foreach (var e in Walk(ex))
        {
            if (ReadNumber(e) is ErDuplicateEntry) return true;
            if (e.Message.Contains("Duplicate entry", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    public static async Task<T> RunAsync<T>(Func<Task<T>> action, ILogger logger, string scope, int attempts = DefaultAttempts, Action? reset = null)
    {
        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            try
            {
                return await action();
            }
            catch (Exception ex) when (IsDeadlock(ex) && attempt < attempts)
            {
                reset?.Invoke();

                var delay = (20 * attempt) + Random.Shared.Next(0, 20);
                logger.LogWarning(ex, "{Scope} 遇到死锁（第 {Attempt}/{Total} 次），{Delay}ms 后整段重试", scope, attempt, attempts, delay);
                await Task.Delay(delay);
            }
            catch (Exception ex) when (IsLockWaitTimeout(ex))
            {
                logger.LogWarning(ex, "{Scope} 等锁超时，判定为并发冲突，直接返回业务提示", scope);
                throw new ConcurrentOperationException(BusyMessage);
            }
        }

        return await action();
    }

    public static async Task RunAsync(Func<Task> action, ILogger logger, string scope, int attempts = DefaultAttempts, Action? reset = null) => await RunAsync(async () => { await action(); return true; }, logger, scope, attempts, reset);

    private static IEnumerable<Exception> Walk(Exception ex)
    {
        for (var e = ex; e != null; e = e.InnerException) yield return e;
    }

    private static int? ReadNumber(Exception ex)
    {
        var prop = ex.GetType().GetProperty("Number", BindingFlags.Public | BindingFlags.Instance);
        if (prop?.PropertyType == typeof(int) && prop.GetValue(ex) is int n) return n;
        return null;
    }

    private static readonly HashSet<int> TransientMySqlNumbers = new() { 0, 2006, 2013, 2055, 1205 };

    public static bool IsTransientConnection(Exception ex)
    {
        foreach (var e in Walk(ex))
        {
            if (e is SocketException or IOException or TimeoutException) return true;
            if (ReadNumber(e) is { } n && TransientMySqlNumbers.Contains(n)) return true;
            if (e.Message.Contains("server has gone away", StringComparison.OrdinalIgnoreCase) || e.Message.Contains("Lost connection", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    public static async Task<T> RetryTransientAsync<T>(Func<Task<T>> action, ILogger logger, string scope, int attempts = 3)
    {
        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            try
            {
                return await action();
            }
            catch (Exception ex) when (IsTransientConnection(ex) && attempt < attempts)
            {
                var delay = (50 * attempt) + Random.Shared.Next(0, 50);
                logger.LogWarning(ex, "{Scope} 遇到瞬时数据库连接故障（第 {Attempt}/{Total} 次），{Delay}ms 后重试", scope, attempt, attempts, delay);
                await Task.Delay(delay);
            }
        }

        return await action();
    }
}
