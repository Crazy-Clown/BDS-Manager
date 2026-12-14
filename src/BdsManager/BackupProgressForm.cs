namespace BdsManager;

/// <summary>
/// The window shown over BDS Manager while a backup the user started is running: the current step, a progress bar,
/// how much is done, the file being handled, and a Cancel button. Progress can be reported from any thread; the
/// window shows the latest value on a short timer.
/// </summary>
public sealed class BackupProgressForm : Form, IProgress<BackupProgress>
{
    private readonly Label _step = new() { AutoSize = true, Font = new Font(SystemFonts.MessageBoxFont!, FontStyle.Bold) };
    private readonly Label _note = new()
    {
        AutoSize = true,
        ForeColor = SystemColors.GrayText,
        MaximumSize = new Size(480, 0),
        Margin = new Padding(3, 0, 3, 8),
    };
    private readonly ProgressBar _bar = new() { Size = new Size(480, 24), Minimum = 0, Maximum = 100, Style = ProgressBarStyle.Marquee };
    private readonly Label _counter = new() { AutoSize = true };
    private readonly Label _file = new() { AutoSize = false, AutoEllipsis = true, Size = new Size(480, 20), ForeColor = SystemColors.GrayText };
    private readonly Button _cancel = new() { Text = "Cancel", AutoSize = true, Anchor = AnchorStyles.Right };
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 80 };
    private readonly Action<BackupProgress>? _mirror;
    private readonly object _gate = new();
    private BackupProgress? _latest;
    private bool _allowClose;

    /// <param name="cancel">Called when the user clicks Cancel.</param>
    public BackupProgressForm(string world, string note, Icon icon, Action cancel, Action<BackupProgress>? mirror = null)
        : this($"Backing up \"{world}\"", "Starting the backup…", note, icon, cancel, mirror)
    {
    }

    /// <summary>A progress window for other work (such as importing add-ons). Without <paramref name="cancel"/> there is no Cancel button.</summary>
    public BackupProgressForm(string title, string firstStep, string note, Icon icon, Action? cancel, Action<BackupProgress>? mirror = null)
    {
        _mirror = mirror;
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = title;
        Icon = icon;
        Font = SystemFonts.MessageBoxFont;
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
        layout.Controls.Add(_step);
        layout.Controls.Add(_note);
        layout.Controls.Add(_bar);
        layout.Controls.Add(_counter);
        layout.Controls.Add(_file);
        if (cancel != null) layout.Controls.Add(_cancel);
        Controls.Add(layout);
        ResumeLayout(performLayout: true);

        _cancel.Click += (_, _) =>
        {
            _cancel.Enabled = false;
            _step.Text = "Cancelling…";
            cancel?.Invoke();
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
        _step.Text = progress.Step + "…";
        if (progress.Total > 0)
        {
            _bar.Style = ProgressBarStyle.Continuous;
            _bar.Value = progress.Percent;
            _counter.Text = $"{FormatBytes(progress.Done)} of {FormatBytes(progress.Total)}  ·  {progress.Percent}%";
        }
        else
        {
            _bar.Style = ProgressBarStyle.Marquee;
            _counter.Text = "";
        }
        _file.Text = progress.File ?? "";
        _mirror?.Invoke(progress);
    }

    private static string FormatBytes(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):N2} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):N1} MB",
        >= 1L << 10 => $"{bytes / 1024.0:N0} KB",
        _ => $"{bytes} bytes",
    };

    /// <summary>Closes the window once the work has finished (it can't be closed any other way).</summary>
    public void Finish()
    {
        _allowClose = true;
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
        base.OnFormClosed(e);
    }
}
