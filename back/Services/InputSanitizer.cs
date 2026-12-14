using System.Reflection;
using System.Text.RegularExpressions;

namespace ERental.Services;

internal static partial class InputSanitizer
{
    [GeneratedRegex(@"<\s*/?\s*[a-zA-Z!][^>]*>")]
    private static partial Regex HtmlTagPattern();

    [GeneratedRegex(@"(?i)\bdata\s*:\s*(?:text/html|application/xhtml\+xml)")]
    private static partial Regex DangerousDataPattern();

    [GeneratedRegex(@"(?i)\b(?:javascript|vbscript)\s*:")]
    private static partial Regex ScriptProtocolPattern();

    private static readonly string[] SkipHints = ["password", "pwd", "secret", "token", "signature", "apikey", "api_key", "privatekey", "private_key"];

    private const int MaxDepth = 2;

    public static string? Clean(string? value)
    {
        if (string.IsNullOrEmpty(value)) return value;
        if (!value.Contains('<') && !value.Contains(':')) return value;

        var s = HtmlTagPattern().Replace(value, string.Empty);
        s = DangerousDataPattern().Replace(s, string.Empty);
        s = ScriptProtocolPattern().Replace(s, string.Empty);
        return s;
    }

    public static int SanitizeObject(object? value, int depth = 0)
    {
        if (!ShouldInspect(value, depth)) return 0;

        return value is System.Collections.IEnumerable seq
            ? SanitizeSequence(value, seq, depth)
            : SanitizeProperties(value!);
    }

    private static bool ShouldInspect(object? value, int depth)
    {
        if (value is null || depth > MaxDepth) return false;
        return value is not string and not IFormFile and not Stream;
    }

    private static int SanitizeSequence(object value, System.Collections.IEnumerable seq, int depth)
    {
        if (value is IDictionary<string, string> topDict) return SanitizeStringDictionary(topDict);

        if (value is IList<string> strings) return SanitizeStringList(strings);

        var sum = 0;
        foreach (var item in seq) sum += SanitizeObject(item, depth + 1);
        return sum;
    }

    private static int SanitizeStringDictionary(IDictionary<string, string> dict)
    {
        var replaced = 0;
        foreach (var key in dict.Keys.ToList())
        {
            var raw = dict[key];
            var cleaned = Clean(raw);
            if (ReferenceEquals(cleaned, raw)) continue;
            dict[key] = cleaned!;
            replaced++;
        }
        return replaced;
    }

    private static int SanitizeStringList(IList<string> strings)
    {
        var replaced = 0;
        for (var i = 0; i < strings.Count; i++)
        {
            var raw = strings[i];
            var cleaned = Clean(raw);
            if (ReferenceEquals(cleaned, raw)) continue;
            strings[i] = cleaned!;
            replaced++;
        }
        return replaced;
    }

    private static int SanitizeProperties(object value)
    {
        var type = value.GetType();
        if (IsFrameworkType(type)) return 0;

        var changed = 0;
        foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            changed += SanitizeProperty(value, p);
        return changed;
    }

    private static bool IsFrameworkType(Type type)
        => type.IsPrimitive
           || type.IsEnum
           || type.Namespace?.StartsWith("System", StringComparison.Ordinal) == true;

    private static int SanitizeProperty(object owner, PropertyInfo p)
    {
        if (!p.CanRead || p.GetIndexParameters().Length > 0) return 0;
        if (IsSkippedProperty(p)) return 0;

        return p.PropertyType == typeof(string)
            ? SanitizeStringProperty(owner, p)
            : CleanCollectionProperty(owner, p);
    }

    private static bool IsSkippedProperty(PropertyInfo p)
        => SkipHints.Any(h => p.Name.Contains(h, StringComparison.OrdinalIgnoreCase));

    private static int SanitizeStringProperty(object owner, PropertyInfo p)
    {
        if (!p.CanWrite || p.GetValue(owner) is not string current) return 0;
        var cleaned = Clean(current);
        if (ReferenceEquals(cleaned, current)) return 0;
        p.SetValue(owner, cleaned);
        return 1;
    }

    private static int CleanCollectionProperty(object owner, PropertyInfo p)
    {
        if (!p.CanWrite) return 0;
        var current = p.GetValue(owner);

        return current switch
        {
            IList<string> list => CleanStringListProperty(owner, p, list),
            IDictionary<string, string> dict => CleanStringDictionaryProperty(owner, p, dict),
            _ => 0
        };
    }

    private static int CleanStringListProperty(object owner, PropertyInfo p, IList<string> list)
    {
        var changed = 0;
        var rebuilt = new List<string>(list.Count);
        foreach (var s in list)
        {
            var cleaned = Clean(s);
            if (!ReferenceEquals(cleaned, s)) changed++;
            rebuilt.Add(cleaned!);
        }
        if (changed == 0) return 0;
        object replacement = p.PropertyType == typeof(string[]) ? rebuilt.ToArray() : rebuilt;
        if (!p.PropertyType.IsInstanceOfType(replacement)) return 0;
        p.SetValue(owner, replacement);
        return changed;
    }

    private static int CleanStringDictionaryProperty(object owner, PropertyInfo p, IDictionary<string, string> dict)
    {
        var comparer = dict is Dictionary<string, string> concrete ? concrete.Comparer : StringComparer.Ordinal;
        var rebuilt = new Dictionary<string, string>(dict.Count, comparer);
        var changed = 0;
        foreach (var kv in dict)
        {
            var cleaned = Clean(kv.Value);
            if (!ReferenceEquals(cleaned, kv.Value)) changed++;
            rebuilt[kv.Key] = cleaned!;
        }
        if (changed == 0 || !p.PropertyType.IsInstanceOfType(rebuilt)) return 0;
        p.SetValue(owner, rebuilt);
        return changed;
    }
}
