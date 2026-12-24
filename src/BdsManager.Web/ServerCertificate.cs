using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace BdsManager.Web;

/// <summary>
/// The certificate the web server shows browsers, with the certificates above it (Let's Encrypt's) so a browser can check
/// it. It can be replaced while the server runs: BDS Manager writes the new file and sends "certificate" and the new
/// password on standard input; the next connection gets it, and no one is signed out.
/// </summary>
internal sealed class ServerCertificate(string path)
{
    private volatile SslStreamCertificateContext? _current;

    public SslStreamCertificateContext Current => _current ?? throw new InvalidOperationException("No certificate was loaded.");

    public string Thumbprint { get; private set; } = "";

    /// <summary>Reads the file. The certificate in use stays if it can't be read.</summary>
    /// <exception cref="System.Security.Cryptography.CryptographicException">The file or its password is wrong.</exception>
    /// <exception cref="IOException">The file can't be read.</exception>
    public void Load(string password)
    {
        // Not EphemeralKeySet: Windows TLS (SChannel) can't use a key that isn't stored.
        var all = X509CertificateLoader.LoadPkcs12CollectionFromFile(path, password);
        var leaf = all.FirstOrDefault(c => c.HasPrivateKey) ?? throw new System.Security.Cryptography.CryptographicException("The file has no certificate with a private key.");
        var chain = new X509Certificate2Collection();
        foreach (var other in all) if (other != leaf) chain.Add(other);
        _current = SslStreamCertificateContext.Create(leaf, chain, offline: true);
        Thumbprint = leaf.Thumbprint;
    }

    /// <summary>A line BDS Manager sent after the first one: the password of a new certificate file, or null if it is something else.</summary>
    public static string? NewPassword(string line) =>
        line.StartsWith(Command, StringComparison.Ordinal) && line.Length > Command.Length ? line[Command.Length..] : null;

    public const string Command = "certificate ";

    /// <summary>The TLS settings for each connection: the certificate in use just then, and no version older than 1.2, whatever Windows allows.</summary>
    public ValueTask<SslServerAuthenticationOptions> OptionsAsync() => ValueTask.FromResult(new SslServerAuthenticationOptions
    {
        ServerCertificateContext = Current,
        EnabledSslProtocols = System.Security.Authentication.SslProtocols.Tls12 | System.Security.Authentication.SslProtocols.Tls13,
        ApplicationProtocols = [SslApplicationProtocol.Http2, SslApplicationProtocol.Http11],
    });
}
