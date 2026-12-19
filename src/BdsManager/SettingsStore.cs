using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace BdsManager;

/// <summary>On settings of BDS Manager itself, which are the same for every instance.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class AppWideAttribute : Attribute;

/// <summary>
/// Keeps the settings in the Data folder: those of BDS Manager in settings.json, and those of each instance in
/// instances\&lt;name&gt;\settings.json. <see cref="AppSettings"/> always has the ones of the loaded instance.
/// </summary>
public sealed class SettingsStore(string dataDirectory)
{
    public const string InstancesFolder = "instances";
    private const string FileName = "settings.json";

    private static readonly PropertyInfo[] Properties = [.. typeof(AppSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p is { CanRead: true, CanWrite: true })];
    private static readonly JsonSerializerOptions AppWideOnly = Only(appWide: true);
    private static readonly JsonSerializerOptions InstanceOnly = Only(appWide: false);

    private static bool IsAppWide(MemberInfo property) => property.IsDefined(typeof(AppWideAttribute));

    private static JsonSerializerOptions Only(bool appWide) => new()
    {
        WriteIndented = true,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver
        {
            Modifiers =
            {
                type =>
                {
                    if (type.Type != typeof(AppSettings)) return;
                    for (var i = type.Properties.Count - 1; i >= 0; i--)
                        if (type.Properties[i].AttributeProvider is not MemberInfo member || IsAppWide(member) != appWide) type.Properties.RemoveAt(i);
                },
            },
        },
    };

    private string AppFile => Path.Combine(dataDirectory, FileName);

    /// <summary>Where the settings of an instance are, and the copies of its settings files.</summary>
    public string FolderOf(Instance instance) => Path.Combine(dataDirectory, InstancesFolder, instance.Name);

    private string FileOf(Instance instance) => Path.Combine(FolderOf(instance), FileName);

    /// <summary>Reads the settings, with those of the loaded instance.</summary>
    public AppSettings Load()
    {
        var settings = Read(AppFile, null) ?? new AppSettings();
        if (settings.Instances != null && settings.CurrentInstance is { } current) CopyInstance(ReadInstance(current), settings);
        return settings;
    }

    /// <summary>The settings of one instance; the defaults if it has none yet.</summary>
    public AppSettings ReadInstance(Instance instance) => Read(FileOf(instance), InstanceOnly) ?? new AppSettings();

    private static AppSettings? Read(string path, JsonSerializerOptions? options)
    {
        try
        {
            if (File.Exists(path)) return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), options);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // Corrupt or unreadable settings: start with defaults rather than refusing to run.
        }
        return null;
    }

    public void Save(AppSettings settings)
    {
        Write(AppFile, JsonSerializer.Serialize(settings, AppWideOnly));
        if (settings.CurrentInstance is { } current) SaveInstance(current, settings);
    }

    /// <summary>Saves the settings of an instance that isn't open, and those of BDS Manager with the open one.</summary>
    public void SaveBeside(AppSettings own, AppSettings main)
    {
        Save(main);
        if (own.CurrentInstance is { } instance && instance != main.CurrentInstance) SaveInstance(instance, own);
    }

    private void SaveInstance(Instance instance, AppSettings settings) => Write(FileOf(instance), JsonSerializer.Serialize(settings, InstanceOnly));

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, text);
        File.Move(tmp, path, overwrite: true);
    }

    private static void CopyInstance(AppSettings from, AppSettings to)
    {
        foreach (var property in Properties)
            if (!IsAppWide(property)) property.SetValue(to, property.GetValue(from));
    }

    /// <summary>
    /// Saves the settings of the instance that is loaded and takes those of the one in <paramref name="folder"/>, which is
    /// added to the list if it isn't there. Null: no instance is loaded.
    /// </summary>
    public Instance? Open(AppSettings settings, string? folder, string? name = null)
    {
        if (settings.CurrentInstance != null) Save(settings);
        var all = settings.Instances ??= [];
        Instance? instance = null;
        if (folder != null)
        {
            instance = Instances.Find(all, folder) ?? AddNew(all, folder, name);
            Show(settings, folder);
            instance.LastOpened = DateTime.Now;
        }
        settings.ServerDirectory = instance?.Folder;
        CopyInstance(instance == null ? new AppSettings() : ReadInstance(instance), settings);
        Save(settings);
        return instance;
    }

    /// <summary>Adds a server to the list without opening it.</summary>
    public void Add(AppSettings settings, string folder)
    {
        var all = settings.Instances ??= [];
        if (Instances.Find(all, folder) != null) return;
        AddNew(all, folder, null);
        Show(settings, folder);
        Save(settings);
    }

    private static void Show(AppSettings settings, string folder) => settings.HiddenInstances.RemoveAll(h => Instances.Same(h, folder));

    private Instance AddNew(List<Instance> all, string folder, string? name)
    {
        var instance = Instances.Add(all, folder, name, BackupsTaken);
        MakeRoom(instance);
        return instance;
    }

    /// <summary>Backups of an earlier instance with this name are never mixed with those of a new one.</summary>
    private bool BackupsTaken(string name) =>
        Directory.Exists(Path.Combine(dataDirectory, WorldBackup.FolderName, name));

    /// <summary>Settings left by an instance of this name that was taken off the list: used again if it is the same folder, put aside otherwise.</summary>
    private void MakeRoom(Instance instance)
    {
        var folder = FolderOf(instance);
        if (!Directory.Exists(folder) || OwnerOf(folder) is { } owner && Instances.Same(owner, instance.Folder)) return;
        PutAside(folder);
    }

    private static void PutAside(string folder)
    {
        var parent = Path.GetDirectoryName(folder)!;
        Directory.Move(folder, Path.Combine(parent, WorldImport.FreeName(Path.GetFileName(folder) + " (old)", n => Directory.Exists(Path.Combine(parent, n)))));
    }

    // ───────────────────────────── Renaming and duplicating ─────────────────────────────

    /// <summary>
    /// Gives an instance another name. What BDS Manager keeps for it goes along; its server folder and the folder of its
    /// backups stay as they are.
    /// </summary>
    public void Rename(AppSettings settings, Instance instance, string name)
    {
        var (old, from) = (instance.Name, FolderOf(instance));
        if (name == old) return;
        var to = Path.Combine(dataDirectory, InstancesFolder, name);
        if (!name.Equals(old, StringComparison.OrdinalIgnoreCase) && Directory.Exists(to)) PutAside(to); // left by one taken off the list
        var moved = Directory.Exists(from);
        if (moved) Directory.Move(from, to);
        instance.Name = name;
        try { Save(settings); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            instance.Name = old;
            if (moved) Directory.Move(to, from);
            throw;
        }
    }

    /// <summary>
    /// Adds the copy of an instance's server in <paramref name="folder"/>, with the same settings. It starts without
    /// backups and player history, and doesn't post to the Discord channel of the other.
    /// </summary>
    public Instance Duplicate(AppSettings settings, Instance source, string folder, string name)
    {
        if (source == settings.CurrentInstance) Save(settings);
        var (from, to) = (Instances.Full(source.Folder), Instances.Full(folder));
        var copy = AddNew(settings.Instances!, to, name);
        var own = ReadInstance(source);
        RekeyWorlds(own, path => Moved(path, from, to));
        own.Discord = new();
        own.Firewall = null; // its rules are for the other program
        copy.Strategy = source.Strategy;
        own.LastBackup = null;
        SaveInstance(copy, own);
        var hashes = FileHashStore.PathFor(FolderOf(source), from);
        if (File.Exists(hashes))
        {
            var copied = FileHashStore.PathFor(FolderOf(copy), to);
            Directory.CreateDirectory(Path.GetDirectoryName(copied)!);
            File.Copy(hashes, copied, overwrite: true);
        }
        copy.FolderId = FolderTracker.IdOf(to);
        if (PreviewServers.Contains(settings.PreviewServers, from)) settings.PreviewServers = PreviewServers.With(settings.PreviewServers, to, true);
        Show(settings, to);
        Save(settings);
        return copy;
    }

    /// <summary>A path after <paramref name="from"/> became <paramref name="to"/>; unchanged if it isn't in there.</summary>
    private static string Moved(string path, string from, string to) =>
        Instances.Same(path, from) ? to : Instances.Inside(path, from) ? Path.Combine(to, Path.GetRelativePath(from, path)) : path;

    /// <summary>Changes the folders under which something is saved for the worlds of an instance.</summary>
    private static void RekeyWorlds(AppSettings own, Func<string, string> moved)
    {
        Dictionary<string, T> Rekeyed<T>(Dictionary<string, T> saved)
        {
            var result = new Dictionary<string, T>(saved.Comparer);
            foreach (var (path, value) in saved) result[moved(path)] = value;
            return result;
        }
        own.WorldSettings = Rekeyed(own.WorldSettings);
        own.NewWorlds = Rekeyed(own.NewWorlds);
        own.ImportedWorlds = Rekeyed(own.ImportedWorlds);
        own.WaitingPermissions = Rekeyed(own.WaitingPermissions);
        own.WorldPlayers = Rekeyed(own.WorldPlayers);
        own.WorldJoined = Rekeyed(own.WorldJoined);
    }

    /// <summary>The server folder that a folder of settings is for.</summary>
    private static string? OwnerOf(string settingsFolder)
    {
        try { return File.ReadAllText(Path.Combine(settingsFolder, OwnerFile)).Trim() is { Length: > 0 } path ? path : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private const string OwnerFile = "server-folder.txt";

    /// <summary>Takes instances off the list. Nothing else is deleted: not the server, and its settings are there if it is opened again.</summary>
    public void Remove(AppSettings settings, IReadOnlyCollection<Instance> remove)
    {
        foreach (var instance in remove)
        {
            if (Directory.Exists(FolderOf(instance))) File.WriteAllText(Path.Combine(FolderOf(instance), OwnerFile), instance.Folder);
            if (settings.CurrentInstance == instance) Open(settings, null);
            settings.Instances!.Remove(instance);
            Show(settings, instance.Folder);
            if (Instances.HasServer(instance.Folder)) settings.HiddenInstances.Add(instance.Folder); // or it would be found again
        }
        Save(settings);
    }

    // ───────────────────────────── Moved server folders ─────────────────────────────

    /// <summary>
    /// Finds instances whose folder was moved or renamed on its drive and uses the new place, and notes where the others are
    /// so they can be found later. One whose new place is listed as another instance is left for the user to decide.
    /// Returns messages for the log.
    /// </summary>
    public IReadOnlyList<string> FollowMoved(AppSettings settings)
    {
        var log = new List<string>();
        var changed = false;
        foreach (var instance in settings.Instances ?? [])
        {
            if (Instances.HasServer(instance.Folder))
            {
                if (FolderTracker.IdOf(instance.Folder) is not { } id || id == instance.FolderId) continue;
                instance.FolderId = id;
                changed = true;
            }
            else if (FolderTracker.Find(instance.FolderId) is { } found && Instances.HasServer(found) && Instances.Find(settings.Instances!, found) == null)
            {
                log.Add($"The instance \"{instance.Name}\" was moved from {instance.Folder} to {found}.");
                Relocate(settings, instance, found);
            }
        }
        if (changed) Save(settings);
        return log;
    }

    /// <summary>
    /// Uses another folder for an instance, because its server was moved there. Everything saved for it under the old folder
    /// goes along. If the new folder is listed as another instance, that one is taken off the list.
    /// </summary>
    public void Relocate(AppSettings settings, Instance instance, string folder)
    {
        var (from, to) = (Instances.Full(instance.Folder), Instances.Full(folder));
        if (Instances.Find(settings.Instances!, to) is { } other && other != instance) Remove(settings, [other]);

        string Moved(string path) => SettingsStore.Moved(path, from, to);

        var current = settings.CurrentInstance;
        var own = instance == current ? settings : ReadInstance(instance);
        RekeyWorlds(own, Moved);
        if (instance != current) SaveInstance(instance, own);

        var (oldHashes, newHashes) = (FileHashStore.PathFor(FolderOf(instance), from), FileHashStore.PathFor(FolderOf(instance), to));
        if (File.Exists(oldHashes)) File.Move(oldHashes, newHashes, overwrite: true);
        if (PreviewServers.Contains(settings.PreviewServers, from))
            settings.PreviewServers = PreviewServers.With(PreviewServers.With(settings.PreviewServers, from, false), to, true);
        settings.BackupsLeft = [.. settings.BackupsLeft.Select(Moved)];
        Show(settings, from);
        Show(settings, to);
        if (settings.BackupsFolder is { } shared && Moved(shared) is var newPlace && newPlace != shared && !Directory.Exists(shared)) settings.BackupsFolder = newPlace;
        if (current == instance) settings.ServerDirectory = to;
        instance.Folder = to;
        instance.FolderId = FolderTracker.IdOf(to);
        Save(settings);
    }

    // ───────────────────────────── At start-up ─────────────────────────────

    /// <summary>
    /// Before the settings are used: a new BDS Manager gets its list of instances, empty, and the backup strategies it begins
    /// with; every instance has a colour.
    /// </summary>
    public void Prepare(AppSettings settings)
    {
        var changed = settings.Instances == null;
        var all = settings.Instances ??= [];
        if (settings.BackupStrategies is not { Count: > 0 })
        {
            settings.BackupStrategies = BackupStrategies.ForNew();
            changed = true;
        }
        if (InstanceColours.Assign(all) || changed) Save(settings);
    }
}
