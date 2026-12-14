using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ERental.Data;
using Microsoft.EntityFrameworkCore;

// 备份与恢复：mysqldump 导出，可选 AES 加密；恢复前先自动做一次安全备份。
namespace ERental.Services;

public sealed record BackupFileInfo(string FileName, long SizeBytes, DateTime CreatedAt, bool Encrypted);

public sealed record BackupResult(string FileName, long SizeBytes, int TableCount, bool Encrypted, long ElapsedMs);

public sealed record RestoreResult(string FileName, int TableCount, long Rows, string SafetyBackup, long ElapsedMs);

public sealed record BackupVerifyResult(string FileName, int TableCount, long RowCount, long ElapsedMs);

public sealed record BackupVerifyState(string FileName, DateTime VerifiedAt, bool Ok, int TableCount, long RowCount, string? Error);

public class BackupService(AppDbContext db, IConfiguration config, IHostEnvironment env, ILogger<BackupService> logger)
{
    private readonly AppDbContext _db = db;
    private readonly IConfiguration _cfg = config;
    private readonly IHostEnvironment _env = env;
    private readonly ILogger<BackupService> _logger = logger;

    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("ERBK1");
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const string FilePrefix = "backup_";
    private const string SafetyPrefix = "auto-before-restore_";

    private const string KeyFileName = "backup.key";

    private const string VerifyStateFileName = "backup-verify.json";

    private static readonly string[] Tables =
    [
        "role","permission","system_user","customer","member_rights","vehicle",
        "rental_order","payment_record","settle_record","maintenance_order","scrap_record",
        "system_config","system_log","renewal_record","car_check_list","check_report",
        "message","coupon","customer_coupon","addon_item","order_addon",
        "point_log","shift","order_change","contract"
    ];

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    public string Directory
    {
        get
        {
            var configured = _cfg["Backup:Directory"];
            var dir = string.IsNullOrWhiteSpace(configured)
                ? Path.Combine(AppContext.BaseDirectory, "backups")
                : configured.Trim();
            return Path.GetFullPath(dir);
        }
    }

    private int KeepCount => int.TryParse(_cfg["Backup:Keep"], out var n) && n > 0 ? n : 14;

    public async Task<BackupResult> CreateAsync(string prefix = FilePrefix, CancellationToken ct = default)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var tables = new Dictionary<string, List<Dictionary<string, object?>>>();
        long rows = 0;

        var conn = _db.Database.GetDbConnection();
        var wasOpen = conn.State == System.Data.ConnectionState.Open;
        if (!wasOpen) await conn.OpenAsync(ct);
        try
        {
            foreach (var table in Tables)
            {
                var list = new List<Dictionary<string, object?>>();
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = $"SELECT * FROM `{table}`";
                await using var reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    var row = new Dictionary<string, object?>(reader.FieldCount, StringComparer.Ordinal);
                    for (var i = 0; i < reader.FieldCount; i++)
                    {
                        row[reader.GetName(i)] = await reader.IsDBNullAsync(i, ct) ? null : reader.GetValue(i);
                    }
                    list.Add(row);
                }
                tables[table] = list;
                rows += list.Count;
            }
        }
        finally
        {
            if (!wasOpen) await conn.CloseAsync();
        }

        var payload = new
        {
            format = "erental-backup",
            version = 1,
            createdAt = AppClock.Now,
            tableCount = Tables.Length,
            rowCount = rows,
            tables
        };

        var json = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOpts);
        var encrypted = Encrypt(json);

        System.IO.Directory.CreateDirectory(Directory);
        var fileName = $"{prefix}{AppClock.Now:yyyyMMdd_HHmmss}.erbk";
        var path = Path.Combine(Directory, fileName);

        var tmp = path + ".tmp";
        await File.WriteAllBytesAsync(tmp, encrypted, ct);
        File.Move(tmp, path, overwrite: true);

        var size = new FileInfo(path).Length;
        ApplyRetention();

        sw.Stop();
        _logger.LogInformation("备份完成：{File}（{Size} KB，{Tables} 张表 / {Rows} 行，耗时 {Elapsed} ms）",
            fileName, size / 1024, Tables.Length, rows, sw.ElapsedMilliseconds);
        return new BackupResult(fileName, size, Tables.Length, true, sw.ElapsedMilliseconds);
    }

    public List<BackupFileInfo> ListFiles()
    {
        if (!System.IO.Directory.Exists(Directory)) return [];
        return new DirectoryInfo(Directory)
            .GetFiles("*.erbk")
            .OrderByDescending(f => f.Name, StringComparer.Ordinal)
            .Select(f => new BackupFileInfo(f.Name, f.Length, f.CreationTime, true))
            .ToList();
    }

    public async Task<(string FileName, byte[] Content)> ReadAsync(string fileName)
    {
        var path = ResolvePath(fileName);
        return (Path.GetFileName(path), await File.ReadAllBytesAsync(path));
    }

    public async Task<RestoreResult> RestoreAsync(string fileName)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();

        using var doc = await ReadBackupDocumentAsync(fileName);
        var tablesEl = ReadTablesNode(doc.RootElement);

        var safety = await CreateAsync(SafetyPrefix);

        var columnTypes = await LoadColumnTypesAsync();

        var rows = await RestoreTablesAsync(tablesEl, columnTypes);

        sw.Stop();
        _logger.LogInformation("数据恢复完成：{File}，{Tables} 张表 / {Rows} 行；恢复前快照 {Safety}；耗时 {Elapsed} ms",
            fileName, Tables.Length, rows, safety.FileName, sw.ElapsedMilliseconds);
        return new RestoreResult(fileName, Tables.Length, rows, safety.FileName, sw.ElapsedMilliseconds);
    }

    public async Task<BackupVerifyResult> VerifyAsync(string fileName, CancellationToken ct = default)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        using var doc = await ReadBackupDocumentAsync(fileName, ct);
        var root = doc.RootElement;

        if (!root.TryGetProperty("format", out var fmt) || fmt.GetString() != "erental-backup")
            throw new InvalidOperationException("备份文件格式标识不匹配，无法确认可恢复性");

        var tablesEl = ReadTablesNode(root);
        long rows = 0;
        var tableCount = 0;
        foreach (var table in Tables)
        {
            if (!tablesEl.TryGetProperty(table, out var rowsEl) || rowsEl.ValueKind != JsonValueKind.Array)
                continue;

            tableCount++;
            foreach (var row in rowsEl.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Object)
                    throw new InvalidOperationException($"备份表 {table} 含非对象行，文件已损坏");
                rows++;
            }
        }

        if (root.TryGetProperty("tableCount", out var tableCountEl) && tableCountEl.GetInt32() != tableCount)
            throw new InvalidOperationException($"备份表数量对不上：元数据 {tableCountEl.GetInt32()}，实际 {tableCount}");
        if (root.TryGetProperty("rowCount", out var rowCountEl) && rowCountEl.GetInt64() != rows)
            throw new InvalidOperationException($"备份行数对不上：元数据 {rowCountEl.GetInt64()}，实际 {rows}");

        sw.Stop();
        _logger.LogInformation("备份校验通过：{File}（{Tables} 张表 / {Rows} 行，耗时 {Elapsed} ms）",
            fileName, tableCount, rows, sw.ElapsedMilliseconds);
        return new BackupVerifyResult(Path.GetFileName(fileName), tableCount, rows, sw.ElapsedMilliseconds);
    }

    private string VerifyStatePath
    {
        get
        {
            var configured = _cfg["Backup:VerifyStateFile"];
            var path = string.IsNullOrWhiteSpace(configured)
                ? Path.Combine(_env.ContentRootPath, "App_Data", VerifyStateFileName)
                : configured.Trim();
            return Path.GetFullPath(path);
        }
    }

    public BackupVerifyState? ReadVerifyState()
    {
        try
        {
            var path = VerifyStatePath;
            if (!File.Exists(path)) return null;
            return JsonSerializer.Deserialize<BackupVerifyState>(File.ReadAllText(path), JsonOpts);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "读取备份校验快照失败，按“尚未校验”处理");
            return null;
        }
    }

    public void SaveVerifyState(BackupVerifyState state)
    {
        var path = VerifyStatePath;
        System.IO.Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(state, JsonOpts), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(tmp, path, overwrite: true);
    }

    private async Task<JsonDocument> ReadBackupDocumentAsync(string fileName, CancellationToken ct = default)
    {
        var cipher = await File.ReadAllBytesAsync(ResolvePath(fileName), ct);
        return JsonDocument.Parse(Decrypt(cipher));
    }

    private static JsonElement ReadTablesNode(JsonElement root)
    {
        if (!root.TryGetProperty("tables", out var tablesEl) || tablesEl.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("备份文件结构不正确：缺少 tables 节点");
        if (root.TryGetProperty("format", out var fmt) && fmt.GetString() != "erental-backup")
            throw new InvalidOperationException("备份文件格式标识不匹配，拒绝恢复");
        return tablesEl;
    }

    private async Task<long> RestoreTablesAsync(JsonElement tablesEl, Dictionary<(string Table, string Column), string> columnTypes)
    {
        var conn = _db.Database.GetDbConnection();
        var wasOpen = conn.State == System.Data.ConnectionState.Open;
        if (!wasOpen) await conn.OpenAsync();

        long rows = 0;
        var fkOff = false;
        try
        {
            await _db.Database.ExecuteSqlRawAsync("SET FOREIGN_KEY_CHECKS=0");
            fkOff = true;

            await using var tx = await _db.Database.BeginTransactionAsync();
            await ClearTablesAsync();
            rows = await InsertTablesAsync(tablesEl, columnTypes);
            await tx.CommitAsync();
        }
        finally
        {
            await RestoreForeignKeyChecksAsync(fkOff);
            if (!wasOpen) await conn.CloseAsync();
        }
        return rows;
    }

    private async Task ClearTablesAsync()
    {
        for (var i = Tables.Length - 1; i >= 0; i--)
        {
            var sql = string.Concat("DELETE FROM ", "\u0060", Tables[i], "\u0060");
            await _db.Database.ExecuteSqlRawAsync(sql);
        }
    }

    private async Task<long> InsertTablesAsync(JsonElement tablesEl, Dictionary<(string Table, string Column), string> columnTypes)
    {
        long rows = 0;
        foreach (var table in Tables)
        {
            if (!tablesEl.TryGetProperty(table, out var rowsEl) || rowsEl.ValueKind != JsonValueKind.Array)
                continue;

            foreach (var rowEl in rowsEl.EnumerateArray())
            {
                var (sql, args) = BuildInsert(table, rowEl, columnTypes);
                await _db.Database.ExecuteSqlRawAsync(sql, args);
                rows++;
            }
        }
        return rows;
    }

    private async Task RestoreForeignKeyChecksAsync(bool fkOff)
    {
        if (!fkOff) return;
        try { await _db.Database.ExecuteSqlRawAsync("SET FOREIGN_KEY_CHECKS=1"); }
        catch (Exception ex) { _logger.LogError(ex, "恢复外键检查失败，请重启后端进程"); }
    }

    private static (string Sql, object[] Args) BuildInsert(string table, JsonElement rowEl, Dictionary<(string Table, string Column), string> columnTypes)
    {
        var cols = new List<string>();
        var placeholders = new List<string>();
        var args = new List<object>();

        foreach (var prop in rowEl.EnumerateObject())
        {
            if (!columnTypes.TryGetValue((table, prop.Name), out var dataType))
                continue;
            cols.Add($"`{prop.Name}`");

            if (prop.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            {
                placeholders.Add("NULL");
                continue;
            }

            placeholders.Add($"@p{args.Count}");
            args.Add(ToDbValue(prop.Value, dataType)!);
        }

        if (cols.Count == 0)
            throw new InvalidOperationException($"备份文件中表 {table} 存在空行");

        return ($"INSERT INTO `{table}` ({string.Join(",", cols)}) VALUES ({string.Join(",", placeholders)})",
            args.ToArray());
    }

    private static object? ToDbValue(JsonElement v, string dataType)
    {
        if (v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return DBNull.Value;

        return dataType switch
        {
            "tinyint" or "smallint" or "mediumint" or "int" or "bigint" => v.GetInt64(),
            "decimal" or "numeric" => v.GetDecimal(),
            "float" or "double" or "real" => v.GetDouble(),
            "date" or "datetime" or "timestamp" =>
                v.ValueKind == JsonValueKind.String
                    ? DateTime.Parse(v.GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.None)
                    : v.GetDateTime(),
            "blob" or "tinyblob" or "mediumblob" or "longblob" or "varbinary" or "binary" => v.GetBytesFromBase64(),
            _ => v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText()
        };
    }

    private async Task<Dictionary<(string Table, string Column), string>> LoadColumnTypesAsync()
    {
        var map = new Dictionary<(string, string), string>();
        var conn = _db.Database.GetDbConnection();
        var wasOpen = conn.State == System.Data.ConnectionState.Open;
        if (!wasOpen) await conn.OpenAsync();
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText =
                "SELECT TABLE_NAME, COLUMN_NAME, DATA_TYPE FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE()";
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                map[(reader.GetString(0), reader.GetString(1))] = reader.GetString(2).ToLowerInvariant();
        }
        finally
        {
            if (!wasOpen) await conn.CloseAsync();
        }
        return map;
    }

    private string KeyFilePath
    {
        get
        {
            var configured = _cfg["Backup:KeyFile"];
            var path = string.IsNullOrWhiteSpace(configured)
                ? Path.Combine(_env.ContentRootPath, "App_Data", KeyFileName)
                : configured.Trim();
            return Path.GetFullPath(path);
        }
    }

    internal byte[] ResolveKey()
    {
        var configured = _cfg["Backup:Key"];
        if (!string.IsNullOrWhiteSpace(configured)) return ParseKey(configured.Trim(), "Backup:Key");

        var path = KeyFilePath;
        if (File.Exists(path))
        {
            var stored = File.ReadAllText(path).Trim();
            if (stored.Length > 0) return ParseKey(stored, path);
        }

        var key = RandomNumberGenerator.GetBytes(32);
        System.IO.Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, Convert.ToBase64String(key), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        _logger.LogWarning("已生成独立备份密钥并写入 {Path}；请将该文件与备份文件分开保管，丢失后所有加密备份都无法恢复", path);
        return key;
    }

    internal static byte[] ParseKey(string base64, string source)
    {
        try
        {
            var key = Convert.FromBase64String(base64);
            if (key.Length == 32) return key;
        }
        catch (FormatException)
        {
        }
        throw new InvalidOperationException($"{source} 必须是 32 字节密钥的 Base64 编码（AES-256）");
    }

    private bool TryResolveLegacyKey(out byte[] key)
    {
        var jwt = _cfg["Jwt:Key"];
        if (string.IsNullOrWhiteSpace(jwt))
        {
            key = [];
            return false;
        }
        key = SHA256.HashData(Encoding.UTF8.GetBytes("erental-backup|" + jwt));
        return true;
    }

    private byte[] Encrypt(byte[] plain)
    {
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var tag = new byte[TagSize];
        var cipher = new byte[plain.Length];
        using var aes = new AesGcm(ResolveKey(), TagSize);
        aes.Encrypt(nonce, plain, cipher, tag, Magic);

        var output = new byte[Magic.Length + NonceSize + TagSize + cipher.Length];
        Magic.CopyTo(output, 0);
        nonce.CopyTo(output, Magic.Length);
        tag.CopyTo(output, Magic.Length + NonceSize);
        cipher.CopyTo(output, Magic.Length + NonceSize + TagSize);
        return output;
    }

    private byte[] Decrypt(byte[] data)
    {
        var header = Magic.Length + NonceSize + TagSize;
        if (data.Length <= header || !data.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            throw new InvalidOperationException("不是有效的加密备份文件（或为旧版明文 JSON，请手工处理）");

        var nonce = data.AsSpan(Magic.Length, NonceSize).ToArray();
        var tag = data.AsSpan(Magic.Length + NonceSize, TagSize).ToArray();
        var cipher = data.AsSpan(header).ToArray();

        try
        {
            return DecryptWith(ResolveKey(), nonce, tag, cipher);
        }
        catch (CryptographicException) when (TryResolveLegacyKey(out var legacy))
        {
            var plain = DecryptWith(legacy, nonce, tag, cipher);
            _logger.LogWarning("备份文件使用旧版派生密钥（Jwt:Key）解密成功；建议立即重新生成一份备份，以迁移到独立备份密钥");
            return plain;
        }
    }

    private static byte[] DecryptWith(byte[] key, byte[] nonce, byte[] tag, byte[] cipher)
    {
        var plain = new byte[cipher.Length];
        using var aes = new AesGcm(key, TagSize);
        aes.Decrypt(nonce, cipher, tag, plain, Magic);
        return plain;
    }


    private string ResolvePath(string fileName)
    {
        var safe = Path.GetFileName(fileName);
        if (!string.Equals(safe, fileName, StringComparison.Ordinal) || !safe.EndsWith(".erbk", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("备份文件名不合法");
        var path = Path.Combine(Directory, safe);
        if (!File.Exists(path)) throw new FileNotFoundException("备份文件不存在", safe);
        return path;
    }

    private void ApplyRetention()
    {
        try
        {
            if (!System.IO.Directory.Exists(Directory)) return;
            var all = new DirectoryInfo(Directory).GetFiles("*.erbk")
                .OrderByDescending(f => f.Name, StringComparer.Ordinal).ToList();

            var normal = all.Where(f => f.Name.StartsWith(FilePrefix, StringComparison.Ordinal)).ToList();
            foreach (var old in normal.Skip(KeepCount)) old.Delete();

            var safety = all.Where(f => f.Name.StartsWith(SafetyPrefix, StringComparison.Ordinal)).ToList();
            foreach (var old in safety.Skip(3)) old.Delete();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "清理过期备份失败");
        }
    }
}

public class BackupSchedulerService(IServiceScopeFactory scopeFactory, IConfiguration config, ILogger<BackupSchedulerService> logger) : BackgroundService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var now = AppClock.Now;
                var next = NextRun(now);
                var wait = next - now;
                logger.LogInformation("下次自动备份时间：{Next:yyyy-MM-dd HH:mm}", next);
                await Task.Delay(wait, stoppingToken);

                using var scope = scopeFactory.CreateScope();

                var locks = scope.ServiceProvider.GetRequiredService<DbLockService>();
                await using var handle = await locks.TryAcquireAsync("erental_backup", TimeSpan.Zero, stoppingToken);
                if (handle is null)
                {
                    logger.LogInformation("自动备份已由其他实例执行，本实例跳过本轮");
                    continue;
                }

                var backup = scope.ServiceProvider.GetRequiredService<BackupService>();
                var result = await backup.CreateAsync(ct: stoppingToken);
                logger.LogInformation("自动备份完成：{File}（{Size} KB，耗时 {Elapsed} ms）",
                    result.FileName, result.SizeBytes / 1024, result.ElapsedMs);

                if (!await handle.IsHeldAsync())
                {
                    logger.LogError(
                        "命名锁 erental_backup 在备份期间丢失（连接可能已失效）：本次备份可能与另一实例重叠，" +
                        "请核对备份目录 {Dir} 是否出现同一时刻的重复文件",
                        backup.Directory);
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                logger.LogError(ex, "自动备份失败，{Delay} 分钟后重试", RetryDelay.TotalMinutes);
                try { await Task.Delay(RetryDelay, stoppingToken); }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    private DateTime NextRun(DateTime now) =>
        DailySchedule.NextRun(now, config["Backup:DailyAt"], new TimeOnly(2, 30));
}

public class BackupVerifySchedulerService(IServiceScopeFactory scopeFactory, IConfiguration config, ILogger<BackupVerifySchedulerService> logger) : BackgroundService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan FreshWindow = TimeSpan.FromHours(24);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken); }
        catch (OperationCanceledException) { return; }

        try { await VerifyIfNeededAsyncSafelyAsync(stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var next = DailySchedule.NextRun(AppClock.Now, config["Backup:VerifyAt"], new TimeOnly(3, 30));
                logger.LogInformation("下次备份校验时间：{Next:yyyy-MM-dd HH:mm}", next);
                await Task.Delay(next - AppClock.Now, stoppingToken);

                await VerifyIfNeededAsyncSafelyAsync(stoppingToken);
            }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task VerifyIfNeededAsyncSafelyAsync(CancellationToken ct)
    {
        try
        {
            await VerifyIfNeededAsync(ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            logger.LogError(ex, "备份校验失败，{Delay} 分钟后重试", RetryDelay.TotalMinutes);
            try { await Task.Delay(RetryDelay, ct); }
            catch (OperationCanceledException) { throw; }
        }
    }

    private async Task VerifyIfNeededAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();

        var locks = scope.ServiceProvider.GetRequiredService<DbLockService>();
        await using var handle = await locks.TryAcquireAsync("erental_backup_verify", TimeSpan.Zero, ct);
        if (handle is null)
        {
            logger.LogInformation("备份校验已由其他实例执行，本实例跳过");
            return;
        }

        var backup = scope.ServiceProvider.GetRequiredService<BackupService>();
        var latest = backup.ListFiles().FirstOrDefault(f => f.FileName.StartsWith("backup_", StringComparison.Ordinal));
        if (latest is null)
        {
            logger.LogInformation("尚无备份文件，跳过校验");
            return;
        }

        var state = backup.ReadVerifyState();
        if (state is { Ok: true } && state.FileName == latest.FileName && AppClock.Now - state.VerifiedAt < FreshWindow)
            return;

        try
        {
            var result = await backup.VerifyAsync(latest.FileName, ct);
            backup.SaveVerifyState(new BackupVerifyState(result.FileName, AppClock.Now, true, result.TableCount, result.RowCount, null));
            logger.LogInformation("备份校验完成：{File}（{Rows} 行，耗时 {Elapsed} ms）", result.FileName, result.RowCount, result.ElapsedMs);
        }
        catch (Exception ex)
        {
            backup.SaveVerifyState(new BackupVerifyState(latest.FileName, AppClock.Now, false, 0, 0, ex.GetType().Name));
            logger.LogError(ex, "备份校验失败：{File}（{ExType}）", latest.FileName, ex.GetType().Name);
            throw;
        }
    }
}
