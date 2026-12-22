namespace BdsManager;

// BDS Manager's side of the channel to the web server (WebBridge). While the web server runs, it is told every instance and
// what it is doing (when that changes, looked at every 2 seconds and after each change of the cards), and every new console
// line. Its requests (start, stop, restart, a console command) are checked here again, against the accounts and the state of
// the instance, and done the way the buttons of the cards do them, without questions on this PC: the web page asks first.
// Each is logged with the account that made it, in the console of the instance and in BDS Manager's log.
public sealed partial class MainForm
{
    /// <summary>How many console lines of each instance the web server gets when it starts.</summary>
    private const int WebConsoleLines = 300;

    private readonly System.Windows.Forms.Timer _webStatusTimer = new() { Interval = 2000 };
    private string? _webInstancesSent;
    private bool _webBridgeWired;

    /// <summary>Once, when the Web Management page is built: the messages from the web server, and the timer.</summary>
    private void WireWebBridge()
    {
        if (_webBridgeWired) return;
        _webBridgeWired = true;
        _webUi.MessageReceived += message => RunOnUi(() => _ = AnswerWebAsync(message));
        _webStatusTimer.Tick += (_, _) => HeldAtStartup("sending the web server what changed", SendWebInstances);
        Disposed += (_, _) => _webStatusTimer.Dispose();
    }

    /// <summary>The web server has just started: everything it needs to show, from the start.</summary>
    private void WebServerStarted()
    {
        _webInstancesSent = _webSettingsSent = null;
        _webPagesSent.Clear();
        _webWorldsSeen.Clear();
        _webPlayersSeen.Clear();
        SendWebInstances();
        foreach (var instance in AllInstances)
        {
            var lines = RunOf(instance).Console.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).TakeLast(WebConsoleLines).ToList();
            _webUi.Send(new WebMessage(WebMessage.Console) { Instance = instance.Name, Lines = lines, Reset = true });
        }
        _webStatusTimer.Start();
    }

    private void WebServerStopped()
    {
        _webStatusTimer.Stop();
        _webInstancesSent = _webSettingsSent = null;
        _webPagesSent.Clear();
        _webWorldsSeen.Clear();
        _webPlayersSeen.Clear();
    }

    private string? _webSettingsSent;

    /// <summary>The theme and the language, sent when they changed since the last time (looked at with the instances).</summary>
    private void SendWebSettings()
    {
        var message = WebSettingsOf(Ore.Theme, Lang.Current, _settings.DarkConsole);
        var encoded = WebBridge.Encode(message);
        if (encoded == _webSettingsSent) return;
        if (_webUi.Send(message)) _webSettingsSent = encoded;
    }

    /// <summary>The theme's colours as CSS custom properties, its pixel font and the language, for the web pages.</summary>
    internal static WebMessage WebSettingsOf(OreTheme theme, string language, bool darkConsole = true)
    {
        static string C(Color c) => $"#{c.R:x2}{c.G:x2}{c.B:x2}";
        var css = new System.Text.StringBuilder(":root {");
        void Add(string name, Color colour) => css.Append($" --{name}: {C(colour)};");
        void Skin(string name, Ore.Skin skin)
        {
            Add(name + "-face", skin.Face); Add(name + "-light", skin.Light); Add(name + "-lip", skin.Lip); Add(name + "-ink", skin.Ink);
        }
        Add("outline", theme.Outline); Add("page", theme.Page); Add("page-light", theme.PageLight); Add("panel", theme.Panel);
        Add("panel-hover", theme.PanelHover); Add("panel-light", theme.PanelLight); Add("panel-dark", theme.PanelDark);
        Add("field-shade", theme.FieldShade); Add("header", theme.Header); Add("header-lip", theme.HeaderLip); Add("header-ink", theme.HeaderInk);
        Add("row", theme.Row); Add("text", theme.Text); Add("muted", theme.Muted); Add("faint", theme.Faint); Add("focus", theme.Focus);
        Add("green", theme.Green); Add("orange", theme.Orange); Add("red", theme.Red); Add("blue", theme.Blue);
        Skin("btn-green", theme.GreenSkin); Skin("btn-green-hover", theme.GreenHover);
        Skin("btn-grey", theme.GreySkin); Skin("btn-grey-hover", theme.GreyHover);
        Skin("btn-red", theme.RedSkin); Skin("btn-red-hover", theme.RedHover);
        Skin("btn-off", theme.OffSkin);
        css.Append($" color-scheme: {(theme.Dark ? "dark" : "light")}; }}");
        return new WebMessage(WebMessage.Settings)
        {
            Css = css.ToString(), Language = language, Font = theme.OwnFont ?? "PixelifySans.ttf", Flat = theme.Flat,
            ConsoleHelp = WebConsoleHelpOf(darkConsole),
            Palette = [.. InstanceColours.Shown.Select(i => new WebColour(i, Hex(InstanceColours.All[i]), InstanceColours.NameOf(i)))],
        };
    }

    /// <summary>The instances as the cards show them, sent when something changed since the last time.</summary>
    private void SendWebInstances()
    {
        if (!_webUi.Running || _exiting || IsDisposed) return;
        SendWebSettings();
        SendWebWorlds(); // looked at every time: a world or a player can change without the cards changing
        SendWebPlayers();
        var list = AllInfo.Select(i => WebInstanceOf(i) with { Online = RunOf(i.Instance).Players.OnlineNames }).ToList();
        var message = new WebMessage(WebMessage.Instances) { List = list };
        var encoded = WebBridge.Encode(message);
        if (encoded != _webInstancesSent && _webUi.Send(message)) _webInstancesSent = encoded;
        SendWebPages(); // every time too: most settings on them don't show on the cards
    }

    internal static WebInstance WebInstanceOf(InstanceInfo info) => new(info.Name, Hex(info.Colour),
        info.State, info.Running, info.CanStart, info.CanStop, info.CanRestart, info.Players, info.World is "—" ? null : info.World, info.Version, info.Tags)
    {
        ColourIndex = info.Instance.Colour ?? -1, Tcp = info.Tcp, Udp = info.Udp, AutoStart = info.StartOnLaunch, Update = info.Update,
        UpToDate = info.UpToDate, CanUpdate = info.CanUpdate, Starting = info.Starting, Restarting = info.Restarting,
    };

    private static string Hex(Color c) => $"#{c.R:x2}{c.G:x2}{c.B:x2}";

    /// <summary>A new line in the console of the instance at hand.</summary>
    private void SendWebConsoleLine(string line)
    {
        if (Here.Instance is not { } instance || !_webUi.Running) return;
        _webUi.Send(new WebMessage(WebMessage.Console) { Instance = instance.Name, Lines = [line] });
    }

    // ───────────────────────────── Requests ─────────────────────────────

    /// <summary>
    /// "firewall" if the Windows Firewall rules of the instance's server need repairing (another folder, other ports), so its
    /// players may not get in. A start from the web goes on all the same, as an automatic one does: repairing needs the UAC
    /// prompt of this PC, which nobody at a phone can answer. The page says so, and the PC shows its usual notice.
    /// </summary>
    private async Task<string?> WebFirewallWarningAsync(InstanceRun run) => await ForAsync(run, async () =>
    {
        if (!await UsesFirewallAsync() || ServerExePath is not { } program || !File.Exists(program)) return (string?)null;
        var (check, _, _) = await CheckFirewallAsync(program);
        return check is { State: not (FirewallState.Allowed or FirewallState.OldName) } ? "firewall" : null; // OldName: players get in
    });

    private async Task AnswerWebAsync(WebMessage message)
    {
        if (message.Type != WebMessage.Request) return;
        WebMessage reply;
        try { reply = await DoWebRequestAsync(message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _appLog.Error($"Web UI: a request failed: {ex.Message}");
            reply = new WebMessage(WebMessage.Reply) { Error = "It failed on the PC. BDS Manager's log says why." };
        }
        _webUi.Send(reply with { Id = message.Id });
        SendWebInstances(); // what it changed, at once
    }

    private async Task<WebMessage> DoWebRequestAsync(WebMessage request)
    {
        static WebMessage No(string why) => new(WebMessage.Reply) { Error = why };
        var done = new WebMessage(WebMessage.Reply) { Ok = true };

        // The web server signed the account in; it must still be one, and the request one BDS Manager knows.
        if (request.User is not { } name || _webUsers.Find(name) is not { } user) return No("This account isn't known to BDS Manager any more.");
        if (request.Action is not { } action || !WebBridge.Actions.Contains(action)) return No("BDS Manager doesn't know this request.");
        if (AllInstances.FirstOrDefault(i => string.Equals(i.Name, request.Instance, StringComparison.OrdinalIgnoreCase)) is not { } instance)
            return No("There is no instance by that name.");
        var run = RunOf(instance);
        var info = InfoOf(instance);
        var who = user.Name;
        _appLog.Info($"Web UI: {who} asked to {action} \"{instance.Name}\"{(action == WebBridge.Command ? $": {request.Command}" : "")}.");

        switch (action)
        {
            case WebBridge.Start:
                if (!info.CanStart) return No(info.Running ? "The server is already running." : $"The server can't be started now ({info.State}).");
                var startWarning = await WebFirewallWarningAsync(run);
                For(run, () =>
                {
                    Log($"Starting the server, as {who} asked in the Web Management UI.");
                    StartServer(interactive: false); // no questions on this PC
                });
                return done with { Warning = startWarning };

            case WebBridge.Stop:
                if (!info.CanStop) return No(info.Running ? $"The server can't be stopped now ({info.State})." : "The server isn't running.");
                if (run.Backup is { } backup) return No($"The world \"{backup.World}\" is being backed up: the server can be stopped when that has finished.");
                For(run, () => Log($"Stopping the server, as {who} asked in the Web Management UI."));
                var stopped = await ForAsync(run, () => StopServerAsync(null, run.Players.OnlineNames)); // the page asked about the players
                RefreshInstances();
                return stopped ? done : No("The server didn't stop. The console of the instance says why.");

            case WebBridge.Restart:
                if (!info.CanRestart) return No(info.Running ? $"The server can't be restarted now ({info.State})." : "The server isn't running.");
                if (run.Backup is { } saving) return No($"The world \"{saving.World}\" is being backed up: the server can be restarted when that has finished.");
                var restartWarning = await WebFirewallWarningAsync(run);
                For(run, () => Log($"Restarting the server, as {who} asked in the Web Management UI."));
                await ForAsync(run, () => RestartServerAsync(run.Players.OnlineNames));
                return done with { Warning = restartWarning };

            case WebBridge.Set:
                if (request.Key is not { Length: > 0 } setting) return No("BDS Manager doesn't know that setting.");
                return SetFromWeb(run, setting, request.Value) is { } refused ? No(refused) : done;

            case WebBridge.Do:
                if (request.Key is not { Length: > 0 } button) return No("BDS Manager doesn't know that button.");
                if (button == "startWorld") return await StartWorldFromWebAsync(run, request.Value, who);
                return await DoFromWebAsync(run, button, who);

            default: // WebBridge.Command: a command as typed, or a message (Key: its kind, Value: its colour, To: for whom)
                if (WebBridge.CommandProblem(request.Command) is { } problem) return No(problem);
                if (!run.Server.IsRunning) return No("The server isn't running under BDS Manager, so the command wasn't sent.");
                return For(run, () => WebCommand(request, who));
        }
    }
}
