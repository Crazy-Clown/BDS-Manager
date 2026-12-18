namespace BdsManager;

// Importing a world of Minecraft Preview: it needs the Preview version of the server, an instance of its own (see
// MainForm.Instances.cs). BDS Manager opens that one, and the world is imported there.
public sealed partial class MainForm
{
    private enum PreviewChoice { Cancel, ImportHere, MyPreview, NewInstance }

    private bool ServerIsPreview => PreviewServers.Contains(_settings.PreviewServers, ServerDirectory);

    /// <summary>The installed version as shown everywhere: a Preview version always says so. Null if it isn't known.</summary>
    private string? InstalledText => _settings.InstalledVersion is { Length: > 0 } version && ServerIsPreview ? $"{version} (Preview)" : _settings.InstalledVersion;

    /// <summary>A server BDS Manager didn't set up that is newer than the latest full release: most likely a Preview version.</summary>
    private bool LooksLikePreview =>
        !ServerIsPreview && _latest is { Preview: false } latest && Version.TryParse(_settings.InstalledVersion, out var installed) && installed > latest.Version;

    /// <summary>Remembers whether the server in a folder is a Preview server: that decides its updates.</summary>
    private void SetPreviewServer(string folder, bool preview)
    {
        _settings.PreviewServers = PreviewServers.With(_settings.PreviewServers, folder, preview);
        SaveSettings();
    }

    /// <summary>Asks whether a server newer than the latest full release is a Preview server. It isn't assumed: a release can also be withdrawn.</summary>
    private bool ConfirmLooksLikePreview()
    {
        if (ServerDirectory is not { } dir ||
            !Prompt.YesNo(this, T($"It has version {_settings.InstalledVersion}, which is newer than the latest official release, {_latest?.VersionText}.") + "\n\n" +
                                T("If it is a Preview server, BDS Manager updates it with Preview versions."),
                TaskDialogIcon.Information, T("Is this a Preview server?"))) return false;
        SetPreviewServer(dir, true);
        UseServerFolder(dir); // its own updates
        return true;
    }

    /// <summary>The Preview instance opened last, if there is one that still has its server.</summary>
    private Instance? ExistingPreviewServer => AllInstances
        .Where(i => PreviewServers.Contains(_settings.PreviewServers, i.Folder) && Instances.HasServer(i.Folder)).MaxBy(i => i.LastOpened ?? DateTime.MinValue);

    /// <summary>Says that a world of Minecraft Preview needs the Preview version of the server, and offers to set it up.</summary>
    private PreviewChoice AskPreviewWorld(WorldArchive world)
    {
        var existing = ExistingPreviewServer;
        var mine = new TaskDialogButton(T("Use My Preview Server"));
        var create = new TaskDialogButton(T("New Preview Instance…"));
        var import = new TaskDialogButton(T("Import Anyway"));
        var answer = Prompt.Show(this, new TaskDialogPage
        {
            Heading = T($"\"{world.Name}\" is a Minecraft Preview world"),
            Text = (world.OpenedWith is { } opened ? T($"It was last opened with Minecraft Preview {opened.Version}.") + " " : "") +
                   T("Worlds from Minecraft Preview (beta) don't work with the full release of Minecraft or its server.") + "\n\n" +
                   (existing != null
                       ? T($"You already have a Preview instance, \"{existing.Name}\":\n{existing.Folder}") + "\n\n" +
                         T("BDS Manager can open it and import the world there. The server you have open now stays as it is.")
                       : T("To load this world, you need the Preview version of the Bedrock Dedicated Server. BDS Manager can download it from minecraft.net, " +
                           "set it up as a new instance and import the world there. Your current server stays as it is.")) + "\n\n" +
                   T("Players need Minecraft Preview to join that server."),
            Icon = TaskDialogIcon.Warning,
            Buttons = { existing != null ? mine : create, existing != null ? create : import, existing != null ? import : TaskDialogButton.Cancel },
            DefaultButton = existing != null ? mine : create,
            AllowCancel = true,
        });
        return answer == mine ? PreviewChoice.MyPreview : answer == create ? PreviewChoice.NewInstance : answer == import ? PreviewChoice.ImportHere : PreviewChoice.Cancel;
    }

    /// <summary>Creates a Preview instance for a world that is being imported, and opens it. True if it is ready.</summary>
    private async Task<bool> NewPreviewInstanceAsync(string worldName)
    {
        if (_busy) return false;
        FindNewInstances();
        await ReadAdaptersNowAsync();
        using var dialog = InColourOfNext(new NewInstanceDialog(EveryInstance, AppSettings.InstancesDirectory, _appIcon, _settings.CurrentInstance?.Name, worldName, interfaces: InterfaceChoices()));
        return dialog.ShowDialog(this) == DialogResult.OK && await SetUpInstanceAsync(dialog.Folder, dialog.InstanceName, dialog.Preview, dialog.Adapter, forImport: true);
    }
}
