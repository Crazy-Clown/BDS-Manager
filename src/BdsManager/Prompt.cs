namespace BdsManager;

/// <summary>A line to type in, shown under the text and choices of a question.</summary>
internal sealed class PromptInput(string label, int maxLength)
{
    public string Label { get; } = label;
    public int MaxLength { get; } = maxLength;
    public string Text { get; set; } = "";
}

/// <summary>
/// Every question and message BDS Manager shows goes through here, so it opens centred over the window it belongs to
/// (or in the middle of the screen when BDS Manager is hidden in the tray). A question is described
/// with Windows Forms' TaskDialogPage and shown in BDS Manager's own look (see OreMessage).
/// </summary>
internal static class Prompt
{
    public const string Caption = "BDS Manager";

    public static TaskDialogButton Show(Form? owner, TaskDialogPage page, PromptInput? input = null)
    {
        if (string.IsNullOrEmpty(page.Caption)) page.Caption = Caption;
        owner ??= Application.OpenForms.OfType<MainForm>().FirstOrDefault();
        return owner is { Visible: true, WindowState: not FormWindowState.Minimized }
            ? Show(page, owner, input)
            : Show(page, null, input);
    }

    private static TaskDialogButton Show(TaskDialogPage page, Form? owner, PromptInput? input)
    {
        using var message = new OreMessage(page, input) { ShowInTaskbar = owner == null };
        message.ShowDialog(owner);
        return message.Result;
    }

    /// <summary>A Yes / No question. Pass yesIsDefault: false for anything destructive, so pressing Enter by accident never says yes.</summary>
    public static bool YesNo(Form? owner, string text, TaskDialogIcon? icon = null, string? heading = null, string? caption = null,
        bool yesIsDefault = true)
    {
        var page = new TaskDialogPage
        {
            Caption = caption ?? Caption,
            Heading = heading,
            Text = text,
            Icon = icon ?? TaskDialogIcon.None,
            Buttons = { TaskDialogButton.Yes, TaskDialogButton.No },
            DefaultButton = yesIsDefault ? TaskDialogButton.Yes : TaskDialogButton.No,
            AllowCancel = true, // Esc or the close button counts as No
        };
        return Show(owner, page) == TaskDialogButton.Yes;
    }

    /// <summary>Asks about changes that aren't saved yet. True: apply them, false: discard them, null: go back to them.</summary>
    public static bool? ApplyChanges(Form? owner, string heading, IReadOnlyList<string> changes, string note = "")
    {
        const int most = 10;
        if (changes.Count > most) changes = [.. changes.Take(most - 1), T($"and {changes.Count - most + 1} more")];
        var apply = new TaskDialogButton(T("Apply Changes"));
        var discard = new TaskDialogButton(T("Discard Changes"));
        var answer = Show(owner, new TaskDialogPage
        {
            Heading = heading,
            Text = T("These changes aren't saved yet:") + "\n\n" + string.Join("\n", changes) + (note.Length > 0 ? "\n\n" + note : ""),
            Icon = TaskDialogIcon.Warning,
            Buttons = { apply, discard, TaskDialogButton.Cancel },
            DefaultButton = apply,
            AllowCancel = true,
        });
        return answer == apply ? true : answer == discard ? false : null;
    }

    public static void Message(Form? owner, string text, TaskDialogIcon icon, string? heading = null)
    {
        Show(owner, new TaskDialogPage
        {
            Heading = heading,
            Text = text,
            Icon = icon,
            Buttons = { TaskDialogButton.OK },
            AllowCancel = true, // Esc or the close button closes it too
        });
    }
}
