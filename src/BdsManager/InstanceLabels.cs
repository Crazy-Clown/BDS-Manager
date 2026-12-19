namespace BdsManager;

/// <summary>The colours that tell instances apart: the 16 dye colours. An instance has the number of one.</summary>
internal static class InstanceColours
{
    /// <summary>By number. The numbers are the ones instances were saved with under the earlier palette, each now the dye colour nearest to it.</summary>
    public static readonly Color[] All =
    [
        Color.FromArgb(0x1D, 0x1D, 0x21), Color.FromArgb(0x47, 0x4F, 0x52), Color.FromArgb(0x83, 0x54, 0x32), Color.FromArgb(0xF9, 0x80, 0x1D),
        Color.FromArgb(0x5E, 0x7C, 0x16), Color.FromArgb(0x16, 0x9C, 0x9C), Color.FromArgb(0xF3, 0x8B, 0xAA), Color.FromArgb(0x89, 0x32, 0xB8),
        Color.FromArgb(0xF9, 0xFF, 0xFE), Color.FromArgb(0x9D, 0x9D, 0x97), Color.FromArgb(0xB0, 0x2E, 0x26), Color.FromArgb(0xFE, 0xD8, 0x3D),
        Color.FromArgb(0x80, 0xC7, 0x1F), Color.FromArgb(0x3A, 0xB3, 0xDA), Color.FromArgb(0x3C, 0x44, 0xAA), Color.FromArgb(0xC7, 0x4E, 0xBD),
    ];

    /// <summary>White: what the first instance gets.</summary>
    public const int Default = 8;

    /// <summary>The numbers in the order they are shown to choose from: white to black, then brown through the rainbow to pink.</summary>
    public static readonly int[] Shown = [8, 9, 1, 0, 2, 10, 3, 11, 12, 4, 5, 13, 14, 7, 15, 6];

    /// <summary>New instances get them in the order shown: the first white, the next light gray, and so on down the list.</summary>
    private static int[] Order => Shown;

    public static string NameOf(int colour) => colour switch
    {
        0 => T("Black"), 1 => T("Gray"), 2 => T("Brown"), 3 => T("Orange"), 4 => T("Green"), 5 => T("Cyan"), 6 => T("Pink"), 7 => T("Purple"),
        8 => T("White"), 9 => T("Light gray"), 10 => T("Red"), 11 => T("Yellow"), 12 => T("Lime"), 13 => T("Light blue"), 14 => T("Blue"), _ => T("Magenta"),
    };

    public static Color Of(Instance instance) => All[instance.Colour is >= 0 and < 16 and var colour ? colour : Default];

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
