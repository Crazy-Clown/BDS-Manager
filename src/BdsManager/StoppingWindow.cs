using System.Runtime.InteropServices;

namespace BdsManager;

/// <summary>Five dots that go up and down one after the other, like a wave: something is being worked on.</summary>
internal sealed class WaveDots : Control
{
    public const int Count = 5;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 30 };
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();

    public WaveDots()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        Size = new Size(200, 56);
        AccessibleRole = AccessibleRole.ProgressBar;
        _timer.Tick += (_, _) => Invalidate();
    }

    /// <summary>How high dot number <paramref name="dot"/> is at a time, from 0 (resting) to 1 (the top of its bounce). Each dot follows the one before it, and between two waves they all rest.</summary>
    public static double Lift(int dot, double seconds)
    {
        const double wave = 1.5, bounce = 0.6, apart = 0.13; // a wave every 1.5 s; a dot is up for 0.6 s, 0.13 s after the one before it
        var at = (seconds - dot * apart) % wave;
        if (at < 0) at += wave;
        return at >= bounce ? 0 : Math.Sin(at / bounce * Math.PI);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        _timer.Enabled = Visible && !IsDisposed;
    }

    /// <summary>Draws the five dots in the middle of an area, as they are at a time.</summary>
    /// <param name="size">How big a dot is; they are a little more than twice that apart, and go up by a little more than that.</param>
    public static void Paint(Graphics g, Rectangle area, int size, Color resting, Color up, double seconds)
    {
        var (step, rise) = (size * 13 / 6, size * 7 / 6);
        var before = g.SmoothingMode;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var left = area.X + (area.Width - ((Count - 1) * step + size)) / 2;
        var rest = area.Y + (area.Height - size) / 2 + rise / 2;
        for (var i = 0; i < Count; i++)
        {
            var lift = Lift(i, seconds);
            // Brighter on the way up, so the wave is seen even from the corner of the eye.
            using var brush = new SolidBrush(Blend(resting, up, lift));
            g.FillEllipse(brush, left + i * step, rest - (float)(lift * rise), size, size);
        }
        g.SmoothingMode = before;
    }

    /// <summary>How often it has been drawn: for a test that it keeps moving.</summary>
    internal int Painted => _painted;
    private volatile int _painted;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        _painted++;
        var (resting, up) = ColoursOn(BackColor, Ore.Text);
        Paint(g, ClientRectangle, LogicalToDeviceUnits(12), resting, up, _clock.Elapsed.TotalSeconds);
    }

    /// <summary>
    /// The colours of the dots on a background, in any theme: at the top of a bounce the wanted colour, or black or white
    /// if that stands out too little there; at rest the same, fainter, but never so faint that it is hard to see.
    /// </summary>
    public static (Color Resting, Color Up) ColoursOn(Color background, Color wanted)
    {
        var up = Contrast(wanted, background) >= 4.5 ? wanted
            : Contrast(Color.White, background) >= Contrast(Color.Black, background) ? Color.White : Color.Black;
        var resting = Blend(background, up, 0.62);
        return (Contrast(resting, background) >= 3 ? resting : up, up);
    }

    /// <summary>How far apart two colours are in brightness, from 1 (the same) to 21 (black on white).</summary>
    public static double Contrast(Color a, Color b)
    {
        static double Part(int value) { var s = value / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
        static double Light(Color c) => 0.2126 * Part(c.R) + 0.7152 * Part(c.G) + 0.0722 * Part(c.B);
        var (first, second) = (Light(a), Light(b));
        return (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);
    }

    private static Color Blend(Color from, Color to, double part) =>
        Color.FromArgb((int)(from.R + (to.R - from.R) * part), (int)(from.G + (to.G - from.G) * part), (int)(from.B + (to.B - from.B) * part));

    protected override void Dispose(bool disposing)
    {
        if (disposing) _timer.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>
/// Shown over the main window while the servers are stopped before BDS Manager closes: the window behind it is blurred and
/// cannot be used, and the dots say that it is being worked on. It has nothing to click: it goes when the servers have stopped.
/// <para>
/// The pop-up has a thread of its own, so the dots keep moving however busy the main window is, such as while many servers
/// write their last lines as they stop. Everything here is called on the main window's thread; the button is reported there too.
/// </para>
/// </summary>
internal sealed class StoppingWindow : IDisposable
{
    private readonly Form? _over;
    private readonly Point _centre; // without a window to be over
    private readonly int _steps;
    private readonly Icon _icon;
    private readonly string _title, _heading, _note;
    private readonly string? _button;
    private readonly SynchronizationContext? _main = SynchronizationContext.Current;
    private Popup? _popup;
    private IntPtr _overHandle;
    private bool _ended;

    [DllImport("user32.dll")]
    private static extern bool EnableWindow(IntPtr window, bool enable);

    /// <summary>The button was pressed, where there is one: the work goes on without this window.</summary>
    public event Action? ButtonPressed;

    public StoppingWindow(Form over, int servers, Icon icon)
        : this(over, icon, T("Stopping Servers"), T("Stopping all instances and running worlds."), T("BDS Manager closes when this is done.")) { }

    /// <summary>The same window for other work that takes a while, with a button if the work can go on without it.</summary>
    public StoppingWindow(Form over, Icon icon, string title, string heading, string note, string? button = null) =>
        (_over, _icon, _title, _heading, _note, _button) = (over, icon, title, heading, note, button);

    /// <summary>The same with a progress bar for a number of steps in place of the dots. See <see cref="Step"/>.</summary>
    public StoppingWindow(Form over, Icon icon, string title, string note, int steps) : this(over, icon, title, title, note) => _steps = steps;

    private StoppingWindow(Point centre, Icon icon, string title, string note, int steps) =>
        (_centre, _icon, _title, _heading, _note, _steps) = (centre, icon, title, title, note, steps);

    /// <summary>While BDS Manager opens again after the last step: on the screen until its window is.</summary>
    public static StoppingWindow? Opening { get; private set; }

    /// <summary>Goes on where the window with the steps was, which has closed with the BDS Manager before this one.</summary>
    /// <param name="place">From <see cref="Place"/>. Nothing is shown if it can't be read.</param>
    public static void ShowOpening(string? place, string title, string note, string step)
    {
        if (Opening != null || place?.Split(',') is not [var x, var y, var steps] || !int.TryParse(x, out var left) || !int.TryParse(y, out var top)
            || !int.TryParse(steps, out var count) || count is < 1 or > 20) return;
        var icon = Environment.ProcessPath is { } exe ? Icon.ExtractAssociatedIcon(exe) : null;
        Opening = new StoppingWindow(new Point(left, top), icon ?? SystemIcons.Application, title, note, count);
        Opening.Open();
        Opening.Step(count - 1, step);
    }

    public static void EndOpening()
    {
        Opening?.Done();
        Opening = null;
    }

    /// <summary>For <see cref="ShowOpening"/>: where the middle of the window is, and how many steps there are.</summary>
    public static string Place(Form over, int steps) => $"{over.Left + over.Width / 2},{over.Top + over.Height / 2},{steps}";

    /// <summary>It has steps, and stays on the screen until BDS Manager has closed.</summary>
    public bool HasSteps => _steps > 0;

    /// <summary>A step begins.</summary>
    /// <param name="step">Its number, from 0.</param>
    public void Step(int step, string text) => OnItsThread(popup => popup.Bar?.Begin(step, text));

    /// <summary>For tests: 0 keeps the pop-up off the screen while it works as usual.</summary>
    internal double Opacity { get; init; } = 1;

    /// <summary>How often its dots have been drawn, and its window: for tests.</summary>
    internal int DotsPainted => _popup?.Dots?.Painted ?? 0;
    internal string? BarText => _popup?.Bar?.AccessibleName;
    internal IntPtr PopupHandle { get; private set; }

    /// <summary>It is on the screen.</summary>
    public bool Shown => _popup is { IsShownNow: true } && !_ended;

    /// <summary>Opens it over the window, which is switched off the way it is for any pop-up: that is what blurs it. Returns once it is drawn.</summary>
    public void Open()
    {
        if (_popup != null || _ended) return;
        if (_over != null) EnableWindow(_overHandle = _over.Handle, false);
        // What the pop-up needs from the main window is read here, on its own thread.
        var (bounds, work) = _over != null ? (_over.Bounds, Screen.FromControl(_over).WorkingArea) : (new Rectangle(_centre, Size.Empty), Screen.FromPoint(_centre).WorkingArea);
        var (heading, body, bold) = ((Font)Ore.Heading.Clone(), (Font)Ore.Body.Clone(), (Font)Ore.BodyBold.Clone());
        var drawn = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            using var popup = new Popup(_overHandle, bounds, work, _icon, _title, _heading, _note, _button, _steps, heading, body, bold) { Opacity = Opacity };
            popup.Shown += (_, _) => { popup.Update(); PopupHandle = popup.Handle; drawn.Set(); };
            popup.ButtonPressed += () => { if (_main != null) _main.Post(_ => ButtonPressed?.Invoke(), null); else ButtonPressed?.Invoke(); };
            _popup = popup;
            Application.Run(popup);
            drawn.Set(); // closed before it was shown
            heading.Dispose();
            body.Dispose();
            bold.Dispose();
        }) { IsBackground = true, Name = "Moving dots" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        drawn.Wait(TimeSpan.FromSeconds(5)); // drawn before the servers are told to stop, which comes next on this thread
    }

    /// <summary>Takes it off the screen, without switching the window behind on again: BDS Manager is closing.</summary>
    public void Hide() => OnItsThread(popup => popup.Hide());

    /// <summary>The work has ended: the window behind can be used again, and the pop-up goes.</summary>
    public void Done()
    {
        if (_ended) return;
        _ended = true;
        if (_overHandle != IntPtr.Zero && _over is { IsDisposed: false } && _over.IsHandleCreated) EnableWindow(_overHandle, true);
        OnItsThread(popup => popup.End());
    }

    public void Dispose() => Done();

    private void OnItsThread(Action<Popup> action)
    {
        if (_popup is not { IsDisposed: false } popup || !popup.IsHandleCreated) return;
        try { popup.BeginInvoke(() => { if (!popup.IsDisposed) action(popup); }); }
        catch (InvalidOperationException) { } // closed meanwhile
    }

    /// <summary>The pop-up itself, on the thread of the dots.</summary>
    private sealed class Popup : OreForm
    {
        private readonly IntPtr _owner;
        private readonly Rectangle _over, _work;
        private bool _done;

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
        private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);

        public WaveDots? Dots { get; }
        public SetupProgress? Bar { get; }

        public event Action? ButtonPressed;

        /// <summary>It is on the screen; read from the main window's thread, so it is kept apart from Visible.</summary>
        public volatile bool IsShownNow;

        public Popup(IntPtr owner, Rectangle over, Rectangle work, Icon icon, string title, string heading, string note, string? button, int steps, Font headingFont, Font body, Font bold)
        {
            (_owner, _over, _work) = (owner, over, work);
            SuspendLayout();
            Font = body;
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = title;
            Icon = icon;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            ControlBox = MaximizeBox = MinimizeBox = ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual; // see OnLoad
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;

            var stack = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(28, 22, 28, 22) };
            stack.Controls.Add(new Label
            {
                Text = heading,
                AutoSize = true, Anchor = AnchorStyles.None, Font = headingFont, UseMnemonic = false, Margin = new Padding(6, 0, 6, 6),
            });
            if (steps > 0)
            {
                stack.Controls.Add(Bar = new SetupProgress { OwnFont = bold, Size = new Size(500, 56), Anchor = AnchorStyles.None, Margin = new Padding(6, 10, 6, 8) });
                Bar.Start(steps);
            }
            else stack.Controls.Add(Dots = new WaveDots { Anchor = AnchorStyles.None, Margin = new Padding(6, 4, 6, 4), AccessibleName = title });
            stack.Controls.Add(new Label
            {
                Text = note,
                AutoSize = true, MaximumSize = new Size(steps > 0 ? 500 : 0, 0), TextAlign = ContentAlignment.MiddleCenter, Anchor = AnchorStyles.None, ForeColor = Ore.Muted, UseMnemonic = false, Margin = new Padding(6, 6, 6, 0),
            });
            if (button != null)
            {
                var go = new OreButton { Text = button, AutoSize = true, Anchor = AnchorStyles.None, Margin = new Padding(6, 16, 6, 0) };
                go.Click += (_, _) => ButtonPressed?.Invoke();
                stack.Controls.Add(go);
            }
            Controls.Add(stack);
            ResumeLayout(performLayout: true);
        }

        /// <summary>Owned by the main window, although that runs on another thread: it stays on top of it, and goes with it.</summary>
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            const int GWLP_HWNDPARENT = -8;
            if (_owner != IntPtr.Zero) SetWindowLongPtr(Handle, GWLP_HWNDPARENT, _owner);
        }

        /// <summary>In the middle of the main window, within the screen.</summary>
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            var x = _over.Left + (_over.Width - Width) / 2;
            var y = _over.Top + (_over.Height - Height) / 2;
            Location = new Point(Math.Max(_work.Left, Math.Min(x, _work.Right - Width)), Math.Max(_work.Top, Math.Min(y, _work.Bottom - Height)));
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            IsShownNow = Visible;
        }

        /// <summary>The work has ended: it closes, and with it its thread.</summary>
        public void End()
        {
            _done = true;
            Close();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_done && e.CloseReason != CloseReason.WindowsShutDown) e.Cancel = true; // Alt+F4, however it comes: it waits for the work
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            IsShownNow = false;
            base.OnFormClosed(e);
        }
    }
}
