using System.Text;
using System.Text.RegularExpressions;

namespace BdsManager;

/// <summary>What the console shows in place of the server's own "LOADING VANILLA WORLD" banner. Kept by number in the settings of the instance, so a new one goes at the end.</summary>
public enum ConsoleBannerKind { Original, World, Custom, Hidden, Cat }

/// <summary>What a banner can tell of the server that starts.</summary>
internal sealed record BannerFacts(string World, string Instance, string Mode, string Difficulty, string Version);

/// <summary>
/// The banner of the console when a world loads. The words are inside bedrock_server.exe, so only what BDS Manager shows is
/// changed (on the Console page and in the Web Management UI); the server itself and the log files keep the original.
/// </summary>
internal static partial class ConsoleBanner
{
    public const int MaxLines = 20, MaxLength = 2000;
    private const int MostWidth = 60, LeastWidth = 34;

    /// <summary>What can be typed in a banner of one's own, and is replaced when a world loads.</summary>
    public static readonly IReadOnlyList<string> Fields = ["{world}", "{instance}", "{mode}", "{difficulty}", "{version}"];

    /// <summary>The lines shown.</summary>
    /// <param name="colour">Minecraft's code of the colour they have, unless a line brings its own.</param>
    public static IReadOnlyList<string> Lines(ConsoleBannerKind kind, string? custom, BannerFacts facts, char? colour) => kind switch
    {
        ConsoleBannerKind.World => [.. Box(facts).Select(l => Coloured(l, colour))],
        ConsoleBannerKind.Cat => [.. Cat(facts, colour != null).Select(l => Coloured(l, colour))],
        ConsoleBannerKind.Custom => [.. Fill(custom ?? "", facts).Select(l => Coloured(l, colour))],
        _ => [],
    };

    private static string Coloured(string line, char? colour) =>
        colour is { } code && line.Trim().Length > 0 && !line.TrimStart().StartsWith(ConsoleInput.Sign) ? $"{ConsoleInput.Sign}{code}{line}" : line;

    /// <summary>A frame of plain characters (the box borrows lines such as "═" from another font, of another width) with the world's name, and the instance, game mode and difficulty under it.</summary>
    private static IEnumerable<string> Box(BannerFacts facts)
    {
        var title = Shorten(Clean(facts.World));
        var about = Shorten(string.Join("  ·  ", new[] { facts.Instance, facts.Mode, facts.Difficulty }.Select(Clean).Where(t => t.Length > 0)));
        var inside = Math.Max(LeastWidth, Math.Max(Width(title), Width(about)) + 6);
        string Middle(string text)
        {
            var room = inside - Width(text);
            return "|" + new string(' ', room / 2) + text + new string(' ', room - room / 2) + "|";
        }
        yield return "+" + new string('=', inside) + "+";
        yield return Middle(title);
        if (about.Length > 0) yield return Middle(about);
        yield return "+" + new string('=', inside) + "+";
    }

    /// <summary>A cat, with the world's name beside it, and the instance, game mode, difficulty and version under that.</summary>
    private static IEnumerable<string> Cat(BannerFacts facts, bool coloured)
    {
        var settings = string.Join(", ", new[] { facts.Mode, facts.Difficulty }.Select(Clean).Where(t => t.Length > 0));
        var about = string.Join(" - ", new[] { Clean(facts.Instance), settings }.Where(t => t.Length > 0));
        if (Clean(facts.Version) is { Length: > 0 } version) about += $" ({version})";
        yield return @"  /\_/\";
        yield return " ( o.o )   " + Shorten(Clean(facts.World));
        yield return "  > ^ <    " + (coloured ? ConsoleInput.Sign + "b" : "") + Shorten(about.Trim());
    }

    private static IEnumerable<string> Fill(string custom, BannerFacts facts)
    {
        // In one go, so a world named "{version}" stays that.
        var filled = Field().Replace(custom[..Math.Min(custom.Length, MaxLength)], m => Clean(m.Value.ToLowerInvariant() switch
        {
            "{world}" => facts.World, "{instance}" => facts.Instance, "{mode}" => facts.Mode, "{difficulty}" => facts.Difficulty, _ => facts.Version,
        }));
        return filled.Replace("\r", "").Split('\n').Select(l => l.TrimEnd()).Take(MaxLines);
    }

    [GeneratedRegex(@"\{(?:world|instance|mode|difficulty|version)\}", RegexOptions.IgnoreCase)]
    private static partial Regex Field();

    /// <summary>A name without colour codes and control characters, which would break the frame.</summary>
    private static string Clean(string text) => new([.. ConsoleInput.Plain(text).Where(c => !char.IsControl(c))]);

    private static string Shorten(string text)
    {
        if (Width(text) <= MostWidth) return text;
        var kept = new StringBuilder();
        var width = 1;
        foreach (var rune in text.EnumerateRunes())
        {
            width += Width(rune);
            if (width > MostWidth) break;
            kept.Append(rune);
        }
        return kept.ToString().TrimEnd() + "…";
    }

    private static int Width(string text) => text.EnumerateRunes().Sum(Width);

    /// <summary>Chinese, Japanese and Korean characters and emoji take the room of two.</summary>
    private static int Width(Rune rune) => rune.Value is >= 0x1100 and <= 0x115F or >= 0x2E80 and <= 0xA4CF or >= 0xAC00 and <= 0xD7A3
        or >= 0xF900 and <= 0xFAFF or >= 0xFE30 and <= 0xFE6F or >= 0xFF00 and <= 0xFF60 or >= 0xFFE0 and <= 0xFFE6 or >= 0x1F300 and <= 0x1FAFF or >= 0x20000 and <= 0x3FFFD ? 2 : 1;

    /// <summary>The colour of Minecraft's that looks most like this one: the console, here and in the browser, only knows those.</summary>
    public static char CodeOf(Color colour) => ConsoleInput.Colours.MinBy(c =>
        Math.Pow(c.Shown.R - colour.R, 2) * 0.3 + Math.Pow(c.Shown.G - colour.G, 2) * 0.59 + Math.Pow(c.Shown.B - colour.B, 2) * 0.11).Code;
}

/// <summary>
/// Finds the server's banner among its lines: an empty line, a line of "#", lines between two "#" that name the world's
/// loading, and a line of "#". Lines that could be the start of one wait until it is clear; if it isn't one they follow as they were.
/// </summary>
internal sealed class BannerFilter
{
    private const int MaxInside = 8;
    private readonly List<string> _held = [];

    /// <summary>The lines to show now that this one came.</summary>
    /// <param name="banner">What to show instead of the banner; null to leave it as it is.</param>
    public IReadOnlyList<string> Next(string line, Func<IReadOnlyList<string>>? banner)
    {
        if (banner == null && _held.Count == 0) return [line];
        _held.Add(line);
        var top = _held[0].Length == 0 ? 1 : 0;
        if (_held.Count <= top) return []; // an empty line: perhaps the one before a banner
        var fits = IsEdge(_held[top]) && _held.Skip(top + 1).All(l => l.StartsWith('#') && l.EndsWith('#')) && _held.Count <= top + 2 + MaxInside;
        if (fits && (_held.Count == top + 1 || !IsEdge(line))) return []; // it goes on
        if (fits && banner != null && _held.Any(l => l.Contains(" VANILLA WORLD ", StringComparison.Ordinal)))
        {
            var instead = banner();
            List<string> shown = instead.Count == 0 ? [] : [.. _held.Take(top), .. instead, ""]; // an empty line above and below; none at all if it is hidden
            _held.Clear();
            return shown;
        }
        List<string> all = [.. _held];
        _held.Clear();
        if (!fits && (line.Length == 0 || IsEdge(line))) // this one may be the start of the banner
        {
            all.RemoveAt(all.Count - 1);
            _held.Add(line);
        }
        return all;
    }

    /// <summary>The lines that still wait, once the server has stopped.</summary>
    public IReadOnlyList<string> Rest()
    {
        List<string> rest = [.. _held];
        _held.Clear();
        return rest;
    }

    private static bool IsEdge(string line) => line.Length >= 20 && line.All(c => c == '#');
}
