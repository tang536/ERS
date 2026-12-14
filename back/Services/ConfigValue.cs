using System.Globalization;
using ERental.Models;

namespace ERental.Services;

internal static class ConfigValue
{
    public static decimal Decimal(IEnumerable<SystemConfig> configs, string key, decimal fallback)
    {
        var raw = configs.FirstOrDefault(c => c.ConfigKey == key)?.ConfigValue;
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        return decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : throw new BusinessException($"系统配置「{key}」当前值为“{raw}”，不是有效数字，请先在「系统配置」页面修正后再操作");
    }

    public static int Int(IEnumerable<SystemConfig> configs, string key, int fallback)
    {
        var raw = configs.FirstOrDefault(c => c.ConfigKey == key)?.ConfigValue;
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : throw new BusinessException($"系统配置「{key}」当前值为“{raw}”，不是有效整数，请先在「系统配置」页面修正后再操作");
    }
}
