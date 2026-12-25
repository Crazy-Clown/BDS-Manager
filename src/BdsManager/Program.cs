using System.Text;

namespace BdsManager;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // A backup process started by BDS Manager: no window, no single-instance check.
        if (args.Length > 0 && args[0] == BackupWorker.Argument)
        {
            using var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
            using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            Environment.ExitCode = BackupWorker.Run(input, output);
            return;
        }

        // Started as administrator by BDS Manager to look for the worlds of other Windows users: no window either.
        if (args.Length > 0 && args[0] == OtherUsersWorlds.Argument)
        {
            Environment.ExitCode = OtherUsersWorlds.Run(args);
            return;
        }

        // A new version that was just downloaded: it replaces the old exe once that has closed, then starts it.
        if (args.Length > 0 && args[0] == AppUpdate.FinishArgument)
        {
            ApplicationConfiguration.Initialize();
            Ore.Start();
            var settings = AppSettings.Load();
            Ore.Use(OreThemes.Find(settings.Theme));
            Lang.Use(settings.Language);
            AppUpdate.Finish(args);
            return;
        }

        using var singleInstance = new Mutex(initiallyOwned: true, @"Local\BDS-Manager-SingleInstance", out var isFirst);
        if (!isFirst)
        {
            // Started by Windows at sign-in: the running one can stay where it is.
            if (args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase)) || RunningCopy.Show()) return;
            Lang.Use(AppSettings.Load().Language);
            MessageBox.Show(T("BDS Manager is already running. Look for its icon in the notification area of the taskbar."),
                "BDS Manager", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        ApplicationConfiguration.Initialize();
        MainForm.ReadyMoreThreads(); // before anything starts in the background
        Ore.Start(); // before any window is created
        try { Ore.Use(OreThemes.Find(AppSettings.Load().Theme)); } // its colours too: controls take them when they are made
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
        Lang.Start();
        Ore.UseLanguage(Lang.CurrentCulture); // its fonts, before any window is made
        var startMinimized = args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        if (Environment.ProcessPath is { } exe) _ = Task.Run(() => AppUpdate.CleanUpAsync(exe, justUpdated: args.Contains(AppUpdate.UpdatedArgument)));
        StayInOwnFolder();
        _ = Task.Run(Lang.Choices); // read once now, so the Language window opens at once
        Application.Run(new MainForm(startMinimized, updated: args.Contains(AppUpdate.UpdatedArgument),
            startServer: args.Contains(AppUpdate.StartServerArgument)));
    }

    /// <summary>
    /// A folder or file picker makes the chosen folder the current folder of BDS Manager, and Windows won't delete a
    /// folder a program is in ("Folder In Use"), such as one backups were exported to. So whenever BDS Manager is idle,
    /// its current folder goes back to its own.
    /// </summary>
    private static void StayInOwnFolder()
    {
        var own = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        void Back()
        {
            try
            {
                if (!string.Equals(Path.TrimEndingDirectorySeparator(Environment.CurrentDirectory), own, StringComparison.OrdinalIgnoreCase))
                    Environment.CurrentDirectory = own;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        Back();
        Application.Idle += (_, _) => Back();
    }
}
