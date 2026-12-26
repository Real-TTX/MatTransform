using System.Collections.Frozen;
using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace MatTransform.Core;

/// <summary>
/// All texts, German and English side by side: the embedded files <c>Texts/*.json</c>, each entry <c>"Key": { "de": "…", "en": "…" }</c>. A program adds its own files
/// with <see cref="Add"/>.
/// </summary>
public static class TextCatalog
{
    private static readonly HashSet<Assembly> Added = [];
    private static readonly Lock Gate = new();
    private static readonly JsonSerializerOptions Strict = new() { AllowDuplicateProperties = false };
    private static FrozenDictionary<string, FrozenDictionary<string, string>> _texts = FrozenDictionary<string, FrozenDictionary<string, string>>.Empty;

    public static IEnumerable<string> Keys => _texts.Keys;

    public static void Add(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        lock (Gate)
        {
            if (Added.Contains(assembly))
            {
                return;
            }

            var all = new Dictionary<string, FrozenDictionary<string, string>>(_texts, StringComparer.Ordinal);
            foreach (var name in assembly.GetManifestResourceNames().Where(name => name.Contains(".Texts.", StringComparison.Ordinal) && name.EndsWith(".json", StringComparison.Ordinal)))
            {
                using var stream = assembly.GetManifestResourceStream(name)!;
                foreach (var (key, value) in JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(stream, Strict) ?? [])
                {
                    if (!all.TryAdd(key, value.ToFrozenDictionary(StringComparer.Ordinal)))
                    {
                        throw new InvalidOperationException($"The text {key} exists twice.");
                    }
                }
            }

            _texts = all.ToFrozenDictionary(StringComparer.Ordinal);
            Added.Add(assembly);
        }
    }

    public static bool Has(string key) => _texts.ContainsKey(key);

    /// <summary>The text in the language, with the values in <c>{0}</c>, <c>{1}</c> … A missing text shows its key, so that it is noticed.</summary>
    public static string Get(string language, string key, params object?[] values)
    {
        if (!_texts.TryGetValue(key, out var text))
        {
            return "[" + key + "]";
        }

        var pattern = text.TryGetValue(language, out var own) ? own : text[Languages.German];
        return values.Length == 0 ? pattern : string.Format(CultureInfo.GetCultureInfo(language), pattern, values);
    }
}
