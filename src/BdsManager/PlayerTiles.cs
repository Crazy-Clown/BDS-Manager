namespace BdsManager;

/// <summary>The players a question is about, shown between its text and <paramref name="After"/>.</summary>
/// <param name="Players">Each with the server they are on, and its colour.</param>
internal sealed record PromptPlayers(IReadOnlyList<(string Name, string Server, Color Colour)> Players, string After);

/// <summary>
/// The players who will be disconnected: a tile with a head for each, in the colour of their server. At most ten, so the
/// window stays small; a line below says how many more there are.
/// </summary>
internal sealed class PlayerTiles : Control
{
    public const int Most = 10;
    private const int Gap = 6;
    private const TextFormatFlags Line = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter;
    private static readonly string[] Head = ["BBBBBBBB", "BBBBBBBB", "BttttttB", "tttttttt", "twuttuwt", "tttbbttt", "ttBBBBtt", "ttBttBtt"];

    private readonly IReadOnlyList<(string Name, string Server, Color Colour)> _shown;
    private readonly string _more;
    private readonly bool _servers; // they are on more than one, so each tile names it

    public PlayerTiles(IReadOnlyList<(string Name, string Server, Color Colour)> players)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        _shown = [.. players.Take(Most)];
        _servers = players.Select(p => p.Server).Distinct().Count() > 1;
        var others = players.Count - _shown.Count;
        _more = others <= 0 ? "" : others == 1 ? T("and 1 more player, who will be disconnected too") : T($"and {others} more players, who will be disconnected too");
        AutoSize = true;
        AccessibleRole = AccessibleRole.StaticText;
        AccessibleName = AsText(players);
    }

    /// <summary>"Alex, Steve", or the first ten names and how many more.</summary>
    public static string AsText(IReadOnlyList<(string Name, string Server, Color Colour)> players) =>
        string.Join(", ", players.Take(Most).Select(p => p.Name)) + (players.Count > Most ? " " + T($"and {players.Count - Most} more") : "");

    private int U(int units) => LogicalToDeviceUnits(units);
    private int Columns => _shown.Count == 1 ? 1 : 2;
    private int TileHeight => U(_servers ? 46 : 36);

    public override Size GetPreferredSize(Size proposedSize)
    {
        var rows = (_shown.Count + Columns - 1) / Columns;
        return new Size(MaximumSize.Width > 0 ? MaximumSize.Width : U(500), rows * (TileHeight + U(Gap)) + (_more.Length > 0 ? U(34) : 0));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Ore.Page);
        var width = (Width - (Columns - 1) * U(Gap)) / Columns;
        for (var i = 0; i < _shown.Count; i++)
        {
            var (name, server, colour) = _shown[i];
            var r = new Rectangle(i % Columns * (width + U(Gap)), i / Columns * (TileHeight + U(Gap)), width, TileHeight);
            Ore.Fill(g, Ore.FieldShade, r);
            Ore.Fill(g, colour, r.X, r.Y, U(4), r.Height);
            Ore.Frame(g, Ore.Outline, r, U(1));
            var dot = Math.Max(1, U(5) / 2);
            Ore.Pixels(g, Head, OreIcons.Colour, new Point(r.X + U(13), r.Y + (r.Height - Head.Length * dot) / 2), dot);
            var x = r.X + U(21) + Head.Length * dot;
            var room = Math.Max(0, r.Right - U(8) - x);
            Ore.DrawText(g, name, Ore.BodyBold, new Rectangle(x, r.Y + U(_servers ? 4 : 0), room, _servers ? U(20) : r.Height), Ore.Text, Line);
            if (_servers) Ore.DrawText(g, server, Ore.Body, new Rectangle(x, r.Y + U(23), room, U(19)), Ore.Muted, Line);
        }
        if (_more.Length == 0) return;
        var bar = new Rectangle(0, Height - U(34), Width, U(28));
        Ore.Fill(g, Ore.Panel, bar);
        Ore.Frame(g, Ore.Outline, bar, U(1));
        Ore.DrawText(g, _more, Ore.BodyBold, bar, Ore.Orange, Line | TextFormatFlags.HorizontalCenter);
    }
}
