using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace BdsManager;

/// <summary>
/// Encrypts the passwords and addresses kept in the settings. Normally only this Windows user on this PC can read them. When
/// BDS Manager runs as a Windows service, it does so under two accounts: the user's and the service's. Then they are encrypted
/// for this PC, together with a key in Data\service that only those two accounts, administrators and Windows can read.
/// </summary>
internal static class KeptSecret
{
    private const string ForService = "m:";

    internal static string KeyPath { get; set; } = Path.Combine(ServiceSetup.Folder, "secrets.key");

    public static string Protect(string secret, byte[] purpose)
    {
        var bytes = Encoding.UTF8.GetBytes(secret);
        return ReadKey() is { } key
            ? ForService + Convert.ToBase64String(ProtectedData.Protect(bytes, [.. purpose, .. key], DataProtectionScope.LocalMachine))
            : Convert.ToBase64String(ProtectedData.Protect(bytes, purpose, DataProtectionScope.CurrentUser));
    }

    /// <summary>The secret, or null if there is none or it can't be read here (another user, another PC).</summary>
    public static string? Unprotect(string kept, byte[] purpose)
    {
        if (string.IsNullOrEmpty(kept)) return null;
        try
        {
            if (!kept.StartsWith(ForService, StringComparison.Ordinal))
                return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(kept), purpose, DataProtectionScope.CurrentUser));
            return ReadKey() is { } key
                ? Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(kept[ForService.Length..]), [.. purpose, .. key], DataProtectionScope.LocalMachine))
                : null;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException) { return null; }
    }

    private static byte[]? ReadKey()
    {
        try { return File.Exists(KeyPath) && File.ReadAllBytes(KeyPath) is { Length: 32 } key ? key : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>From now on secrets are encrypted for the service too. The folder must be closed to others already.</summary>
    public static void MakeKey()
    {
        if (ReadKey() == null) File.WriteAllBytes(KeyPath, RandomNumberGenerator.GetBytes(32));
    }

    public static void DeleteKey() => File.Delete(KeyPath);

    /// <summary>
    /// Every secret in the settings encrypted anew, after <paramref name="change"/> decided for whom. One that can't be read
    /// stays as it is. Returns the setters of the new values, so nothing is changed before all of them are made.
    /// </summary>
    public static List<Action> Again(IEnumerable<(string Kept, byte[] Purpose, Action<string> Set)> secrets, Action change)
    {
        var known = secrets.Select(s => (s.Purpose, s.Set, Secret: Unprotect(s.Kept, s.Purpose))).Where(s => s.Secret != null).ToList();
        change();
        return [.. known.Select(s => { var again = Protect(s.Secret!, s.Purpose); return (Action)(() => s.Set(again)); })];
    }
}
