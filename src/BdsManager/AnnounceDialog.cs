namespace BdsManager;

/// <summary>A running instance a message can be sent to.</summary>
/// <param name="Chat">Who would see it in the game chat.</param>
/// <param name="Public">The webhook of its public channel on Discord; null if it has none now.</param>
/// <param name="Private">The same for its private channel.</param>
internal sealed record AnnounceTarget(string Name, Color Colour, string Chat, string? Public, string? Private);

/// <summary>
/// The Announce button: a message for the players, and for which instances it is, each in its game chat, in its public channel
/// on Discord, in its private one, or several of these.
/// </summary>
internal sealed class AnnounceDialog : OreForm
{
    private const int MostRows = 8; // more of them scroll

    private readonly IReadOnlyList<AnnounceTarget> _targets;
    private readonly List<OreCheckBox> _chat = [], _public = [], _private = [];
    private readonly OreCheckBox _allChat = new() { AutoSize = true };
    private readonly OreCheckBox _allPublic = new() { AutoSize = true }, _allPrivate = new() { AutoSize = true };
    private readonly OreTextBox _message;
    private readonly OreButton _send = new() { Text = T("Send Announcement"), AutoSize = true, Kind = ButtonKind.Primary };
    private readonly Label _where = new() { AutoSize = true, MaximumSize = new Size(640, 0), UseMnemonic = false, ForeColor = Ore.Muted, Margin = new Padding(6, 8, 3, 0) };
    private bool _changing;

    public string Message => _message.Text.Trim();

    /// <summary>The places in the list of the instances whose game chat gets it.</summary>
    public IReadOnlyList<int> InChat => Ticked(_chat);

    /// <summary>The same for their public channels on Discord.</summary>
    public IReadOnlyList<int> OnPublic => Ticked(_public);

    /// <summary>The same for their private channels.</summary>
    public IReadOnlyList<int> OnPrivate => Ticked(_private);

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
        var (anyPublic, anyPrivate) = (targets.Any(t => t.Public != null), targets.Any(t => t.Private != null));
        var anyDiscord = anyPublic || anyPrivate;
        var privateColumn = anyPublic ? 4 : 3; // only the columns there is something to choose in
        // A table: one row for each instance, one column for each place a message can go, named at the top.
        var rows = new TableLayoutPanel { ColumnCount = 5, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty };
        foreach (var width in new[] { 34, 190, 150, 180, 180 }) rows.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, width));
        rows.Controls.Add(Heading(T("Game chat"), T("In the game")), 2, 0);
        if (anyPublic) rows.Controls.Add(Heading(T("Public channel"), T("On Discord, for your players")), 3, 0);
        if (anyPrivate) rows.Controls.Add(Heading(T("Private channel"), T("On Discord, for your admins")), privateColumn, 0);
        var top = 1;
        if (several)
        {
            _allChat.AccessibleName = T("Game chat of all instances");
            _allPublic.AccessibleName = T("Public channel of all instances");
            _allPrivate.AccessibleName = T("Private channel of all instances");
            rows.Controls.Add(Cell(new Label { Text = T("All running instances"), AutoSize = true, Font = Ore.BodyBold }), 1, top);
            rows.Controls.Add(Cell(_allChat), 2, top);
            if (anyPublic) rows.Controls.Add(Cell(_allPublic), 3, top);
            if (anyPrivate) rows.Controls.Add(Cell(_allPrivate), privateColumn, top);
            top++;
        }
        for (var i = 0; i < targets.Count; i++)
        {
            var target = targets[i];
            var chosen = first < 0 || i == first;
            var chat = new OreCheckBox { Text = target.Chat, Checked = chosen, AccessibleName = $"{target.Name}. {T("Game chat")}: {target.Chat}" };
            // The public channel is where the players read, so that one is chosen at first. The private one is for the admins.
            var open = new OreCheckBox { Enabled = target.Public != null, Checked = chosen && target.Public != null, AccessibleName = $"{target.Name}. {T("Discord")}: {T("Public channel")}" };
            var closed = new OreCheckBox { Enabled = target.Private != null, Checked = false, AccessibleName = $"{target.Name}. {T("Discord")}: {T("Private channel")}" };
            foreach (var box in new[] { chat, open, closed })
            {
                box.AutoSize = true;
                box.MaximumSize = new Size(144, 0);
                box.CheckedChanged += (_, _) => Check();
            }
            _chat.Add(chat);
            _public.Add(open);
            _private.Add(closed);
            rows.Controls.Add(Cell(new ColourSwatch { Colour = target.Colour, Enabled = false, TabStop = false }), 0, top + i);
            rows.Controls.Add(Cell(new Label { Text = target.Name, AutoSize = false, AutoEllipsis = true, Size = new Size(180, 24), TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false, Font = Ore.BodyBold }), 1, top + i);
            rows.Controls.Add(Cell(chat), 2, top + i);
            // Only what there is to choose: a channel without a webhook says so.
            if (anyPublic) rows.Controls.Add(Cell(target.Public != null ? open : NotSetUp()), 3, top + i);
            if (anyPrivate) rows.Controls.Add(Cell(target.Private != null ? closed : NotSetUp()), privateColumn, top + i);
        }
        _allChat.CheckedChanged += (_, _) => TickAll(_chat, _allChat.Checked);
        _allPublic.CheckedChanged += (_, _) => TickAll(_public, _allPublic.Checked);
        _allPrivate.CheckedChanged += (_, _) => TickAll(_private, _allPrivate.Checked);

        Control list = rows;
        if (targets.Count > MostRows)
        {
            list = new Panel { AutoScroll = true, Size = new Size(760, 340), Margin = Padding.Empty };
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
                ? T("Write to your players. Choose the instances the message is for, and where it appears: in their game chat, in their public channel on Discord, in their private one, or several of these.")
                : T("Write to your players. Choose where the message appears: in the game chat, in your public channel on Discord, in your private one, or several of these."),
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

    /// <summary>The top of a column: what it is, and under it for whom.</summary>
    private static Control Heading(string title, string about)
    {
        var stack = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(3, 0, 3, 6) };
        stack.Controls.Add(new Label { Text = title, AutoSize = true, UseMnemonic = false, Font = Ore.BodyBold, Margin = Padding.Empty });
        stack.Controls.Add(new Label { Text = about, AutoSize = true, MaximumSize = new Size(170, 0), UseMnemonic = false, ForeColor = Ore.Muted, Margin = Padding.Empty });
        return stack;
    }

    private static Label NotSetUp() => new() { Text = T("Not set up"), AutoSize = true, UseMnemonic = false, ForeColor = Ore.Muted };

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
        _allPublic.Checked = _public.Any(b => b.Enabled) && _public.All(b => !b.Enabled || b.Checked);
        _allPrivate.Checked = _private.Any(b => b.Enabled) && _private.All(b => !b.Enabled || b.Checked);
        _changing = false;
        var (chats, channels) = (InChat, ChannelsOf(_targets, OnPublic, OnPrivate));
        var says = DiscordWebhook.Announcement("say " + Message) != null; // not only spaces and colour codes
        _send.Enabled = says && chats.Count + channels.Count > 0;
        string Names(IEnumerable<int> of) => string.Join(", ", of.Select(i => _targets[i].Name));
        List<string> lines = [];
        if (chats.Count > 0) lines.Add(T("Game chat") + ": " + Names(chats));
        if (OnPublic.Count > 0) lines.Add(T("Public channel") + ": " + Names(OnPublic));
        if (OnPrivate.Count > 0) lines.Add(T("Private channel") + ": " + Names(OnPrivate));
        if (channels.Count < OnPublic.Count + OnPrivate.Count) lines.Add(T("A channel that several of these share gets the message once."));
        _where.Text = lines.Count == 0 ? T("Choose where to send it.") : string.Join("\n", lines);
    }

    /// <summary>
    /// Channels can have the same webhook, of one instance or of several: each webhook gets the message once, about all the
    /// instances that were chosen and post there.
    /// </summary>
    public static IReadOnlyList<(string Webhook, IReadOnlyList<int> About)> ChannelsOf(IReadOnlyList<AnnounceTarget> targets, IEnumerable<int> inPublic, IEnumerable<int> inPrivate) =>
    [
        .. inPublic.Select(i => (Webhook: targets[i].Public, Place: i)).Concat(inPrivate.Select(i => (Webhook: targets[i].Private, Place: i)))
            .Where(c => c.Webhook != null).GroupBy(c => c.Webhook!).Select(g => (g.Key, (IReadOnlyList<int>)[.. g.Select(c => c.Place).Distinct().Order()])),
    ];

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        WindowPlacement.Center(this);
    }
}
