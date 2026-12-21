namespace BdsManager;

// What the web pages' Console and Worlds need from BDS Manager, and what they ask of it. Nothing here changes BDS Manager's
// own window: the console's input from the web is turned into a command the way the desktop's box does it, and a world is
// started the way its Start World does it, without questions on this PC (the page asks first).
public sealed partial class MainForm
{
    // ───────────────────────────── Console ─────────────────────────────

    /// <summary>What the web console's box needs, in BDS Manager's language: the same kinds, colours and suggestions as the desktop's.</summary>
    internal static WebConsoleHelp WebConsoleHelpOf(bool dark)
    {
        var kinds = new[] { CommandKind.Console, CommandKind.Say, CommandKind.Whisper, CommandKind.Tellraw, CommandKind.Title }
            .Select(k => new WebCommandKind(WebBridge.Kinds[(int)k], CommandKindName(k), CommandKindAbout(k), CommandPlaceholder(k),
                HasTo: k is not (CommandKind.Console or CommandKind.Say), HasColour: k != CommandKind.Console))
            .ToList();
        var colours = ConsoleInput.Colours.Select(c => new WebColour(Convert.ToInt32(c.Code.ToString(), 16), Hex(c.Shown), CommandColourName(c.Code))).ToList();
        // "name=value" lines change a setting on the desktop's Advanced page, which the web pages don't have.
        var suggestions = ConsoleInput.Suggestions(GameRules.All(), ServerOptions.All()).Where(s => !s.Contains('=')).ToList();
        var to = "{to}"; // filled in by the page
        var words = new Dictionary<string, string>
        {
            ["kind"] = T("Type of message"),
            ["colour"] = T("Colour"),
            ["colourOf"] = T("Colour of the message"),
            ["noColour"] = T("No colour"),
            ["everyone"] = T("Everyone"),
            ["to"] = T($"To: {to}"),
            ["toAbout"] = T("Who the message is for"),
            ["nobody"] = T("No players are online"),
        };
        return new WebConsoleHelp(kinds, colours, suggestions, words, dark);
    }

    private static string CommandPlaceholder(CommandKind kind) => kind switch
    {
        CommandKind.Say => T("Message for the chat of all players"),
        CommandKind.Whisper => T("Private message: choose who it is for, or type @ and a name"),
        CommandKind.Tellraw => T("Message for the chat of all players, without the server's name"),
        CommandKind.Title => T("Text for the middle of every player's screen"),
        _ => T("Server command, e.g. list or say Hello"),
    };

    /// <summary>
    /// A line from the web console: a command as typed, or a message in one of the kinds, with its colour and who it is for,
    /// made into a command as the desktop's box makes it. Done in the context of the instance (For).
    /// </summary>
    private WebMessage WebCommand(WebMessage request, string who)
    {
        static WebMessage No(string why) => new(WebMessage.Reply) { Error = why };
        var done = new WebMessage(WebMessage.Reply) { Ok = true };
        var typed = request.Command!.Trim();
        var index = request.Key is { } key ? WebBridge.Kinds.ToList().IndexOf(key) : 0;
        if (index < 0) return No("BDS Manager doesn't know that kind of message.");
        var kind = (CommandKind)index;
        char? colour = request.Value is [var code] && ConsoleInput.Colours.Any(c => c.Code == code) ? code : null;
        if (request.Value is { Length: > 0 } && colour == null) return No("BDS Manager doesn't know that colour.");
        var online = _players.OnlineNames;
        var to = kind is CommandKind.Console or CommandKind.Say ? null : request.To;
        // "@Steve hello" is for Steve alone. A "say" can't be for one player, so it is whispered then.
        if (kind != CommandKind.Console && ConsoleInput.Addressed(typed, online) is var (name, message))
        {
            if (message.Length == 0) return No("The message is empty.");
            (to, typed) = (name, message);
            if (kind == CommandKind.Say) kind = CommandKind.Whisper;
        }
        if (to != null && !online.Contains(to)) return No($"{to} is not online, so the message was not sent.");
        if (kind == CommandKind.Console) colour = null; // a command is sent as typed
        if (to == null && kind is CommandKind.Whisper or CommandKind.Tellraw or CommandKind.Title && online.Count == 0)
            return No("No players are online, so the message was not sent to the game.");
        var command = ConsoleInput.Command(kind, typed, colour, to);
        if (!_server.SendCommand(command)) return No("The server isn't running under BDS Manager, so the command wasn't sent.");
        Log($"> {command}   ({who}, Web Management UI)");
        // As from the desktop's box: a message for everyone goes to Discord too, if that is set up.
        if (to == null && kind != CommandKind.Console) DiscordConsoleCommand(kind == CommandKind.Whisper ? ConsoleInput.Command(CommandKind.Say, typed, colour) : command);
        return done;
    }

    // ───────────────────────────── Worlds ─────────────────────────────

    private readonly Dictionary<string, string> _webWorldsSeen = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The worlds of every instance, each sent when something about them changed since the last time.</summary>
    private void SendWebWorlds()
    {
        foreach (var instance in AllInstances)
        {
            var run = RunOf(instance);
            var stamp = For(run, () => $"{WorldsStamp()}#{RunningWorldName()}#{BackupsHere.Count()}#{run.Backup?.World}#{Lang.Current}");
            if (_webWorldsSeen.TryGetValue(instance.Name, out var seen) && seen == stamp) continue;
            var message = new WebMessage(WebMessage.Worlds) { Instance = instance.Name, WorldList = WebWorldsOf(run) };
            if (_webUi.Send(message)) _webWorldsSeen[instance.Name] = stamp;
        }
    }

    /// <summary>The worlds of an instance as its Worlds page lists them: created ones, new ones waiting, and the active one.</summary>
    private List<WebWorld> WebWorldsOf(InstanceRun run) => For(run, () =>
    {
        if (WorldsDirectory is not { } dir) return [];
        var active = ActiveWorldName();
        var running = RunningWorldName();
        var rows = (Directory.Exists(dir) ? LevelDat.ListWorlds(dir) : [])
            .Select(w => new WorldRow(w, true, string.Equals(w, active, StringComparison.OrdinalIgnoreCase))).ToList();
        foreach (var name in NewWorlds.Names(_settings.NewWorlds, dir))
            rows.Add(new WorldRow(name, false, name.Equals(active, StringComparison.OrdinalIgnoreCase), NewWorlds.Find(_settings.NewWorlds, Path.Combine(dir, name))));
        rows = [.. rows.DistinctBy(r => r.Name, StringComparer.OrdinalIgnoreCase).OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)];
        if (active != null && !rows.Any(r => r.Active) && Directory.Exists(Path.Combine(dir, active)))
            rows.Insert(0, new WorldRow(active, false, true));
        string[] labels = [T("Seed"), T("Created"), T("Last played"), T("Last backup")];
        return rows.Select(row =>
        {
            var runs = row.Name.Equals(running, StringComparison.OrdinalIgnoreCase);
            var status = runs ? T("Running") : row.Active ? T("Loaded") : row.New != null ? T("Not loaded yet") : "";
            string[] facts;
            try { facts = DescribeWorld(row); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { facts = [row.Name, "", "—", "—", "—", "—"]; }
            var shown = labels.Select((label, i) => new WebRow(label, facts[i + 2])).Where(r => r.Value is not ("—" or "")).ToList();
            return new WebWorld(row.Name, status, row.Active, runs, row.Exists, shown);
        }).ToList();
    });

    /// <summary>
    /// Start World from the web: starts the instance with this world. Another world is loaded first, and a running server is
    /// stopped for that (the page asked about the players). Refused where the desktop would have questions to ask on this PC.
    /// </summary>
    private async Task<WebMessage> StartWorldFromWebAsync(InstanceRun run, string? world, string who) => await ForAsync(run, async () =>
    {
        static WebMessage No(string why) => new(WebMessage.Reply) { Error = why };
        var done = new WebMessage(WebMessage.Reply) { Ok = true };
        var info = InfoOf(run.Instance!);
        if (WorldsDirectory is not { } dir || world is not { Length: > 0 } ||
            WebWorldsOf(run).FirstOrDefault(w => w.Name.Equals(world, StringComparison.OrdinalIgnoreCase)) is not { } found)
            return No("There is no world by that name.");
        if (found.Running) return No($"\"{found.Name}\" is already running.");
        if (PropertiesPath is not { } properties || !File.Exists(properties))
            return No($"There is no {ServerProperties.FileName} in the server folder yet. Install the server on the PC first.");
        if (_busy || _startChecking || run.Backup != null) return No($"The server can't be started now ({info.State}).");
        if (!found.Active)
        {
            if (_settings.PlayersPerWorld && WorldPlayers.Find(_settings.WorldPlayers, Path.Combine(dir, found.Name)) == null)
                return No($"\"{found.Name}\" has no allowlist and permissions of its own yet. Load it once in BDS Manager on the PC.");
            // Loading would ask on the PC whether to keep or drop them.
            if ((_settings.PlayersPerWorld || _playersPanel?.ImportWaiting == true) && _playersPanel is { HasChanges: true })
                return No("The Permissions page on the PC has changes that aren't saved yet.");
        }
        if (!_server.IsRunning && HasExternalServer()) return No("A server BDS Manager didn't start is running in this folder. Stop it on the PC first.");
        var warning = await WebFirewallWarningAsync(run);
        if (_server.IsRunning)
        {
            if (!info.CanStop) return No($"The server can't be stopped now ({info.State}).");
            Log($"Stopping the server to start \"{found.Name}\", as {who} asked in the Web Management UI.");
            if (!await StopServerAsync(null, run.Players.OnlineNames)) return No("The server didn't stop. The console of the instance says why.");
        }
        else if (!info.CanStart) return No($"The server can't be started now ({info.State}).");
        string? failed = null;
        if (!found.Active && !await LoadWorldAsync(found.Name, quiet: true, failed: why => failed = why))
            return No(failed ?? $"\"{found.Name}\" couldn't be loaded. The console of the instance says why.");
        Log($"Starting the server with \"{found.Name}\", as {who} asked in the Web Management UI.");
        StartServer(interactive: false);
        _webWorldsSeen.Remove(run.Instance!.Name);
        return done with { Warning = warning };
    });
}
