namespace BdsManager;

/// <summary>A backup that is being made. Its progress can be reported from any thread.</summary>
internal sealed class BackupActivity(string instance, Color colour, string world, string type, Action cancel) : IProgress<BackupProgress>
{
    private readonly object _gate = new();
    private BackupProgress? _latest;

    public string Instance { get; } = instance;
    public Color Colour { get; } = colour;
    public string World { get; } = world;
    /// <summary>"Incremental backup  ·  while the server runs".</summary>
    public string Type { get; } = type;

    public bool Cancelling { get; private set; }
    /// <summary>As many backups as may run at once are running: this one starts when another has ended.</summary>
    public bool Waiting { get; set; }
    /// <summary>What it ended with; null while it runs.</summary>
    public string? Result { get; private set; }
    public DateTime Ended { get; private set; }

    public BackupProgress? Latest { get { lock (_gate) return _latest; } }
    public int Percent => Result != null ? 100 : Latest is { Total: > 0 } progress ? progress.Percent : 0;

    public void Report(BackupProgress value)
    {
        lock (_gate) _latest = value;
    }

    public void Cancel()
    {
        if (Cancelling || Result != null) return;
        Cancelling = true;
        cancel();
    }

    public void Finish(string result) => (Result, Ended) = (result, DateTime.Now);
}

/// <summary>One backup in the window of active backups, in the colour of its instance.</summary>
internal sealed class BackupCard : Control
{
    public const int CardHeight = 138, CardWidth = 580;
    private const TextFormatFlags Line = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter;
    private readonly OreProgressBar _bar = new() { Style = ProgressBarStyle.Marquee };
    private readonly OreButton _cancel = new() { Text = T("Cancel"), AutoSize = true };
    private string _painted = "";

    public BackupActivity Backup { get; }

    public BackupCard(BackupActivity backup)
    {
        Backup = backup;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.ContainerControl, true);
        SetStyle(ControlStyles.Selectable, false);
        AccessibleRole = AccessibleRole.Grouping;
        _cancel.AccessibleName = T($"Cancel the backup of \"{backup.World}\"");
        _cancel.Click += (_, _) => { backup.Cancel(); Follow(); };
        Controls.AddRange([_bar, _cancel]);
        Follow();
    }

    private int U(int units) => LogicalToDeviceUnits(units);

    private string Step => Backup.Result ?? (Backup.Cancelling ? T("Cancelling…") : Backup.Waiting ? T("Waiting for another backup to finish…") : Backup.Latest is { } progress ? progress.Step + "…" : T("Starting the backup…"));

    private string Counter => Backup.Result == null && Backup.Latest is { Total: > 0 } progress
        ? T($"{BackupProgressForm.FormatBytes(progress.Done)} of {BackupProgressForm.FormatBytes(progress.Total)}  ·  {progress.Percent}%") : "";

    /// <summary>Shows how far it is now.</summary>
    public void Follow()
    {
        _bar.Style = Backup.Result != null || Backup.Latest is { Total: > 0 } ? ProgressBarStyle.Continuous : ProgressBarStyle.Marquee;
        if (_bar.Value != Backup.Percent) _bar.Value = Backup.Percent;
        _cancel.Enabled = !Backup.Cancelling && Backup.Result == null;
        var text = $"{Step}\n{Counter}\n{Backup.Latest?.File}";
        if (text == _painted) return;
        _painted = text;
        AccessibleName = $"{T($"Backing up \"{Backup.World}\"")}. {Backup.Instance}. {Backup.Type}. {Step} {Counter}";
        Invalidate();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        var size = _cancel.PreferredSize;
        _cancel.SetBounds(Width - U(12) - size.Width, U(14), size.Width, size.Height);
        _bar.SetBounds(U(14), U(88), Width - U(28), U(18));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Ore.Fill(g, Ore.FieldShade, ClientRectangle);
        Ore.Fill(g, Backup.Colour, 0, 0, Width, U(5));
        Ore.Frame(g, Ore.Outline, ClientRectangle, U(1));
        InstanceColours.Paint(g, Backup.Colour, new Rectangle(U(16), U(17), U(18), U(18)), U(1));
        var right = _cancel.Left - U(8);
        Ore.DrawText(g, Backup.Instance, Ore.Heading, new Rectangle(U(44), U(12), right - U(44), U(28)), Ore.Text, Line);
        Ore.DrawText(g, $"{Backup.World}  ·  {Backup.Type}", Ore.Body, new Rectangle(U(14), U(40), right - U(14), U(20)), Ore.Muted, Line);
        var counter = TextRenderer.MeasureText(Counter, Ore.Body, Size.Empty, TextFormatFlags.SingleLine).Width + U(4);
        Ore.DrawText(g, Step, Ore.BodyBold, new Rectangle(U(14), U(62), Width - U(34) - counter, U(22)), Backup.Result != null ? Ore.Green : Ore.Text, Line);
        Ore.DrawText(g, Counter, Ore.Body, new Rectangle(Width - U(14) - counter, U(62), counter, U(22)), Ore.Text, Line | TextFormatFlags.Right);
        Ore.DrawText(g, Backup.Result == null ? Backup.Latest?.File ?? "" : "", Ore.Body, new Rectangle(U(14), U(110), Width - U(28), U(20)), Ore.Muted, Line);
    }
}

/// <summary>
/// All backups that are running, each with its progress and a Cancel button. Run in Background hides it (it says Completed once they have all ended); the notice at the
/// top of the main window brings it back.
/// </summary>
internal sealed class ActiveBackupsWindow : OreForm
{
    private readonly List<BackupCard> _cards = [];
    private readonly Label _note = new()
    {
        AutoSize = true, ForeColor = Ore.Muted, UseMnemonic = false,
        Text = T("Players stay online while a world is backed up. You can go on using BDS Manager meanwhile."),
    };
    private readonly OreButton _hide = new() { Text = T("Run in Background"), AutoSize = true, Kind = ButtonKind.Primary };
    private bool _placed;

    public ActiveBackupsWindow(Icon icon)
    {
        AutoScaleMode = AutoScaleMode.None; // laid out in OnLayout for the scale of the screen
        Text = T("Active Backups");
        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Controls.AddRange([_note, _hide]);
        _hide.Click += (_, _) => Hide();
        AcceptButton = _hide;
    }

    private int U(int units) => LogicalToDeviceUnits(units);

    public void Show(IReadOnlyList<BackupActivity> backups)
    {
        if (!_cards.Select(c => c.Backup).SequenceEqual(backups))
        {
            SuspendLayout();
            foreach (var card in _cards.Where(c => !backups.Contains(c.Backup)).ToList())
            {
                _cards.Remove(card);
                card.Dispose();
            }
            foreach (var backup in backups.Where(b => _cards.All(c => c.Backup != b)))
            {
                var card = new BackupCard(backup);
                _cards.Add(card);
                Controls.Add(card);
            }
            ResumeLayout(performLayout: false);
            Fit();
        }
        foreach (var card in _cards) card.Follow();
        // Once every backup in it has ended, the button says so; it still hides the window.
        var text = _cards.Count > 0 && _cards.All(c => c.Backup.Result != null) ? T("Completed") : T("Run in Background");
        if (_hide.Text != text)
        {
            _hide.Text = text;
            Fit();
        }
    }

    private void Fit()
    {
        _note.MaximumSize = new Size(U(BackupCard.CardWidth) - _hide.PreferredSize.Width - U(16), 0);
        var y = U(14);
        foreach (var card in _cards)
        {
            card.SetBounds(U(14), y, U(BackupCard.CardWidth), U(BackupCard.CardHeight));
            y += card.Height + U(10);
        }
        var (note, hide) = (_note.PreferredSize, _hide.PreferredSize);
        var row = Math.Max(note.Height, hide.Height);
        _note.Location = new Point(U(14), y + (row - note.Height) / 2);
        _hide.SetBounds(U(14 + BackupCard.CardWidth) - hide.Width, y + (row - hide.Height) / 2, hide.Width, hide.Height);
        ClientSize = new Size(U(BackupCard.CardWidth + 28), y + row + U(14));
    }

    /// <summary>Shows the window over its owner, or brings it to the front.</summary>
    public void Open(Form owner)
    {
        if (!Visible)
        {
            _ = Handle; // so it knows the scale of the screen
            Fit();
            Show(owner);
            if (!_placed) WindowPlacement.Center(this);
            _placed = true;
        }
        Activate();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e) { base.OnDpiChanged(e); Fit(); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape) Hide();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true; // the backups go on; Cancel stops one
            Hide();
        }
        base.OnFormClosing(e);
    }
}

/// <summary>The notice in the header while backups are running: the colours of the instances, what is saved, and how far it is.</summary>
internal sealed class BackupNotice : Button
{
    private List<Color> _colours = [];
    private int _percent;
    private bool _hover;

    public BackupNotice()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        FlatStyle = FlatStyle.Flat;
        Font = Ore.BodyBold;
        Cursor = Cursors.Hand;
        Visible = false;
        AccessibleDescription = T("Show the active backups");
    }

    private int U(int units) => LogicalToDeviceUnits(units);

    public void Show(IReadOnlyList<BackupActivity> running)
    {
        if (running.Count > 0)
        {
            var (count, world) = (running.Count, running[0].World);
            _colours = [.. running.Select(b => b.Colour).Distinct().Take(6)];
            _percent = (int)running.Average(b => b.Percent);
            Text = (count == 1 ? T($"Backing up \"{world}\"") : T($"{count} backups running")) + $"  {_percent}%";
            var text = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
            Size = new Size(Math.Min(U(340), U(10) + _colours.Count * U(20) + text + U(16)), U(36));
        }
        Visible = running.Count > 0;
        Invalidate();
    }

    /// <summary>The same notice for other work that runs in the background, such as an import of add-ons. Without a colour it is hidden.</summary>
    public void ShowWork(Color? colour, string text, int percent)
    {
        if (colour is { } shown)
        {
            _colours = [shown];
            _percent = Math.Clamp(percent, 0, 100);
            Text = $"{text}  {_percent}%";
            var width = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
            Size = new Size(Math.Min(U(340), U(10) + U(20) + width + U(16)), U(36));
        }
        Visible = colour != null;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var t = U(2);
        Ore.Fill(g, _hover ? Ore.PanelHover : Ore.Panel, ClientRectangle);
        Ore.Frame(g, Focused && KeyboardFocus.Shown ? Ore.Focus : Ore.Outline, ClientRectangle, t);
        var inner = Width - 2 * t;
        Ore.Fill(g, Ore.PanelDark, t, Height - t - U(4), inner, U(4));
        Ore.Fill(g, Ore.Green, t, Height - t - U(4), inner * _percent / 100, U(4));
        var x = U(10);
        foreach (var colour in _colours)
        {
            InstanceColours.Paint(g, colour, new Rectangle(x + U(1), (Height - U(16)) / 2, U(12), U(12)), U(1));
            x += U(20);
        }
        Ore.DrawText(g, Text, Font, new Rectangle(x, 0, Width - x - U(6), Height - U(4)), Ore.Text,
            TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
}
