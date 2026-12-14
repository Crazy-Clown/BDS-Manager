namespace BdsManager;

/// <summary>
/// A small window shown while an update is installed: the current step, a progress bar, a file counter and the file
/// being handled. Progress can be reported from any thread; the window shows the latest value on a short timer.
/// </summary>
public sealed class InstallProgressForm : Form, IProgress<InstallProgress>
{
    private const int StepCount = 3;

    private readonly Label _step = new() { AutoSize = true, Font = new Font(SystemFonts.MessageBoxFont!, FontStyle.Bold) };
    private readonly ProgressBar _bar = new() { Size = new Size(480, 24), Minimum = 0, Maximum = 100 };
    private readonly Label _counter = new() { AutoSize = true };
    private readonly Label _file = new()
    {
        AutoSize = false,
        AutoEllipsis = true,
        Size = new Size(480, 20),
        ForeColor = SystemColors.GrayText,
    };
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 50 };
    private readonly Action<InstallProgress>? _mirror;
    private readonly object _gate = new();
    private InstallProgress? _latest;

    public InstallProgressForm(string version, Icon icon, Action<InstallProgress>? mirror = null)
    {
        _mirror = mirror;
        Text = $"Installing Bedrock Dedicated Server {version}";
        Icon = icon;
        Font = SystemFonts.MessageBoxFont;
        _file.Height = TextRenderer.MeasureText("Ag", Font).Height + 6; // AutoEllipsis hides text that doesn't fit
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ControlBox = false; // the install can't be stopped half-way
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual; // see OnLoad
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Padding = new Padding(16, 14, 16, 12) };
        var note = new Label
        {
            AutoSize = true,
            Text = "Only files that changed are written. Your worlds and kept settings are not touched.",
            ForeColor = SystemColors.GrayText,
            MaximumSize = new Size(480, 0),
            Margin = new Padding(3, 0, 3, 8),
        };
        layout.Controls.Add(_step);
        layout.Controls.Add(note);
        layout.Controls.Add(_bar);
        layout.Controls.Add(_counter);
        layout.Controls.Add(_file);
        Controls.Add(layout);

        Display(new InstallProgress(InstallStage.Checking, 0, 0, null));
        _timer.Tick += (_, _) => Flush();
        _timer.Start();
    }

    public void Report(InstallProgress value)
    {
        lock (_gate) _latest = value;
    }

    /// <summary>Shows the latest reported progress right away (for example, just before the window closes).</summary>
    public void Flush()
    {
        InstallProgress? value;
        lock (_gate) { value = _latest; _latest = null; }
        if (value is { } progress) Display(progress);
    }

    private void Display(InstallProgress progress)
    {
        var number = (int)progress.Stage + 1;
        _step.Text = $"Step {number} of {StepCount}: {progress.StageText}…";
        _bar.Value = Math.Clamp(progress.Percent, 0, 100);
        _counter.Text = progress.Stage == InstallStage.Finishing || progress.Total == 0
            ? $"{progress.Percent}%"
            : $"{progress.Done:N0} of {progress.Total:N0} files  ·  {progress.Percent}%";
        _file.Text = progress.CurrentFile ?? "";
        _mirror?.Invoke(progress);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        WindowPlacement.Center(this); // over BDS Manager, or mid-screen when it's in the tray
    }
    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _timer.Dispose();
        base.OnFormClosed(e);
    }
}
