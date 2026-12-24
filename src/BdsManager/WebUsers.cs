using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BdsManager;

// The accounts of the Web Management UI. This file is part of both BDS Manager and its web server (BdsManager.Web links
// it in), so it uses nothing of Windows or Windows Forms, and no translated text.
//
// Three files in Data\webui, each written by one program only:
//   users.json  — the accounts: BDS Manager writes it (add, rename, delete, new password); the web server only reads it.
//   logons.json — sign-ins and lockouts: the web server writes it; BDS Manager only reads it, to show them.
//   signedout.json — sessions that were signed out before their time: the web server's alone.
// A new password ends the account's sessions and lockout: both belong to the password they were made with.

/// <summary>One account. The password is kept only as a salted hash.</summary>
/// <param name="Stamp">Changes with every new password: a session made before it is no longer valid.</param>
/// <param name="Email">The email address of whoever uses it, if given. Nothing is sent there so far.</param>
/// <param name="EarlierLogonUtc">The last sign-in under an earlier name, because logons.json goes by name.</param>
/// <param name="Permission">What the account may do. Not used yet: every account may do everything.</param>
public sealed record WebUser(string Name, string PasswordHash, string Stamp, DateTime CreatedUtc, DateTime PasswordSetUtc, string? Permission = null,
    DateTime? UnlockedUtc = null, DateTime? EarlierLogonUtc = null, string? Email = null)
{
    /// <summary>Failed sign-ins and lockouts from before this no longer count: a new password, or an unlock in BDS Manager.</summary>
    [JsonIgnore] public DateTime FreshSinceUtc => UnlockedUtc is { } unlocked && unlocked > PasswordSetUtc ? unlocked : PasswordSetUtc;
}

/// <summary>What happened at the sign-ins of one account.</summary>
/// <param name="Failures">Failed sign-ins in a row, since <see cref="FailuresSinceUtc"/>.</param>
/// <param name="LockedUntilUtc">Locked out until then, after too many failures.</param>
public sealed record WebLogon(string Name, DateTime? LastLogonUtc = null, string? LastAddress = null, int Failures = 0,
    DateTime? FailuresSinceUtc = null, DateTime? LockedUntilUtc = null);

public static class WebPasswords
{
    private const string Scheme = "pbkdf2-sha256";
    public const int Iterations = 600_000; // OWASP's advice for PBKDF2 with SHA-256
    private const int SaltBytes = 16, HashBytes = 32;

    /// <summary>The fewest characters of a new password. One set before there was a rule still works.</summary>
    public const int MinLength = 10;

    public static string Hash(string password, int iterations = Iterations)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, HashBytes);
        return $"{Scheme}${iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    /// <summary>Whether the password is the one the hash was made from. Takes as long for a wrong one as for the right one.</summary>
    public static bool Verify(string password, string stored)
    {
        var parts = stored.Split('$');
        if (parts.Length != 4 || parts[0] != Scheme || !int.TryParse(parts[1], out var iterations) || iterations < 1) return false;
        try
        {
            var salt = Convert.FromBase64String(parts[2]);
            var expected = Convert.FromBase64String(parts[3]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException) { return false; }
    }

    /// <summary>A hash of no account's password: checked against when the name is unknown, so that takes as long as a real one.</summary>
    public static readonly string Decoy = Hash(Convert.ToBase64String(RandomNumberGenerator.GetBytes(18)));
}

/// <summary>
/// When an account is locked out: after <see cref="MaxFailures"/> failed sign-ins within <see cref="Window"/>, for
/// <see cref="LockedFor"/>. Each failure also makes the next answer wait a little longer, so guessing is slow anyway.
/// </summary>
public static class WebLockout
{
    public const int MaxFailures = 5;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan LockedFor = TimeSpan.FromMinutes(15);

    /// <summary>The sign-in record as it stands for this account now: what came before its newest password no longer counts.</summary>
    public static WebLogon Current(WebLogon logon, WebUser user, DateTime now)
    {
        if (logon.FailuresSinceUtc is { } since && (since < user.FreshSinceUtc || now - since > Window) && logon.LockedUntilUtc is not { } _)
            logon = logon with { Failures = 0, FailuresSinceUtc = null };
        if (logon.LockedUntilUtc is { } until && (until <= now || until - LockedFor < user.FreshSinceUtc))
            logon = logon with { LockedUntilUtc = null, Failures = 0, FailuresSinceUtc = null };
        return logon;
    }

    /// <summary>How long the account is still locked out, or null.</summary>
    public static TimeSpan? Left(WebLogon logon, WebUser user, DateTime now) =>
        Current(logon, user, now).LockedUntilUtc is { } until ? until - now : null;

    /// <summary>The record after a failed sign-in: locked out if that was one too many.</summary>
    public static WebLogon Failed(WebLogon logon, WebUser user, DateTime now)
    {
        logon = Current(logon, user, now);
        var failures = logon.Failures + 1;
        var since = logon.FailuresSinceUtc ?? now;
        return failures >= MaxFailures
            ? logon with { Failures = failures, FailuresSinceUtc = since, LockedUntilUtc = now + LockedFor }
            : logon with { Failures = failures, FailuresSinceUtc = since };
    }

    /// <summary>The record after a sign-in that worked.</summary>
    public static WebLogon Succeeded(WebLogon logon, string address, DateTime now) =>
        logon with { LastLogonUtc = now, LastAddress = address, Failures = 0, FailuresSinceUtc = null, LockedUntilUtc = null };

    /// <summary>How long to wait before answering after this many failures in a row: 1, 2, 4 then 8 seconds.</summary>
    public static TimeSpan Delay(int failures) => failures <= 0 ? TimeSpan.Zero : TimeSpan.FromSeconds(Math.Min(8, 1 << Math.Min(failures - 1, 3)));
}

/// <summary>
/// Failed sign-ins under names that no account has. They are locked out by the same rule as real accounts, so the answers
/// don't tell which names exist. Kept in memory only, and no more than <see cref="Most"/> of them.
/// </summary>
public sealed class WebUnknownNames
{
    public const int Most = 1000;

    private static readonly WebUser NoOne = new("", "", "", DateTime.MinValue, DateTime.MinValue);
    private readonly Dictionary<string, WebLogon> _names = new(StringComparer.OrdinalIgnoreCase);

    public int Count { get { lock (_names) return _names.Count; } }

    /// <summary>How long the name is still locked out, or null.</summary>
    public TimeSpan? Left(string name, DateTime now)
    {
        lock (_names) return _names.TryGetValue(Key(name), out var logon) ? WebLockout.Left(logon, NoOne, now) : null;
    }

    /// <summary>Notes a failed sign-in under the name.</summary>
    public WebLogon Failed(string name, DateTime now)
    {
        var key = Key(name);
        lock (_names)
        {
            var logon = WebLockout.Failed(_names.GetValueOrDefault(key) ?? new WebLogon(key), NoOne, now);
            _names[key] = logon;
            if (_names.Count > Most) _names.Remove(_names.Where(n => n.Key != key).MinBy(n => n.Value.LockedUntilUtc ?? n.Value.FailuresSinceUtc).Key);
            return logon;
        }
    }

    // No account's name is longer, so a longer one is only kept in part.
    private static string Key(string name) => name.Trim() is var typed && typed.Length > WebUserStore.MaxNameLength ? typed[..(WebUserStore.MaxNameLength + 1)] : name.Trim();
}

/// <summary>
/// Sessions that were signed out. A session is only a cookie, so without this list a copy of the cookie would go on working
/// after "Sign Out" until it expired. Each is kept until its cookie would have expired, in signedout.json, so a restart forgets none.
/// </summary>
public sealed class WebSignOuts
{
    public const string FileName = "signedout.json";

    private readonly string _path;
    private readonly Dictionary<string, DateTime> _until;

    public WebSignOuts(string folder)
    {
        _path = Path.Combine(folder, FileName);
        _until = WebUserStore.Read<Dictionary<string, DateTime>>(_path) ?? [];
    }

    public bool Contains(string session) { lock (_until) return _until.ContainsKey(session); }

    /// <summary>Ends a session. It has ended even if the file can't be written (an exception says so): then only until a restart.</summary>
    public void Add(string session, DateTime until, DateTime now)
    {
        lock (_until)
        {
            foreach (var old in _until.Where(s => s.Value <= now).Select(s => s.Key).ToList()) _until.Remove(old);
            _until[session] = until;
            WebUserStore.Write(_path, _until);
        }
    }
}

/// <summary>Reads and writes users.json and logons.json in one folder.</summary>
public sealed class WebUserStore(string folder)
{
    public const string UsersFile = "users.json", LogonsFile = "logons.json";
    public const int MaxNameLength = 32;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public string Folder { get; } = folder;
    private string UsersPath => Path.Combine(Folder, UsersFile);
    private string LogonsPath => Path.Combine(Folder, LogonsFile);

    public IReadOnlyList<WebUser> Users() => Read<List<WebUser>>(UsersPath) ?? [];
    public IReadOnlyList<WebLogon> Logons() => Read<List<WebLogon>>(LogonsPath) ?? [];

    /// <summary>When users.json last changed, so a reader knows to read it again.</summary>
    public DateTime UsersChanged => File.Exists(UsersPath) ? File.GetLastWriteTimeUtc(UsersPath) : DateTime.MinValue;
    public DateTime LogonsChanged => File.Exists(LogonsPath) ? File.GetLastWriteTimeUtc(LogonsPath) : DateTime.MinValue;

    public WebUser? Find(string name) => Users().FirstOrDefault(u => SameName(u.Name, name));

    public static bool SameName(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>What is wrong with a new account's name, or null. The texts are for the log; BDS Manager shows its own.</summary>
    public static string? NameProblem(string name, IEnumerable<WebUser> existing)
    {
        name = name.Trim();
        if (name.Length == 0) return "empty";
        if (name.Length > MaxNameLength) return "too long";
        if (name.Any(char.IsControl)) return "control characters";
        if (existing.Any(u => SameName(u.Name, name))) return "taken";
        return null;
    }

    public WebUser Add(string name, string password, DateTime now, string? permission = null, string? email = null)
    {
        var users = Users().ToList();
        if (NameProblem(name, users) is { } problem) throw new ArgumentException($"The name can't be used: {problem}.", nameof(name));
        var user = new WebUser(name.Trim(), WebPasswords.Hash(password), NewStamp(), now, now, permission, Email: email);
        users.Add(user);
        Write(UsersPath, users);
        return user;
    }

    /// <summary>A new password: the account's sessions end, and so does a lockout.</summary>
    public void SetPassword(string name, string password, DateTime now)
    {
        var users = Users().ToList();
        var index = users.FindIndex(u => SameName(u.Name, name));
        if (index < 0) throw new KeyNotFoundException(name);
        users[index] = users[index] with { PasswordHash = WebPasswords.Hash(password), Stamp = NewStamp(), PasswordSetUtc = now };
        Write(UsersPath, users);
    }

    /// <summary>
    /// Another name for an account. Its sessions end, because they are for the old name; failed sign-ins and lockouts
    /// start afresh. Only other capitals change nothing else.
    /// </summary>
    public WebUser Rename(string name, string newName, DateTime now)
    {
        var users = Users().ToList();
        var index = users.FindIndex(u => SameName(u.Name, name));
        if (index < 0) throw new KeyNotFoundException(name);
        var user = users[index];
        if (NameProblem(newName, users.Where(u => u != user)) is { } problem) throw new ArgumentException($"The name can't be used: {problem}.", nameof(newName));
        users[index] = SameName(user.Name, newName)
            ? user with { Name = newName.Trim() }
            : user with
            {
                Name = newName.Trim(), Stamp = NewStamp(), UnlockedUtc = now,
                EarlierLogonUtc = Logons().FirstOrDefault(l => SameName(l.Name, user.Name))?.LastLogonUtc ?? user.EarlierLogonUtc,
            };
        Write(UsersPath, users);
        return users[index];
    }

    /// <summary>The email address of an account; null for none. Devices stay signed in.</summary>
    public void SetEmail(string name, string? email)
    {
        var users = Users().ToList();
        var index = users.FindIndex(u => SameName(u.Name, name));
        if (index < 0) throw new KeyNotFoundException(name);
        users[index] = users[index] with { Email = email };
        Write(UsersPath, users);
    }

    /// <summary>Ends a lockout and forgets failed sign-ins. users.json carries it, because only the web server writes logons.json.</summary>
    public bool Unlock(string name, DateTime now)
    {
        var users = Users().ToList();
        var index = users.FindIndex(u => SameName(u.Name, name));
        if (index < 0) return false;
        users[index] = users[index] with { UnlockedUtc = now };
        Write(UsersPath, users);
        return true;
    }

    public bool Delete(string name)
    {
        var users = Users().ToList();
        if (users.RemoveAll(u => SameName(u.Name, name)) == 0) return false;
        Write(UsersPath, users);
        return true;
    }

    /// <summary>Changes the sign-in record of one account (the web server only).</summary>
    public void UpdateLogon(string name, Func<WebLogon, WebLogon> change)
    {
        var logons = Logons().ToList();
        var index = logons.FindIndex(l => SameName(l.Name, name));
        var changed = change(index < 0 ? new WebLogon(name.Trim()) : logons[index]);
        if (index < 0) logons.Add(changed); else logons[index] = changed;
        // Records of accounts that are gone are dropped along the way.
        var names = Users().Select(u => u.Name).ToList();
        logons.RemoveAll(l => !names.Any(n => SameName(n, l.Name)));
        Write(LogonsPath, logons);
    }

    private static string NewStamp() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    internal static T? Read<T>(string path) where T : class
    {
        for (var attempt = 0; ; attempt++)
        {
            try { return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path)) : null; }
            catch (IOException) when (attempt < 5) { Thread.Sleep(20); } // the other program is writing it
            catch (JsonException) { return null; }
        }
    }

    internal static void Write<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Environment.ProcessId + ".new";
        File.WriteAllText(temp, JsonSerializer.Serialize(value, Json));
        for (var attempt = 0; ; attempt++)
        {
            try { File.Move(temp, path, overwrite: true); return; }
            catch (IOException) when (attempt < 10) { Thread.Sleep(20); } // being read just now
            catch (UnauthorizedAccessException) when (attempt < 10) { Thread.Sleep(20); }
        }
    }
}
