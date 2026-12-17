namespace BdsManager;

/// <summary>The colours that tell instances apart: the 16 of the old Paint. An instance has the number of one.</summary>
internal static class InstanceColours
{
    /// <summary>In the order of Paint's palette: the dark ones in the first row, the light ones below them.</summary>
    public static readonly Color[] All =
    [
        Color.FromArgb(0x00, 0x00, 0x00), Color.FromArgb(0x80, 0x80, 0x80), Color.FromArgb(0x80, 0x00, 0x00), Color.FromArgb(0x80, 0x80, 0x00),
        Color.FromArgb(0x00, 0x80, 0x00), Color.FromArgb(0x00, 0x80, 0x80), Color.FromArgb(0x00, 0x00, 0x80), Color.FromArgb(0x80, 0x00, 0x80),
        Color.FromArgb(0xFF, 0xFF, 0xFF), Color.FromArgb(0xC0, 0xC0, 0xC0), Color.FromArgb(0xFF, 0x00, 0x00), Color.FromArgb(0xFF, 0xFF, 0x00),
        Color.FromArgb(0x00, 0xFF, 0x00), Color.FromArgb(0x00, 0xFF, 0xFF), Color.FromArgb(0x00, 0x00, 0xFF), Color.FromArgb(0xFF, 0x00, 0xFF),
    ];

    /// <summary>For new instances: the ones easiest to tell apart on the dark window first.</summary>
    private static readonly int[] Order = [13, 11, 15, 12, 10, 14, 5, 3, 7, 8, 4, 2, 9, 1, 6, 0];

    public static string NameOf(int colour) => colour switch
    {
        0 => T("Black"), 1 => T("Gray"), 2 => T("Maroon"), 3 => T("Olive"), 4 => T("Dark green"), 5 => T("Teal"), 6 => T("Navy"), 7 => T("Purple"),
        8 => T("White"), 9 => T("Silver"), 10 => T("Red"), 11 => T("Yellow"), 12 => T("Lime"), 13 => T("Aqua"), 14 => T("Blue"), _ => T("Pink"),
    };

    public static Color Of(Instance instance) => All[instance.Colour is >= 0 and < 16 and var colour ? colour : Order[0]];

    /// <summary>Gives every instance without a colour the next one that isn't used yet. True if there were any.</summary>
    public static bool Assign(IReadOnlyCollection<Instance> all)
    {
        var changed = false;
        foreach (var instance in all.Where(i => i.Colour is not (>= 0 and < 16)))
        {
            instance.Colour = Next(all);
            changed = true;
        }
        return changed;
    }

    /// <summary>The first colour in order that the fewest instances have.</summary>
    public static int Next(IEnumerable<Instance> all)
    {
        var used = all.Select(i => i.Colour).OfType<int>().GroupBy(c => c).ToDictionary(g => g.Key, g => g.Count());
        return Order.MinBy(c => used.GetValueOrDefault(c)); // the first of those with the least
    }

    /// <summary>A square in a colour, with a light edge so that the dark ones stand out too.</summary>
    public static void Paint(Graphics g, Color colour, Rectangle r, int t)
    {
        Ore.Fill(g, colour, r);
        Ore.Frame(g, Ore.Outline, r, t);
        Ore.Frame(g, Ore.Header, Rectangle.Inflate(r, t, t), t);
    }
}

/// <summary>The labels the user gives instances, and looking for instances by name, label or folder.</summary>
public static class InstanceTags
{
    public const int MaxLength = 24, MostTags = 8;

    /// <summary>The labels in a text with commas between them: trimmed, each once.</summary>
    public static List<string> Parse(string text) =>
        [.. text.Split([',', ';', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(t => t.TrimStart('#').Trim()).Where(t => t.Length > 0).Select(t => t.Length > MaxLength ? t[..MaxLength].TrimEnd() : t)
            .Distinct(StringComparer.CurrentCultureIgnoreCase).Take(MostTags)];

    public static string Join(IEnumerable<string> tags) => string.Join(", ", tags);

    /// <summary>True if every word typed is somewhere in the name, the labels or the folder.</summary>
    public static bool Matches(string search, string name, IEnumerable<string> tags, string folder)
    {
        var all = string.Join('\n', tags.Prepend(name).Append(folder));
        return search.Split([' ', ',', '#'], StringSplitOptions.RemoveEmptyEntries).All(word => all.Contains(word, StringComparison.CurrentCultureIgnoreCase));
    }

    /// <summary>The name or label that begins with what is typed, names first. Null if there is none.</summary>
    public static string? Complete(string typed, IEnumerable<(string Name, IReadOnlyList<string> Tags)> instances)
    {
        if (typed.Length == 0) return null;
        var all = instances.ToList();
        return all.Select(i => i.Name).Concat(all.SelectMany(i => i.Tags)).FirstOrDefault(t => t.StartsWith(typed, StringComparison.CurrentCultureIgnoreCase));
    }
}
