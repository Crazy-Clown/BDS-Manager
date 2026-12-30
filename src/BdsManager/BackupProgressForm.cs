namespace BdsManager;

/// <summary>
/// The window shown over BDS Manager while a backup the user started is running: the current step, a progress bar,
/// how much is done, the file being handled, and a Cancel button. Progress can be reported from any thread; the
/// window shows the latest value on a short timer.
/// </summary>
public sealed class BackupProgressForm : OreForm, IProgress<BackupProgress>
{
    // Long steps ("Copying "…" to the server's resource_packs folder") wrap at the width of the window instead of widening it.
    private readonly Label _step = new() { AutoSize = true, Font = Ore.Heading, MaximumSize = new Size(480, 0), UseMnemonic = false };
    private readonly Label _note = new()
    {
        AutoSize = true,
        ForeColor = Ore.Muted,
        MaximumSize = new Size(480, 0),
        Margin = new Padding(3, 0, 3, 8),
    };
    private readonly OreProgressBar _bar = new() { Size = new Size(480, 22), Style = ProgressBarStyle.Marquee };
    private readonly Label _counter = new() { AutoSize = true };
    private readonly Label _file = new() { AutoSize = false, AutoEllipsis = true, Size = new Size(480, 20), ForeColor = Ore.Muted };
    private readonly OreButton _cancel = new() { Text = T("Cancel"), AutoSize = true };
    private readonly OreButton _background = new() { Text = T("Run in Background"), AutoSize = true };
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 80 };
    private readonly Action<BackupProgress>? _mirror;
    private readonly object _gate = new();
    private BackupProgress? _latest;

    /// <summary>The last progress shown: for the notice at the top of the main window while it runs in the background.</summary>
    public BackupProgress? Shown { get; private set; }

    /// <summary>"Run in Background" was clicked: the window has hidden itself.</summary>
    public event Action? RanInBackground;
    private bool _allowClose;

    /// <summary>A progress window for other work (such as importing add-ons). Without <paramref name="cancel"/> there is no Cancel button.</summary>
    public BackupProgressForm(string title, string firstStep, string note, Icon icon, Action? cancel, Action<BackupProgress>? mirror = null,
        (string Name, Color Colour)? instance = null, string[]? picture = null, bool canRunInBackground = false)
    {
        _mirror = mirror;
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = title;
        Icon = icon;
        _file.Height = TextRenderer.MeasureText("Ag", Font).Height + 6; // AutoEllipsis hides text that doesn't fit
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ControlBox = false; // use Cancel, so the backup is always stopped cleanly
        MinimizeBox = MaximizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual; // see OnLoad
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Padding = new Padding(16, 14, 16, 12) };
        _note.Text = note;
        _step.Text = firstStep;
        // With steps that can take two lines, two are kept free from the start, so the window doesn't grow and shrink as they change.
        if (canRunInBackground) _step.MinimumSize = new Size(0, TextRenderer.MeasureText("Ag\nAg", _step.Font).Height);
        if (instance is { } about) layout.Controls.Add(new InstanceMark(about.Name, about.Colour) { Size = new Size(480, InstanceMark.MarkHeight), Margin = new Padding(3, 0, 3, 10) });
        layout.Controls.Add(_step);
        layout.Controls.Add(_note);
        layout.Controls.Add(_bar);
        layout.Controls.Add(_counter);
        layout.Controls.Add(_file);
        if (cancel != null || canRunInBackground)
        {
            var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Anchor = AnchorStyles.Right, Margin = Padding.Empty };
            if (canRunInBackground) buttons.Controls.Add(_background);
            if (cancel != null) buttons.Controls.Add(_cancel);
            layout.Controls.Add(buttons);
        }
        Controls.Add(layout);
        ResumeLayout(performLayout: true);
        if (instance == null) TitleStrip.OnTopOf(this, picture ?? OreIcons.Backups);

        _cancel.Click += (_, _) =>
        {
            _cancel.Enabled = false;
            _step.Text = T("Cancelling…");
            cancel?.Invoke();
        };
        _background.Click += (_, _) =>
        {
            Hide();
            RanInBackground?.Invoke();
        };
        _timer.Tick += (_, _) => Flush();
        _timer.Start();
    }

    public void Report(BackupProgress value)
    {
        lock (_gate) _latest = value;
    }

    private void Flush()
    {
        BackupProgress? value;
        lock (_gate) { value = _latest; _latest = null; }
        if (value is not { } progress || !_cancel.Enabled) return;
        Shown = progress;
        _step.Text = progress.Step + "…";
        if (progress.Total > 0)
        {
            _bar.Style = ProgressBarStyle.Continuous;
            _bar.Value = progress.Percent;
            _counter.Text = T($"{FormatBytes(progress.Done)} of {FormatBytes(progress.Total)}  ·  {progress.Percent}%");
        }
        else
        {
            _bar.Style = ProgressBarStyle.Marquee;
            _counter.Text = "";
        }
        _file.Text = progress.File ?? "";
        _mirror?.Invoke(progress);
    }

    internal static string FormatBytes(long bytes) => bytes switch
    {
        >= 1L << 30 => T($"{bytes / (double)(1L << 30):N2} GB"),
        >= 1L << 20 => T($"{bytes / (double)(1L << 20):N1} MB"),
        >= 1L << 10 => T($"{bytes / 1024.0:N0} KB"),
        _ => T($"{bytes} bytes"),
    };

    private Form? _locked;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool EnableWindow(IntPtr window, bool enable);

    /// <summary>Shows it over a window that can't be used until the work has finished, and is blurred for as long.</summary>
    public void ShowOver(Form window)
    {
        EnableWindow(window.Handle, false);
        _locked = window;
        Show(window);
    }

    private void Unlock()
    {
        if (_locked is { IsDisposed: false, IsHandleCreated: true } window) EnableWindow(window.Handle, true);
        _locked = null;
    }

    /// <summary>Closes the window once the work has finished (it can't be closed any other way).</summary>
    public void Finish()
    {
        _allowClose = true;
        Unlock(); // before it goes, or Windows would bring another program to the front
        Close();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        WindowPlacement.Center(this); // over BDS Manager, or mid-screen when it's in the tray
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_allowClose && e.CloseReason == CloseReason.UserClosing) e.Cancel = true;
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _timer.Dispose();
        Unlock();
        base.OnFormClosed(e);
    }
}
