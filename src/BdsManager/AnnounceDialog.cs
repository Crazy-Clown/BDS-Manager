namespace BdsManager;

/// <summary>A running instance a message can be sent to.</summary>
/// <param name="Chat">Who would see it in the game chat.</param>
/// <param name="Webhook">Where its messages on Discord go; null if nowhere now.</param>
/// <param name="Discord">Which webhook that is.</param>
internal sealed record AnnounceTarget(string Name, Color Colour, string Chat, string? Webhook, string Discord);

/// <summary>The Announce button: a message for the players, and for which instances it is, each in its game chat, on Discord or both.</summary>
internal sealed class AnnounceDialog : OreForm
{
    private const int MostRows = 8; // more of them scroll

    private readonly IReadOnlyList<AnnounceTarget> _targets;
    private readonly List<OreCheckBox> _chat = [], _discord = [];
    private readonly OreCheckBox _allChat = new() { Text = T("Game chat"), AutoSize = true }, _allDiscord = new() { Text = T("Discord"), AutoSize = true };
    private readonly OreTextBox _message;
    private readonly OreButton _send = new() { Text = T("Send Announcement"), AutoSize = true, Kind = ButtonKind.Primary };
    private readonly Label _where = new() { AutoSize = true, MaximumSize = new Size(640, 0), UseMnemonic = false, ForeColor = Ore.Muted, Margin = new Padding(6, 8, 3, 0) };
    private bool _changing;

    public string Message => _message.Text.Trim();

    /// <summary>The places in the list of the instances whose game chat gets it.</summary>
    public IReadOnlyList<int> InChat => Ticked(_chat);

    /// <summary>The same for Discord.</summary>
    public IReadOnlyList<int> OnDiscord => Ticked(_discord);

    /// <param name="first">The place of the instance that is chosen at first; -1: all are.</param>
    public AnnounceDialog(IReadOnlyList<AnnounceTarget> targets, int first, int longest, Icon icon)
    {
        _targets = targets;
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = T("Announcement");
        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual; // see OnLoad
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        _message = new OreTextBox { MaxLength = longest, Width = 620, AccessibleName = T("Your message:") };
        _message.TextChanged += (_, _) => Check();

        var several = targets.Count > 1;
        var anyDiscord = targets.Any(t => t.Webhook != null);
        var rows = new TableLayoutPanel { ColumnCount = 4, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty };
        foreach (var width in new[] { 34, 190, 190, 190 }) rows.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, width));
        if (several)
        {
            _allChat.AccessibleName = T("Game chat of all instances");
            _allDiscord.AccessibleName = T("Discord for all instances");
            rows.Controls.Add(Cell(new Label { Text = T("All running instances"), AutoSize = true, Font = Ore.BodyBold }), 1, 0);
            rows.Controls.Add(Cell(_allChat), 2, 0);
            if (anyDiscord) rows.Controls.Add(Cell(_allDiscord), 3, 0);
        }
        for (var i = 0; i < targets.Count; i++)
        {
            var target = targets[i];
            var chosen = first < 0 || i == first;
            var chat = new OreCheckBox { Text = several ? target.Chat : T("Game chat") + ": " + target.Chat, Checked = chosen, AccessibleName = $"{target.Name}. {T("Game chat")}: {target.Chat}" };
            var discord = new OreCheckBox { Text = several ? target.Discord : T("Discord") + ": " + target.Discord, Enabled = target.Webhook != null, Checked = chosen && target.Webhook != null, AccessibleName = $"{target.Name}. {T("Discord")}: {target.Discord}" };
            foreach (var box in new[] { chat, discord })
            {
                box.AutoSize = true;
                box.MaximumSize = new Size(184, 0);
                box.CheckedChanged += (_, _) => Check();
            }
            _chat.Add(chat);
            _discord.Add(discord);
            rows.Controls.Add(Cell(new ColourSwatch { Colour = target.Colour, Enabled = false, TabStop = false }), 0, i + 1);
            rows.Controls.Add(Cell(new Label { Text = target.Name, AutoSize = false, AutoEllipsis = true, Size = new Size(180, 24), TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false, Font = Ore.BodyBold }), 1, i + 1);
            rows.Controls.Add(Cell(chat), 2, i + 1);
            if (target.Webhook != null) rows.Controls.Add(Cell(discord), 3, i + 1); // only what there is to choose
        }
        _allChat.CheckedChanged += (_, _) => TickAll(_chat, _allChat.Checked);
        _allDiscord.CheckedChanged += (_, _) => TickAll(_discord, _allDiscord.Checked);

        Control list = rows;
        if (targets.Count > MostRows)
        {
            list = new Panel { AutoScroll = true, Size = new Size(640, 340), Margin = Padding.Empty };
            list.Controls.Add(rows);
        }

        var cancel = new OreButton { Text = T("Cancel"), AutoSize = true, DialogResult = DialogResult.Cancel };
        _send.Click += (_, _) => DialogResult = DialogResult.OK;
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Anchor = AnchorStyles.Right, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0, 14, 0, 0) };
        buttons.Controls.AddRange([cancel, _send]);

        var stack = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(14) };
        stack.Controls.Add(new Label
        {
            Text = !anyDiscord
                ? several ? T("Write to your players. Choose the running instances whose game chat shows the message.") : T("Write to your players. The message appears in the game chat.")
                : several
                ? T("Write to your players. Choose the instances the message is for, and whether it appears in their game chat, on Discord through the webhook of the instance, or both.")
                : T("Write to your players. Choose whether the message appears in the game chat, on Discord through your webhook, or both."),
            AutoSize = true, MaximumSize = new Size(640, 0), ForeColor = Ore.Muted, Margin = new Padding(6, 0, 3, 10),
        });
        stack.Controls.Add(Section(T("Your message"), _message));
        stack.Controls.Add(Section(T("Send it to"), list));
        stack.Controls.Add(_where);
        stack.Controls.Add(buttons);
        Controls.Add(stack);
        AcceptButton = _send;
        CancelButton = cancel;
        ActiveControl = _message;
        Check();
        ResumeLayout(performLayout: true);
        TitleStrip.OnTopOf(this, OreIcons.Notifications);
    }

    private static Control Cell(Control control)
    {
        control.Anchor = AnchorStyles.Left;
        control.Margin = new Padding(3, 4, 3, 4);
        return control;
    }

    private static OreSection Section(string title, Control content)
    {
        var grid = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
        grid.Controls.Add(content);
        var section = new OreSection { Text = title, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
        section.Controls.Add(grid);
        return section;
    }

    private static List<int> Ticked(List<OreCheckBox> boxes) => [.. Enumerable.Range(0, boxes.Count).Where(i => boxes[i].Enabled && boxes[i].Checked)];

    private void TickAll(List<OreCheckBox> boxes, bool on)
    {
        if (_changing) return;
        _changing = true;
        foreach (var box in boxes.Where(b => b.Enabled)) box.Checked = on;
        _changing = false;
        Check();
    }

    /// <summary>The boxes for all follow the others, and the line at the bottom says what is missing or who gets the message.</summary>
    private void Check()
    {
        if (_changing) return;
        _changing = true;
        _allChat.Checked = _chat.Any(b => b.Enabled) && _chat.All(b => !b.Enabled || b.Checked);
        _allDiscord.Checked = _discord.Any(b => b.Enabled) && _discord.All(b => !b.Enabled || b.Checked);
        _changing = false;
        var (chats, channels) = (InChat, ChannelsOf(_targets, OnDiscord));
        var says = DiscordWebhook.Announcement("say " + Message) != null; // not only spaces and colour codes
        _send.Enabled = says && chats.Count + channels.Count > 0;
        string Names(IEnumerable<int> of) => string.Join(", ", of.Select(i => _targets[i].Name));
        List<string> lines = [];
        if (chats.Count > 0) lines.Add(T("Game chat") + ": " + Names(chats));
        if (channels.Count > 0) lines.Add(T("Discord") + ": " + Names(OnDiscord) + (channels.Count < OnDiscord.Count ? "  ·  " + T("posted once in a channel they share") : ""));
        _where.Text = lines.Count == 0 ? T("Choose where to send it.") : string.Join("\n", lines);
    }

    /// <summary>Instances can share a webhook: each channel gets the message once, about all that were chosen and post there.</summary>
    public static IReadOnlyList<(string Webhook, IReadOnlyList<int> About)> ChannelsOf(IReadOnlyList<AnnounceTarget> targets, IEnumerable<int> chosen) =>
        [.. chosen.Where(i => targets[i].Webhook != null).GroupBy(i => targets[i].Webhook!).Select(g => (g.Key, (IReadOnlyList<int>)[.. g]))];

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        WindowPlacement.Center(this);
    }
}
