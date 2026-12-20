using System.Text;

namespace BdsManager;

/// <summary>Reads and edits server.properties while keeping every other line and comment as it was.</summary>
public static class ServerProperties
{
    public const string FileName = "server.properties";
    public const string LevelName = "level-name";
    public const string LevelSeed = "level-seed";
    public const string ServerPort = "server-port";
    public const string ServerPublicIp = "server-public-ip";
    public const string ServerUdpPorts = "server-udp-ports";

    public static Dictionary<string, string> Read(string path) => Parse(File.ReadAllText(path));

    public static Dictionary<string, string> Parse(string content)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in SplitLines(content))
        {
            if (TryParse(line, out var key, out var value)) values[key] = value;
        }
        return values;
    }

    /// <summary>
    /// Returns <paramref name="content"/> with the given keys set. A key that is only present as a commented-out
    /// placeholder ("# server-udp-ports=") or with a value ("#server-public-ip=203.0.113.10") is uncommented in place; keys
    /// not present at all are appended. If a key is set on more than one line, the extra lines are commented out, so the
    /// server can't read an old value as well.
    /// </summary>
    public static string Apply(string content, IReadOnlyDictionary<string, string> values)
    {
        var newline = content.Contains("\r\n") ? "\r\n" : "\n";
        var lines = content.Length == 0 ? [] : content.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var endsWithNewline = content.EndsWith('\n');
        if (endsWithNewline) lines.RemoveAt(lines.Count - 1);

        var remaining = new Dictionary<string, string>(values, StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < lines.Count; i++)
        {
            if (!TryParse(lines[i], out var key, out _) || !values.TryGetValue(key, out var value)) continue;
            lines[i] = remaining.Remove(key) ? $"{key}={value}" : "#" + lines[i];
        }
        foreach (var (key, value) in values)
        {
            if (!remaining.ContainsKey(key)) continue;
            var placeholder = lines.FindIndex(l => IsPlaceholder(l, key));
            if (placeholder < 0) placeholder = lines.FindIndex(l => IsCommentedOut(l, key));
            if (placeholder >= 0) lines[placeholder] = $"{key}={value}";
            else lines.Add($"{key}={value}");
        }

        return string.Join(newline, lines) + (endsWithNewline || lines.Count > 0 ? newline : "");
    }

    /// <summary>
    /// Puts the settings in <paramref name="mine"/> into <paramref name="newVersion"/>, the file shipped with a new
    /// server version. Null if either has no settings at all, because then there is nothing sensible to merge.
    /// </summary>
    public static PropertiesMerge? Merge(string mine, string newVersion)
    {
        // Every line of the user's, by setting: a setting on several lines keeps them all.
        var myLines = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var myOrder = new List<string>();
        foreach (var line in SplitLines(mine))
        {
            if (!TryParse(line, out var key, out _)) continue;
            if (!myLines.TryGetValue(key, out var lines))
            {
                myLines[key] = lines = [];
                myOrder.Add(key);
            }
            lines.Add(line);
        }
        var template = SplitLines(newVersion);
        if (myLines.Count == 0 || !template.Any(l => TryParse(l, out _, out _))) return null;

        var added = new List<string>();
        var different = new List<string>();
        var placed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var merged = new List<string>();
        var active = template.Select(l => TryParse(l, out var key, out _) ? key : null).OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Settings the new file only has commented out ("# server-public-ip=") go where that line is.
        var placeholders = new Dictionary<int, string>();
        foreach (var key in myOrder.Where(k => !active.Contains(k)))
        {
            var at = template.FindIndex(l => IsPlaceholder(l, key));
            if (at < 0) at = template.FindIndex(l => IsCommentedOut(l, key));
            if (at >= 0) placeholders.TryAdd(at, key);
        }

        for (var i = 0; i < template.Count; i++)
        {
            if (placeholders.TryGetValue(i, out var commented))
            {
                merged.AddRange(myLines[commented]);
                placed.Add(commented);
            }
            else if (!TryParse(template[i], out var key, out var value))
            {
                merged.Add(template[i]);
            }
            else if (!myLines.TryGetValue(key, out var lines))
            {
                merged.Add(template[i]);
                added.Add($"{key}={value.Trim()}");
            }
            else if (placed.Add(key))
            {
                merged.AddRange(lines);
                TryParse(lines[^1], out _, out var myValue);
                if (myValue.Trim() != value.Trim())
                    different.Add($"{key}={myValue.Trim()} (default {(value.Trim().Length == 0 ? "blank" : value.Trim())})");
            }
        }

        var leftOver = myOrder.Where(k => !placed.Contains(k)).ToList();
        if (leftOver.Count > 0)
        {
            if (merged.Count > 0 && merged[^1].Length > 0) merged.Add("");
            merged.Add(PropertiesMerge.KeptHeading);
            merged.AddRange(leftOver.SelectMany(k => myLines[k]));
        }

        var newline = newVersion.Contains("\r\n") ? "\r\n" : "\n";
        return new PropertiesMerge(string.Join(newline, merged) + newline, added, leftOver, different);
    }

    /// <summary>The file without the lines that set the given keys. Comments stay.</summary>
    public static string Without(string content, IReadOnlyCollection<string> keys) =>
        string.Join('\n', SplitLines(content).Where(l => !(TryParse(l, out var key, out _) && keys.Contains(key, StringComparer.OrdinalIgnoreCase)))) + "\n";

    /// <summary>The lines of a file, without line endings and without an empty last line for a final line break.</summary>
    private static List<string> SplitLines(string content)
    {
        var lines = content.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        if (lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        return lines;
    }

    /// <summary>
    /// Backs up the file into <paramref name="backupDirectory"/>, then writes the new values. An existing backup is
    /// never overwritten: if the folder already holds one, the new copy gets a numbered name instead.
    /// </summary>
    public static string Update(string path, IReadOnlyDictionary<string, string> values, string backupDirectory)
    {
        Directory.CreateDirectory(backupDirectory);
        var backup = Path.Combine(backupDirectory, FileName);
        for (var n = 2; File.Exists(backup); n++)
            backup = Path.Combine(backupDirectory, $"{Path.GetFileNameWithoutExtension(FileName)} ({n}){Path.GetExtension(FileName)}");
        File.Copy(path, backup, overwrite: false);

        var updated = Apply(File.ReadAllText(path), values);
        var temp = path + ".tmp";
        File.WriteAllText(temp, updated, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(temp, path, overwrite: true);
        return backup;
    }

    /// <summary>
    /// Writes new values, and comments other settings out, each with the value given for it ("#max-files=5"). The file is copied to
    /// <paramref name="backupDirectory"/> first, unless that is null.
    /// </summary>
    public static void Change(string path, IReadOnlyDictionary<string, string> values, IReadOnlyDictionary<string, string> commentedOut, string? backupDirectory)
    {
        if (backupDirectory != null)
        {
            Directory.CreateDirectory(backupDirectory);
            File.Copy(path, Path.Combine(backupDirectory, FileName), overwrite: false);
        }
        var temp = path + ".tmp";
        File.WriteAllText(temp, CommentOut(Apply(File.ReadAllText(path), values), commentedOut), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Comments out the lines that set these keys, with the value given for each. The rest stays as it is.</summary>
    public static string CommentOut(string content, IReadOnlyDictionary<string, string> keys)
    {
        var values = new Dictionary<string, string>(keys, StringComparer.OrdinalIgnoreCase);
        var lines = content.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (!TryParse(lines[i].TrimEnd('\r'), out var key, out _) || !values.TryGetValue(key, out var value)) continue;
            lines[i] = $"#{key}={value}" + (lines[i].EndsWith('\r') ? "\r" : "");
        }
        return string.Join('\n', lines);
    }

    /// <summary>A commented-out setting with no value, e.g. "# server-udp-ports=". Example lines with values don't count.</summary>
    private static bool IsPlaceholder(string line, string key)
    {
        var trimmed = line.Trim();
        if (!trimmed.StartsWith('#')) return false;
        var body = trimmed.TrimStart('#').Trim();
        return body.Equals(key + "=", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A setting someone commented out, e.g. "#server-public-ip=203.0.113.10". The examples in the shipped comments are
    /// indented further, or have an explanation after the value.
    /// </summary>
    private static bool IsCommentedOut(string line, string key)
    {
        if (!line.StartsWith('#')) return false;
        var body = line[1..];
        if (body.StartsWith(' ')) body = body[1..];
        return body.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase) && !body.TrimEnd().Contains(' ');
    }

    private static bool TryParse(string line, out string key, out string value)
    {
        key = value = "";
        var trimmed = line.TrimStart();
        if (trimmed.Length == 0 || trimmed[0] is '#' or '!') return false;
        var eq = trimmed.IndexOf('=');
        if (eq <= 0) return false;
        key = trimmed[..eq].Trim();
        value = trimmed[(eq + 1)..].TrimEnd('\r');
        return true;
    }
}

public static class WorldNames
{
    private static readonly char[] Invalid = Path.GetInvalidFileNameChars();

    /// <summary>The name a world of a new instance gets: "World 1", or the next number that no world BDS Manager knows has yet.</summary>
    public static string Suggest(IEnumerable<string> taken)
    {
        var known = taken.ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var n = 1; ; n++)
            if (T($"World {n}") is var name && !known.Contains(name)) return name;
    }

    /// <summary>Returns why <paramref name="name"/> can't be used as a world folder name, or null if it can.</summary>
    public static string? Validate(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return T("Enter a world name.");
        if (name != name.Trim()) return T("The world name can't start or end with a space.");
        if (name.EndsWith('.')) return T("The world name can't end with a full stop.");
        if (name.Length > 100) return T("The world name is too long (100 characters at most).");
        if (name.IndexOfAny(Invalid) >= 0) return T("The world name can't contain any of these characters: \\ / : * ? \" < > |");
        var reserved = new[] { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
                               "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" };
        if (reserved.Contains(name.Split('.')[0], StringComparer.OrdinalIgnoreCase)) return T($"\"{name}\" is a name Windows reserves.");
        return null;
    }

    /// <summary>Returns why <paramref name="seed"/> can't be used, or null if it can. Blank means a random seed.</summary>
    public static string? ValidateSeed(string seed) =>
        seed.IndexOfAny(['\r', '\n']) >= 0 ? T("The seed must be on one line.") :
                seed.Length > 100 ? T("The seed is too long (100 characters at most).") : null;
}
