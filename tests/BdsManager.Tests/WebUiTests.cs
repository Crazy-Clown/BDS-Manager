using System.Drawing;
using System.Net;
using System.Windows.Forms;
using System.Security.Cryptography.X509Certificates;
using BdsManager;

namespace BdsManager.Tests;

public sealed class WebUiTests
{
    [Theory]
    [InlineData("info: Microsoft.Hosting.Lifetime[14] Now listening on: https://[::]:8080", AppLogLevel.Info, "Now listening on: https://[::]:8080")]
    [InlineData("warn: Microsoft.AspNetCore.Server.Kestrel[0] Something odd", AppLogLevel.Warning, "Something odd")]
    [InlineData("fail: Program[0] Broken: [x] y", AppLogLevel.Error, "Broken: [x] y")]
    [InlineData("crit: X[1] Down", AppLogLevel.Error, "Down")]
    [InlineData("plain text", AppLogLevel.Info, "plain text")]
    public void Log_lines_of_the_web_server_get_their_level(string line, AppLogLevel level, string message) =>
        Assert.Equal(new WebUiLogLine(level, message), WebUiHost.ParseLogLine(line));

    [Fact]
    public void Other_Windows_users_are_kept_out_of_the_web_folder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "bdsm-webui-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, "users.json");
            File.WriteAllText(file, "there before");
            var everyone = new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.BuiltinUsersSid, null);
            var open = new DirectoryInfo(folder).GetAccessControl();
            open.AddAccessRule(new(everyone, System.Security.AccessControl.FileSystemRights.Modify, System.Security.AccessControl.InheritanceFlags.ObjectInherit,
                System.Security.AccessControl.PropagationFlags.None, System.Security.AccessControl.AccessControlType.Allow));
            new DirectoryInfo(folder).SetAccessControl(open);
            bool UsersGetIn(System.Security.AccessControl.FileSystemSecurity of) => of.GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier))
                .Cast<System.Security.AccessControl.FileSystemAccessRule>().Any(r => r.IdentityReference == everyone);
            Assert.True(UsersGetIn(new FileInfo(file).GetAccessControl()));

            Assert.True(WebUiHost.ProtectFolder(folder));
            Assert.False(UsersGetIn(new DirectoryInfo(folder).GetAccessControl()));
            Assert.False(UsersGetIn(new FileInfo(file).GetAccessControl())); // a file that was there already
            Assert.Equal("there before", File.ReadAllText(file)); // this user still gets in
            File.WriteAllText(Path.Combine(folder, "new.json"), "");
            Assert.False(UsersGetIn(new FileInfo(Path.Combine(folder, "new.json")).GetAccessControl()));
            Assert.False(WebUiHost.ProtectFolder(folder)); // nothing left to change
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void The_web_server_files_inside_the_exe_are_written_only_when_missing_or_different()
    {
        var folder = Path.Combine(Path.GetTempPath(), "bdsm-webui-" + Guid.NewGuid().ToString("N"));
        var assembly = typeof(WebUiTests).Assembly;
        try
        {
            Assert.Equal(1, WebUiHost.UnpackFiles(assembly, folder)); // missing: written
            var file = Path.Combine(folder, "sample.txt");
            Assert.Equal("A file the web server would have.", File.ReadAllText(file).TrimEnd()); // its line end as git checked it out
            File.WriteAllText(Path.Combine(folder, WebUiHost.CertificateName), "kept");
            Assert.Equal(0, WebUiHost.UnpackFiles(assembly, folder)); // the same: left alone
            File.WriteAllText(file, "an older version");
            Assert.Equal(1, WebUiHost.UnpackFiles(assembly, folder)); // different: replaced
            Assert.Equal("A file the web server would have.", File.ReadAllText(file).TrimEnd()); // its line end as git checked it out
            Assert.Equal("kept", File.ReadAllText(Path.Combine(folder, WebUiHost.CertificateName))); // the rest stays
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void The_Lets_Encrypt_setup_only_continues_from_the_token_once_Cloudflare_accepted_it() => OreTests.OnUiThread(() =>
    {
        using var window = new WebHttpsWindow(null, null, [new PcAddress("192.0.2.10", "Ethernet")], 8080, _ => { }, SystemIcons.Application);
        window.Opacity = 0;
        window.Show(); // opens at the API token
        static IEnumerable<Control> All(Control of) => of.Controls.Cast<Control>().SelectMany(c => All(c).Prepend(c));
        var go = All(window).OfType<OreButton>().Single(b => b.Text == "Continue");
        Assert.False(go.Enabled); // no token yet
        All(window).OfType<OreTextBox>().Single(b => b.UseSystemPasswordChar).Text = "a-token-not-checked"; // the API token box
        Assert.False(go.Enabled); // typed, but not checked with Cloudflare
    });

    [Fact]
    public void Empty_log_lines_are_left_out()
    {
        Assert.Null(WebUiHost.ParseLogLine(null));
        Assert.Null(WebUiHost.ParseLogLine("   "));
    }

    [Fact]
    public void The_firewall_rule_is_changed_in_place_and_open_to_any_address()
    {
        var script = FirewallRules.BuildWebUiScript(@"C:\BDS\Data\webui\BDS-Manager-Web.exe", 8443, @"C:\Temp\e.txt");
        Assert.Contains("Set-NetFirewallPortFilter -Protocol TCP -LocalPort 8443", script);
        Assert.Contains(@"Set-NetFirewallApplicationFilter -Program 'C:\BDS\Data\webui\BDS-Manager-Web.exe'", script);
        Assert.Contains("Set-NetFirewallAddressFilter -RemoteAddress Any", script);
        Assert.Contains("-RemoteAddress Any -Profile", script);
        Assert.DoesNotContain("LocalSubnet", script);
        Assert.Contains($"-DisplayName '{FirewallRules.WebUiRuleName}'", script);
        Assert.DoesNotContain("Remove-NetFirewallRule", script); // never taken away and made again
        Assert.DoesNotContain("UDP", script);
    }

    [Fact]
    public void The_self_signed_certificate_is_for_this_PC_and_opens_with_its_password()
    {
        var folder = Path.Combine(Path.GetTempPath(), "bds-webui-test-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(folder, "certificate.pfx");
        try
        {
            var password = WebUiHost.MakeSelfSignedCertificate(path, ["localhost", "MYPC"], [IPAddress.Loopback, IPAddress.Parse("192.0.2.5")], DateTimeOffset.Now);
            Assert.True(password.Length >= 24);
            Assert.NotNull(WebUiHost.Thumbprint(path, password));
            Assert.Null(WebUiHost.Thumbprint(path, "wrong"));
            using var certificate = X509CertificateLoader.LoadPkcs12FromFile(path, password);
            Assert.True(certificate.HasPrivateKey);
            Assert.True(certificate.NotAfter > DateTime.Now.AddYears(1));
            var names = certificate.Extensions.OfType<X509SubjectAlternativeNameExtension>().Single();
            Assert.Contains("MYPC", names.EnumerateDnsNames());
            Assert.Contains(IPAddress.Parse("192.0.2.5"), names.EnumerateIPAddresses());
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Secrets_are_kept_encrypted_and_read_back()
    {
        var kept = WebUiSecret.Protect("s3cret");
        Assert.DoesNotContain("s3cret", kept);
        Assert.Equal("s3cret", WebUiSecret.Unprotect(kept));
        Assert.Null(WebUiSecret.Unprotect(""));
        Assert.Null(WebUiSecret.Unprotect("not base64!"));
    }

    [Fact]
    public void The_web_UI_is_off_at_first_on_port_8080()
    {
        var settings = new AppSettings();
        Assert.False(settings.WebUiOn);
        Assert.Equal(8080, settings.WebUiPort);
        settings.WebUiPort = 0;
        Assert.Equal(8080, settings.WebUiPort);
    }
}
