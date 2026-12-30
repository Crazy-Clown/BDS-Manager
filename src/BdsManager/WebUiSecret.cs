using System.Text;

namespace BdsManager;

/// <summary>
/// Secrets of the Web Management UI kept in the settings (the certificate's password; later the Cloudflare token),
/// encrypted so only this Windows user on this PC (and the BDS Manager service, if it is on) can read them. See KeptSecret.
/// </summary>
public static class WebUiSecret
{
    internal static readonly byte[] Purpose = Encoding.UTF8.GetBytes("BDS Manager Web UI");

    public static string Protect(string secret) => KeptSecret.Protect(secret, Purpose);

    /// <summary>The secret, or null if there is none or it can't be read here (another user, another PC).</summary>
    public static string? Unprotect(string kept) => KeptSecret.Unprotect(kept, Purpose);
}
