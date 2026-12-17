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
    public const string BeforeInstances = "settings-before-instances.json";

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

    /// <summary>Reads the settings, with those of the loaded instance. Ones from before there were instances are all in one file.</summary>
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
        new[] { WorldBackup.FolderName, WorldBackup.PreviewFolderName }.Any(f => Directory.Exists(Path.Combine(dataDirectory, f, name)));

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
        (own.LastBackup, own.LastPreviewBackup) = (null, null);
        if (own.BackupLocation is { } place && (Instances.Same(place, from) || Instances.Inside(place, from))) own.BackupLocation = null;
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
        foreach (var each in settings.Instances!)
        {
            var own = each == current ? settings : ReadInstance(each);
            // Any instance may keep its backups in the folder that was moved.
            var backups = own.BackupLocation is { } place && Moved(place) is var now && now != place && !Directory.Exists(place) && Directory.Exists(now);
            if (backups) own.BackupLocation = Moved(own.BackupLocation!);
            if (each == instance) RekeyWorlds(own, Moved);
            if (each != current && (backups || each == instance)) SaveInstance(each, own);
        }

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

    // ───────────────────────────── From before several instances could run ─────────────────────────────

    public const string BeforeSeveral = "settings-before-4.0";

    /// <summary>
    /// The first time version 4 runs: the backup settings of the instances become strategies, the backups get one folder for
    /// all instances, and each instance a colour. The settings files are copied first, so an earlier version can have them back.
    /// Returns messages for the log.
    /// </summary>
    public IReadOnlyList<string> UpgradeToSeveral(AppSettings settings)
    {
        var log = new List<string>();
        var all = settings.Instances ??= [];
        if (settings.BackupStrategies is not { Count: > 0 } strategies)
        {
            if (File.Exists(AppFile) && KeepSettingsFiles() is { } kept) log.Add($"The settings from before version 4 are kept in {kept}.");
            settings.BackupStrategies = strategies = [BackupStrategies.From(settings, T("Normal"))];
            foreach (var instance in all.Where(i => i != settings.CurrentInstance && File.Exists(FileOf(i))))
            {
                var plan = BackupStrategies.From(ReadInstance(instance), instance.Name);
                if (strategies.Find(s => s.SameAs(plan)) is not { } same)
                {
                    if (BackupStrategies.Named(strategies, plan.Name) != null) plan.Name += " (2)";
                    strategies.Add(same = plan);
                }
                if (same != strategies[0]) instance.Strategy = same.Name;
            }
            // One in a server folder was made by a very old version: it isn't a place for the backups of all instances.
            if (settings.BackupLocation is { } place && !all.Any(i => Instances.Same(place, i.Folder) || Instances.Inside(place, i.Folder))) settings.BackupsFolder = place;
            InstanceColours.Assign(all);
            Save(settings);
        }
        else if (InstanceColours.Assign(all)) Save(settings);
        return log;
    }

    /// <summary>Copies settings.json and those of the instances. Returns where they are; null if that was done before.</summary>
    private string? KeepSettingsFiles()
    {
        var to = Path.Combine(dataDirectory, BeforeSeveral);
        if (Directory.Exists(to)) return null;
        Directory.CreateDirectory(to);
        File.Copy(AppFile, Path.Combine(to, FileName));
        var instances = Path.Combine(dataDirectory, InstancesFolder);
        if (Directory.Exists(instances))
            foreach (var file in Directory.GetDirectories(instances).Select(f => Path.Combine(f, FileName)).Where(File.Exists))
            {
                var copy = Path.Combine(to, InstancesFolder, Path.GetFileName(Path.GetDirectoryName(file)!), FileName);
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.Copy(file, copy);
            }
        return to;
    }

    // ───────────────────────────── From before there were instances ─────────────────────────────

    /// <summary>
    /// Turns settings from before there were instances into an instance for each server folder known: the one in use and the
    /// others that still have a server. Each gets what was saved for it and the choices made so far. The old file is kept.
    /// Returns messages for the log.
    /// </summary>
    public IReadOnlyList<string> Upgrade(AppSettings settings)
    {
        if (settings.Instances != null) return [];
        var log = new List<string>();
        var all = settings.Instances = [];
        if (!File.Exists(AppFile)) settings.BackupStrategies = [BackupStrategies.First()]; // the first start of a new BDS Manager
        if (settings.ServerDirectory is { Length: > 0 } current)
        {
            if (File.Exists(AppFile)) File.Copy(AppFile, Path.Combine(dataDirectory, BeforeInstances), overwrite: true);
            settings.LastBackup = PreviewServers.Contains(settings.PreviewServers, current) ? settings.LastPreviewBackup : settings.LastBackup;
            Instances.Add(all, current).LastOpened = DateTime.Now;
            var worlds = settings.WorldSettings.Keys.Concat(settings.WorldJoined.Keys).Concat(settings.WorldPlayers.Keys).Concat(settings.NewWorlds.Keys).Concat(settings.ImportedWorlds.Keys);
            foreach (var folder in settings.PreviewServers.Concat(worlds.Select(w => Path.GetDirectoryName(Path.GetDirectoryName(w))).OfType<string>()).Concat(settings.WaitingPermissions.Keys))
                if (Instances.HasServer(folder)) Instances.Add(all, folder);

            var before = JsonSerializer.Serialize(settings);
            foreach (var instance in all)
            {
                var own = instance == settings.CurrentInstance ? settings : JsonSerializer.Deserialize<AppSettings>(before)!;
                KeepOwnWorlds(own, instance.Folder);
                if (own != settings)
                {
                    (own.InstalledVersion, own.LastUpdateCheck, own.LastBackup) = (null, null, null);
                }
                SaveInstance(instance, own);
            }
            TakeSavedFiles(all, settings.PreviewServers, log);
            log.Add($"Each server is an instance now: {string.Join(", ", all.Select(i => $"\"{i.Name}\" ({i.Folder})"))}. The settings from before are kept in {BeforeInstances}.");
        }
        Save(settings);
        return log;
    }

    /// <summary>Forgets what is saved for worlds of other server folders.</summary>
    private static void KeepOwnWorlds(AppSettings settings, string folder)
    {
        void Keep<T>(Dictionary<string, T> worlds)
        {
            foreach (var key in worlds.Keys.Where(k => !Instances.Inside(k, folder)).ToList()) worlds.Remove(key);
        }
        Keep(settings.WorldSettings);
        Keep(settings.WorldJoined);
        Keep(settings.WorldPlayers);
        Keep(settings.NewWorlds);
        Keep(settings.ImportedWorlds);
        foreach (var key in settings.WaitingPermissions.Keys.Where(k => !Instances.Same(k, folder)).ToList()) settings.WaitingPermissions.Remove(key);
    }

    /// <summary>
    /// The copies of settings files were in one place for all official servers and one for all Preview servers. They go to
    /// the instance of that kind; with several, each gets a copy, as it can't be told whose they are.
    /// </summary>
    private void TakeSavedFiles(List<Instance> all, List<string> previewServers, List<string> log)
    {
        foreach (var (root, preview) in new[] { (dataDirectory, false), (Path.Combine(dataDirectory, "preview"), true) })
        {
            var owners = all.Where(i => PreviewServers.Contains(previewServers, i.Folder) == preview).ToList();
            if (owners.Count == 0) continue;
            try
            {
                foreach (var instance in owners)
                {
                    foreach (var name in preview ? new[] { "backups" } : ["backups", "public-ip-backups"])
                    {
                        var (from, to) = (Path.Combine(root, name), Path.Combine(FolderOf(instance), name));
                        if (!Directory.Exists(from)) continue;
                        if (owners.Count == 1 && !Directory.Exists(to)) Directory.Move(from, to);
                        else DataMigration.CopyMissing(from, to);
                    }
                    var (hashes, own) = (FileHashStore.PathFor(root, instance.Folder), FileHashStore.PathFor(FolderOf(instance), instance.Folder));
                    if (!File.Exists(hashes) || File.Exists(own)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(own)!);
                    File.Copy(hashes, own);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.Add($"Some saved settings files could not be moved from {root} to their instance: {ex.Message}");
            }
        }
    }
}
