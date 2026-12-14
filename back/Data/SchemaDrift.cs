using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

// 启动时比对 EF 模型与真实表：模型新增的列尝试自动 ADD COLUMN，
// 其余差异只写日志，不在运行时隐式改动线上结构。
namespace ERental.Data;

public static class SchemaDrift
{
    public static void Reconcile(AppDbContext db)
    {
        var existing = LoadColumns(db);
        var added = new List<string>();
        var manual = new List<string>();

        foreach (var entity in db.Model.GetEntityTypes())
        {
            if (entity.GetViewName() is not null) continue;

            var table = entity.GetTableName();
            if (string.IsNullOrEmpty(table)) continue;

            foreach (var prop in entity.GetProperties())
                InspectProperty(db, table, prop, existing, (added, manual));
        }

        ReportDrift(added, manual);
    }

    private static void InspectProperty(
        AppDbContext db,
        string table,
        IProperty prop,
        HashSet<(string, string)> existing,
        (List<string> Added, List<string> Manual) report)
    {
        var column = prop.GetColumnName();
        if (string.IsNullOrEmpty(column)) return;
        if (prop.IsPrimaryKey()) return;
        if (existing.Contains((table, column))) return;

        var storeType = ResolveStoreType(prop);
        if (storeType == null)
        {
            report.Manual.Add($"`{table}`.`{column}`：无法从模型推断存储类型，请手工补列");
            return;
        }

        var ddl = BuildAddColumnDdl(db, table, column, prop.ClrType, storeType, prop.IsNullable);
        if (ddl == null)
        {
            report.Manual.Add($"{table}.{column}（{storeType}，{(prop.IsNullable ? "可空" : "NOT NULL")}）：未能生成补列语句，请手工补列");
            return;
        }

        if (!prop.IsNullable)
        {
            report.Manual.Add($"{ddl}   —— 模型要求 NOT NULL，请确认默认值后执行");
            return;
        }

        TryApplyAddColumn(db, table, column, storeType, ddl, existing, report);
    }

    private static void TryApplyAddColumn(
        AppDbContext db,
        string table,
        string column,
        string storeType,
        string ddl,
        HashSet<(string, string)> existing,
        (List<string> Added, List<string> Manual) report)
    {
        try
        {
            db.Database.ExecuteSqlRaw(ddl);
            report.Added.Add($"{table}.{column} {storeType}");
            existing.Add((table, column));
        }
        catch (Exception ex)
        {
            report.Manual.Add($"{ddl}   —— 自动执行失败：{ex.Message}");
        }
    }

    private static void ReportDrift(List<string> added, List<string> manual)
    {
        if (added.Count > 0) Console.WriteLine($"[结构自愈] 自动补齐 {added.Count} 个缺失的可空列：{string.Join("、", added)}");

        if (manual.Count > 0)
        {
            Console.WriteLine($"[结构差异] {manual.Count} 处需要人工确认（未自动变更）：");
            foreach (var item in manual) Console.WriteLine("  · " + item);
        }
    }

    private static HashSet<(string, string)> LoadColumns(AppDbContext db)
    {
        var set = new HashSet<(string, string)>();
        using var cmd = db.Database.GetDbConnection().CreateCommand();
        cmd.CommandText = "SELECT TABLE_NAME, COLUMN_NAME FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE()";
        if (cmd.Connection!.State != ConnectionState.Open) cmd.Connection.Open();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            if (reader.IsDBNull(0) || reader.IsDBNull(1)) continue;
            set.Add((reader.GetString(0).ToLowerInvariant(), reader.GetString(1).ToLowerInvariant()));
        }
        return set;
    }

    private static string? BuildAddColumnDdl(AppDbContext db, string table, string column, Type clrType, string storeType, bool nullable)
    {
        try
        {
            var operations = db.GetService<IMigrationsSqlGenerator>().Generate(
            [
                new AddColumnOperation
                {
                    Table = table,
                    Name = column,
                    ColumnType = storeType,
                    ClrType = clrType,
                    IsNullable = nullable
                }
            ]);
            var sql = string.Join(" ", operations.Select(o => o.CommandText).Where(t => !string.IsNullOrWhiteSpace(t)));
            return string.IsNullOrWhiteSpace(sql) ? null : sql;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[结构自愈] 生成 {table}.{column} 的补列语句失败，转人工处理：{ex.Message}");
            return null;
        }
    }

    private static string? ResolveStoreType(IProperty prop)
    {
        var configured = prop.GetColumnType();
        if (!string.IsNullOrWhiteSpace(configured)) return configured;

        var clr = Nullable.GetUnderlyingType(prop.ClrType) ?? prop.ClrType;
        if (clr == typeof(string)) return $"VARCHAR({prop.GetMaxLength() ?? 255})";
        if (clr == typeof(int)) return "INT";
        if (clr == typeof(long)) return "BIGINT";
        if (clr == typeof(short)) return "SMALLINT";
        if (clr == typeof(byte)) return "TINYINT UNSIGNED";
        if (clr == typeof(bool)) return "TINYINT(1)";
        if (clr == typeof(decimal)) return "DECIMAL(18,2)";
        if (clr == typeof(double)) return "DOUBLE";
        if (clr == typeof(float)) return "FLOAT";
        if (clr == typeof(DateTime)) return "DATETIME";
        if (clr == typeof(byte[])) return "BLOB";
        if (clr == typeof(Guid)) return "CHAR(36)";
        return clr.IsEnum ? "INT" : null;
    }
}
