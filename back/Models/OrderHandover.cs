using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using ERental.Services;
using ERental.Data;

namespace ERental.Models;

[Table("order_handover")]
public class OrderHandover
{
    public const string PhasePickup = "取车";

    public const string PhaseReturn = "还车";

    [Key]
    [Column("handover_id")]
    public int HandoverId { get; init; }

    [Column("order_id")]
    public int OrderId { get; private set; }

    [Required, MaxLength(6)]
    [Column("phase")]
    public string Phase { get; private set; } = PhasePickup;

    [Column("battery_level")]
    public int? BatteryLevel { get; private set; }

    [MaxLength(500)]
    [Column("photo_paths")]
    public string? PhotoPaths { get; private set; }

    [MaxLength(200)]
    [Column("condition_note")]
    public string? ConditionNote { get; private set; }

    [Column("operator_id")]
    public int? OperatorId { get; private set; }

    [Column("create_time")]
    public DateTime CreateTime { get; init; } = AppClock.Now;

    public const int MaxPhotos = 3;

    public static OrderHandover Create(int orderId, string phase, int? batteryLevel,
        string? photoPaths, string? conditionNote, int? operatorId)
    {
        if (orderId <= 0) throw new BusinessException("验车快照必须关联到有效订单");
        if (phase is not (PhasePickup or PhaseReturn))
            throw new BusinessException("验车阶段只能是「取车」或「还车」");
        CheckBattery(batteryLevel);

        return new OrderHandover
        {
            OrderId = orderId,
            Phase = phase,
            BatteryLevel = batteryLevel,
            PhotoPaths = Normalize(photoPaths),
            ConditionNote = Trim200(conditionNote),
            OperatorId = operatorId,
        };
    }

    public void Overwrite(int? batteryLevel, string? photoPaths, string? conditionNote, int? operatorId)
    {
        CheckBattery(batteryLevel);
        BatteryLevel = batteryLevel ?? BatteryLevel;
        PhotoPaths = MergePhotos(PhotoPaths, Normalize(photoPaths));
        ConditionNote = Trim200(conditionNote) ?? ConditionNote;
        OperatorId = operatorId ?? OperatorId;
    }

    private static void CheckBattery(int? batteryLevel)
    {
        if (batteryLevel is < 0 or > 100) throw new BusinessException("电量只能是 0~100 之间的整数");
    }

    private static string? Normalize(string? paths)
    {
        if (string.IsNullOrWhiteSpace(paths)) return null;
        var list = paths.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Distinct()
                        .Take(MaxPhotos)
                        .ToList();
        return list.Count == 0 ? null : string.Join(',', list);
    }

    private static string? MergePhotos(string? existing, string? incoming)
    {
        var all = new List<string>();
        foreach (var p in new[] { existing, incoming })
        {
            if (string.IsNullOrWhiteSpace(p)) continue;
            foreach (var one in p.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (!all.Contains(one)) all.Add(one);
        }
        return all.Count == 0 ? null : string.Join(',', all.Take(MaxPhotos));
    }

    private static string? Trim200(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var t = s.Trim();
        return t.Length <= 200 ? t : t[..200];
    }
}
