using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using ERental.Services;
using ERental.Data;
namespace ERental.Models;

[Table("system_config")]
public class SystemConfig
{
    [Key]
    [Column("config_id")]
    public int ConfigId { get; init; }

    [Required, MaxLength(50)]
    [Column("config_key")]
    public string ConfigKey { get; private set; } = string.Empty;

    [MaxLength(65535)]
    [Column("config_value", TypeName = "text")]
    public string? ConfigValue { get; private set; }

    [MaxLength(100)]
    [Column("config_desc")]
    public string? ConfigDesc { get; private set; }

    [Column("update_time")]
    public DateTime UpdateTime { get; private set; } = AppClock.Now;

    public static SystemConfig Create(string configKey, string? configValue, string? configDesc)
    {
        if (string.IsNullOrWhiteSpace(configKey)) throw new BusinessException("配置键不能为空");

        return new SystemConfig
        {
            ConfigKey = configKey.Trim(),
            ConfigValue = configValue,
            ConfigDesc = string.IsNullOrWhiteSpace(configDesc) ? null : configDesc.Trim(),
            UpdateTime = AppClock.Now,
        };
    }

    public void SetValue(string? value)
    {
        ConfigValue = value;
        UpdateTime = AppClock.Now;
    }

    public void SetDescription(string? desc) =>
        ConfigDesc = string.IsNullOrWhiteSpace(desc) ? null : desc.Trim();
}
