namespace ERental.Options;

public class LanOptions
{
    public bool Enabled { get; set; }

    public string Host { get; set; } = string.Empty;

    public int CustomerPort { get; set; } = 5173;

    public string FrontScheme { get; set; } = "https";
}
