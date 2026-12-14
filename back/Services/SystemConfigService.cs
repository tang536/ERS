using System.Globalization;
using ERental.Data;
using ERental.DTOs;
using ERental.Models;
using Microsoft.EntityFrameworkCore;

namespace ERental.Services;

public class SystemConfigService(AppDbContext db)
{
    private readonly AppDbContext _db = db;

    private static readonly Dictionary<string, (decimal Min, decimal Max, bool Integer)> NumericKeys = new()
    {
        ["daily_rent"] = (0m, 100000m, false),
        ["deposit"] = (0m, 1000000m, false),
        ["overdue_multiplier"] = (0.1m, 10m, false),
        ["max_login_fail"] = (1m, 100m, true),
        ["lock_minutes"] = (1m, 10000m, true),
        ["maintain_cycle_days"] = (0m, 3650m, true),
        ["damage_maintenance_threshold"] = (0m, 100000m, false),
        ["pending_pay_timeout_minutes"] = (1m, 1440m, true),
        ["credit_deposit_multiplier"] = (1m, 10m, false),
        ["credit_overdue_threshold"] = (0m, 100m, true),
        ["credit_max_lease_days"] = (0m, 365m, true),
        ["upload_archive_days"] = (0m, 3650m, true),
        ["member_default_price"] = (0m, 100000m, false)
    };

    private static readonly (string Code, string Name)[] DictGroups =
    [
        ("brand","车辆品牌"),
        ("model","车型"),
        ("color","颜色"),
        ("fault_type","故障类型"),
        ("fee_type","费用类型"),
        ("member_level","会员等级")
    ];

    private const string DictPrefix = "dict.";

    private const string PayPrefix = "pay.";

    private const string AiPrefix = "ai.";

    private const string SchemaPrefix = "schema.";

    private const string MemberPayPrefix = "memberpay.";

    private const int MaxValueLength = 200;

    public async Task<List<SystemConfigDto>> GetAll()
    {
        var rows = await _db.SystemConfigs.AsNoTracking()
            .Where(c => !c.ConfigKey.StartsWith(DictPrefix) && !c.ConfigKey.StartsWith(PayPrefix) && !c.ConfigKey.StartsWith(MemberPayPrefix) && !c.ConfigKey.StartsWith(AiPrefix) && !c.ConfigKey.StartsWith(SchemaPrefix) && !c.ConfigKey.StartsWith(SessionRegistry.Prefix))
            .OrderBy(c => c.ConfigId)
            .ToListAsync();
        return rows.Select(SystemConfigDto.From).ToList();
    }

    public async Task<Dictionary<string, string>> GetPublic()
    {
        var keys = new[] { "site.name", "login.modes", "theme.options", "daily_rent", "deposit", "overdue_multiplier" };
        var rows = await _db.SystemConfigs.AsNoTracking().Where(c => keys.Contains(c.ConfigKey)).ToListAsync();
        var map = rows.ToDictionary(c => c.ConfigKey, c => c.ConfigValue ?? string.Empty);
        return new Dictionary<string, string>
        {
            ["site.name"] = map.GetValueOrDefault("site.name", "途电驿站租赁系统"),
            ["login.modes"] = map.GetValueOrDefault("login.modes", "staff,customer"),
            ["theme.options"] = map.GetValueOrDefault("theme.options", "light,dark,pink"),
            ["daily_rent"] = map.GetValueOrDefault("daily_rent", "30"),
            ["deposit"] = map.GetValueOrDefault("deposit", "500"),
            ["overdue_multiplier"] = map.GetValueOrDefault("overdue_multiplier", "1.5"),
        };
    }

    public async Task Update(string key, string value)
    {
        if (key.StartsWith(AiPrefix))
            throw new BusinessException("ComfyUI 地址请在系统配置页的「ComfyUI 设置」卡片中维护");

        if (key.StartsWith(SchemaPrefix))
            throw new BusinessException("数据库对象安装状态由系统自动维护，不能手工修改");

        var c = await GetOrCreateAsync(key);
        var text = NormalizeValue(value);
        text = NormalizeNumericValue(key, c, text);

        c.SetValue(text);
        await _db.SaveChangesAsync();
    }

    private async Task<SystemConfig> GetOrCreateAsync(string key)
    {
        var c = await _db.SystemConfigs.FirstOrDefaultAsync(x => x.ConfigKey == key);
        if (c is not null) return c;

        if (key.StartsWith(DictPrefix) || key.StartsWith(PayPrefix)
            || key.StartsWith(MemberPayPrefix) || key.StartsWith(SchemaPrefix) || key.StartsWith(SessionRegistry.Prefix))
            throw new BusinessException("数据字典、支付配置、系统安装状态及在线会话请在各自流程中维护");

        c = SystemConfig.Create(key, null, "管理员新增");
        _db.SystemConfigs.Add(c);
        return c;
    }

    private static string NormalizeValue(string value)
    {
        var text = value.Trim();
        if (text.Length == 0) throw new BusinessException("配置值不能为空");
        if (text.Length > MaxValueLength) throw new BusinessException($"配置值不能超过 {MaxValueLength} 个字符");
        return text;
    }

    private static string NormalizeNumericValue(string key, SystemConfig config, string text)
    {
        if (!NumericKeys.TryGetValue(key, out var rule)) return text;

        var name = config.ConfigDesc ?? key;
        return rule.Integer ? NormalizeInteger(name, rule, text) : NormalizeDecimal(name, rule, text);
    }

    private static string NormalizeInteger(string name, (decimal Min, decimal Max, bool Integer) rule, string text)
    {
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var iv))
            throw new BusinessException($"「{name}」必须填写整数");
        if (iv < rule.Min || iv > rule.Max)
            throw new BusinessException($"「{name}」需在 {rule.Min:0} ~ {rule.Max:0} 之间");
        return iv.ToString(CultureInfo.InvariantCulture);
    }

    private static string NormalizeDecimal(string name, (decimal Min, decimal Max, bool Integer) rule, string text)
    {
        if (!decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var dv))
            throw new BusinessException($"「{name}」必须填写数字");
        if (dv < rule.Min || dv > rule.Max)
            throw new BusinessException($"「{name}」需在 {rule.Min:0.##} ~ {rule.Max:0.##} 之间");
        return decimal.Round(dv, 2).ToString("0.##", CultureInfo.InvariantCulture);
    }

    public async Task Delete(string key)
    {
        if (key.StartsWith(DictPrefix) || key.StartsWith(PayPrefix)
            || key.StartsWith(MemberPayPrefix) || key.StartsWith(AiPrefix)
            || key.StartsWith(SchemaPrefix) || key.StartsWith(SessionRegistry.Prefix))
            throw new BusinessException("数据字典、支付配置、AI 生图配置、系统安装状态及在线会话请在各自流程中维护");
        if (NumericKeys.ContainsKey(key))
            throw new BusinessException("核心业务参数不能删除，只能修改数值");
        var c = await _db.SystemConfigs.FirstOrDefaultAsync(x => x.ConfigKey == key)
            ?? throw new BusinessException("配置项不存在");
        _db.SystemConfigs.Remove(c);
        await _db.SaveChangesAsync();
    }

    public async Task<List<DictGroupDto>> GetDict()
    {
        var rows = await _db.SystemConfigs
            .Where(c => c.ConfigKey.StartsWith(DictPrefix))
            .OrderBy(c => c.ConfigKey)
            .ToListAsync();

        return [.. DictGroups.Select(g =>
        {
            var prefix=DictPrefix+g.Code+".";
            return new DictGroupDto
            {
                Group=g.Code,
                GroupName=g.Name,
                Items=[.. rows.Where(r=>r.ConfigKey.StartsWith(prefix))
                    .Select(r=>new DictItemDto
                    {
                        Id=r.ConfigId,
                        Key=r.ConfigKey,
                        Value=r.ConfigValue??"",
                        Desc=r.ConfigDesc
                    })]
            };
        })];
    }

    public async Task<DictItemDto> AddDict(DictRequest req)
    {
        var groupName = DictGroups.FirstOrDefault(g => g.Code == req.Group).Name
            ?? throw new BusinessException("字典分组不存在");

        var value = CheckValue(req.Value);
        var prefix = DictPrefix + req.Group + ".";

        var existing = await _db.SystemConfigs.Where(c => c.ConfigKey.StartsWith(prefix)).ToListAsync();
        if (existing.Any(c => (c.ConfigValue ?? "").Trim() == value))
            throw new BusinessException($"「{groupName}」下已存在「{value}」，请勿重复添加");

        var seq = 1;
        while (existing.Any(c => c.ConfigKey == prefix + seq.ToString("D3"))) seq++;

        var entity = SystemConfig.Create(prefix + seq.ToString("D3"), value, req.Desc);
        _db.SystemConfigs.Add(entity);
        await _db.SaveChangesAsync();

        return new DictItemDto { Id = entity.ConfigId, Key = entity.ConfigKey, Value = value, Desc = entity.ConfigDesc };
    }

    public async Task UpdateDict(int id, DictRequest req)
    {
        var entity = await _db.SystemConfigs.FindAsync(id)
            ?? throw new BusinessException("字典项不存在");
        if (!entity.ConfigKey.StartsWith(DictPrefix))
            throw new BusinessException("该记录不是数据字典项，不能在此修改");

        var value = CheckValue(req.Value);
        var group = entity.ConfigKey.Split('.')[1];

        var siblings = await _db.SystemConfigs
            .Where(c => c.ConfigKey.StartsWith(DictPrefix + group + ".") && c.ConfigId != id)
            .ToListAsync();
        if (siblings.Any(c => (c.ConfigValue ?? "").Trim() == value))
            throw new BusinessException($"该分组下已存在「{value}」，请勿重复");

        entity.SetValue(value);
        entity.SetDescription(req.Desc);
        await _db.SaveChangesAsync();
    }

    public async Task DeleteDict(int id)
    {
        var entity = await _db.SystemConfigs.FindAsync(id)
            ?? throw new BusinessException("字典项不存在");
        if (!entity.ConfigKey.StartsWith(DictPrefix))
            throw new BusinessException("该记录不是数据字典项，不能在此删除");

        _db.SystemConfigs.Remove(entity);
        await _db.SaveChangesAsync();
    }

    private static string CheckValue(string? raw)
    {
        var value = (raw ?? "").Trim();
        if (value.Length == 0) throw new BusinessException("字典项名称不能为空");
        return value.Length > 50 ? throw new BusinessException("字典项名称不能超过 50 个字符") : value;
    }

    public async Task<List<(string Group, string GroupName, int Added)>> SyncDictFromDbAsync(int operatorId)
    {
        var brandValues = await _db.Vehicles
            .Where(v => v.Brand != null && v.Brand != "")
            .Select(v => v.Brand!.Trim()).Distinct().ToListAsync();
        var faultValues = await _db.MaintenanceOrders
            .Where(m => m.FaultType != null && m.FaultType != "")
            .Select(m => m.FaultType!.Trim()).Distinct().ToListAsync();
        var levelValues = await _db.MemberRights.Select(m => m.MemberLevel.Trim()).ToListAsync();

        var sources = new List<(string Code, List<string> Values)>
        {
            ("brand",brandValues),
            ("fault_type",faultValues),
            ("member_level",levelValues)
        };

        var existingAll = await _db.SystemConfigs.Where(c => c.ConfigKey.StartsWith(DictPrefix)).ToListAsync();

        var result = new List<(string Group, string GroupName, int Added)>();
        var addedTotal = 0;
        foreach (var (code, values) in sources)
        {
            var meta = DictGroups.FirstOrDefault(g => g.Code == code);
            if (meta.Code == null) continue;

            var prefix = DictPrefix + code + ".";
            var existing = existingAll.Where(c => c.ConfigKey.StartsWith(prefix)).ToList();
            var have = existing.Select(c => (c.ConfigValue ?? "").Trim()).ToHashSet();

            var seq = existing
                .Select(c => int.TryParse(c.ConfigKey[prefix.Length..], out var n) ? n : 0)
                .DefaultIfEmpty(0).Max();

            var added = 0;
            foreach (var v in values)
            {
                if (v.Length == 0 || v.Length > MaxValueLength || have.Contains(v)) continue;
                seq++;
                _db.SystemConfigs.Add(SystemConfig.Create(prefix + seq.ToString("D3"), v, "由数据库同步生成"));
                have.Add(v);
                added++;
            }
            addedTotal += added;
            result.Add((code, meta.Name, added));
        }

        if (addedTotal > 0)
        {
            var detail = string.Join("、", result.Where(r => r.Added > 0).Select(r => $"{r.GroupName}+{r.Added}"));
            _db.SystemLogs.Add(SystemLog.Create(
                operatorId, null,
                $"数据字典自更新：从数据库同步 {addedTotal} 项（{detail}）",
                "数据字典", "成功"));
            await _db.SaveChangesAsync();
        }
        return result;
    }

    public async Task<(int TablesCleared, long RowsCleared)> ResetDatabaseAsync(int operatorId, string? ip)
    {
        long rows = 0;
        rows += await _db.SettleRecords.ExecuteDeleteAsync();
        rows += await _db.PaymentRecords.ExecuteDeleteAsync();
        rows += await _db.RenewalRecords.ExecuteDeleteAsync();
        rows += await _db.RentalOrders.ExecuteDeleteAsync();
        rows += await _db.MaintenanceOrders.ExecuteDeleteAsync();
        rows += await _db.ScrapRecords.ExecuteDeleteAsync();
        rows += await _db.CarCheckLists.ExecuteDeleteAsync();
        rows += await _db.CheckReports.ExecuteDeleteAsync();
        rows += await _db.Messages.ExecuteDeleteAsync();
        rows += await _db.SystemLogs.ExecuteDeleteAsync();
        rows += await _db.Customers.ExecuteDeleteAsync();
        rows += await _db.Vehicles.ExecuteDeleteAsync();

        rows += await _db.MemberRights.ExecuteDeleteAsync();
        rows += await _db.SystemConfigs
            .Where(c => c.ConfigKey.StartsWith(DictPrefix))
            .ExecuteDeleteAsync();
        var adminRoleIds = await _db.Roles
            .Where(r => r.RoleName == "管理员")
            .Select(r => r.RoleId)
            .ToListAsync();
        rows += await _db.SystemUsers
            .Where(u => !adminRoleIds.Contains(u.RoleId))
            .ExecuteDeleteAsync();

        _db.SystemLogs.Add(SystemLog.Create(
            operatorId, null,
            $"执行数据库初始化：清空业务流水、会员类型、数据字典与非管理员账号（共 {rows} 行），管理员账号、系统配置与支付配置保留",
            "系统管理", "成功", ip));
        await _db.SaveChangesAsync();
        return (15, rows);
    }
}
