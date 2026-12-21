using System.Text.Json;
using System.Text.RegularExpressions;

namespace BdsManager.Web;

/// <summary>
/// The texts of the web pages, in the language chosen in BDS Manager. They come from the same language files as BDS Manager's
/// own (Data\languages, next to this server's folder), under keys that start with "webui.". A text that is missing, or whose
/// {placeholders} differ from the English one, is shown in English; a key missing in English too is shown as itself.
/// </summary>
internal sealed partial class WebText(string languagesFolder)
{
    public const string Prefix = "webui.";
    private const string English = "english";

    private readonly object _lock = new();
    private (string Language, DateTime Written, IReadOnlyDictionary<string, string> Texts)? _loaded;

    /// <summary>The language files: Data\languages, beside the web server's own folder (Data\webui).</summary>
    public static string FolderBeside(string webFolder) => Path.GetFullPath(Path.Combine(webFolder, "..", "languages"));

    /// <summary>Every web text in this language, with English where it has none. Read again when a file changes.</summary>
    public IReadOnlyDictionary<string, string> All(string? language)
    {
        language = string.IsNullOrWhiteSpace(language) || language.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ? English : language;
        var written = Written(language).Ticks + Written(English).Ticks;
        lock (_lock)
        {
            if (_loaded is { } loaded && loaded.Language == language && loaded.Written.Ticks == written) return loaded.Texts;
            var english = Read(English);
            var own = language == English ? english : Read(language);
            var texts = new Dictionary<string, string>(english);
            foreach (var (key, text) in own)
                if (english.TryGetValue(key, out var source) && Placeholders(source).SetEquals(Placeholders(text))) texts[key] = text;
            _loaded = (language, new DateTime(written), texts);
            return texts;
        }
    }

    /// <summary>One text, with its {placeholders} filled in.</summary>
    public string Get(string? language, string key, params (string Name, string Value)[] values)
    {
        var text = All(language).TryGetValue(key, out var found) ? found : key;
        foreach (var (name, value) in values) text = text.Replace("{" + name + "}", value, StringComparison.Ordinal);
        return text;
    }

    private DateTime Written(string language)
    {
        var path = Path.Combine(languagesFolder, language + ".json");
        return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
    }

    private Dictionary<string, string> Read(string language)
    {
        try
        {
            using var file = File.OpenRead(Path.Combine(languagesFolder, language + ".json"));
            using var json = JsonDocument.Parse(file);
            return json.RootElement.TryGetProperty("texts", out var texts)
                ? texts.EnumerateObject().Where(p => p.Name.StartsWith(Prefix, StringComparison.Ordinal) && p.Value.ValueKind == JsonValueKind.String)
                    .ToDictionary(p => p.Name, p => p.Value.GetString()!)
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    private static HashSet<string> Placeholders(string text) => [.. PlaceholderPattern().Matches(text).Select(m => m.Value)];

    [GeneratedRegex(@"\{\w+\}")]
    private static partial Regex PlaceholderPattern();
}
