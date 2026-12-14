namespace ERental.DTOs;

public class AiImageRequest
{
    public string Template { get; init; } = string.Empty;

    public string Prompt { get; init; } = string.Empty;

    public string? NegativePrompt { get; init; }

    public int? Width { get; init; }

    public int? Height { get; init; }

    public int? Steps { get; init; }

    public double? Cfg { get; init; }

    public double? Denoise { get; init; }

    public long Seed { get; init; } = -1;

    public string? Model { get; init; }

    public Dictionary<string, object?>? Inputs { get; set; }

    public string? JobId { get; init; }
}

public class AiImageResult
{
    public string Url { get; init; } = string.Empty;

    public long Seed { get; init; }

    public int Width { get; init; }
    public int Height { get; init; }

    public long ElapsedMs { get; init; }
}

public class AiImageStatus
{
    public bool Online { get; init; }

    public List<string> Templates { get; init; } = [];

    public string? Message { get; set; }

    public List<string> Checkpoints { get; set; } = [];

    public List<string> DiffusionModels { get; set; } = [];
}

public class AiFieldDef
{
    public string Key { get; init; } = string.Empty;

    public string Label { get; init; } = string.Empty;

    public string Group { get; init; } = "other";

    public string Kind { get; set; } = "text";

    public List<string> Options { get; set; } = [];

    public object? Default { get; set; }

    public double? Min { get; set; }
    public double? Max { get; set; }
    public double? Step { get; set; }

    public bool Required { get; set; }

    public string NodeType { get; init; } = string.Empty;

    public string InputName { get; init; } = string.Empty;
}

public class AiTemplateSchema
{
    public string Template { get; init; } = string.Empty;

    public List<AiFieldDef> Fields { get; init; } = [];

    public string? Notice { get; set; }
}
