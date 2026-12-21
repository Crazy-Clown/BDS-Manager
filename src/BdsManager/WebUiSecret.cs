using System.Security.Cryptography;
using System.Text;

namespace BdsManager;

/// <summary>
/// Secrets of the Web Management UI kept in the settings (the certificate's password; later the Cloudflare token),
/// encrypted so only this Windows user on this PC can read them, as the Discord webhook is.
/// </summary>
public static class WebUiSecret
{
    private static readonly byte[] Purpose = Encoding.UTF8.GetBytes("BDS Manager Web UI");

    public static string Protect(string secret) =>
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(secret), Purpose, DataProtectionScope.CurrentUser));

    /// <summary>The secret, or null if there is none or it can't be read here (another user, another PC).</summary>
    public static string? Unprotect(string kept)
    {
        if (string.IsNullOrEmpty(kept)) return null;
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(kept), Purpose, DataProtectionScope.CurrentUser)); }
        catch (Exception ex) when (ex is CryptographicException or FormatException) { return null; }
    }
}
