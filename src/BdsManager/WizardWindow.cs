namespace BdsManager;

/// <summary>
/// The New World and Delete World windows: a list of steps, where Edit unfolds the choices of a step. Once it starts, the same
/// steps stay where they are, under a progress bar, and each shows how far it is and what came of it. A step that isn't
/// necessary stays too, with a dash. The window is as high as what it shows.
/// </summary>
/// <typeparam name="TStage">What is done one after the other. A step of the list can take several stages.</typeparam>
internal abstract class WizardWindow<TStage> : OreForm where TStage : struct, Enum
{
    protected const int TextWidth = 620;
    protected const string Dot = "  ·  ";

    private readonly LiveScrollPanel _scroller = new() { Dock = DockStyle.Fill };
    private readonly TableLayoutPanel _page = Stack(), _list = Stack();
    private readonly SetupProgress _bar = new() { Dock = DockStyle.Fill, Margin = new Padding(2, 0, 2, 10), Visible = false };
    private readonly List<string> _noted = [];
    private IReadOnlyList<SetupStep> _steps = [];
    private IReadOnlyDictionary<TStage, SetupStep> _stages = new Dictionary<TStage, SetupStep>();
    private List<TStage> _order = [];
    private TStage? _stage;

    protected readonly Label Heading = new() { AutoSize = true, MaximumSize = new Size(700, 0), UseMnemonic = false, Font = Ore.Title, Margin = new Padding(2, 0, 2, 6) };
    protected readonly Label Intro = new() { AutoSize = true, MaximumSize = new Size(700, 0), UseMnemonic = false, Margin = new Padding(2, 0, 2, 10) };
    protected readonly OreButton Cancel = new() { Text = T("Cancel"), AutoSize = true };

    /// <summary>Starts the server at the end, if it is offered. The window is closed then.</summary>
    protected readonly OreButton StartButton = new() { Text = T("Start Server"), AutoSize = true, Kind = ButtonKind.Primary, Visible = false };
    /// <summary>Left of Continue, while a step after the first one is open: opens the step before it.</summary>
    protected readonly OreButton PreviousButton = new() { Text = T("Back"), AutoSize = true, Visible = false, AccessibleDescription = T("Open the step before this one") };

    /// <summary>It is being done, so the window can't be closed.</summary>
    public bool Working { get; private set; }

    /// <summary>"Run in Background" is offered while it works: the window hides, and the work goes on.</summary>
    protected bool CanRunInBackground { get; set; }

    /// <summary>It was sent to the background at least once. While it is hidden, BDS Manager tells how it ends.</summary>
    public bool InBackground { get; private set; }

    /// <summary>"Run in Background" was clicked: the window has hidden itself.</summary>
    public event Action? RanInBackground;

    /// <summary>How far the work is, over all its steps.</summary>
    public int Percent => _bar.Percent;

    /// <summary>What it is doing, as its heading says: "Deleting "Survival Island"".</summary>
    public string WorkHeading => Heading.Text;

    /// <summary>It offers to start the server, now that it has ended.</summary>
    public bool OffersStart => StartButton.Visible;

    private bool _toBackground; // the dialog ends because it goes to the background, not because it was closed

    private readonly OreButton _backgroundButton = new() { Text = T("Run in Background"), AutoSize = true, Visible = false };

    /// <summary>It ended, and well.</summary>
    public bool Succeeded { get; private set; }

    /// <summary>Start Server was clicked at the end.</summary>
    public bool StartWanted { get; private set; }

    /// <param name="steps">The list of steps.</param>
    /// <param name="stages">The step that each stage belongs to.</param>
    /// <param name="onTop">Shown above the steps.</param>
    /// <param name="above">Shown above the buttons.</param>
    protected void Build(string title, Icon icon, IReadOnlyList<SetupStep> steps, IReadOnlyDictionary<TStage, SetupStep> stages, Control? onTop, Control[] above, OreButton go)
    {
        (_steps, _stages) = (steps, stages);
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = title;
        Icon = icon;
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual; // see OnLoad
        ClientSize = new Size(760, 620);
        MinimumSize = new Size(700, 320);

        foreach (var step in steps)
        {
            step.Toggled += s => Toggle(s);
            _list.Controls.Add(step);
        }
        _page.Dock = DockStyle.Top;
        _page.Padding = new Padding(16, 14, 16, 4);
        _page.Controls.AddRange([Heading, Intro]);
        if (onTop != null) _page.Controls.Add(onTop);
        _page.Controls.AddRange([_bar, _list]);
        _scroller.Controls.Add(_page);

        Cancel.Anchor = AnchorStyles.Right;
        var left = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
        left.Controls.AddRange([PreviousButton, go, StartButton]);
        var footer = new TableLayoutPanel { Dock = DockStyle.Bottom, ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(12, 8, 12, 10) };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (var i = 0; i < above.Length; i++)
        {
            footer.Controls.Add(above[i], 0, i);
            footer.SetColumnSpan(above[i], 2);
        }
        footer.Controls.Add(left, 0, above.Length);
        // At the right: Run in Background (while it works, where it is offered), then Cancel or Close.
        var right = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty, Anchor = AnchorStyles.Right };
        right.Controls.AddRange([_backgroundButton, Cancel]);
        footer.Controls.Add(right, 1, above.Length);
        Controls.Add(_scroller);
        Controls.Add(footer);
        Intro.TextChanged += (_, _) => Intro.Visible = Intro.Text.Length > 0; // no empty line
        Cancel.Click += (_, _) => Close();
        _backgroundButton.Click += (_, _) =>
        {
            if (!Working) return;
            InBackground = true;
            // Shown as a dialog, the dialog ends (the main window can be used again), but the window isn't disposed and
            // the work goes on. Shown again from the notice, it is a window of its own, and only hides.
            if (Modal)
            {
                _toBackground = true;
                DialogResult = DialogResult.Cancel;
            }
            else Hide();
            RanInBackground?.Invoke();
        };
        StartButton.Click += (_, _) =>
        {
            StartWanted = true;
            Close();
        };
        ResumeLayout(performLayout: true);
    }

    // ───────────────────────────── Parts ─────────────────────────────

    protected static TableLayoutPanel Stack()
    {
        var stack = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Margin = Padding.Empty };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return stack;
    }

    protected static OreCheckBox Switch(string text) => new() { Text = text, AutoSize = true, Switch = true };

    protected static OreRadioButton Option(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(3, 4, 3, 2) };

    protected static Label Note(string text, Color? colour = null) =>
        new() { Text = text, AutoSize = true, MaximumSize = new Size(TextWidth, 0), ForeColor = colour ?? Ore.Muted, UseMnemonic = false, Margin = new Padding(3, 2, 3, 4) };

    /// <summary>A choice: its name, the control and what it does.</summary>
    protected static void Add(SetupStep step, string label, Control input, string? note = null)
    {
        if (input is not (CheckBox or RadioButton)) input.AccessibleName = label; // those say what they are for themselves
        if (input is OreChoice or OreComboBox or OreTextBox { Width: > 300 }) input.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        step.Body.Controls.Add(new Label { Text = label, AutoSize = true, Font = Ore.Label, Margin = new Padding(3, 8, 3, 2), UseMnemonic = false });
        step.Body.Controls.Add(input);
        if (note != null) step.Body.Controls.Add(Note(note));
    }

    // ───────────────────────────── The choices ─────────────────────────────

    /// <summary>Shows the list of steps, with everything as it was chosen.</summary>
    protected void ShowSteps()
    {
        Working = false;
        _bar.Visible = false;
        foreach (var step in _steps) step.Locked = false;
        (Cancel.Text, Cancel.Enabled) = (T("Cancel"), true);
        FitHeight();
    }

    /// <summary>A step was unfolded.</summary>
    protected virtual void Opened(SetupStep step) { }

    /// <summary>A step was unfolded or folded again.</summary>
    protected virtual void StepsToggled() { }

    /// <summary>The step that is unfolded.</summary>
    protected SetupStep? OpenStep => _steps.FirstOrDefault(s => s.Open);

    /// <param name="top">Leaves the window scrolled to the very top, so what is above the steps is in view too, as when it opens.</param>
    protected void Toggle(SetupStep step, bool top = false)
    {
        if (step.Locked || !step.Edit.Enabled) return; // there is nothing to choose
        var open = !step.Open;
        SuspendLayout();
        foreach (var other in _steps) other.Open = other == step && open;
        ResumeLayout(performLayout: true);
        FitHeight();
        StepsToggled();
        if (!open)
        {
            _scroller.AutoScrollPosition = Point.Empty; // all the steps, from the top
            return;
        }
        Opened(step);
        step.Body.SelectNextControl(null, forward: true, tabStopOnly: true, nested: true, wrap: false);
        _scroller.AutoScrollPosition = Point.Empty; // what follows is from the top
        if (top) return;
        _scroller.AutoScrollPosition = new Point(0, _scroller.PointToClient(step.PointToScreen(Point.Empty)).Y - LogicalToDeviceUnits(8));
    }

    /// <summary>
    /// How high the inside of the window always is, at 96 dpi, with what is more scrolled to. Null for a window that is
    /// as high as what it shows.
    /// </summary>
    protected virtual int? FixedClientHeight => null;

    /// <summary>Makes the window as high as what it shows, so there is no empty space; what doesn't fit on the screen can be scrolled to.</summary>
    protected void FitHeight()
    {
        if (!IsHandleCreated) return;
        PerformLayout();
        var area = Screen.FromControl(this).WorkingArea;
        var wanted = FixedClientHeight is { } set ? Height - ClientSize.Height + LogicalToDeviceUnits(set) + (Controls.OfType<TitleStrip>().FirstOrDefault()?.Height ?? 0) // the strip on top comes on top of it
            : Height + _page.Height - _scroller.ClientSize.Height;
        Height = Math.Min(wanted, area.Height);
        if (Bottom > area.Bottom) Top = Math.Max(area.Top, area.Bottom - Height);
    }

    // ───────────────────────────── At work ─────────────────────────────

    /// <param name="stages">What there is to do this time, in its order.</param>
    protected void ShowProgress(IEnumerable<TStage> stages, string heading, string intro)
    {
        Working = true;
        _stage = null;
        _order = [.. stages];
        _noted.Clear();
        (Heading.Text, Heading.ForeColor, Intro.Text) = (heading, Ore.Text, intro);
        (Intro.Font, Intro.ForeColor) = (Ore.Body, Ore.Text); // not the subheading of the choices
        SuspendLayout();
        foreach (var step in _steps)
        {
            step.Locked = true;
            step.Show(_order.Any(s => _stages[s] == step) ? SetupState.Waiting : SetupState.Skipped, step.Summary); // what was chosen stays there to read
        }
        _bar.Visible = true;
        ResumeLayout(performLayout: true);
        (Cancel.Text, Cancel.Enabled) = (T("Close"), false);
        _backgroundButton.Visible = CanRunInBackground;
        _bar.Start(_steps.Count);
        _scroller.AutoScrollPosition = Point.Empty;
        FitHeight();
    }

    /// <summary>The step of a stage, its place in the list, and which of the stages of that step it is.</summary>
    private (SetupStep Step, int Place, int Part, int Parts) Find(TStage stage)
    {
        var step = _stages[stage];
        var parts = _order.Where(s => _stages[s] == step).ToList();
        return (step, _steps.ToList().IndexOf(step), parts.IndexOf(stage), parts.Count);
    }

    /// <param name="text">What is being done; blank leaves what the step says.</param>
    public void Begin(TStage stage, string text = "")
    {
        if (!_order.Contains(stage)) return;
        _stage = stage;
        var (step, place, part, parts) = Find(stage);
        step.Show(SetupState.Working, text.Length > 0 ? text : step.Summary);
        _bar.Begin(place, step.Title);
        _bar.Part(part * 100 / parts);
    }

    /// <summary>What goes on in the step that is being done.</summary>
    public void Status(string text, int? percent = null)
    {
        if (!Working || _stage is not { } stage) return;
        var (step, _, part, parts) = Find(stage);
        step.Show(SetupState.Working, text);
        if (percent is { } done) _bar.Part((part * 100 + done) / parts);
    }

    /// <summary>A stage is done. Its step is too, unless another stage of it follows.</summary>
    /// <param name="text">What came of it; blank leaves what the step says.</param>
    public void End(TStage stage, string text = "", SetupState state = SetupState.Done)
    {
        if (!_order.Contains(stage)) return;
        var (step, place, part, parts) = Find(stage);
        var last = part == parts - 1;
        var goesOn = !last && _stages[_order[_order.IndexOf(stage) + 1]] == step; // the rest of it may also come after another step
        step.Show(goesOn ? SetupState.Working : state, text.Length > 0 ? text : step.Summary);
        if (last) _bar.End(place);
        else _bar.Part((part + 1) * 100 / parts);
        _stage = null;
    }

    /// <summary>Something the user should know at the end; the rest is done all the same.</summary>
    public void Warn(TStage stage, string text, string note)
    {
        End(stage, text, SetupState.Warning);
        _noted.Add(note);
    }

    /// <param name="canStart">Offer to start the server.</param>
    public void Succeed(string heading, string text, bool canStart = false) => Finish(heading, text, canStart, succeeded: true);

    /// <summary>It stopped at the step that was being done.</summary>
    public void Fail(string heading, string text)
    {
        foreach (var step in _steps)
        {
            if (step.State == SetupState.Working) step.Show(SetupState.Failed, T("Failed"));
            else if (step.State == SetupState.Waiting) step.Show(SetupState.Skipped, step.Summary);
        }
        Finish(heading, text, canStart: false, succeeded: false);
    }

    private void Finish(string heading, string text, bool canStart, bool succeeded)
    {
        Working = false;
        Succeeded = succeeded;
        (Heading.Text, Heading.ForeColor) = (heading, succeeded ? Ore.Green : Ore.Red);
        Intro.Text = string.Join("\n\n", _noted.Prepend(text));
        _bar.Finish(succeeded);
        StartButton.Visible = canStart;
        _backgroundButton.Visible = false;
        Cancel.Enabled = true;
        FitHeight();
        (canStart ? StartButton : Cancel).Focus();
    }

    /// <summary>Escape closes the window. Enter is no shortcut for starting it.</summary>
    protected override bool ProcessDialogKey(Keys keyData)
    {
        if (keyData != Keys.Escape) return base.ProcessDialogKey(keyData);
        Close();
        return true;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_toBackground) _toBackground = false; // leaves the dialog; the work goes on
        else if (Working && e.CloseReason is CloseReason.UserClosing or CloseReason.None) e.Cancel = Working;
        base.OnFormClosing(e);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        FitHeight();
        WindowPlacement.Center(this); // over BDS Manager, or mid-screen when it's in the tray
    }
}
