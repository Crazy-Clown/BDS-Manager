using System.Drawing;
using BdsManager;

namespace BdsManager.Tests;

public sealed class NewWorldDialogTests
{
    [Theory]
    [InlineData(null, "4")]   // not in server.properties: the server's default
    [InlineData("4", "4")]
    [InlineData("10", "10")]
    [InlineData("2", "4")]    // the server accepts 4 to 12
    [InlineData("50", "12")]
    [InlineData("abc", "4")]
    public void Tick_distance_starts_from_server_properties_and_is_written_back(string? inFile, string expected)
    {
        foreach (var editWorld in new[] { null, "My World" })
        {
            var current = new Dictionary<string, string>();
            if (inFile != null) current["tick-distance"] = inFile;
            Assert.Equal(expected, SettingsFor(current, editWorld)["tick-distance"]);
        }
    }

    [Theory]
    [InlineData(null, "member")] // not in server.properties: the server's default
    [InlineData("visitor", "visitor")]
    [InlineData("member", "member")]
    [InlineData("Operator", "operator")]
    [InlineData("abc", "member")]
    public void Default_permission_starts_from_server_properties_and_is_written_back(string? inFile, string expected)
    {
        foreach (var editWorld in new[] { null, "My World" })
        {
            var current = new Dictionary<string, string>();
            if (inFile != null) current["default-player-permission-level"] = inFile;
            Assert.Equal(expected, SettingsFor(current, editWorld)["default-player-permission-level"]);
        }
    }

    [Theory]
    [InlineData(null, "false")] // not in server.properties: the server's default
    [InlineData("false", "false")]
    [InlineData("true", "true")]
    [InlineData("abc", "false")]
    public void Force_texture_packs_starts_from_server_properties_and_is_written_back(string? inFile, string expected)
    {
        foreach (var editWorld in new[] { null, "My World" })
        {
            var current = new Dictionary<string, string>();
            if (inFile != null) current["texturepack-required"] = inFile;
            Assert.Equal(expected, SettingsFor(current, editWorld)["texturepack-required"]);
        }
    }

    private static IReadOnlyDictionary<string, string> SettingsFor(Dictionary<string, string> current, string? editWorld)
    {
        IReadOnlyDictionary<string, string>? settings = null;
        Exception? failure = null;
        var thread = new Thread(() => // windows need a single-threaded apartment
        {
            try
            {
                using var dialog = new NewWorldDialog(Path.GetTempPath(), SystemIcons.Application, current, "", "", editWorld: editWorld);
                settings = dialog.Settings;
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
        return settings!;
    }
}
