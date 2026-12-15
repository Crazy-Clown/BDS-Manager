namespace BdsManager;

/// <summary>
/// Every question and message BDS Manager shows goes through here, so it opens centred over the window it belongs to
/// (or in the middle of the screen when BDS Manager is hidden in the tray). A question is described
/// with Windows Forms' TaskDialogPage and shown in BDS Manager's own look (see OreMessage).
/// </summary>
internal static class Prompt
{
    public const string Caption = "BDS Manager";

    public static TaskDialogButton Show(Form? owner, TaskDialogPage page)
    {
        if (string.IsNullOrEmpty(page.Caption)) page.Caption = Caption;
        owner ??= Application.OpenForms.OfType<MainForm>().FirstOrDefault();
        return owner is { Visible: true, WindowState: not FormWindowState.Minimized }
            ? Show(page, owner)
            : Show(page, null);
    }

    private static TaskDialogButton Show(TaskDialogPage page, Form? owner)
    {
        using var message = new OreMessage(page) { ShowInTaskbar = owner == null };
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
