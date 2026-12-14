namespace ERental.DTOs;

public class SystemLogDto
{
    public int LogId { get; init; }

    public int? UserId { get; init; }

    public string OperatorName { get; init; } = string.Empty;

    public string OperatorAccount { get; init; } = string.Empty;

    public string OperatorType { get; init; } = string.Empty;

    public string? OperateModule { get; init; }
    public string? OperateContent { get; init; }
    public string? OperateResult { get; init; }
    public string? IpAddress { get; init; }
    public DateTime OperateTime { get; init; }
}
