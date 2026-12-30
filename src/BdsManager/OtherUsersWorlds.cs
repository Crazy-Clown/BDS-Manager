using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace BdsManager;

/// <summary>
/// Finds and copies the Minecraft worlds of the other people who sign in to this PC. Windows keeps each user's files to
/// themselves, so this is done by a second copy of BDS Manager ("--other-users-worlds") that Windows starts as
/// administrator once the user has approved it. BDS Manager itself keeps running without those rights.
/// <para>
/// The two talk over a named pipe, one line at a time. The helper sends WORLDS &lt;json&gt; (names, dates and sizes) and
/// waits. BDS Manager answers COPY &lt;number&gt; &lt;folder&gt; for one of those worlds, and the helper sends PROGRESS lines
/// and then DONE, or ERROR &lt;message&gt;. The helper can only copy a world it listed, changes nothing in it, and ends as
/// soon as it has done that or BDS Manager closes the pipe.
/// </para>
/// </summary>
public sealed class OtherUsersWorlds : IAsyncDisposable
{
    public const string Argument = "--other-users-worlds";
    private const string ProfileList = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList";

    // ───────────────────────────── The users of this PC ─────────────────────────────

    /// <summary>The profile folders of the people who sign in to this PC, apart from one. Reading the list needs no special rights.</summary>
    private static List<(string Sid, string Folder)> Profiles(string exceptSid)
    {
        var profiles = new List<(string, string)>();
        try
        {
            using var list = Registry.LocalMachine.OpenSubKey(ProfileList);
            foreach (var sid in list?.GetSubKeyNames() ?? [])
            {
                // Local and domain accounts, and work or school accounts; the rest are Windows' own.
                if (!sid.StartsWith("S-1-5-21-", StringComparison.Ordinal) && !sid.StartsWith("S-1-12-1-", StringComparison.Ordinal)) continue;
                if (sid.Equals(exceptSid, StringComparison.OrdinalIgnoreCase)) continue;
                using var profile = list!.OpenSubKey(sid);
                if (profile?.GetValue("ProfileImagePath") is string folder && Directory.Exists(folder)) profiles.Add((sid, folder));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return profiles;
    }

    private static string CurrentSid()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User?.Value ?? "";
    }

    /// <summary>Whether anybody else signs in to this PC.</summary>
    public static bool HasOtherUsers() => Profiles(CurrentSid()).Count > 0;

    private static string NameOf(string sid, string folder)
    {
        try { return new SecurityIdentifier(sid).Translate(typeof(NTAccount)).Value.Split('\\')[^1]; }
        catch (Exception ex) when (ex is IdentityNotMappedException or ArgumentException or SystemException) { return Path.GetFileName(folder); }
    }

    // ───────────────────────────── The helper (as administrator) ─────────────────────────────

    /// <summary>The helper itself: arguments are the pipe's name and the user who asks. Returns the exit code.</summary>
    public static int Run(string[] args)
    {
        if (args.Length < 3) return 2;
        try
        {
            Lang.Use(AppSettings.Load().Language); // its errors are shown in BDS Manager's window
            using var pipe = new NamedPipeClientStream(".", args[1], PipeDirection.InOut);
            pipe.Connect(15_000);
            var worlds = Profiles(args[2]).SelectMany(p =>
                    LocalWorlds.List(LocalWorlds.DataFolders(Path.Combine(p.Folder, "AppData", "Roaming"), Path.Combine(p.Folder, "AppData", "Local")))
                        .Select(w => w with { Owner = NameOf(p.Sid, p.Folder) }))
                .OrderByDescending(w => w.LastPlayed ?? DateTime.MinValue).ToList();
            Serve(pipe, worlds);
            return 0;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
        {
            return 1; // BDS Manager closed the pipe, or never opened it
        }
    }

    /// <summary>Tells which worlds there are, and copies the one asked for.</summary>
    public static void Serve(Stream pipe, IReadOnlyList<LocalWorld> worlds)
    {
        var reader = new StreamReader(pipe, new UTF8Encoding(false));
        var writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true };
        writer.WriteLine("WORLDS " + JsonSerializer.Serialize(worlds.Select(w => w with { Folder = "" }))); // the paths stay here

        if (reader.ReadLine() is not { } request || !request.StartsWith("COPY ", StringComparison.Ordinal)) return;
        var parts = request.Split(' ', 3);
        try
        {
            if (parts.Length < 3 || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number >= worlds.Count)
                throw new InvalidDataException("Unknown world.");
            WorldImport.CopyFolder(worlds[number].Folder, parts[2], new Steps(writer));
            writer.WriteLine("DONE");
        }
        catch (Exception ex) when (pipe is not PipeStream { IsConnected: false } && ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            writer.WriteLine("ERROR " + ex.Message.ReplaceLineEndings(" "));
        }
    }

    private sealed class Steps(StreamWriter writer) : IProgress<BackupProgress>
    {
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private long _last = -1000;

        public void Report(BackupProgress value)
        {
            if (_clock.ElapsedMilliseconds - _last < 100) return;
            _last = _clock.ElapsedMilliseconds;
            writer.WriteLine(string.Create(CultureInfo.InvariantCulture, $"PROGRESS {value.Done} {value.Total} {value.File}"));
        }
    }

    // ───────────────────────────── In BDS Manager ─────────────────────────────

    private readonly Stream _pipe;
    private readonly Process? _process;
    private readonly StreamReader _reader;
    private readonly StreamWriter _writer;

    /// <summary>The worlds found, with the name of the Windows user each belongs to.</summary>
    public IReadOnlyList<LocalWorld> Worlds { get; private set; } = [];

    private OtherUsersWorlds(Stream pipe, Process? process)
    {
        (_pipe, _process) = (pipe, process);
        _reader = new StreamReader(pipe, new UTF8Encoding(false));
        _writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true };
    }

    /// <summary>Asks Windows for permission and looks for the worlds. Null if permission was refused.</summary>
    public static async Task<OtherUsersWorlds?> StartAsync()
    {
        if (ServiceLink.Headless) return null; // nobody is there to give permission
        var name = $"bds-manager-{Guid.NewGuid():N}";
        var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        Process? process = null;
        try
        {
            var start = new ProcessStartInfo(Environment.ProcessPath!, $"{Argument} {name} {CurrentSid()}")
            {
                UseShellExecute = true, // required for "runas"
                Verb = "runas",         // Windows asks for permission
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            process = await Task.Run(() => Process.Start(start)) ?? throw new IOException(T("The search could not be started."));
            using var ended = new CancellationTokenSource();
            var connected = pipe.WaitForConnectionAsync(ended.Token);
            if (await Task.WhenAny(connected, process.WaitForExitAsync(ended.Token), Task.Delay(TimeSpan.FromSeconds(30), ended.Token)) != connected)
            {
                await ended.CancelAsync();
                throw new IOException(T("The search could not be started."));
            }
            await connected;
            await ended.CancelAsync();
            return await ConnectAsync(pipe, process);
        }
        catch (Exception ex)
        {
            await pipe.DisposeAsync();
            process?.Dispose();
            if (ex is Win32Exception { NativeErrorCode: 1223 }) return null; // ERROR_CANCELLED: permission was refused
            if (ex is Win32Exception) throw new IOException(ex.Message, ex);
            throw;
        }
    }

    /// <summary>Reads the list from a helper that is connected.</summary>
    public static async Task<OtherUsersWorlds> ConnectAsync(Stream pipe, Process? process = null)
    {
        var helper = new OtherUsersWorlds(pipe, process);
        if (await helper._reader.ReadLineAsync() is not { } line || !line.StartsWith("WORLDS ", StringComparison.Ordinal))
            throw new IOException(T("The search could not be started."));
        try { helper.Worlds = JsonSerializer.Deserialize<List<LocalWorld>>(line["WORLDS ".Length..]) ?? []; }
        catch (JsonException ex) { throw new IOException(ex.Message, ex); }
        return helper;
    }

    /// <summary>Has the helper copy one of <see cref="Worlds"/> into an empty folder. It can be asked once.</summary>
    public async Task CopyAsync(LocalWorld world, string target, IProgress<BackupProgress>? progress = null, CancellationToken cancel = default)
    {
        var number = Worlds.ToList().FindIndex(w => ReferenceEquals(w, world)); // two worlds can look the same
        await _writer.WriteLineAsync($"COPY {number.ToString(CultureInfo.InvariantCulture)} {target}".AsMemory(), cancel);
        while (await _reader.ReadLineAsync(cancel) is { } line)
        {
            if (line == "DONE") return;
            if (line.StartsWith("ERROR ", StringComparison.Ordinal)) throw new IOException(line["ERROR ".Length..]);
            if (line.Split(' ', 4) is ["PROGRESS", var done, var total, var file])
                progress?.Report(new BackupProgress(T($"Copying \"{world.Name}\""), long.Parse(done, CultureInfo.InvariantCulture),
                    long.Parse(total, CultureInfo.InvariantCulture), file));
        }
        throw new IOException(T("Copying the world ended early."));
    }

    /// <summary>Closes the pipe, which ends the helper, and waits a moment for it to let go of its files.</summary>
    public async ValueTask DisposeAsync()
    {
        await _pipe.DisposeAsync();
        if (_process == null) return;
        try { await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)); }
        catch (Exception ex) when (ex is TimeoutException or InvalidOperationException or Win32Exception) { }
        _process.Dispose();
    }
}
