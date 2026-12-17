using System.Drawing;

namespace BdsManager.Tests;

public class PlayerTilesTests
{
    private static List<(string Name, string Server, Color Colour)> Players(int count, int servers = 1) =>
        [.. Enumerable.Range(1, count).Select(n => ($"Player {n}", $"Server {n % servers}", Color.Aqua))];

    [Fact]
    public void Ten_players_are_named_and_the_others_counted()
    {
        Assert.Equal("Player 1, Player 2", PlayerTiles.AsText(Players(2)));
        var many = PlayerTiles.AsText(Players(60));
        Assert.Contains("Player 10", many);
        Assert.DoesNotContain("Player 11", many);
        Assert.Contains("50", many);
    }

    [Fact]
    public void The_window_stays_as_high_however_many_players_there_are() => OreTests.OnUiThread(() =>
    {
        int Height(int count)
        {
            using var tiles = new PlayerTiles(Players(count, 2)) { MaximumSize = new Size(500, 0) };
            tiles.Size = tiles.PreferredSize;
            using var picture = new Bitmap(tiles.Width, tiles.Height);
            tiles.DrawToBitmap(picture, tiles.ClientRectangle);
            return tiles.Height;
        }
        Assert.Equal(Height(11), Height(200));
        Assert.True(Height(2) < Height(10) && Height(10) < Height(11));
    });
}
