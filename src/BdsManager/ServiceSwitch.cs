namespace BdsManager;

/// <summary>What changes in the settings and folders when BDS Manager starts or stops running as a Windows service.</summary>
internal static class ServiceSwitch
{
    /// <summary>What is done to turn the service on, or to repair it, in this order.</summary>
    /// <param name="administrator">Windows doesn't ask for permission.</param>
    /// <param name="running">The service runs now.</param>
    public static List<ServiceStep> StepsOn(bool servers, bool administrator, bool running, bool firewall) =>
        Those((ServiceStep.Servers, servers), (ServiceStep.Permission, !administrator), (ServiceStep.Stop, running), (ServiceStep.Folders, true),
            (ServiceStep.SetUp, true), (ServiceStep.Firewall, firewall), (ServiceStep.Start, true), (ServiceStep.Open, true));

    public static List<ServiceStep> StepsOff(bool servers, bool administrator, bool running) =>
        Those((ServiceStep.Servers, servers), (ServiceStep.Permission, !administrator), (ServiceStep.Stop, running), (ServiceStep.Remove, true),
            (ServiceStep.Folders, true), (ServiceStep.Open, true));

    private static List<ServiceStep> Those(params (ServiceStep Step, bool Done)[] steps) => [.. steps.Where(s => s.Done).Select(s => s.Step)];

    public static string TextOf(ServiceStep step) => step switch
    {
        ServiceStep.Servers => T("Stopping the servers safely"),
        ServiceStep.Permission => T("Waiting for permission from Windows"),
        ServiceStep.Stop => T("Stopping the service"),
        ServiceStep.Folders => T("Setting the access to the folders"),
        ServiceStep.SetUp => T("Setting up the service"),
        ServiceStep.Remove => T("Removing the service"),
        ServiceStep.Firewall => T("Setting the Windows Firewall rules"),
        ServiceStep.Start => T("Starting the service"),
        _ => T("Opening BDS Manager again"),
    };

    /// <summary>The folders the service has to be able to change: BDS Manager's own, those of the servers, and those for backups.</summary>
    public static List<string> FoldersOf(AppSettings settings)
    {
        List<string> folders = [ServiceSetup.AppFolder, AppSettings.AppDataDirectory, AppSettings.InstancesDirectory, .. (settings.Instances ?? []).Select(i => i.Folder)];
        if (settings.BackupsFolder is { Length: > 0 } backups) folders.Add(Path.GetPathRoot(backups) == backups ? Path.Combine(backups, WorldBackup.FolderName) : backups);
        // Of a whole drive only the top level is allowed: the program itself has to be replaced by an update too.
        if (Path.GetPathRoot(AppContext.BaseDirectory) == AppContext.BaseDirectory) folders.Add(Path.Combine(AppContext.BaseDirectory, "BDS-Manager.exe"));
        return ServiceSetup.Outermost(folders);
    }

    /// <summary>
    /// The passwords and addresses kept in the settings, encrypted so that the service can read them too, or only this user again.
    /// </summary>
    public static void EncryptAgain(AppSettings main, bool forService)
    {
        var instances = (main.Instances ?? []).Where(i => i != main.CurrentInstance).Select(i => AppSettings.Store.ReadInstance(i).For(i, main)).ToList();
        List<(string Kept, byte[] Purpose, Action<string> Set)> secrets =
        [
            (main.WebUiCertificateKey, WebUiSecret.Purpose, v => main.WebUiCertificateKey = v),
            (main.Smtp.ProtectedPassword, WebUiSecret.Purpose, v => main.Smtp.ProtectedPassword = v),
        ];
        if (main.WebUiHttps is { } https)
        {
            secrets.Add((https.ProtectedToken, WebUiSecret.Purpose, v => https.ProtectedToken = v));
            secrets.Add((https.ProtectedAccountKey, WebUiSecret.Purpose, v => https.ProtectedAccountKey = v));
        }
        foreach (var settings in instances.Prepend(main))
            if (settings.OwnSmtp is { } own) secrets.Add((own.ProtectedPassword, WebUiSecret.Purpose, v => own.ProtectedPassword = v));
        foreach (var settings in instances.Prepend(main))
            foreach (var channel in new[] { settings.Discord.Channel(false), settings.Discord.Channel(true) })
                secrets.Add((channel.ProtectedAddress, DiscordWebhook.Purpose, v => channel.ProtectedAddress = v));

        foreach (var set in KeptSecret.Again(secrets, forService ? KeptSecret.MakeKey : KeptSecret.DeleteKey)) set();
        main.Save();
        foreach (var settings in instances) settings.Save();
    }
}
