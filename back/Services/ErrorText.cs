using Microsoft.EntityFrameworkCore;

namespace ERental.Services;

public sealed class BusinessException(string message) : Exception(message);

internal static class ErrorText
{
    public const string Generic = "服务内部错误，请稍后重试";

    public const string Unavailable = "服务暂时不可用，请稍后重试";

    public const string Conflict = "这条数据刚才已被其他人修改，请刷新后重试";

    public static bool IsBusiness(Exception ex) => ex is BusinessException;

    public static bool IsInfrastructure(Exception ex)
    {
        for (var e = ex; e != null; e = e.InnerException)
        {
            if (e is TimeoutException or System.Net.Sockets.SocketException) return true;
            if (!IsDatabaseException(e)) continue;

            var detail = e.InnerException?.Message ?? e.Message;
            if (IsInfrastructureMessage(detail)) return true;
        }
        return false;
    }

    public static bool IsHandled(Exception ex)
    {
        if (IsBusiness(ex)) return true;

        if (IsInfrastructure(ex)) return false;

        if (ex is ConcurrentOperationException) return true;
        for (var e = ex; e != null; e = e.InnerException)
        {
            if (e is DbUpdateConcurrencyException) return true;
            if (DbConcurrency.IsLockWaitTimeout(e)) return true;
        }
        return DescribeDatabase(ex) is not null;
    }

    public static string Safe(Exception ex, string? fallback = null)
    {
        if (ex is ConcurrentOperationException) return ex.Message;

        for (var e = ex; e != null; e = e.InnerException)
        {
            if (e is DbUpdateConcurrencyException) return Conflict;
            if (DbConcurrency.IsLockWaitTimeout(e)) return "该单据正在被其他同事处理，请稍后刷新后重试";
        }

        if (IsBusiness(ex)) return ex.Message;

        if (IsInfrastructure(ex)) return fallback ?? Unavailable;

        return DescribeDatabase(ex) ?? fallback ?? Generic;
    }

    private static readonly string[] InfrastructureMarkers =
    [
        "Unable to connect to any of the specified MySQL hosts",
        "Connect Timeout expired",
        "Timeout expired. The timeout period elapsed",
        "The timeout period elapsed prior to obtaining a connection",
        "Reading from the stream has failed",
        "Lost connection to MySQL server",
        "server has gone away",
        "Too many connections",
        "Access denied for user",
        "Authentication to host",
        "Authentication plugin",
        "SSL connection could not be established",
        "No such host is known",
        "connection attempt failed",
        "The underlying connection was closed",
        "Fatal error encountered during connection",
        "The connection is already in use",
        "Connection pool",
        "network is unreachable",
    ];

    private static bool IsInfrastructureMessage(string detail)
    {
        if (detail.Contains("Lock wait timeout", StringComparison.OrdinalIgnoreCase)) return false;
        return InfrastructureMarkers.Any(m => detail.Contains(m, StringComparison.OrdinalIgnoreCase));
    }

    public static string? DescribeDatabase(Exception ex)
    {
        for (var e = ex; e != null; e = e.InnerException)
        {
            if (!IsDatabaseException(e)) continue;

            var detail = e.InnerException?.Message ?? e.Message;
            return MatchMySqlError(detail);
        }
        return null;
    }

    private static bool IsDatabaseException(Exception e)
    {
        var typeName = e.GetType().Name;
        return typeName is "MySqlException" or "DbUpdateException";
    }

    private static string MatchMySqlError(string detail)
    {
        const string prefix = "ERENTAL:";
        var at = detail.IndexOf(prefix, StringComparison.Ordinal);
        if (at >= 0)
        {
            var text = detail[(at + prefix.Length)..].Trim();
            if (text.Length > 0) return text;
        }

        if (detail.Contains("Check constraint") || detail.Contains("CHECK constraint"))
            return "填写的数据不符合校验规则，请核对金额、状态等字段后重试";
        if (detail.Contains("Duplicate entry")) return "该数据已存在（编号 / 账号 / 身份证号等唯一字段重复），请修改后重试";
        if (detail.Contains("foreign key constraint")) return "该数据已被其他业务记录引用，无法删除或修改";
        if (detail.Contains("Data too long")) return "填写的内容超出长度限制，请精简后重试";
        if (detail.Contains("doesn't have a default value") || detail.Contains("cannot be null")) return "缺少必填字段，请补全后重试";
        if (detail.Contains("Unknown column") || detail.Contains("doesn't exist")) return "数据库结构与程序不一致，请先执行 database/schema.sql，或重启后端自动升级表结构";
        return "数据库操作失败，请检查填写内容后重试";
    }
}
