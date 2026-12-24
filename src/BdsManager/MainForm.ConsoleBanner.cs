namespace BdsManager;

// The banner of the console when a world loads: the server's own, another one, or none (ConsoleBanner), chosen for each instance.
public sealed partial class MainForm
{
    private readonly OreButton _consoleBannerButton = new() { Text = T("Banner…"), AutoSize = true };

    /// <summary>A line of the server: to the log file as it is, and to the console with the banner chosen.</summary>
    private void AppendServerLine(string line)
    {
        WriteActivity(line);
        var kind = _settings.ConsoleBanner;
        foreach (var shown in Here.Banner.Next(line, kind == ConsoleBannerKind.Original ? null
            : () => ConsoleBanner.Lines(kind, _settings.ConsoleBannerText, BannerFactsHere(), _settings.ConsoleBannerColoured ? BannerColourHere() : null)))
            ShowConsoleLine(shown);
    }

    private BannerFacts BannerFactsHere()
    {
        var now = KnownProperties();
        return new BannerFacts(_loadedWorld ?? ActiveWorldName() ?? "", HereName, ModeName(now.GetValueOrDefault(NewWorldDialog.GameMode, "")),
            DifficultyName(now.GetValueOrDefault(NewWorldDialog.Difficulty, "")), InstalledText ?? "");
    }

    private char? BannerColourHere() => Here.Instance is { } instance ? ConsoleBanner.CodeOf(InstanceColours.Of(instance)) : null;

    private static string ModeName(string value) => value switch
    {
        "survival" or "0" => T("Survival"), "creative" or "1" => T("Creative"), "adventure" or "2" => T("Adventure"), _ => value,
    };

    private static string DifficultyName(string value) => value switch
    {
        "peaceful" or "0" => T("Peaceful"), "easy" or "1" => T("Easy"), "normal" or "2" => T("Normal"), "hard" or "3" => T("Hard"), _ => value,
    };

    private void ChooseConsoleBanner()
    {
        if (Here.Instance is not { } instance) return;
        using var dialog = new ConsoleBannerDialog(_settings.ConsoleBanner, _settings.ConsoleBannerText, _settings.ConsoleBannerColoured, BannerFactsHere(),
            ConsoleBanner.CodeOf(InstanceColours.Of(instance)), _settings.DarkConsole, _appIcon);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        _settings.ConsoleBanner = dialog.Kind;
        if (dialog.Kind == ConsoleBannerKind.Custom) _settings.ConsoleBannerText = dialog.Custom;
        _settings.ConsoleBannerColoured = dialog.Coloured;
        SaveSettings();
    }
}
