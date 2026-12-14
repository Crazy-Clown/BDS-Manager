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

    public static Dictionary<string, string> Read(string path)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in File.ReadLines(path))
        {
            if (TryParse(line, out var key, out var value)) values[key] = value;
        }
        return values;
    }

    /// <summary>
    /// Returns <paramref name="content"/> with the given keys set. A key that is only present as a commented-out
    /// placeholder ("# server-udp-ports=") is uncommented in place; keys not present at all are appended.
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
            if (TryParse(lines[i], out var key, out _) && remaining.Remove(key, out var value))
                lines[i] = $"{key}={value}";
        }
        foreach (var (key, value) in values)
        {
            if (!remaining.ContainsKey(key)) continue;
            var placeholder = lines.FindIndex(l => IsPlaceholder(l, key));
            if (placeholder >= 0) lines[placeholder] = $"{key}={value}";
            else lines.Add($"{key}={value}");
        }

        return string.Join(newline, lines) + (endsWithNewline || lines.Count > 0 ? newline : "");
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

    /// <summary>A commented-out setting with no value, e.g. "# server-udp-ports=". Example lines with values don't count.</summary>
    private static bool IsPlaceholder(string line, string key)
    {
        var trimmed = line.Trim();
        if (!trimmed.StartsWith('#')) return false;
        var body = trimmed.TrimStart('#').Trim();
        return body.Equals(key + "=", StringComparison.OrdinalIgnoreCase);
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

    /// <summary>Returns why <paramref name="name"/> can't be used as a world folder name, or null if it can.</summary>
    public static string? Validate(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Enter a world name.";
        if (name != name.Trim()) return "The world name can't start or end with a space.";
        if (name.EndsWith('.')) return "The world name can't end with a full stop.";
        if (name.Length > 100) return "The world name is too long (100 characters at most).";
        if (name.IndexOfAny(Invalid) >= 0) return "The world name can't contain any of these characters: \\ / : * ? \" < > |";
        var reserved = new[] { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
                               "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" };
        if (reserved.Contains(name.Split('.')[0], StringComparer.OrdinalIgnoreCase)) return $"\"{name}\" is a name Windows reserves.";
        return null;
    }

    /// <summary>Returns why <paramref name="seed"/> can't be used, or null if it can. Blank means a random seed.</summary>
    public static string? ValidateSeed(string seed) =>
        seed.IndexOfAny(['\r', '\n']) >= 0 ? "The seed must be on one line." :
        seed.Length > 100 ? "The seed is too long (100 characters at most)." : null;
}
