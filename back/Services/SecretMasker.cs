namespace ERental.Services;

internal static class SecretMasker
{
    private const string Placeholder = "••••••••";

    public static string Scrub(string? text, params string?[] secrets)
    {
        var result = text ?? "";
        if (secrets is null) return result;
        foreach (var s in secrets)
        {
            var v = (s ?? "").Trim();
            if (v.Length < 8) continue;
            result = result.Replace(v, Placeholder, StringComparison.Ordinal);
        }
        return result;
    }

    public static string Truncate(string? text, int max = 300)
    {
        var t = text ?? "";
        return t.Length <= max ? t : t[..max] + $"…（共 {t.Length} 字符，已截断）";
    }
}
