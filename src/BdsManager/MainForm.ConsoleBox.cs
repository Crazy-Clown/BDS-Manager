namespace BdsManager;

public sealed partial class MainForm
{
    private CommandKind _commandKind;
    private bool _commandKeyTyped;  // a key that changes the text was pressed, and the change is still to come
    private bool _commandFromList;  // the text in the box was last changed by choosing a suggestion, not by typing
    private readonly CommandHistory _commandHistory = new();

    /// <summary>Up brings back the commands sent before, newest first, and Down goes the other way, while the box is empty or shows one.</summary>
    private void ShowCommandFromHistory(KeyEventArgs e)
    {
        var text = _commandBox.Text;
        if (!_commandHistory.Owns(text)) return; // the arrow keys are for the list of suggestions then
        e.Handled = e.SuppressKeyPress = true;
        if ((e.KeyData == Keys.Up ? _commandHistory.Older(text) : _commandHistory.Newer(text)) is not { } shown) return;
        _commandBox.Text = shown;
        _commandFromList = false; // filled in, but Enter sends it
        _commandBox.SelectionStart = _commandBox.TextLength;
    }
    private readonly OreButton _commandKindButton = new() { AutoSize = true };
    private readonly ContextMenuStrip _commandKindMenu = new();
    private char? _commandColour;
    private string? _commandTo; // the player a message is for; null for everyone
    private readonly OreButton _commandToButton = new() { AutoSize = true };
    private readonly ContextMenuStrip _commandToMenu = new();
    private readonly OreButton _commandColourButton = new() { AutoSize = true, HasSwatch = true };
    private readonly ContextMenuStrip _commandColourMenu = new();
    private readonly FlowLayoutPanel _commandButtons = new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty, Anchor = AnchorStyles.Left };

    /// <summary>The button to the left of the console's box, and what the box suggests while typing.</summary>
    private void BuildCommandKind()
    {
        _commandKindButton.Click += (_, _) =>
        {
            _commandKindMenu.Items.Clear();
            foreach (var kind in Enum.GetValues<CommandKind>())
            {
                var item = new ToolStripMenuItem(CommandKindAbout(kind)) { Checked = kind == _commandKind };
                item.Click += (_, _) =>
                {
                    _commandKind = kind;
                    ShowCommandKind();
                    if (_commandBox.Enabled) _commandBox.Focus();
                };
                _commandKindMenu.Items.Add(item);
            }
            _commandKindMenu.Show(_commandKindButton, new Point(0, 0), ToolStripDropDownDirection.AboveRight);
        };
        _commandToButton.Click += (_, _) => ShowCommandToMenu();
        _commandBox.KeyPress += (_, _) => _commandKeyTyped = true;
        _commandBox.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete) _commandKeyTyped = true; };
        _commandBox.KeyUp += (_, _) => _commandKeyTyped = false; // a key that changed nothing
        _commandBox.TextChanged += (_, _) =>
        {
            _commandFromList = !_commandKeyTyped && _commandBox.TextLength > 0 && _commandBox.Focused;
            _commandKeyTyped = false;
        };
        // The names to choose from after an "@" are those who are online when the box is entered or emptied.
        _commandBox.Enter += (_, _) => ListPlayersForBox();
        _commandBox.TextChanged += (_, _) => { if (_commandBox.TextLength == 0 && IsHandleCreated) BeginInvoke(ListPlayersForBox); };
        _commandColourButton.Click += (_, _) =>
        {
            foreach (ToolStripItem old in _commandColourMenu.Items) old.Image?.Dispose();
            _commandColourMenu.Items.Clear();
            void Add(char? code, Color? shown)
            {
                var item = new ToolStripMenuItem(CommandColourName(code)) { Checked = shown == null && _commandColour == null };
                if (shown is { } colour)
                {
                    var picture = new Bitmap(16, 16);
                    using (var g = Graphics.FromImage(picture))
                    using (var brush = new SolidBrush(colour))
                    {
                        g.FillRectangle(brush, 1, 1, 14, 14);
                        g.DrawRectangle(code == _commandColour ? Pens.White : Pens.Black, 0, 0, 15, 15);
                    }
                    item.Image = picture;
                }
                item.Click += (_, _) =>
                {
                    _commandColour = code;
                    ShowCommandKind();
                    if (_commandBox.Enabled) _commandBox.Focus();
                };
                _commandColourMenu.Items.Add(item);
            }
            Add(null, null);
            foreach (var (code, shown) in ConsoleInput.Colours) Add(code, shown);
            _commandColourMenu.Show(_commandColourButton, new Point(0, 0), ToolStripDropDownDirection.AboveRight);
        };
        _commandRules = ConsoleInput.Suggestions(GameRules.All(), ServerOptions.All());
        _commandSuggestions.AddRange(_commandRules);
        _commandBox.AutoCompleteSource = AutoCompleteSource.CustomSource;
        ShowCommandKind();
    }

    private readonly AutoCompleteStringCollection _commandSuggestions = [];
    private readonly AutoCompleteStringCollection _commandPlayers = [];

    private string[] _commandRules = [];
    private string _commandListed = "";

    /// <summary>
    /// What the box suggests about the players who are online: in a message their names after an "@", to search and choose from;
    /// in a command the commands that write to one of them, beside the game rules and settings.
    /// </summary>
    private void ListPlayersForBox()
    {
        if (IsDisposed) return;
        var online = _players.OnlineNames;
        var listed = string.Join("\n", online);
        if (listed == _commandListed) return;
        _commandListed = listed;
        _commandPlayers.Clear();
        _commandPlayers.AddRange([.. online.Select(n => "@" + n + " ")]);
        _commandSuggestions.Clear();
        _commandSuggestions.AddRange([.. _commandRules, .. ConsoleInput.PlayerSuggestions(online)]);
    }

    /// <summary>The list of who a message can be for: everyone, or one of the players who are online.</summary>
    private void ShowCommandToMenu()
    {
        _commandToMenu.Items.Clear();
        void Add(string? name)
        {
            var item = new ToolStripMenuItem(name ?? T("Everyone")) { Checked = name == _commandTo };
            item.Click += (_, _) =>
            {
                _commandTo = name;
                ShowCommandKind();
                if (_commandBox.Enabled) _commandBox.Focus();
            };
            _commandToMenu.Items.Add(item);
        }
        Add(null);
        var online = _players.OnlineNames;
        _commandToMenu.Items.Add(new ToolStripSeparator());
        foreach (var name in online) Add(name);
        if (online.Count == 0) _commandToMenu.Items.Add(new ToolStripMenuItem(T("No players are online")) { Enabled = false });
        _commandToMenu.Show(_commandToButton, new Point(0, 0), ToolStripDropDownDirection.AboveRight);
    }

    private static string CommandKindName(CommandKind kind) => kind switch
    {
        CommandKind.Say => T("Say"),
        CommandKind.Whisper => T("Whisper"),
        CommandKind.Tellraw => T("Tellraw"),
        CommandKind.Title => T("Title"),
        _ => T("Console"),
    };

    internal static string CommandColourName(char? code) => code switch
    {
        '0' => T("Black"), '1' => T("Dark blue"), '2' => T("Dark green"), '3' => T("Dark aqua"),
        '4' => T("Dark red"), '5' => T("Dark purple"), '6' => T("Gold"), '7' => T("Gray"),
        '8' => T("Dark gray"), '9' => T("Blue"), 'a' => T("Green"), 'b' => T("Aqua"),
        'c' => T("Red"), 'd' => T("Light purple"), 'e' => T("Yellow"), 'f' => T("White"),
        _ => T("No colour"),
    };

    private static string CommandKindAbout(CommandKind kind) => kind switch
    {
        CommandKind.Say => T("Say: a chat message from the server"),
        CommandKind.Whisper => T("Whisper: a private chat message to one player"),
        CommandKind.Tellraw => T("Tellraw: a chat message without the server's name"),
        CommandKind.Title => T("Title: large text in the middle of the screen"),
        _ => T("Console: any server command"),
    };

    /// <summary>Shows the chosen kind on the button and in the box; also after the language changed.</summary>
    private void ShowCommandKind()
    {
        _commandKindButton.Text = CommandKindName(_commandKind) + " ▾";
        _commandKindButton.AccessibleName = T("Type of message");
        _commandColourButton.Text = (_commandColour == null ? T("Colour") : CommandColourName(_commandColour)) + " ▾";
        _commandColourButton.AccessibleName = T("Colour of the message");
        _commandColourButton.Swatch = _commandColour is { } code ? ConsoleInput.Colours.First(c => c.Code == code).Shown : null;
        var to = _commandTo ?? T("Everyone");
        _commandToButton.Text = T($"To: {to}") + " ▾";
        _commandToButton.AccessibleName = T("Who the message is for");
        _commandToButton.Visible = _commandKind is not (CommandKind.Console or CommandKind.Say); // a "say" is always for all
        _commandColourButton.Visible = _commandKind != CommandKind.Console; // a command is sent as typed
        _commandButtons.PerformLayout(); // also while the Console page is hidden, so it is right when the page shows
        _commandBox.PlaceholderText = _commandKind switch
        {
            CommandKind.Say => T("Message for the chat of all players"),
            CommandKind.Whisper => T("Private message: choose who it is for, or type @ and a name"),
            CommandKind.Tellraw => T("Message for the chat of all players, without the server's name"),
            CommandKind.Title => T("Text for the middle of every player's screen"),
            _ => T("Server command, e.g. list or say Hello"),
        };
        // A command gets the game rules and settings suggested, a message the players after an "@".
        ListPlayersForBox();
        var source = _commandKind == CommandKind.Console ? _commandSuggestions : _commandPlayers;
        if (_commandBox.AutoCompleteCustomSource != source) _commandBox.AutoCompleteCustomSource = source;
        if (_commandBox.AutoCompleteMode != AutoCompleteMode.Suggest) _commandBox.AutoCompleteMode = AutoCompleteMode.Suggest;
    }

    /// <summary>A line such as "max-threads=8" typed in the console: changed as on the Server page, since the server has no command for it.</summary>
    private void SetFromConsole(ServerOption option, string value)
    {
        Log($"> {option.Id}={(option.Secret ? "(hidden)" : value)}");
        if (!_main.AdvancedOn)
        {
            Log("Advanced Server Configurations is switched off on the Server page, so the setting was not changed.");
            return;
        }
        if (option.Problem(value) is { } problem)
        {
            Log($"{option.Id}: {problem}");
            return;
        }
        if (PropertiesPath is not { } path || !File.Exists(path) || Occupied)
        {
            Log("The setting can't be changed right now.");
            return;
        }
        ChangeAdvanced([(option, value)]);
        if (Here.AdvancedChanged) Log("The setting is saved, and applies once the server is restarted.");
        _commandBox.Clear();
    }
}
