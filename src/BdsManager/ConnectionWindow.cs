namespace BdsManager;

/// <summary>
/// Tests the connection of a network adapter step by step. With new IP settings for it, sets those first, and puts the earlier
/// ones back if the connection doesn't work, unless the user keeps them.
/// </summary>
internal sealed class ConnectionWindow : OreForm
{
    private const int SecondsToDecide = 60;
    private readonly NetworkAdapter _adapter;
    private readonly IpSettings? _to;
    private readonly int _before; // steps before those of the test
    private readonly CheckList _steps;
    private readonly Label _result = new() { AutoSize = true, UseMnemonic = false, Font = Ore.BodyBold, MaximumSize = new Size(600, 0), Margin = new Padding(4, 10, 4, 6) };
    private readonly OreButton _close = new() { Text = T("Close"), AutoSize = true, Kind = ButtonKind.Primary };
    private readonly OreButton _back = new() { AutoSize = true, Kind = ButtonKind.Primary, Visible = false };
    private readonly OreButton _keep = new() { Text = T("Keep Anyway"), AutoSize = true, Kind = ButtonKind.Caution, Visible = false };
    private readonly OreButton _cancelTest = new() { Text = T("Cancel Test"), AutoSize = true, Visible = false };
    private readonly TableLayoutPanel _grid;
    private readonly CancellationTokenSource _closed = new();
    private CancellationTokenSource? _testing;
    private bool _cancelled; // the user ended the test early
    private TaskCompletionSource<bool>? _decision;
    private bool _changing; // the window stays until the settings are kept or put back

    /// <summary>What became of the new settings, for the log. Null if nothing was changed.</summary>
    public string? Outcome { get; private set; }

    public ConnectionWindow(NetworkAdapter adapter, IpSettings? to, Icon icon)
    {
        (_adapter, _to, _before) = (adapter, to, to == null ? 0 : 2);
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = to == null ? T("Connection Test") : T("New IP Settings");
        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual; // see OnLoad
        ClientSize = new Size(640, 400);
        BackColor = Ore.Panel;

        _steps = new CheckList([.. to == null ? Array.Empty<string>() : [T("The new address is free"), T("Windows has the new settings")], .. ConnectionTest.Steps()]);
        var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, FlowDirection = FlowDirection.RightToLeft, Anchor = AnchorStyles.Right, Margin = new Padding(0, 8, 0, 0) };
        buttons.Controls.AddRange([_close, _back, _keep, _cancelTest]);
        _grid = new TableLayoutPanel { ColumnCount = 1, Dock = DockStyle.Fill, Padding = new Padding(14, 10, 14, 10) };
        _grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var control in new Control[]
                 {
                     new Label { Text = adapter.Name, Font = Ore.Heading, AutoSize = true, UseMnemonic = false, Margin = new Padding(4, 0, 3, 0) },
                     new Label { Text = adapter.Description, ForeColor = Ore.Muted, AutoSize = true, UseMnemonic = false, Margin = new Padding(6, 0, 3, 8) },
                     _steps, _result, buttons,
                 })
        {
            _grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _grid.Controls.Add(control);
        }
        Controls.Add(_grid);
        CancelButton = _close;
        _cancelTest.Click += (_, _) =>
        {
            _cancelled = true;
            _cancelTest.Enabled = false;
            _testing?.Cancel();
        };
        _close.Click += (_, _) => Close();
        _back.Click += (_, _) => _decision?.TrySetResult(false);
        _keep.Click += (_, _) => _decision?.TrySetResult(true);
        ResumeLayout(performLayout: true);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Say(T("Testing…"), Ore.Muted);
        WindowPlacement.Center(this);
    }

    private void Fit() => ClientSize = new Size(ClientSize.Width, _grid.Top + _grid.GetPreferredSize(new Size(ClientSize.Width, 0)).Height);

    private void Say(string text, Color colour)
    {
        if (IsDisposed) return;
        (_result.Text, _result.ForeColor) = (text, colour);
        Fit();
    }

    private void Step(int step, StepState state, string detail)
    {
        if (IsDisposed) return;
        _steps.Set(step, state, detail);
        Fit();
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        try
        {
            if (_to == null)
            {
                var works = await TestAsync(null);
                if (_cancelled) Say(T("The test was cancelled."), Ore.Muted);
                else Say(works ? T("The connection works.") : T("The connection has a problem: see the red steps above."), works ? Ore.Green : Ore.Red);
            }
            else await ChangeAsync(_to);
        }
        catch (OperationCanceledException) { } // the window was closed
        catch (IOException ex)
        {
            Outcome ??= "may not be what was chosen: " + ex.Message;
            Say(ex.Message, Ore.Red);
        }
        finally
        {
            _changing = false;
            if (!IsDisposed)
            {
                _close.Visible = _close.Enabled = true;
                _back.Visible = _keep.Visible = false;
                Fit();
            }
        }
    }

    private async Task<bool> TestAsync(string? expected)
    {
        using var testing = _testing = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
        _cancelTest.Visible = true;
        try { return await ConnectionTest.RunAsync(_adapter.Id, expected, (step, state, detail) => { if (!_cancelled) Step(_before + step, state, detail); }, testing.Token); }
        catch (OperationCanceledException) when (_cancelled && !_closed.IsCancellationRequested)
        {
            _steps.EndEarly();
            return false;
        }
        finally
        {
            _testing = null;
            _cancelTest.Visible = false;
        }
    }

    private async Task ChangeAsync(IpSettings to)
    {
        _changing = true;
        _close.Enabled = false;
        var ip = to.Addresses.FirstOrDefault()?.Ip;
        if (_adapter is { Up: true, Ip: { } own } && ip != null && _adapter.Addresses.All(a => a.Ip != ip))
        {
            Step(0, StepState.Running, "");
            if (await Task.Run(() => NetworkAdapters.AskForDevice(ip, own)) is { } other && other != _adapter.Mac)
            {
                Step(0, StepState.Failed, T($"Another device ({other}) has {ip} already."));
                Say(T("Nothing was changed. Choose another address."), Ore.Red);
                return;
            }
            Step(0, StepState.Passed, ip);
        }
        else Step(0, StepState.Skipped, T("Not needed"));

        Step(1, StepState.Running, FirewallRules.IsAdministrator() ? "" : T("Windows asks for permission"));
        IpChange? change;
        try { change = await IpChange.StartAsync(_adapter, to); }
        catch (IOException ex)
        {
            Step(1, StepState.Failed, ex.Message);
            Say(T("The settings were not changed."), Ore.Red);
            Outcome = $"were not changed: {ex.Message}";
            return;
        }
        if (change == null)
        {
            Step(1, StepState.Skipped, T("Windows was not given permission"));
            Say(T("Nothing was changed."), Ore.Muted);
            return;
        }
        using (change)
        {
            Step(1, StepState.Passed, to.Dhcp ? "DHCP" : ip ?? "");
            var works = true;
            if (_adapter.Up) works = await TestAsync(ip);
            else
            {
                Step(_before, StepState.Skipped, T("It isn't connected, so it can't be tested."));
                for (var i = 1; i < ConnectionTest.Steps().Length; i++) Step(_before + i, StepState.Skipped, "");
            }
            var keep = works || await AskAsync();
            Say(keep ? T("Keeping the new settings…") : T("Putting the earlier settings back…"), Ore.Muted);
            await change.FinishAsync(keep);
            Outcome = keep ? works ? "were changed" : "were changed, although the connection test found a problem or was cancelled" : "were put back, because the connection test found a problem or was cancelled";
            Say(!keep ? T("The earlier settings are back.") : _cancelled ? T("The new settings are kept.") : !works ? T("The new settings are kept, although the test found a problem.")
                : _adapter.Up ? T("The connection works, and the new settings are kept.") : T("The new settings are kept."), works ? Ore.Green : Ore.Orange);
        }
    }

    /// <summary>Whether to keep settings that don't work. Without an answer they aren't: the user may be unable to reach this PC now.</summary>
    private async Task<bool> AskAsync()
    {
        _decision = new TaskCompletionSource<bool>();
        (_close.Visible, _back.Visible, _keep.Visible) = (false, true, true);
        _back.Text = T($"Go Back ({SecondsToDecide})");
        if (_cancelled) Say(T("The test was cancelled, so it isn't known if the new settings work. Go back to the earlier ones?"), Ore.Orange);
        else Say(T("The connection has a problem: see the red steps above. Go back to the earlier settings?"), Ore.Red);
        for (var left = SecondsToDecide; left > 0; left--)
        {
            _back.Text = T($"Go Back ({left})");
            if (await Task.WhenAny(_decision.Task, Task.Delay(1000)) == _decision.Task) break;
        }
        _back.Visible = _keep.Visible = false;
        return _decision.Task is { IsCompletedSuccessfully: true, Result: true };
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_changing && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            _decision?.TrySetResult(false);
        }
        base.OnFormClosing(e);
        if (!e.Cancel) _closed.Cancel();
    }
}

/// <summary>Steps with how each went: a mark, its name, and details underneath.</summary>
internal sealed class CheckList : Control
{
    private const TextFormatFlags Wrapped = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;
    private readonly (string Name, StepState State, string Detail)[] _steps;

    public CheckList(string[] names)
    {
        _steps = [.. names.Select(n => (n, StepState.Waiting, ""))];
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        Dock = DockStyle.Fill;
        AutoSize = true; // as high as its steps
        Margin = new Padding(4);
        AccessibleRole = AccessibleRole.StaticText;
    }

    public void Set(int step, StepState state, string detail)
    {
        _steps[step] = (_steps[step].Name, state, detail);
        AccessibleName = string.Join(". ", _steps.Select(s => $"{s.Name}: {s.State}{(s.Detail.Length > 0 ? ", " + s.Detail : "")}"));
        Parent?.PerformLayout(this, nameof(PreferredSize));
        Invalidate();
    }

    /// <summary>The steps that weren't done yet are left out.</summary>
    public void EndEarly()
    {
        for (var i = 0; i < _steps.Length; i++)
            if (_steps[i].State is StepState.Waiting or StepState.Running) Set(i, StepState.Skipped, "");
    }

    private int U(int units) => LogicalToDeviceUnits(units);

    public override Size GetPreferredSize(Size proposedSize) => new(U(300), Arrange(null, proposedSize.Width is > 0 and < 20000 ? proposedSize.Width : Width));

    protected override void OnPaint(PaintEventArgs e) => Arrange(e.Graphics, Width);

    private int Arrange(Graphics? g, int width)
    {
        if (g != null)
        {
            Ore.Fill(g, Ore.FieldShade, ClientRectangle);
            Ore.Frame(g, Ore.Outline, ClientRectangle, U(1));
        }
        var y = U(8);
        foreach (var (name, state, detail) in _steps)
        {
            var (mark, colour) = state switch
            {
                StepState.Passed => ("✔", Ore.Green), StepState.Failed => ("✖", Ore.Red), StepState.Running => ("►", Ore.Blue), _ => ("–", Ore.Faint),
            };
            var ink = state is StepState.Waiting or StepState.Skipped ? Ore.Faint : Ore.Text;
            if (g != null) Ore.DrawText(g, mark, Ore.BodyBold, new Rectangle(U(10), y + U(3), U(24), U(22)), colour, TextFormatFlags.NoPrefix | TextFormatFlags.HorizontalCenter);
            y += U(3);
            y += Say(name, Ore.BodyBold, ink);
            if (detail.Length > 0) y += Say(detail, Ore.Body, state == StepState.Failed ? Ore.Red : Ore.Muted);
            y += U(5);
        }
        return y + U(5);

        int Say(string text, Font font, Color colour)
        {
            var room = new Size(Math.Max(U(60), width - U(54)), int.MaxValue);
            var height = TextRenderer.MeasureText(text, font, room, Wrapped).Height;
            if (g != null) Ore.DrawText(g, text, font, new Rectangle(U(42), y, room.Width, height), colour, Wrapped);
            return height;
        }
    }
}
