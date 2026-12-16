using System.Text;

namespace BdsManager;

/// <summary>A world of Minecraft on this PC.</summary>
/// <param name="Folder">Its folder, which Minecraft names with random characters.</param>
/// <param name="Preview">Minecraft Preview last opened it, or it is in its folder and the version isn't noted.</param>
/// <param name="Owner">The other Windows user it belongs to, or null for the one who is signed in.</param>
public sealed record LocalWorld(string Folder, string Name, DateTime? LastPlayed, string? GameMode, long Size, bool Preview, string? Owner = null);

/// <summary>
/// Finds the worlds Minecraft has stored on this PC for a Windows user. Only looks: nothing here is
/// changed, and the paths (which hold the user's name and account number) are never logged or sent anywhere.
/// </summary>
public static class LocalWorlds
{
    private const string GameFolder = "com.mojang";
    private const string WorldsFolder = "minecraftWorlds";

    /// <summary>
    /// Whether Minecraft (or Minecraft Preview) is installed on this PC, for this Windows user or another: Windows keeps lists
    /// of the installed apps in the registry. Its worlds can still be there after it is uninstalled, so their folder doesn't tell.
    /// </summary>
    public static bool IsMinecraftInstalled()
    {
        const string apps = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\";
        return Lists(Microsoft.Win32.Registry.CurrentUser, apps + @"Repository\Packages") ||
               Lists(Microsoft.Win32.Registry.LocalMachine, apps + @"PackageRepository\Packages");

        static bool Lists(Microsoft.Win32.RegistryKey root, string path)
        {
            try
            {
                using var packages = root.OpenSubKey(path);
                return packages != null && packages.GetSubKeyNames().Any(IsMinecraft);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                return false;
            }
        }
    }

    /// <summary>True for the app Minecraft for Windows or its Preview, not for other games such as Minecraft Dungeons.</summary>
    public static bool IsMinecraft(string package) =>
        package.StartsWith("Microsoft.MinecraftUWP_", StringComparison.OrdinalIgnoreCase) ||
        package.StartsWith("Microsoft.MinecraftWindowsBeta_", StringComparison.OrdinalIgnoreCase);

    /// <summary>Minecraft's data folders ("com.mojang"): one for each account, and those of the older Microsoft Store version.</summary>
    public static IReadOnlyList<(string Folder, bool Preview)> DataFolders(string roaming, string local)
    {
        var found = new List<(string, bool)>();
        foreach (var (name, preview) in new[] { ("Minecraft Bedrock", false), ("Minecraft Bedrock Preview", true) })
        {
            var main = Path.Combine(roaming, name);
            found.Add((Path.Combine(main, "games", GameFolder), preview));
            var users = Path.Combine(main, "Users");
            if (Directory.Exists(users)) found.AddRange(Directory.GetDirectories(users).Select(u => (Path.Combine(u, "games", GameFolder), preview)));
        }
        foreach (var (name, preview) in new[] { ("Microsoft.MinecraftUWP_8wekyb3d8bbwe", false), ("Microsoft.MinecraftWindowsBeta_8wekyb3d8bbwe", true) })
            found.Add((Path.Combine(local, "Packages", name, "LocalState", "games", GameFolder), preview));
        return [.. found.Where(f => Directory.Exists(f.Item1))];
    }

    /// <summary>The worlds in these data folders, last played first. Folders without a readable world are left out.</summary>
    public static IReadOnlyList<LocalWorld> List(IEnumerable<(string Folder, bool Preview)> dataFolders)
    {
        var worlds = new List<LocalWorld>();
        foreach (var (data, preview) in dataFolders)
        {
            try
            {
                var folder = Path.Combine(data, WorldsFolder);
                if (Directory.Exists(folder)) worlds.AddRange(Directory.GetDirectories(folder).Select(f => Read(f, preview)).OfType<LocalWorld>());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return [.. worlds.OrderByDescending(w => w.LastPlayed ?? DateTime.MinValue).ThenBy(w => w.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    private static LocalWorld? Read(string folder, bool preview)
    {
        try
        {
            IReadOnlyDictionary<string, object> level;
            using (var stream = new FileStream(Path.Combine(folder, "level.dat"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                level = LevelDat.ReadValues(stream);
            var nameFile = Path.Combine(folder, WorldImport.LevelNameFile);
            var name = WorldImport.NameOf(File.Exists(nameFile) ? File.ReadAllText(nameFile, Encoding.UTF8) : "", level, Path.GetFileName(folder));
            return new LocalWorld(folder, name, LevelDat.ToDetails(level).LastPlayed,
                WorldImport.Gameplay(level).GetValueOrDefault(NewWorldDialog.GameMode),
                new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length), LevelDat.OpenedWith(level)?.Preview ?? preview);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or OverflowException)
        {
            return null;
        }
    }

    /// <summary>
    /// The data folders whose resource_packs and behavior_packs a world can use: the one it is in, and the one all
    /// accounts share. Minecraft keeps packs there that were imported on their own rather than with a world.
    /// </summary>
    public static IReadOnlyList<string> PackSources(string worldFolder)
    {
        if (Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(worldFolder))) is not { } worlds ||
            !Path.GetFileName(worlds).Equals(WorldsFolder, StringComparison.OrdinalIgnoreCase) || Path.GetDirectoryName(worlds) is not { } data) return [];
        var sources = new List<string> { data };
        // …\Users\<account>\games\com.mojang → …\Users\Shared\games\com.mojang
        if (Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(data))) is { } users &&
            Path.GetFileName(users).Equals("Users", StringComparison.OrdinalIgnoreCase) &&
            Path.Combine(users, "Shared", "games", GameFolder) is var shared && Directory.Exists(shared) && !shared.Equals(data, StringComparison.OrdinalIgnoreCase))
            sources.Add(shared);
        return sources;
    }
}
