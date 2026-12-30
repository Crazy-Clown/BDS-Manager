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

    /// <summary>The name and colour of the instance a question is about, or null if it is about none. MainForm sets it.</summary>
    public static Func<TaskDialogPage, (string Name, Color Colour)?>? AboutInstance { get; set; }

    /// <param name="general">It is about BDS Manager, not about an instance.</param>
    /// <param name="players">Players to show under the text.</param>
    /// <param name="about">The instance it is about, if that can't be told from the question.</param>
    /// <param name="bold">A name in the text that is shown in bold.</param>
    public static TaskDialogButton Show(Form? owner, TaskDialogPage page, PromptInput? input = null, bool general = false, (string Name, Color Colour)? about = null,
        PromptPlayers? players = null, string? bold = null, bool instantly = false)
    {
        if (ServiceLink.Headless) return Unanswered(page);
        if (string.IsNullOrEmpty(page.Caption)) page.Caption = Caption;
        about ??= general ? null : AboutInstance?.Invoke(page);
        if (about is { Name: var name } && page.Text is { } text) page.Text = text.Replace(T($"Instance: {name}") + "\n\n", ""); // the line in its colour says it
        owner ??= Application.OpenForms.OfType<MainForm>().FirstOrDefault();
        return owner is { Visible: true, WindowState: not FormWindowState.Minimized }
            ? Show(page, owner, input, about, players, bold, instantly)
            : Show(page, null, input, about, players, bold, instantly);
    }

    /// <summary>Told about a question that nobody can see, because BDS Manager runs without a window. MainForm sets it.</summary>
    public static Action<string>? NotAsked { get; set; }

    /// <summary>Nobody is there to answer: as if it was closed without a choice, so nothing is done that would have to be confirmed.</summary>
    internal static TaskDialogButton Unanswered(TaskDialogPage page)
    {
        NotAsked?.Invoke(string.Join(" ", new[] { page.Heading, page.Text }.Where(t => !string.IsNullOrWhiteSpace(t))).ReplaceLineEndings(" "));
        return page.Buttons.Contains(TaskDialogButton.No) && !page.Buttons.Contains(TaskDialogButton.Cancel) ? TaskDialogButton.No
            : page.Buttons.Count == 1 ? page.Buttons[0] : TaskDialogButton.Cancel;
    }

    /// <summary>
    /// A question made ahead of time, windows and all, for one that is asked often: <see cref="ShowPrepared"/> then only has to
    /// draw it. It opens without Windows' animation.
    /// </summary>
    internal static OreMessage Prepare(TaskDialogPage page)
    {
        if (string.IsNullOrEmpty(page.Caption)) page.Caption = Caption;
        var message = new OreMessage(page) { ShowInTaskbar = false, OpensInstantly = true };
        static void Create(Control control)
        {
            _ = control.Handle;
            foreach (Control child in control.Controls) Create(child);
        }
        Create(message);
        return message;
    }

    /// <summary>Asks a question made with <see cref="Prepare"/>. The caller disposes of it afterwards.</summary>
    internal static TaskDialogButton ShowPrepared(Form owner, OreMessage message)
    {
        if (ServiceLink.Headless) return TaskDialogButton.Cancel;
        message.ShowDialog(owner);
        return message.Result;
    }

    private static TaskDialogButton Show(TaskDialogPage page, Form? owner, PromptInput? input, (string, Color)? about, PromptPlayers? players, string? bold = null,
        bool instantly = false)
    {
        using var message = new OreMessage(page, input, about, players, bold) { ShowInTaskbar = owner == null, OpensInstantly = instantly };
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
