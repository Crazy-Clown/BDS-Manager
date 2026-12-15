using System.Runtime.CompilerServices;

namespace BdsManager;

/// <summary>
/// Puts windows that are already open into another language: labels, buttons, sections, list headings, menus, tooltips
/// and hints. What the user typed, and lists of worlds, players and packs, are left alone (the pages refill those).
/// </summary>
internal static class LangForms
{
    // The English each control's text came from, noted when its window is built. Two English texts can have the same
    // translation, so it can't always be told from what is shown.
    private static readonly ConditionalWeakTable<object, Dictionary<string, string>> Sources = [];

    /// <summary>Notes where a new window's texts came from. Call it at the end of the constructor.</summary>
    public static void Remember(Control root, params ToolStrip[] menus) =>
        Visit(root, menus, (owner, part, get, _) =>
        {
            if (Lang.SourceOf(get()) is { } source) Sources.GetOrCreateValue(owner)[part] = source;
        });

    public static void Switch(Lang.Switcher to, Control root, params ToolStrip[] menus)
    {
        root.SuspendLayout();
        Visit(root, menus, (owner, part, get, set) =>
        {
            var shown = get();
            var again = to.Again(shown, Sources.TryGetValue(owner, out var parts) ? parts.GetValueOrDefault(part) : null);
            if (again != shown) set(again);
        });
        root.ResumeLayout(performLayout: true);
        root.Invalidate(invalidateChildren: true);
    }

    private delegate void Visitor(object owner, string part, Func<string> get, Action<string> set);

    private static void Visit(Control root, ToolStrip[] menus, Visitor visit)
    {
        VisitControl(root, visit);
        foreach (var menu in menus) VisitItems(menu.Items, visit);
    }

    private static void VisitControl(Control c, Visitor visit)
    {
        if (c is Form or Label or ButtonBase or GroupBox or OrePage) visit(c, "text", () => c.Text, v => c.Text = v);
        if (!string.IsNullOrEmpty(c.AccessibleName)) visit(c, "name", () => c.AccessibleName ?? "", v => c.AccessibleName = v);
        if (!string.IsNullOrEmpty(c.AccessibleDescription)) visit(c, "description", () => c.AccessibleDescription ?? "", v => c.AccessibleDescription = v);
        switch (c)
        {
            case TextBox box:
                visit(box, "hint", () => box.PlaceholderText, v => box.PlaceholderText = v);
                break;
            case ListView list:
                foreach (ColumnHeader column in list.Columns) visit(column, "text", () => column.Text, v => column.Text = v);
                break;
            case ComboBox { DropDownStyle: ComboBoxStyle.DropDownList } choices when choices.Items.Cast<object>().All(i => i is string):
                for (var i = 0; i < choices.Items.Count; i++)
                {
                    var index = i;
                    visit(choices, $"item{i}", () => (string)choices.Items[index]!, v => choices.Items[index] = v);
                }
                break;
        }
        if (c.ContextMenuStrip is { } own) VisitItems(own.Items, visit);
        if (c is PlayersPanel players) VisitItems(players.Menu.Items, visit);
        foreach (var tips in Ore.ToolTips)
            if (tips.GetToolTip(c) is { Length: > 0 }) visit(c, "tip", () => tips.GetToolTip(c) ?? "", v => tips.SetToolTip(c, v));
        foreach (Control child in c.Controls) VisitControl(child, visit);
    }

    private static void VisitItems(ToolStripItemCollection items, Visitor visit)
    {
        foreach (ToolStripItem item in items)
        {
            visit(item, "text", () => item.Text ?? "", v => item.Text = v);
            if (!string.IsNullOrEmpty(item.ToolTipText)) visit(item, "tip", () => item.ToolTipText ?? "", v => item.ToolTipText = v);
            if (item is ToolStripDropDownItem more) VisitItems(more.DropDownItems, visit);
        }
    }
}
