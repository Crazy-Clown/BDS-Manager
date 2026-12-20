namespace BdsManager;

/// <summary>
/// The commands sent from the console box, for Up and Down: Up brings back older ones, Down newer ones,
/// and Down past the newest gives back what was being typed before Up was first pressed.
/// </summary>
internal sealed class CommandHistory(int max = CommandHistory.Kept)
{
    /// <summary>How many commands are kept: the oldest goes when another is sent.</summary>
    public const int Kept = 30;

    private readonly List<string> _sent = [];
    private int _at = -1;     // the entry shown in the box, or -1 while the box holds the user's own text
    private string _draft = "";

    public int Count => _sent.Count;

    /// <summary>A command was sent. The same one twice in a row is kept once.</summary>
    public void Add(string command)
    {
        _at = -1;
        _draft = "";
        command = command.Trim();
        if (command.Length == 0) return;
        if (_sent.Count > 0 && _sent[^1] == command) return;
        _sent.Add(command);
        if (_sent.Count > max) _sent.RemoveAt(0);
    }

    /// <summary>
    /// Whether Up and Down belong to the history with this text in the box: when it is empty or shows an entry.
    /// Otherwise they are left to the list of suggestions.
    /// </summary>
    public bool Owns(string text) => text.Length == 0 || (_at >= 0 && _sent[_at] == text);

    /// <summary>The text for the box after Up, or null when there is nothing older.</summary>
    public string? Older(string text)
    {
        if (_sent.Count == 0) return null;
        if (_at < 0 || _sent[_at] != text) { _draft = text; _at = _sent.Count; }
        if (_at == 0) return null;
        return _sent[--_at];
    }

    /// <summary>The text for the box after Down, or null when it already shows what was being typed.</summary>
    public string? Newer(string text)
    {
        if (_at < 0 || _sent[_at] != text) { _at = -1; return null; }
        if (++_at < _sent.Count) return _sent[_at];
        _at = -1;
        return _draft;
    }
}
