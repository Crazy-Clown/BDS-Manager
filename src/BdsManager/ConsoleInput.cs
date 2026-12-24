using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BdsManager;

/// <summary>What the box on the Console page sends: a command as typed, or a message for all players.</summary>
internal enum CommandKind { Console, Say, Whisper, Tellraw, Title }

/// <summary>Turns what is typed on the Console page into a command, and lists what the box suggests while typing.</summary>
internal static partial class ConsoleInput
{
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Minecraft's colours for text: the letter after the section sign, and how it looks.</summary>
    public static readonly IReadOnlyList<(char Code, Color Shown)> Colours =
    [
        ('0', Color.FromArgb(0, 0, 0)), ('1', Color.FromArgb(0, 0, 170)), ('2', Color.FromArgb(0, 170, 0)), ('3', Color.FromArgb(0, 170, 170)),
        ('4', Color.FromArgb(170, 0, 0)), ('5', Color.FromArgb(170, 0, 170)), ('6', Color.FromArgb(255, 170, 0)), ('7', Color.FromArgb(170, 170, 170)),
        ('8', Color.FromArgb(85, 85, 85)), ('9', Color.FromArgb(85, 85, 255)), ('a', Color.FromArgb(85, 255, 85)), ('b', Color.FromArgb(85, 255, 255)),
        ('c', Color.FromArgb(255, 85, 85)), ('d', Color.FromArgb(255, 85, 255)), ('e', Color.FromArgb(255, 255, 85)), ('f', Color.FromArgb(255, 255, 255)),
    ];

    /// <summary>The section sign, which starts a colour or style code in Minecraft's texts.</summary>
    public const char Sign = '§';

    /// <summary>A text without Minecraft's colour and style codes, as the log files keep it.</summary>
    public static string Plain(string text) => text.Contains(Sign) ? ColourCode().Replace(text, "") : text;

    [GeneratedRegex("§[0-9A-Za-z]")]
    private static partial Regex ColourCode();

    /// <summary>A text in the parts that have one colour each, without the codes. Null is the usual colour.</summary>
    public static List<(string Text, Color? Colour)> Runs(string text)
    {
        var runs = new List<(string, Color?)>();
        var part = new System.Text.StringBuilder();
        Color? colour = null;
        void End()
        {
            if (part.Length > 0) runs.Add((part.ToString(), colour));
            part.Clear();
        }
        // In a tellraw the colour is inside a text of the JSON: it ends with that text, and the rest of the JSON keeps the usual colour.
        var json = false;
        var inString = false;
        var escaped = false;
        var colourInString = false;
        for (var i = 0; i < text.Length; i++)
        {
            if (i == 0 || text[i - 1] == '\n')
            {
                var lineEnd = text.IndexOf('\n', i);
                json = text.AsSpan(i, (lineEnd < 0 ? text.Length : lineEnd) - i).Contains("\"rawtext\"", StringComparison.Ordinal);
                inString = escaped = colourInString = false;
            }
            if (text[i] == '\n')
            {
                part.Append('\n');
                End();
                colour = null; // a colour ends with its line
                continue;
            }
            if (json && text[i] == '"' && !escaped)
            {
                if (inString && colourInString) { End(); colour = null; }
                inString = !inString;
                colourInString = false;
            }
            escaped = json && inString && text[i] == '\\' && !escaped;
            if (text[i] != Sign || i + 1 >= text.Length || text[i + 1] == '\n')
            {
                part.Append(text[i]);
                continue;
            }
            var code = char.ToLowerInvariant(text[++i]);
            var known = Colours.FirstOrDefault(c => c.Code == code);
            if (known.Code == code) { End(); colour = known.Shown; colourInString = inString; }
            else if (code == 'r') { End(); colour = null; }
            // Styles such as bold are left out.
        }
        End();
        return runs;
    }

    /// <summary>
    /// The command for the server. A colour is for messages only: a command is sent as typed.
    /// With a player's name the message is for that player alone, except a "say", which is always for all.
    /// </summary>
    public static string Command(CommandKind kind, string typed, char? colour = null, string? to = null)
    {
        var target = to == null ? "@a" : "\"" + to.Replace("\"", "") + "\"";
        typed = typed.Trim();
        if (colour is { } code) typed = kind == CommandKind.Console ? Coloured(typed, code) : $"§{code}{typed}";
        return kind switch
        {
            CommandKind.Say => "say " + typed,
            CommandKind.Whisper => $"w {target} {typed}",
            CommandKind.Tellraw => $"tellraw {target} " + "{\"rawtext\":[{\"text\":" + JsonSerializer.Serialize(typed, Json) + "}]}",
            CommandKind.Title => $"title {target} title {typed}",
            _ => typed,
        };
    }

    /// <summary>A typed command with the colour put before its message, if it is one for the players (say, w, tell, msg, title, tellraw); otherwise as it is.</summary>
    public static string Coloured(string command, char code)
    {
        if (MessageCommand().Match(command) is { Success: true } plain) return $"{plain.Groups[1].Value}§{code}{plain.Groups[2].Value}";
        return RawCommand().IsMatch(command) ? FirstRawText().Replace(command, m => m.Value + "§" + code, 1) : command;
    }

    /// <summary>What the box offers for the players who are online, while a command is typed: the commands that write to one of them.</summary>
    public static IEnumerable<string> PlayerSuggestions(IEnumerable<string> online)
    {
        foreach (var name in online)
        {
            var target = name.Contains(' ') ? $"\"{name}\"" : name;
            yield return $"w {target} ";
            yield return $"tell {target} ";
            yield return $"msg {target} ";
            yield return $"title {target} title ";
            yield return $"tellraw {target} " + "{\"rawtext\":[{\"text\":\"\"}]}";
        }
    }

    [GeneratedRegex("^(/?(?:say|(?:w|tell|msg)\\s+(?:\"[^\"]*\"|\\S+)|title\\s+(?:\"[^\"]*\"|\\S+)\\s+(?:title|subtitle|actionbar))\\s+)(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex MessageCommand();

    [GeneratedRegex("^/?tellraw\\s", RegexOptions.IgnoreCase)]
    private static partial Regex RawCommand();

    [GeneratedRegex("\"text\"\\s*:\\s*\"")]
    private static partial Regex FirstRawText();

    /// <summary>A message that starts with "@" and the name of a player who is online: who it is for, and the message itself. Null for any other.</summary>
    public static (string To, string Message)? Addressed(string typed, IEnumerable<string> online)
    {
        typed = typed.Trim();
        if (!typed.StartsWith('@')) return null;
        // The longest name first: "Alex" before "Al".
        foreach (var name in online.OrderByDescending(n => n.Length))
        {
            if (!typed.AsSpan(1).StartsWith(name, StringComparison.OrdinalIgnoreCase)) continue;
            var rest = typed[(1 + name.Length)..];
            if (rest.Length == 0 || rest[0] == ' ') return (name, rest.Trim());
        }
        return null;
    }

    /// <summary>A line such as "max-threads=8": a setting of Advanced Server Configurations and its new value; null for anything else.</summary>
    public static (ServerOption Option, string Value)? Setting(string typed, IEnumerable<ServerOption> options)
    {
        if (SettingLine().Match(typed.Trim()) is not { Success: true } match) return null;
        var option = options.FirstOrDefault(o => o.Id.Equals(match.Groups[1].Value, StringComparison.OrdinalIgnoreCase));
        if (option == null) return null;
        var value = match.Groups[2].Value.Trim();
        if (option.Type == OptionType.Switch) value = value.ToLowerInvariant();
        else if (option.Type == OptionType.Choice) value = option.Choices.FirstOrDefault(c => c.Equals(value, StringComparison.OrdinalIgnoreCase)) ?? value;
        return (option, value);
    }

    /// <summary>What the box offers while typing: the game rules as commands, and the advanced settings as "name=value".</summary>
    public static string[] Suggestions(IEnumerable<GameRule> rules, IEnumerable<ServerOption> options)
    {
        var all = new List<string> { "gamerule" };
        foreach (var rule in rules)
        {
            all.Add($"gamerule {rule.Id}");
            IEnumerable<long> values = rule.IsNumber ? [.. rule.Presets.Select(p => p.Value), .. rule.Default is { } normal ? new[] { normal } : []] : [1, 0];
            all.AddRange(values.Distinct().Select(rule.Command));
        }
        foreach (var option in options.Where(o => !o.Secret))
        {
            IEnumerable<string> values = option.Type switch
            {
                OptionType.Switch => ["true", "false"],
                OptionType.Choice => option.Choices,
                _ => ["", option.Default ?? ""],
            };
            all.AddRange(values.Distinct().Select(v => $"{option.Id}={v}"));
        }
        return [.. all.Distinct()];
    }

    [GeneratedRegex(@"^([A-Za-z0-9-]+)\s*=(.*)$")]
    private static partial Regex SettingLine();
}
