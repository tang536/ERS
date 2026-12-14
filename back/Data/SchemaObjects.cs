using System.Data;
using System.Data.Common;
using System.Security.Cryptography;
using System.Text;

// 安装 database/objects.sql 里的视图/函数/触发器/存储过程/事件，
// 用定义内容的哈希判断是否要重装；账号没有 EVENT 权限时跳过事件，但仍视为就绪。
namespace ERental.Data;

internal static class SchemaObjects
{
    private const string ResourceName = "ERental.database.objects.sql";

    private const string HashKey = "schema.objects_hash";

    private const string LockName = "erental:schema_objects";

    private const int LockTimeoutSeconds = 30;

    private static readonly string[] ExpectedViews =
    [
        "v_order_overview",
        "v_settlement_bill",
        "v_vehicle_maintenance_due"
    ];

    private static readonly string[] ExpectedFunctions =
    [
        "fn_effective_daily_rent",
        "fn_member_discount",
        "fn_billable_hours",
        "fn_vehicle_has_active_order"
    ];

    private static readonly string[] ExpectedTriggers =
    [
        "trg_order_status_transition",
        "trg_order_terminal_release",
        "trg_renewal_sync_lease",
        "trg_payment_paid_insert",
        "trg_payment_paid_update",
        "trg_message_receiver_insert",
        "trg_message_receiver_update",
        "trg_order_values_insert",
        "trg_payment_values_insert",
        "trg_payment_values_update",
        "trg_customer_coupon_insert",
        "trg_customer_coupon_update",
        "trg_shift_single_open"
    ];

    private static readonly string[] ExpectedProcedures =
    [
        "sp_claim_vehicle",
        "sp_release_vehicle",
        "sp_cancel_order",
        "sp_cancel_pending_order",
        "sp_apply_renewal",
        "sp_cancel_expired_pending_orders"
    ];

    private static readonly string[] ExpectedEvents =
    [
        "ev_expire_benefits",
        "ev_purge_stale_sessions",
        "ev_purge_reconcile_logs",
        "ev_purge_notification_outbox"
    ];

    public static void EnsureInstalled(AppDbContext db)
    {
        if (db.Database.CurrentTransaction is not null)
            throw new InvalidOperationException(
                "数据库对象安装不能在事务中执行：安装包含 DDL（MySQL 会隐式提交），" +
                "且 GET_LOCK 只对当前连接有效。请在启动阶段、业务事务开始之前执行安装。");

        var sql = LoadSql();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sql))).ToLowerInvariant();

        using var connection = DbConnectionFactory.CreateDedicated(db);
        connection.Open();
        MySqlSessionTimeZoneInterceptor.ApplySessionTimeZone(connection);

        var canManageEvents = HasEventPrivilege(connection);

        if (ObjectsReady(connection, hash, canManageEvents)) return;

        if (!TryAcquireLock(connection))
        {
            Console.WriteLine("[数据库对象] 未取得安装锁，跳过本次安装（其他实例正在安装）");
            return;
        }

        try
        {
            if (ObjectsReady(connection, hash, canManageEvents)) return;

            DropShadowViewTables(connection);

            var statements = SqlScript.Split(sql);
            var executed = 0;
            var skippedEvents = 0;
            foreach (var statement in statements)
            {
                if (!canManageEvents && IsEventStatement(statement))
                {
                    skippedEvents++;
                    continue;
                }
                Execute(connection, statement);
                executed++;
            }

            SaveHash(connection, hash);
            Console.WriteLine($"[数据库对象] 已安装 {executed} 条语句（{ExpectedViews.Length} 个视图 / {ExpectedFunctions.Length} 个函数 / {ExpectedTriggers.Length} 个触发器 / {ExpectedProcedures.Length} 个存储过程 / {ExpectedEvents.Length} 个事件）");
            if (skippedEvents > 0)
                Console.WriteLine($"[数据库对象] 当前账号无 EVENT 权限，已跳过 {skippedEvents} 条事件语句；授权后下次启动会自动补装");
            else if (canManageEvents)
                WarnIfEventSchedulerOff(connection);
        }
        finally
        {
            ReleaseLock(connection);
        }
    }

    private static void DropShadowViewTables(DbConnection connection)
    {
        foreach (var view in ExpectedViews)
        {
            if (!IsBaseTable(connection, view)) continue;

            var rows = Convert.ToInt64(Scalar(connection, $"SELECT COUNT(*) FROM `{view}`") ?? 0);
            if (rows > 0)
                throw new InvalidOperationException(
                    $"数据库中存在与视图同名的表 `{view}`，且含 {rows} 行数据。" +
                    "无法自动转换为视图，请先备份并迁移该表数据，再删除表后重启。");

            Execute(connection, $"DROP TABLE `{view}`");
            Console.WriteLine($"[数据库对象] 已清理旧版遗留的空占位表 `{view}`");
        }
    }

    private static bool IsBaseTable(DbConnection connection, string name)
    {
        var count = Scalar(connection,
            "SELECT COUNT(*) FROM information_schema.tables " +
            "WHERE table_schema = DATABASE() AND table_name = @n AND table_type = 'BASE TABLE'",
            ("@n", name));
        return Convert.ToInt32(count ?? 0) > 0;
    }

    private static bool ObjectsReady(DbConnection connection, string hash, bool requireEvents)
    {
        var stored = ScalarString(connection,
            "SELECT `config_value` FROM `system_config` WHERE `config_key` = @k",
            ("@k", HashKey));
        if (!string.Equals(stored, hash, StringComparison.OrdinalIgnoreCase)) return false;

        var coreReady = CountExisting(connection, "VIEWS", "TABLE_SCHEMA", "TABLE_NAME", ExpectedViews) == ExpectedViews.Length
            && CountExisting(connection, "TRIGGERS", "TRIGGER_SCHEMA", "TRIGGER_NAME", ExpectedTriggers) == ExpectedTriggers.Length
            && CountRoutines(connection, "PROCEDURE", ExpectedProcedures) == ExpectedProcedures.Length
            && CountRoutines(connection, "FUNCTION", ExpectedFunctions) == ExpectedFunctions.Length;

        return coreReady
            && (!requireEvents
                || CountExisting(connection, "EVENTS", "EVENT_SCHEMA", "EVENT_NAME", ExpectedEvents) == ExpectedEvents.Length);
    }

    private static bool HasEventPrivilege(DbConnection connection)
    {
        var count = Scalar(connection, """
            SELECT
              (SELECT COUNT(*)
                 FROM information_schema.USER_PRIVILEGES
                WHERE PRIVILEGE_TYPE = 'EVENT'
                  AND GRANTEE = CONCAT(QUOTE(SUBSTRING_INDEX(CURRENT_USER(), '@', 1)), '@',
                                       QUOTE(SUBSTRING_INDEX(CURRENT_USER(), '@', -1))))
            + (SELECT COUNT(*)
                 FROM information_schema.SCHEMA_PRIVILEGES
                WHERE TABLE_SCHEMA = DATABASE()
                  AND PRIVILEGE_TYPE = 'EVENT'
                  AND GRANTEE = CONCAT(QUOTE(SUBSTRING_INDEX(CURRENT_USER(), '@', 1)), '@',
                                       QUOTE(SUBSTRING_INDEX(CURRENT_USER(), '@', -1))))
            """);
        return Convert.ToInt32(count ?? 0) > 0;
    }

    private static bool IsEventStatement(string statement)
    {
        var trimmed = statement.TrimStart();
        return trimmed.StartsWith("CREATE EVENT", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("DROP EVENT", StringComparison.OrdinalIgnoreCase);
    }

    private static void WarnIfEventSchedulerOff(DbConnection connection)
    {
        var scheduler = Scalar(connection, "SELECT @@global.event_scheduler");
        if (!string.Equals(Convert.ToString(scheduler), "ON", StringComparison.OrdinalIgnoreCase))
            Console.WriteLine($"[数据库对象] event_scheduler 当前为 {scheduler}，事件已创建但不会执行；请由 DBA 开启 event_scheduler=ON");
    }

    private static int CountExisting(DbConnection connection, string table, string schemaColumn, string nameColumn, string[] names)
    {
        var placeholders = string.Join(",", names.Select((_, i) => $"@p{i}"));
        var sql = $"SELECT COUNT(*) FROM information_schema.`{table}` WHERE `{schemaColumn}` = DATABASE() AND `{nameColumn}` IN ({placeholders})";
        var parameters = names.Select((name, i) => ($"@p{i}", (object)name)).ToArray();
        return Convert.ToInt32(Scalar(connection, sql, parameters) ?? 0);
    }

    private static int CountRoutines(DbConnection connection, string routineType, string[] names)
    {
        var placeholders = string.Join(",", names.Select((_, i) => $"@p{i}"));
        var sql = $"SELECT COUNT(*) FROM information_schema.`ROUTINES` " +
            "WHERE `ROUTINE_SCHEMA` = DATABASE() AND `ROUTINE_TYPE` = @routineType " +
            $"AND `ROUTINE_NAME` IN ({placeholders})";
        var parameters = new List<(string, object)> { ("@routineType", routineType) };
        parameters.AddRange(names.Select((name, i) => ($"@p{i}", (object)name)));
        return Convert.ToInt32(Scalar(connection, sql, parameters.ToArray()) ?? 0);
    }

    private static void SaveHash(DbConnection connection, string hash)
    {
        Execute(connection,
            "INSERT INTO `system_config` (`config_key`, `config_value`, `config_desc`, `update_time`) VALUES (@k, @v, @d, NOW()) " +
            "ON DUPLICATE KEY UPDATE `config_value` = VALUES(`config_value`), `update_time` = NOW()",
            ("@k", HashKey), ("@v", hash), ("@d", "数据库对象安装哈希（内部使用，请勿修改）"));
    }

    private static bool TryAcquireLock(DbConnection connection)
    {
        var value = Scalar(connection, "SELECT GET_LOCK(@name, @timeout)",
            ("@name", LockName), ("@timeout", LockTimeoutSeconds));
        return value is not null and not DBNull && Convert.ToInt32(value) == 1;
    }

    private static void ReleaseLock(DbConnection connection)
    {
        try
        {
            var released = Scalar(connection, "SELECT RELEASE_LOCK(@name)", ("@name", LockName));
            if (released is null or DBNull || Convert.ToInt32(released) == 0)
                Console.WriteLine("[数据库对象] 释放安装锁时发现锁已不属于当前连接（可能已被 MySQL 回收）");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[数据库对象] 释放安装锁失败：{ex.Message}");
        }
    }

    private static void Execute(DbConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        using var cmd = CreateCommand(connection, sql, parameters);
        cmd.ExecuteNonQuery();
    }

    private static object? Scalar(DbConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        using var cmd = CreateCommand(connection, sql, parameters);
        return cmd.ExecuteScalar();
    }

    private static string? ScalarString(DbConnection connection, string sql, (string Name, object Value) arg)
    {
        var value = Scalar(connection, sql, arg);
        return value is null or DBNull ? null : Convert.ToString(value);
    }

    private static DbCommand CreateCommand(DbConnection connection, string sql, (string Name, object Value)[] parameters)
    {
        var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters) AddParameter(cmd, name, value);
        return cmd;
    }

    private static void AddParameter(DbCommand cmd, string name, object value)
    {
        var p = cmd.CreateParameter();
        p.ParameterName = name;
        p.Value = value;
        cmd.Parameters.Add(p);
    }

    private static string LoadSql()
    {
        using var stream = typeof(SchemaObjects).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"找不到嵌入资源 {ResourceName}，请确认 back.csproj 已包含 database/objects.sql");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}

internal static class SqlScript
{
    public static List<string> Split(string script)
    {
        var statements = new List<string>();
        var buffer = new StringBuilder();
        var delimiter = ";";

        foreach (var rawLine in script.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var line = rawLine;
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("DELIMITER ", StringComparison.OrdinalIgnoreCase))
            {
                delimiter = trimmed["DELIMITER ".Length..].Trim();
                continue;
            }

            if (line.TrimEnd().EndsWith(delimiter, StringComparison.Ordinal))
            {
                var cut = line.TrimEnd();
                buffer.AppendLine(cut[..^delimiter.Length]);
                var sql = buffer.ToString().Trim();
                if (HasExecutable(sql)) statements.Add(sql);
                buffer.Clear();
            }
            else
            {
                buffer.AppendLine(line);
            }
        }

        var tail = buffer.ToString().Trim();
        if (HasExecutable(tail)) statements.Add(tail);
        return statements;
    }

    private static bool HasExecutable(string sql) =>
        sql.Split('\n').Any(line =>
        {
            var t = line.Trim();
            return t.Length > 0 && !t.StartsWith("--", StringComparison.Ordinal) && !t.StartsWith('#');
        });
}
