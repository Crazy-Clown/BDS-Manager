using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace BdsManager;

/// <summary>A published version of BDS Manager itself (not of the Bedrock server).</summary>
/// <param name="Text">The version as GitHub shows it, e.g. "2.4".</param>
/// <param name="Sha256">The download's checksum as GitHub lists it, in lower-case hex.</param>
public sealed record AppRelease(Version Version, string Text, Uri Download, long Size, string Sha256, Uri Page);

/// <summary>
/// Updates BDS Manager itself from its GitHub releases. The new version is downloaded beside the running exe and checked
/// against GitHub's checksum. Once BDS Manager has closed, the new version replaces the old exe and starts it, so the
/// old one stays in place unless the new one is able to run.
/// </summary>
public static class AppUpdate
{
    public const string FinishArgument = "--finish-update";
    public const string UpdatedArgument = "--updated";
    public const string StartServerArgument = "--start-server";

    private const string Repository = "/Crazy-Clown/BDS-Manager/";
    private const string ExeName = "BDS-Manager.exe";

#if DEBUG
    private static readonly string? TestFeed = Environment.GetEnvironmentVariable("BDSMANAGER_TEST_UPDATE_FEED");
#else
    private const string? TestFeed = null;
#endif

    /// <summary>The version that is running, e.g. 2.3.0.</summary>
    public static Version Current { get; } = ParseVersion(Application.ProductVersion) ?? new Version(0, 0, 0);

    /// <summary>"v2.4", "2.4.0" or "2.4.0+abc" → 2.4.0, so versions written differently compare equal; null if it isn't a version.</summary>
    public static Version? ParseVersion(string? text)
    {
        text = text?.Trim().TrimStart('v', 'V').Split('+')[0];
        return Version.TryParse(text, out var v) ? new Version(v.Major, v.Minor, Math.Max(v.Build, 0)) : null;
    }

    /// <summary>The newest published release on GitHub (drafts and pre-releases are not included).</summary>
    public static async Task<AppRelease> GetLatestAsync(HttpClient http, TimeSpan? most = null, CancellationToken ct = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(most ?? TimeSpan.FromSeconds(30));
        using var request = new HttpRequestMessage(HttpMethod.Get, TestFeed ?? $"https://api.github.com/repos{Repository}releases/latest");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await http.SendAsync(request, timeout.Token);
        response.EnsureSuccessStatusCode();
        return Parse(await response.Content.ReadAsStringAsync(timeout.Token), trustAnyHost: TestFeed != null);
    }

    /// <exception cref="InvalidDataException">The answer isn't a release with a BDS-Manager.exe that can be checked.</exception>
    public static AppRelease Parse(string json, bool trustAnyHost = false)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var tag = root.GetProperty("tag_name").GetString();
            var version = ParseVersion(tag) ?? throw new InvalidDataException(T($"GitHub's latest release has an unexpected version: {tag}"));
            foreach (var asset in root.GetProperty("assets").EnumerateArray())
            {
                if (!string.Equals(asset.GetProperty("name").GetString(), ExeName, StringComparison.OrdinalIgnoreCase)) continue;
                var digest = asset.TryGetProperty("digest", out var d) ? d.GetString() : null;
                if (digest == null || !digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) || digest.Length != 7 + 64)
                    throw new InvalidDataException(T("GitHub doesn't list a checksum for the download, so it can't be checked."));
                var download = new Uri(asset.GetProperty("browser_download_url").GetString()!);
                var page = new Uri(root.GetProperty("html_url").GetString()!);
                if (!trustAnyHost && (!IsOurs(download) || !IsOurs(page)))
                    throw new InvalidDataException(T("The download isn't from BDS Manager's own GitHub page."));
                return new AppRelease(version, tag!.Trim().TrimStart('v', 'V'), download, asset.GetProperty("size").GetInt64(),
                    digest[7..].ToLowerInvariant(), page);
            }
            throw new InvalidDataException(T($"GitHub's latest release ({tag}) has no {ExeName}."));
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentNullException)
        {
            throw new InvalidDataException(T("GitHub's answer wasn't understood."), ex);
        }
    }

    private static bool IsOurs(Uri url) =>
        url.Scheme == Uri.UriSchemeHttps && url.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) &&
        url.AbsolutePath.StartsWith(Repository + "releases/", StringComparison.OrdinalIgnoreCase);

    /// <summary>Where a new version waits until BDS Manager has closed: "BDS-Manager.update.exe" beside the exe.</summary>
    public static string WaitingPath(string exe) => Path.ChangeExtension(exe, ".update.exe");

    /// <summary>Where the version being replaced is put, until the new one has started.</summary>
    public static string PreviousPath(string exe) => Path.ChangeExtension(exe, ".previous.exe");

    /// <summary>
    /// Downloads the release beside <paramref name="exe"/> and checks its size and checksum. Nothing is left behind if it
    /// fails or is cancelled. If the folder can't be written to, it fails before anything is downloaded.
    /// </summary>
    public static async Task<string> DownloadAsync(HttpClient http, AppRelease release, string exe,
        IProgress<DownloadProgress>? progress = null, CancellationToken ct = default)
    {
        ClearWaiting(exe);
        return await FetchAsync(http, release, WaitingPath(exe), progress, ct);
    }

    /// <summary>
    /// Puts the release beside <paramref name="exe"/>, ready for <see cref="StartReplacing"/>: from the versions downloaded
    /// ahead of time if it is there, else it is downloaded (and kept with them, if that folder can be written to).
    /// </summary>
    public static async Task PrepareAsync(HttpClient http, AppRelease release, string exe, AppUpdateFiles files,
        IProgress<DownloadProgress>? progress = null, CancellationToken ct = default)
    {
        string? kept = null;
        try { kept = await files.GetAsync(http, release, progress, ct); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && ex is not InvalidDataException) { } // a full or locked folder
        if (kept == null)
        {
            await DownloadAsync(http, release, exe, progress, ct);
            return;
        }
        await Task.Run(() =>
        {
            ClearWaiting(exe);
            try { File.Copy(kept, WaitingPath(exe), overwrite: true); }
            catch
            {
                TryDelete(WaitingPath(exe));
                throw;
            }
        }, ct);
    }

    /// <summary>
    /// Ends an updater that was left running by an update that got stuck: as long as it runs, its file can't be replaced,
    /// and every later update would fail.
    /// </summary>
    private static void ClearWaiting(string exe)
    {
        var waiting = WaitingPath(exe);
        if (TryDelete(waiting)) return;
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(waiting)))
            using (process)
                if (process.Id != Environment.ProcessId && RunsFrom(process, waiting)) End(process);
        for (var attempt = 0; attempt < 10 && !TryDelete(waiting); attempt++) Thread.Sleep(200);
    }

    private static bool RunsFrom(Process process, string path)
    {
        try { return string.Equals(process.MainModule?.FileName, path, StringComparison.OrdinalIgnoreCase); }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { return false; } // of another user, or just closed
    }

    /// <summary>Ends a process. False if it still runs afterwards.</summary>
    private static bool End(Process process)
    {
        try
        {
            process.Kill();
            return process.WaitForExit(10_000);
        }
        catch (InvalidOperationException) { return true; } // it closed meanwhile
        catch (Win32Exception) { return process.HasExited; } // not allowed, or it is closing
    }

    /// <summary>Downloads the release to a file and checks its size and checksum. Nothing is left behind if it fails or is cancelled.</summary>
    internal static async Task<string> FetchAsync(HttpClient http, AppRelease release, string target, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        try
        {
            string hash;
            long read = 0;
            await using (var file = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
            {
                using var response = await http.GetAsync(release.Download, HttpCompletionOption.ResponseHeadersRead, ct);
                response.EnsureSuccessStatusCode();
                await using var source = await response.Content.ReadAsStreamAsync(ct);
                using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[1 << 16];
                int n;
                while ((n = await source.ReadAsync(buffer, ct)) > 0)
                {
                    read += n;
                    if (read > release.Size) break; // not the file GitHub listed
                    sha.AppendData(buffer, 0, n);
                    await file.WriteAsync(buffer.AsMemory(0, n), ct);
                    progress?.Report(new DownloadProgress(read, release.Size));
                }
                hash = Convert.ToHexStringLower(sha.GetHashAndReset());
            }
            if (read != release.Size || hash != release.Sha256)
                throw new InvalidDataException(T("The downloaded file is incomplete or damaged (it doesn't match GitHub's checksum)."));
            return target;
        }
        catch
        {
            TryDelete(target);
            throw;
        }
    }

    /// <summary>Starts the downloaded version, which waits for this process to close, replaces <paramref name="exe"/> and starts it.</summary>
    public static void StartReplacing(string exe, IEnumerable<string> argumentsForNewVersion) =>
        Start(WaitingPath(exe), exe, [FinishArgument, Environment.ProcessId.ToString(), exe, .. argumentsForNewVersion])?.Dispose();

    /// <summary>How long the old version gets to close. Its servers were stopped before; one that still runs after this is stuck.</summary>
    private static readonly TimeSpan CloseLimit = TimeSpan.FromSeconds(35);

    /// <summary>A new version that ends with an error within this time didn't start.</summary>
    private static readonly TimeSpan StartWatch = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The new version's part (<see cref="FinishArgument"/>): args are the old process, the exe to replace, then what to start
    /// it with. A small window says what it waits for if that takes more than a moment.
    /// </summary>
    public static void Finish(string[] args)
    {
        if (args.Length < 3 || !int.TryParse(args[1], out var oldProcess) || Environment.ProcessPath is not { } self) return;
        var exe = args[2];
        // Only ever replaces the exe this download was made for.
        if (!string.Equals(WaitingPath(exe), self, StringComparison.OrdinalIgnoreCase)) return;

        string? problem = null;
        UpdateWindow.While(opens => problem = Finish(oldProcess, exe, self, args[3..], opens));
        if (problem != null)
            Prompt.Message(null, T($"BDS Manager wasn't updated. You still have the previous version.\n\n{problem}"), TaskDialogIcon.Error);
    }

    /// <summary>Replaces the exe and starts it. What went wrong, or null; the previous version is started again then.</summary>
    private static string? Finish(int oldProcess, string exe, string self, string[] arguments, Action opens)
    {
        var log = new AppUpdateFiles().Log;
        string? problem = null;
        try
        {
            log($"Updating to {Current}: waiting for the previous version to close.");
            if (!WaitUntilClosed(oldProcess, exe, CloseLimit, log)) problem = T("The previous version is still running.");
            else
            {
                Replace(exe, self);
                log("The new version is in place.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { problem = ex.Message; }

        if (problem == null)
        {
            problem = StartAndWatch(exe, arguments, log, opens);
            if (problem == null)
            {
                log("The new version was started.");
                return null;
            }
            try { PutBack(exe); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log($"The previous version couldn't be put back: {ex.Message}"); }
        }
        log($"Not updated: {problem}");
        // Started before anything is said, so a server that was stopped for the update isn't kept waiting.
        if (File.Exists(exe)) StartAndWatch(exe, arguments.Where(a => a != UpdatedArgument), log, opens);
        return problem;
    }

    /// <summary>
    /// Waits for the old version to close. If it hangs while closing (no window and no icon any more, but still running), it is
    /// ended: until then no BDS Manager could start. False if it still runs.
    /// </summary>
    internal static bool WaitUntilClosed(int processId, string exe, TimeSpan limit, Action<string> log)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            if (process.WaitForExit(limit)) return true;
            if (!RunsFrom(process, exe))
            {
                log("The previous version didn't close, and it can't be told whether that process is BDS Manager, so it was left alone.");
                return process.HasExited;
            }
            log($"The previous version didn't close within {limit.TotalSeconds:N0} seconds, so it is ended.");
            return End(process);
        }
        catch (ArgumentException)
        {
            return true; // already closed
        }
    }

    /// <summary>Starts the exe, again if it is still locked (by a virus scanner, for example). What went wrong, or null if it runs.</summary>
    private static string? StartAndWatch(string exe, IEnumerable<string> arguments, Action<string> log, Action opens)
    {
        List<string> with = [.. arguments];
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var process = Start(exe, exe, with);
                opens();
                // 0: it closed as it should, such as when BDS Manager was started by hand meanwhile.
                if (process == null || !process.WaitForExit(StartWatch) || process.ExitCode == 0) return null;
                log($"It ended straight away with error {process.ExitCode}.");
                return T("The new version didn't start.");
            }
            catch (Win32Exception ex)
            {
                if (attempt == 1) log($"It couldn't be started: {ex.Message}");
                if (attempt >= 20) return ex.Message;
                Thread.Sleep(500);
            }
            catch (InvalidOperationException) { return null; } // it can't be watched
        }
    }

    /// <summary>Puts the version from before the update in place again.</summary>
    internal static void PutBack(string exe)
    {
        if (File.Exists(PreviousPath(exe))) File.Move(PreviousPath(exe), exe, overwrite: true);
    }

    /// <summary>Puts a copy of <paramref name="newExe"/> in place of <paramref name="exe"/>; if that fails, the old one is put back.</summary>
    public static void Replace(string exe, string newExe)
    {
        var previous = PreviousPath(exe);
        // The old exe can stay locked for a moment after it closes (by a virus scanner, for example).
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(exe, previous, overwrite: true);
                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 20)
            {
                Thread.Sleep(500);
            }
        }
        try
        {
            File.Copy(newExe, exe);
        }
        catch
        {
            File.Move(previous, exe, overwrite: true);
            throw;
        }
    }

    /// <summary>Removes what an update left beside the exe, once the helper and the old version have closed.</summary>
    /// <param name="justUpdated">The updater still watches whether this version starts well, and needs the previous one if not.</param>
    public static async Task CleanUpAsync(string exe, bool justUpdated = false)
    {
        if (justUpdated) await Task.Delay(StartWatch + TimeSpan.FromSeconds(5));
        for (var attempt = 0; attempt < 20; attempt++)
        {
            if (TryDelete(WaitingPath(exe)) & TryDelete(PreviousPath(exe))) return;
            await Task.Delay(500);
        }
    }

    private static Process? Start(string program, string exe, IEnumerable<string> arguments)
    {
        var start = new ProcessStartInfo(program) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        return Process.Start(start);
    }

    private static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path); // no error if it doesn't exist
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
