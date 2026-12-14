namespace ERental.Services;

public sealed class SecretProvider(IConfiguration config)
{
    private readonly IConfiguration _config = config;

    public string Resolve(string key, string? dbValue, out string source)
    {
        var envValue = Environment.GetEnvironmentVariable(ToEnvName(key))
                       ?? Environment.GetEnvironmentVariable(ToLegacyEnvName(key));
        if (!string.IsNullOrWhiteSpace(envValue))
        {
            source = "env";
            return envValue.Trim();
        }

        var confValue = _config[key.Replace('.', ':')] ?? _config[key];
        if (!string.IsNullOrWhiteSpace(confValue))
        {
            source = "secrets";
            return confValue.Trim();
        }

        var v = (dbValue ?? "").Trim();
        source = v.Length > 0 ? "db" : "none";
        return v;
    }

    private static string ToEnvName(string key) => key.Replace(".", "__").Replace(":", "__").ToUpperInvariant();

    private static string ToLegacyEnvName(string key) => key.Replace('.', '_').Replace(':', '_').Replace("_", "__").ToUpperInvariant();
}
