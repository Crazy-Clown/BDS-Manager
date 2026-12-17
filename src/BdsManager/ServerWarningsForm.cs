using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace BdsManager;

/// <summary>A WARN or ERROR line from the server console.</summary>
public sealed record ServerProblem(DateTime Time, bool IsError, string Message, string Line)
{
    public string LevelText => IsError ? "ERROR" : "WARN";
}

/// <summary>Picks warnings and errors out of the server's console lines, such as "[2026-12-13 16:50:02:004 WARN] …".</summary>
public static partial class ServerProblems
{
    [GeneratedRegex(@"^\[(?<time>\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2})(?::\d+)? (?<level>WARN|WARNING|ERROR)\]\s*(?<message>.*)$",
        RegexOptions.IgnoreCase)]
    private static partial Regex ProblemLine();

    /// <summary>
    /// Warnings the server prints on every normal start, which need no attention. They stay in the console and the
    /// log file but don't open the warnings window.
    /// </summary>
    private static readonly string[] Routine =
    [
        "Content logging to console is disabled", // the default content-log-console-output-enabled=false
    ];

    /// <summary>The warning or error on this line, or null for any other line (or a routine warning).</summary>
    public static ServerProblem? Parse(string line, DateTime now)
    {
        var m = ProblemLine().Match(line.Trim());
        if (!m.Success) return null;
        if (Routine.Any(r => m.Groups["message"].Value.Contains(r, StringComparison.OrdinalIgnoreCase))) return null;
        var time = DateTime.TryParseExact(m.Groups["time"].Value, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var t) ? t : now;
        var message = m.Groups["message"].Value.Trim();
        return new ServerProblem(time, m.Groups["level"].Value.Equals("ERROR", StringComparison.OrdinalIgnoreCase),
            message.Length > 0 ? message : T("(no message)"), line.Trim());
    }
}

/// <summary>
/// Recognises the banner the server prints when it starts with the allowlist on and nobody on it. It takes several WARN
/// lines, from "==== ALLOW LIST WARNING ====" to a line of "=". BDS Manager shows one message of its own instead.
/// </summary>
public sealed class EmptyAllowlistBanner
{
    private bool _inside;

    /// <summary>True if this warning is a line of the banner. <paramref name="complete"/> is true on its last line.</summary>
    public bool Includes(ServerProblem problem, out bool complete)
    {
        complete = false;
        if (problem.IsError) return false;
        var text = problem.Message;
        if (text.Contains("ALLOW LIST WARNING", StringComparison.OrdinalIgnoreCase)) return _inside = true;
        if (!_inside) return false;
        if (text.All(c => c == '='))
        {
            _inside = false;
            return complete = true;
        }
        // Another warning can come in between; that one is shown as usual.
        return text.Contains("Allow list is enabled", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("Use allowlist add", StringComparison.OrdinalIgnoreCase) || text == T("(no message)");
    }

    /// <summary>For a new run of the server.</summary>
    public void Reset() => _inside = false;
}

/// <summary>
/// Lists the warnings and errors the server reported. It stays open (without blocking BDS Manager) and new ones are
/// added to it. Close hides it until the next warning; Ignore Until Restart hides it until the server is started again.
/// </summary>
public sealed class ServerWarningsForm : OreForm
{
    private readonly Label _heading = new()
    {
        AutoSize = true,
        Font = Ore.Heading,
        Margin = new Padding(3, 3, 3, 2),
    };
    private readonly OreListView _list = new()
    {
        ShowItemToolTips = true, // the whole console line
        Dock = DockStyle.Fill,
    };
    private readonly string _logFolder;
    private readonly Action _ignore;
    private readonly List<ServerProblem> _problems = [];
    private readonly TitleStrip _strip = new(OreIcons.Console);
    private readonly List<(string Name, Color Colour)> _instances = []; // whose warnings are listed

    public IReadOnlyList<ServerProblem> Problems => _problems;

    /// <param name="logFolder">Opened by Open Log Folder.</param>
    /// <param name="ignore">Called by Ignore Until Restart, before the window hides.</param>
    public ServerWarningsForm(Icon icon, string logFolder, Action ignore)
    {
        _logFolder = logFolder;
        _ignore = ignore;

        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = T("Server warnings and errors");
        Icon = icon;
        MinimizeBox = MaximizeBox = true;
        ShowInTaskbar = true;
        StartPosition = FormStartPosition.Manual; // see OnLoad
        ClientSize = new Size(860, 420);
        MinimumSize = new Size(680, 320);

        var note = new Label
        {
            AutoSize = true,
            ForeColor = Ore.Muted,
            Text = T("They are also in the activity and server console, and in today's log file."),
            Margin = new Padding(3, 0, 3, 8),
        };
        var header = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            FlowDirection = FlowDirection.TopDown,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Padding = new Padding(10, 10, 10, 0),
        };
        header.Controls.AddRange([_heading, note]);

        _list.Columns.Add(T("Time"), 90);
        _list.Columns.Add(T("Level"), 70);
        _list.Columns.Add(T("Message"), 560);
        var listPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 0, 12, 0) };
        listPanel.Controls.Add(new OreFrame(_list));

        var copy = new OreButton { Text = T("Copy"), AutoSize = true };
        var openFolder = new OreButton { Text = T("Open Log Folder"), AutoSize = true };
        var ignoreButton = new OreButton { Text = T("Ignore Until Restart"), AutoSize = true };
        var close = new OreButton { Text = T("Close"), AutoSize = true, MinimumSize = new Size(100, 0), Kind = ButtonKind.Primary };
        copy.Click += (_, _) => CopyToClipboard();
        openFolder.Click += (_, _) => OpenLogFolder();
        ignoreButton.Click += (_, _) => { _ignore(); Hide(); };
        close.Click += (_, _) => Hide();

        var left = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Anchor = AnchorStyles.Left };
        left.Controls.AddRange([copy, openFolder]);
        var right = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Anchor = AnchorStyles.Right };
        right.Controls.AddRange([ignoreButton, close]);
        // Copy and Open Log Folder on the left, Ignore Until Restart and Close on the right; as tall as the buttons need.
        var footer = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom,
            ColumnCount = 2,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(9, 8, 9, 8),
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.Controls.Add(left, 0, 0);
        footer.Controls.Add(right, 1, 0);

        Controls.Add(listPanel);
        Controls.Add(footer);
        Controls.Add(header);
        AcceptButton = close;
        CancelButton = close;
        ResumeLayout(performLayout: true);
        TitleStrip.Place(this, _strip);
        UpdateHeading();
    }

    /// <summary>Adds a warning or error to the list.</summary>
    /// <param name="instance">The instance it comes from; null if there is only one.</param>
    public void Add(ServerProblem problem, (string Name, Color Colour)? instance = null)
    {
        if (instance is { } about)
        {
            _instances.RemoveAll(i => i.Name == about.Name); // its colour may have changed
            _instances.Add(about);
            _strip.ShowInstances(_instances);
        }
        _problems.Add(problem);
        var item = new ListViewItem([problem.Time.ToString("HH:mm:ss", CultureInfo.CurrentCulture), problem.LevelText, problem.Message])
        {
            ToolTipText = problem.Line,
        };
        if (problem.IsError) item.ForeColor = Ore.Red;
        _list.Items.Add(item);
        item.EnsureVisible();
        _list.FitColumns();
        UpdateHeading();
    }

    /// <summary>Empties the list (when the server is started again).</summary>
    public void Clear()
    {
        _problems.Clear();
        _instances.Clear();
        _strip.ShowInstances(_instances);
        _list.Items.Clear();
        UpdateHeading();
    }

    private void UpdateHeading()
    {
        var warnings = _problems.Count(p => !p.IsError);
        var errors = _problems.Count - warnings;
        var warningText = warnings == 1 ? T("1 warning") : T($"{warnings} warnings");
        var errorText = errors == 1 ? T("1 error") : T($"{errors} errors");
        _heading.Text = _problems.Count == 0 ? T("The server hasn't reported any warnings or errors.")
            : errors == 0 ? T($"The server reported {warningText}.")
            : warnings == 0 ? T($"The server reported {errorText}.")
            : T($"The server reported {warningText} and {errorText}.");
    }

    private void CopyToClipboard()
    {
        var selected = _list.SelectedIndices.Cast<int>().Select(i => _problems[i]).ToList();
        var lines = (selected.Count > 0 ? selected : _problems).Select(p => p.Line);
        try { Clipboard.SetText(string.Join(Environment.NewLine, lines)); }
        catch (System.Runtime.InteropServices.ExternalException) { } // the clipboard is busy; nothing to do
    }

    private void OpenLogFolder()
    {
        try
        {
            System.IO.Directory.CreateDirectory(_logFolder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_logFolder}\"") { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { }
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        WindowPlacement.Center(this);
    }

    /// <summary>The X button hides the window, like Close, so it can be shown again with its list.</summary>
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnFormClosing(e);
    }
}
