using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BdsManager;

/// <summary>
/// The app's languages. The code is written in English, with every text shown to the user inside <c>T(…)</c>, which
/// returns the same text in the chosen language. Each language is a file in Data\languages (english.json, german.json …):
/// <code>{ "language": "Deutsch", "texts": { "server.start-server": "Server starten", "worlds.backups": "{count} Sicherungen" } }</code>
/// The official files are part of the exe and are copied there; any other .json file in the folder is offered as a
/// language too. A text that is missing, or whose {placeholders} don't match the English ones, is shown in English.
/// </summary>
public static partial class Lang
{
    public const string English = "english";
    private const string ResourcePrefix = "BdsManager.languages.";
    private const string OfficialFolder = "official";

    /// <summary>A language file: its file name without .json, the language's own name for itself, and its code ("de").</summary>
    public sealed record Choice(string File, string Name, string? Culture = null);

    /// <summary>One English text as the code has it ("{0} of {1}"), with its key and its placeholders' names.</summary>
    private sealed record Source(string Key, string Text, string[] Names);

    private static readonly Dictionary<string, Source> BySource = ReadSources();

    private static Table _table = new(English, "English", []);

    /// <summary>The language in use: its file name without .json.</summary>
    public static string Current => _table.File;

    /// <summary>The name the language in use has for itself, such as "Deutsch".</summary>
    public static string CurrentName => _table.Name;

    /// <summary>The culture code of the language in use, such as "de"; null if its file names none.</summary>
    public static string? CurrentCulture => _table.Culture;

    public static string Folder => Path.Combine(AppSettings.AppDataDirectory, "languages");

    // ───────────────────────────── Looking texts up ─────────────────────────────

    /// <summary>The text in the chosen language. Spaces and line breaks around it are kept as they are.</summary>
    [return: NotNullIfNotNull(nameof(text))]
    public static string? T(string? text) => text == null ? null : _table.Plain(text);

    /// <summary>An interpolated text in the chosen language: T($"{done} of {total}").</summary>
    public static string T(ref TextHandler text) => _table.Filled(text.Format, text.Values);

    /// <summary>A value from server.properties or permissions.json as shown to the user: "survival" → "Survival".</summary>
    public static string Value(string value) => value.ToLowerInvariant() switch
    {
        "survival" => T("Survival"),
        "creative" => T("Creative"),
        "adventure" => T("Adventure"),
        "peaceful" => T("Peaceful"),
        "easy" => T("Easy"),
        "normal" => T("Normal"),
        "hard" => T("Hard"),
        PlayerLists.Visitor => T("Visitor"),
        PlayerLists.Member => T("Member"),
        PlayerLists.Operator => T("Operator"),
        _ => value.Length > 0 && char.IsLower(value[0]) ? char.ToUpperInvariant(value[0]) + value[1..] : value,
    };

    /// <summary>A date and time in full, with the day and month named in the chosen language.</summary>
    public static string LongDate(DateTime date)
    {
        var culture = CultureInfo.CurrentCulture;
        if (_table.Culture is { } name && !culture.TwoLetterISOLanguageName.Equals(name.Split('-')[0], StringComparison.OrdinalIgnoreCase))
        {
            try { culture = CultureInfo.GetCultureInfo(name); }
            catch (CultureNotFoundException) { }
        }
        return date.ToString("F", culture);
    }

    /// <summary>What T($"…") is built from: the text with {0}, {1} … in it, and the values, formatted.</summary>
    [InterpolatedStringHandler]
    public ref struct TextHandler
    {
        private readonly StringBuilder _format;
        private readonly List<string> _values;

        public TextHandler(int literalLength, int formattedCount)
        {
            _format = new StringBuilder(literalLength + 4 * formattedCount);
            _values = new List<string>(formattedCount);
        }

        internal readonly string Format => _format.ToString();
        internal readonly List<string> Values => _values;

        public readonly void AppendLiteral(string text) => _format.Append(text);

        public readonly void AppendFormatted(string? value) => Add(value ?? "");

        public readonly void AppendFormatted<TValue>(TValue value, string? format = null) =>
            Add(value is IFormattable f ? f.ToString(format, CultureInfo.CurrentCulture) : value?.ToString() ?? "");

        private readonly void Add(string value)
        {
            _format.Append('{').Append(_values.Count.ToString(CultureInfo.InvariantCulture)).Append('}');
            _values.Add(value);
        }
    }

    // ───────────────────────────── The table of one language ─────────────────────────────

    [GeneratedRegex(@"\{(\d+)\}")]
    private static partial Regex Slot();

    [GeneratedRegex(@"\{([A-Za-z][A-Za-z0-9]*)\}")]
    private static partial Regex NamedSlot();

    private static string Fill(string format, IReadOnlyList<string> values) =>
        Slot().Replace(format, m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) is var i && i < values.Count ? values[i] : m.Value);

    /// <summary>Splits off the spaces and line breaks around a text, so the files don't have to repeat them.</summary>
    private static (string Before, string Middle, string After) Split(string text)
    {
        var middle = text.AsSpan().Trim();
        if (middle.Length == text.Length) return ("", text, "");
        var start = text.AsSpan().IndexOf(middle);
        return middle.Length == 0 ? (text, "", "") : (text[..start], middle.ToString(), text[(start + middle.Length)..]);
    }

    private sealed class SameString : IEqualityComparer<string>
    {
        public static readonly SameString Instance = new();
        public bool Equals(string? a, string? b) => ReferenceEquals(a, b);
        public int GetHashCode(string text) => RuntimeHelpers.GetHashCode(text);
    }

    private sealed class Table(string file, string name, Dictionary<string, string> texts, string? culture = null)
    {
        // Texts handed out with values filled in, so they can be put into another language when it is switched.
        private readonly Dictionary<string, (string Format, List<string> Values)> _filled = [];
        private readonly Dictionary<string, string> _sourceOf = new(SameString.Instance); // a text handed out, by reference → its English
        private readonly Lock _gate = new();

        public string File => file;
        public string Name => name;
        public string? Culture => culture;

        public string Look(string middle) => texts.TryGetValue(middle, out var text) ? text : middle;

        public string Plain(string text)
        {
            var (before, middle, after) = Split(text);
            if (middle.Length == 0) return text;
            var shown = before.Length + after.Length == 0 ? Look(middle) : before + Look(middle) + after;
            if (before.Length + after.Length == 0 && BySource.ContainsKey(middle))
                lock (_gate) _sourceOf.TryAdd(shown, text);
            return shown;
        }

        public string Filled(string format, List<string> values)
        {
            var (before, middle, after) = Split(format);
            var shown = before + Fill(Look(middle), values) + after;
            lock (_gate)
            {
                if (_filled.Count > 5000) _filled.Clear();
                _filled[shown] = (format, values);
            }
            return shown;
        }

        /// <summary>The English text a shown text came from, if that very string was handed out by this table.</summary>
        public string? SourceOf(string shown)
        {
            lock (_gate) return _sourceOf.GetValueOrDefault(shown);
        }

        public (string Format, List<string> Values)? FilledFrom(string shown)
        {
            lock (_gate) return _filled.TryGetValue(shown, out var f) ? f : null;
        }

        private Dictionary<string, string>? _reverse;

        /// <summary>The English for a text of this language, when it isn't known where it came from.</summary>
        public string? Reverse(string shown)
        {
            if (_reverse == null)
            {
                _reverse = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var english in BySource.Keys) _reverse.TryAdd(Look(english), english);
            }
            return _reverse.GetValueOrDefault(shown);
        }
    }

    // ───────────────────────────── Language files ─────────────────────────────

    private static readonly JsonSerializerOptions Readable = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // ü and quotes as typed
    };

    private static readonly JsonDocumentOptions Lenient = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>The official language files inside the exe, by file name without .json.</summary>
    private static IEnumerable<string> Official =>
        Assembly.GetExecutingAssembly().GetManifestResourceNames()
            .Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal))
            .Select(n => n[ResourcePrefix.Length..^".json".Length]);

    private static string? ReadOfficial(string file)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"{ResourcePrefix}{file}.json");
        if (stream == null) return null;
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static Dictionary<string, Source> ReadSources()
    {
        var result = new Dictionary<string, Source>(StringComparer.Ordinal);
        if (ReadOfficial(English) is not { } json) return result;
        foreach (var (key, text) in TextsOf(Parse(json)))
        {
            var names = NamedSlot().Matches(text).Select(m => m.Groups[1].Value).ToArray();
            var number = 0;
            var source = NamedSlot().Replace(text, _ => $"{{{number++}}}");
            result[source] = new Source(key, source, names);
        }
        return result;
    }

    private static JsonObject? Parse(string json) => JsonNode.Parse(json, documentOptions: Lenient) as JsonObject;

    private static Dictionary<string, string> TextsOf(JsonObject? file)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (file?["texts"] is not JsonObject texts) return result;
        foreach (var (key, value) in texts)
            if (value is JsonValue v && v.TryGetValue<string>(out var text)) result[key] = text;
        return result;
    }

    /// <summary>Puts a file's texts in place of the English ones. Those with other {placeholders} than the English are left out.</summary>
    private static Table ReadTable(string file, string json)
    {
        var root = Parse(json) ?? throw new JsonException("The file isn't a JSON object.");
        var texts = TextsOf(root);
        var table = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var source in BySource.Values)
            if (texts.TryGetValue(source.Key, out var text) && text.Length > 0 && Numbered(text.Trim(), source.Names) is { } numbered)
                table[source.Text] = numbered;
        return new Table(file, NameOf(root, file), table, Text(root, "culture"));
    }

    /// <summary>"{done} of {total}" → "{0} of {1}", in the order of the English names; null if a placeholder isn't one of them.</summary>
    internal static string? Numbered(string text, string[] names)
    {
        var known = true;
        var result = NamedSlot().Replace(text, m =>
        {
            var index = Array.IndexOf(names, m.Groups[1].Value);
            if (index < 0) known = false;
            return $"{{{index}}}";
        });
        return known ? result : null;
    }

    private static string? Text(JsonObject root, string name) =>
        root[name] is JsonValue v && v.TryGetValue<string>(out var text) && text.Trim().Length > 0 ? text.Trim() : null;

    private static string NameOf(JsonObject root, string file) => Text(root, "language") ?? file;

    /// <summary>
    /// Copies the official files to <paramref name="folder"/>, and brings copies that are there up to date: new texts are
    /// added and changed ones replaced, except those the user has edited. (What was copied last time is kept in the
    /// "official" folder, to tell the two apart.) A file that isn't valid JSON is left alone.
    /// </summary>
    internal static void UpdateFiles(string folder, IReadOnlyDictionary<string, string> official)
    {
        var copies = Path.Combine(folder, OfficialFolder);
        Directory.CreateDirectory(copies);
        foreach (var (file, json) in official)
        {
            var path = Path.Combine(folder, file + ".json");
            var copy = Path.Combine(copies, file + ".json");
            try
            {
                if (!File.Exists(path)) File.WriteAllText(path, json);
                else if (!File.Exists(copy) || File.ReadAllText(copy) != json)
                {
                    var before = File.Exists(copy) ? TextsOf(Parse(File.ReadAllText(copy))) : [];
                    var mine = Parse(File.ReadAllText(path));
                    if (mine != null) WriteIfChanged(path, Merge(mine, before, Parse(json)!));
                }
                WriteIfChanged(copy, json);
            }
            catch (JsonException) { } // the user's file can't be read: nothing is written to it
        }
    }

    private static void WriteIfChanged(string path, string text)
    {
        if (File.Exists(path) && File.ReadAllText(path) == text) return;
        File.WriteAllText(path, text);
    }

    private static string Merge(JsonObject mine, Dictionary<string, string> before, JsonObject official)
    {
        var edited = TextsOf(mine);
        var texts = new JsonObject();
        foreach (var (key, text) in TextsOf(official))
        {
            var keep = edited.TryGetValue(key, out var own) && own != text && !(before.TryGetValue(key, out var old) && old == own);
            texts[key] = keep ? own : text;
        }
        foreach (var (key, own) in edited) // keys of the user's own, or of texts that are gone but were edited
            if (!texts.ContainsKey(key) && !(before.TryGetValue(key, out var old) && old == own)) texts[key] = own;
        var result = new JsonObject();
        foreach (var (name, value) in mine)
            if (name != "texts") result[name] = value?.DeepClone();
        foreach (var (name, value) in official)
            if (name != "texts" && !result.ContainsKey(name)) result[name] = value?.DeepClone();
        result["texts"] = texts;
        return result.ToJsonString(Readable);
    }

    /// <summary>The languages to choose from: the files in the folder, and the official ones if the folder can't be used.</summary>
    public static IReadOnlyList<Choice> Choices()
    {
        lock (ChoiceCache)
        {
            // The official files never change while BDS Manager runs, so they are read once. A file in the languages folder
            // is read again only when its time or size has changed: reading them all took a moment each time the list opened.
            _officialChoices ??= [.. Official.Select(file => { var root = Parse(ReadOfficial(file)!)!; return new Choice(file, NameOf(root, file), Text(root, "culture")); })];
            var found = _officialChoices.ToDictionary(c => c.File, StringComparer.OrdinalIgnoreCase);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var path in Directory.Exists(Folder) ? Directory.GetFiles(Folder, "*.json") : [])
                {
                    seen.Add(path);
                    var info = new FileInfo(path);
                    var stamp = (info.LastWriteTimeUtc, info.Length);
                    if (!ChoiceCache.TryGetValue(path, out var cached) || cached.Stamp != stamp)
                    {
                        var file = Path.GetFileNameWithoutExtension(path);
                        Choice? choice = null;
                        try { if (Parse(File.ReadAllText(path)) is { } root && root["texts"] is JsonObject) choice = new Choice(file, NameOf(root, file), Text(root, "culture")); }
                        catch (JsonException) { } // not a language file, or damaged: the official one stays listed
                        ChoiceCache[path] = cached = (stamp, choice);
                    }
                    if (cached.Choice is { } own) found[own.File] = own;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            foreach (var gone in ChoiceCache.Keys.Where(k => !seen.Contains(k)).ToList()) ChoiceCache.Remove(gone);
            return [.. found.Values.OrderBy(c => c.File.Equals(English, StringComparison.OrdinalIgnoreCase) ? 0 : 1).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)];
        }
    }

    private static List<Choice>? _officialChoices;
    private static readonly Dictionary<string, ((DateTime, long) Stamp, Choice? Choice)> ChoiceCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The language Windows is shown in, as it was when BDS Manager started.</summary>
    private static readonly CultureInfo WindowsLanguage = CultureInfo.CurrentUICulture;

    /// <summary>The choice that goes with the language of Windows; English if there is none.</summary>
    public static Choice ForWindows() => ForWindows(Choices(), WindowsLanguage);

    /// <summary>The same, from a list of the choices already read.</summary>
    public static Choice ForWindows(IReadOnlyList<Choice> choices) => ForWindows(choices, WindowsLanguage);

    /// <summary>"pt-BR" is matched first as it is and then as "pt", with a file for "pt" before one for another country.</summary>
    internal static Choice ForWindows(IReadOnlyList<Choice> choices, CultureInfo windows)
    {
        static bool Same(string? a, string b) => string.Equals(a?.Replace('_', '-'), b, StringComparison.OrdinalIgnoreCase);
        for (var culture = windows; culture.Name.Length > 0; culture = culture.Parent) // pt-BR, then pt
            if (choices.FirstOrDefault(c => Same(c.Culture, culture.Name)) is { } match) return match;
        var language = windows.TwoLetterISOLanguageName;
        return choices.FirstOrDefault(c => Same(c.Culture?.Split('-', '_')[0], language))
            ?? choices.FirstOrDefault(c => Same(c.File, English))
            ?? new Choice(English, "English", "en");
    }

    /// <summary>Copies the official files to the languages folder. Returns what went wrong, for the log.</summary>
    public static string? PrepareFolder()
    {
        try
        {
            UpdateFiles(Folder, Official.ToDictionary(f => f, f => ReadOfficial(f)!));
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"The language files couldn't be copied to {Folder}: {ex.Message}";
        }
    }

    /// <summary>
    /// Switches to a language. The file in the languages folder is used, or the official one if that is missing or can't
    /// be read; English if there is neither. Empty: the language of Windows. Returns what went wrong, for the log; null if
    /// all is well.
    /// </summary>
    public static string? Use(string? file)
    {
        file = string.IsNullOrWhiteSpace(file) ? ForWindows().File : file;
        string? problem = null;
        if (file.AsSpan().IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
        {
            try
            {
                var path = Path.Combine(Folder, file + ".json");
                if (File.Exists(path))
                {
                    _table = ReadTable(file, File.ReadAllText(path));
                    return null;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                problem = $"The language file {file}.json can't be read: {ex.Message}";
            }
            if (ReadOfficial(file.ToLowerInvariant()) is { } json)
            {
                _table = ReadTable(file.ToLowerInvariant(), json);
                return problem;
            }
        }
        _table = new Table(English, "English", []);
        return problem ?? $"The language file {file}.json is missing, so BDS Manager is shown in English.";
    }

    /// <summary>What went wrong with the language files at start-up, for the log; null if all is well.</summary>
    public static string? StartNote { get; private set; }

    /// <summary>Called once before the first window: puts the language files in place and loads the chosen language.</summary>
    public static void Start()
    {
        string?[] problems = [PrepareFolder(), Use(AppSettings.Load().Language)];
        StartNote = problems.All(p => p == null) ? null : string.Join(" ", problems.Where(p => p != null));
    }

    // ───────────────────────────── Switching while windows are open ─────────────────────────────

    /// <summary>Puts texts shown in the language used so far into the one now in use. Made just before <see cref="Use"/>.</summary>
    internal sealed class Switcher
    {
        private readonly Table _old = _table;

        /// <param name="source">The English this text is known to come from, if it is known.</param>
        public string Again(string shown, string? source = null)
        {
            if (shown.Length == 0 || ReferenceEquals(_old, _table)) return shown;
            if (_old.FilledFrom(shown) is { } filled)
                return _table.Filled(filled.Format, [.. filled.Values.Select(Value)]);
            if (source != null && _old.Plain(source) == shown) return _table.Plain(source);
            if (_old.SourceOf(shown) is { } exact) return _table.Plain(exact);
            var (before, middle, after) = Split(shown);
            return _old.Reverse(middle) is { } english ? before + _table.Look(english) + after : shown;
        }

        /// <summary>A value inside a text: only translated if it came from T itself, so a world called "Refresh" keeps its name.</summary>
        private string Value(string value) =>
            _old.FilledFrom(value) != null || _old.SourceOf(value) != null ? Again(value) : value;
    }

    /// <summary>The English a text just came from, if it is one of T's own.</summary>
    internal static string? SourceOf(string shown) => _table.SourceOf(shown);

    /// <summary>The official files' keys and texts, for the tests.</summary>
    internal static IReadOnlyDictionary<string, Dictionary<string, string>> OfficialTexts() =>
        Official.ToDictionary(f => f, f => TextsOf(Parse(ReadOfficial(f)!)));
}
