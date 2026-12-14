namespace ERental.DTOs;

public class DictItemDto
{
    public int Id { get; init; }
    public string Key { get; init; } = string.Empty;
    public string Value { get; init; } = string.Empty;
    public string? Desc { get; init; }
}

public class DictGroupDto
{
    public string Group { get; init; } = string.Empty;
    public string GroupName { get; init; } = string.Empty;
    public List<DictItemDto> Items { get; init; } = [];
}

public class DictRequest
{
    public string Group { get; init; } = string.Empty;
    public string Value { get; init; } = string.Empty;
    public string? Desc { get; init; }
}

public class ComfyUiUrlRequest
{
    public string Url { get; init; } = string.Empty;
}
