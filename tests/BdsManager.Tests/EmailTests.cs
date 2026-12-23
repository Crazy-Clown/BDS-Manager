using System.Drawing;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using BdsManager;

namespace BdsManager.Tests;

public sealed class EmailTests : IDisposable
{
    private const string Password = "s3cret-pass";
    private readonly string _folder = Directory.CreateTempSubdirectory("bds-mail-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>A mail server on this PC that takes one connection, with a self-signed certificate.</summary>
    private sealed class FakeServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly bool _tls;
        public List<string> Lines { get; } = [];
        public bool Encrypted { get; private set; }
        public Task Done { get; }
        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public FakeServer(bool tls = true)
        {
            _tls = tls;
            _listener.Start();
            Done = Task.Run(ServeAsync);
        }

        private async Task ServeAsync()
        {
            try
            {
                using var client = await _listener.AcceptTcpClientAsync();
                Stream stream = client.GetStream();
                async Task Say(string text) => await stream.WriteAsync(Encoding.ASCII.GetBytes(text + "\r\n"));
                async Task<string?> Hear()
                {
                    var line = new List<byte>();
                    var one = new byte[1];
                    while (await stream.ReadAsync(one) == 1)
                    {
                        if (one[0] == '\n') return Encoding.UTF8.GetString([.. line]).TrimEnd('\r');
                        line.Add(one[0]);
                    }
                    return null;
                }
                await Say("220 test");
                while (await Hear() is { } line)
                {
                    Lines.Add(line);
                    if (line.StartsWith("EHLO")) await Say(_tls && !Encrypted ? "250-test\r\n250 STARTTLS" : "250-test\r\n250 AUTH PLAIN");
                    else if (line == "STARTTLS")
                    {
                        await Say("220 go");
                        using var key = RSA.Create(2048);
                        using var made = new CertificateRequest("CN=test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1).CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(1));
                        var ssl = new SslStream(stream);
                        await ssl.AuthenticateAsServerAsync(X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pfx), null));
                        stream = ssl;
                        Encrypted = true;
                    }
                    else if (line.StartsWith("AUTH PLAIN"))
                    {
                        var sent = line.Split(' ') is [_, _, var given] ? given : null;
                        if (sent == null) { await Say("334 "); sent = await Hear(); }
                        await Say(Encoding.UTF8.GetString(Convert.FromBase64String(sent!)) == $"\0user\0{Password}" ? "235 ok" : "535 wrong");
                    }
                    else if (line == "DATA")
                    {
                        await Say("354 go");
                        while (await Hear() is { } data && data != ".") Lines.Add(data);
                        await Say("250 taken");
                    }
                    else if (line == "QUIT") { await Say("221 bye"); return; }
                    else await Say("250 ok");
                }
            }
            catch (Exception ex) when (ex is IOException or SocketException or System.Security.Authentication.AuthenticationException or ObjectDisposedException) { }
        }

        public void Dispose() => _listener.Stop();
    }

    private static SmtpSettings For(FakeServer server) => new()
    {
        Server = "127.0.0.1", Port = server.Port, Username = "user", ProtectedPassword = WebUiSecret.Protect(Password), SenderEmail = "me@example.com",
    };

    /// <summary>Sends a test email; what went wrong, if anything, and what is in the log.</summary>
    private async Task<(Exception? Problem, string Log)> SendAsync(SmtpSettings settings, params string[] recipients)
    {
        Exception? problem;
        using (var log = new AppLog(_folder))
            problem = await Record.ExceptionAsync(() => EmailSender.SendAsync("the test email", settings, recipients, "Subject here", "Line one\n\nLine two", log));
        return (problem, string.Concat(Directory.GetFiles(Path.Combine(_folder, AppLog.FolderName), "*.log").Select(File.ReadAllText)));
    }

    [Fact]
    public async Task An_email_goes_encrypted_and_signed_in_from_the_sender_to_the_sender()
    {
        using var server = new FakeServer();
        var (problem, log) = await SendAsync(For(server));
        Assert.Null(problem);
        await server.Done;
        Assert.True(server.Encrypted);
        Assert.Contains(server.Lines, l => l.StartsWith("MAIL FROM:<me@example.com>"));
        Assert.Contains(server.Lines, l => l.StartsWith("RCPT TO:<me@example.com>"));
        Assert.Contains("Subject: Subject here", server.Lines);
        Assert.Contains("Line two", server.Lines);
        Assert.Contains($"INFO    | SMTP: sending the test email to 1 recipient(s) through 127.0.0.1:{server.Port} (STARTTLS, certificate not verified, with authentication)", log);
        Assert.Contains("INFO    | SMTP: the test email was sent in", log);
        Assert.DoesNotContain(Password, log);
    }

    [Fact]
    public async Task Each_recipient_gets_the_email()
    {
        using var server = new FakeServer();
        Assert.Null((await SendAsync(For(server), "a@example.com", "b@example.org")).Problem);
        await server.Done;
        Assert.Equal(["RCPT TO:<a@example.com>", "RCPT TO:<b@example.org>"], server.Lines.Where(l => l.StartsWith("RCPT")).Select(l => l.Split(' ')[0] + " " + l.Split(' ')[1]));
    }

    [Fact]
    public void Recipients_are_separated_by_commas_or_lines()
    {
        var (good, bad) = EmailSender.ReadRecipients(" a@example.com, b@example.com\r\nc@example.org,\r\n\r\nA@example.com, nobody ");
        Assert.Equal(["a@example.com", "b@example.com", "c@example.org"], good);
        Assert.Equal(["nobody"], bad);
    }

    [Theory]
    [InlineData("[BDS-Manager]", "[BDS-Manager] It happened")]
    [InlineData("  Home:  ", "Home: It happened")]
    [InlineData("", "It happened")]
    public void The_subject_is_the_prefix_and_the_event(string prefix, string subject) => Assert.Equal(subject, EmailSender.Subject(prefix, "It happened"));

    [Fact]
    public async Task A_certificate_that_is_not_valid_is_refused_when_it_must_be_verified()
    {
        using var server = new FakeServer();
        var settings = For(server);
        settings.VerifyCertificate = true;
        var (problem, log) = await SendAsync(settings);
        Assert.IsType<MailKit.Security.SslHandshakeException>(problem);
        Assert.True(EmailSender.IsFailure(problem));
        Assert.DoesNotContain(server.Lines, l => l.StartsWith("AUTH"));
        Assert.Contains("ERROR   | SMTP: the test email could not be sent: SslHandshakeException", log);
    }

    /// <summary>The password never goes over a connection that isn't encrypted when a secure one is required.</summary>
    [Fact]
    public async Task Nothing_is_sent_when_the_server_has_no_encryption_but_it_is_required()
    {
        using var server = new FakeServer(tls: false);
        var (problem, _) = await SendAsync(For(server));
        Assert.True(EmailSender.IsFailure(problem!));
        Assert.DoesNotContain(server.Lines, l => l.StartsWith("AUTH") || l.StartsWith("MAIL"));
    }

    [Fact]
    public async Task Without_encryption_or_signing_in_it_is_sent_plainly()
    {
        using var server = new FakeServer(tls: false);
        var settings = For(server);
        settings.Secure = settings.Authenticate = false;
        Assert.Null((await SendAsync(settings)).Problem);
        await server.Done;
        Assert.DoesNotContain(server.Lines, l => l.StartsWith("AUTH"));
        Assert.Contains("DATA", server.Lines);
    }

    [Fact]
    public async Task A_wrong_password_and_an_unreachable_server_are_in_the_log_without_the_password()
    {
        using var server = new FakeServer();
        var settings = For(server);
        settings.ProtectedPassword = WebUiSecret.Protect("other-pass");
        var (problem, log) = await SendAsync(settings);
        Assert.IsType<MailKit.Security.AuthenticationException>(problem);
        Assert.Contains("ERROR   | SMTP: the test email could not be sent: AuthenticationException", log);
        Assert.DoesNotContain("other-pass", log);

        server.Dispose();
        (problem, log) = await SendAsync(settings);
        Assert.IsAssignableFrom<SocketException>(problem);
        Assert.Contains("SocketException", log);
    }

    [Fact]
    public void The_settings_are_app_wide_and_never_hold_the_password_readable()
    {
        var json = JsonSerializer.Serialize(new AppSettings { EmailModule = true, Smtp = new() { Server = "smtp.example.com", SenderEmail = "me@example.com", Username = "me", ProtectedPassword = WebUiSecret.Protect(Password) } });
        Assert.DoesNotContain(Password, json);
        var read = JsonSerializer.Deserialize<AppSettings>(json)!;
        Assert.True(read.EmailModule && read.Smtp.Ready);
        Assert.Equal(Password, WebUiSecret.Unprotect(read.Smtp.ProtectedPassword));
        Assert.False(new AppSettings().EmailModule || new AppSettings().EmailTriggers.Count > 0 || new AppSettings().Smtp.Ready);
        foreach (var name in new[] { nameof(AppSettings.EmailModule), nameof(AppSettings.EmailTriggers), nameof(AppSettings.EmailAppUpdateSent), nameof(AppSettings.Smtp), nameof(AppSettings.SmtpPerInstance), nameof(AppSettings.EmailRecipients), nameof(AppSettings.EmailWebUsers), nameof(AppSettings.EmailSubjectPrefix) })
            Assert.True(typeof(AppSettings).GetProperty(name)!.IsDefined(typeof(AppWideAttribute), false));
    }

    [Theory]
    [InlineData("me@example.com", true)]
    [InlineData("me", false)]
    [InlineData("", false)]
    [InlineData("Me <me@example.com>", false)]
    [InlineData("a@example.com, b@example.com", false)]
    public void Only_one_plain_address_is_a_sender(string text, bool good) => Assert.Equal(good, SmtpSettings.IsAddress(text));

    [Fact]
    public void Test_Settings_is_greyed_out_after_a_success_until_something_changes()
    {
        var seen = new List<bool>();
        var sent = 0;
        List<string> asked = [], sentTo = [];
        IReadOnlyList<string>? typed = ["you@example.org"];
        OreTests.OnUiThread(() =>
        {
            Exception? answer = new SocketException(10061);
            using var window = new SmtpSetupWindow(new() { Server = "smtp.example.com", Username = "me", SenderEmail = "me@example.com" }, true, [], 0, [], SystemIcons.Application,
                (_, to, _) => { sentTo.Add(string.Join(',', to)); sent++; return answer == null ? Task.CompletedTask : Task.FromException(answer); },
                first => { asked.Add(string.Join(',', first)); return typed; });
            T Part<T>(string name) => (T)typeof(SmtpSetupWindow).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
            var run = typeof(SmtpSetupWindow).GetMethod("TestAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
            void Test() { ((Task)run.Invoke(window, null)!).GetAwaiter().GetResult(); seen.Add(Part<OreButton>("_test").Enabled); }

            Test(); // fails: can be tried again
            typed = null;
            Test(); // cancelled: nothing is sent
            typed = ["other@example.org"];
            answer = null;
            Test(); // works: greyed out
            Part<OreTextBox>("_server").Text = "mail.example.com";
            seen.Add(Part<OreButton>("_test").Enabled);
            Part<OreCheckBox>("_authenticate").Checked = false;
            seen.Add(Part<OreTextBox>("_password").Enabled);
            Part<OreTextBox>("_senderEmail").Text = "nobody";
            Test(); // not an address: nothing is sent
        });
        Assert.Equal([true, true, false, true, false, true], seen);
        Assert.Equal(["me@example.com", "you@example.org", "you@example.org"], asked);
        Assert.Equal(["you@example.org", "other@example.org"], sentTo);
        Assert.Equal(2, sent);
    }

    /// <summary>What is typed for one instance is kept while another is shown, and only what was changed is saved.</summary>
    [Fact]
    public void Settings_apply_to_all_instances_or_to_each()
    {
        var seen = new List<string>();
        OreTests.OnUiThread(() =>
        {
            SmtpSettings Of(string server) => new() { Server = server, Username = "me", SenderEmail = "me@example.com" };
            using var window = new SmtpSetupWindow(Of("all.example.com"), true, [new("One", Color.Red, null), new("Two", Color.Blue, Of("two.example.com")), new("Three", Color.Green, null)], 0, [], SystemIcons.Application, (_, _, _) => Task.CompletedTask);
            T Part<T>(string name) => (T)typeof(SmtpSetupWindow).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
            var keep = typeof(SmtpSetupWindow).GetMethod("Keep", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var (forAll, choice, server) = (Part<OreCheckBox>("_forAll"), Part<OreComboBox>("_instance"), Part<OreTextBox>("_server"));
            seen.Add(server.Text);
            forAll.Checked = false;
            seen.Add(server.Text); // One has none of its own: that of all
            choice.SelectedIndex = 1;
            seen.Add(server.Text);
            choice.SelectedIndex = 0;
            server.Text = "";
            choice.SelectedIndex = 2;
            seen.Add($"{keep.Invoke(window, null)} {choice.SelectedIndex}"); // One can't be saved so, and is shown again
            server.Text = "one.example.com";
            choice.SelectedIndex = 1;
            choice.SelectedIndex = 0;
            seen.Add(server.Text);
            seen.Add($"{keep.Invoke(window, null)} {window.ForAll} {window.ChangedShared == null} {string.Join(',', window.ChangedInstances.Select(c => $"{c.Instance}={c.Settings.Server}"))}");
        });
        Assert.Equal(["all.example.com", "all.example.com", "two.example.com", "False 0", "one.example.com", "True False True 0=one.example.com"], seen);
    }

    [Fact]
    public void Without_instances_the_switch_can_still_be_used()
    {
        var seen = new List<string>();
        OreTests.OnUiThread(() =>
        {
            using var window = new SmtpSetupWindow(new(), true, [], 0, [], SystemIcons.Application, (_, _, _) => Task.CompletedTask);
            var forAll = (OreCheckBox)typeof(SmtpSetupWindow).GetField("_forAll", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
            var keep = typeof(SmtpSetupWindow).GetMethod("Keep", BindingFlags.NonPublic | BindingFlags.Instance)!;
            seen.Add($"{forAll.Enabled} {forAll.Checked}");
            forAll.Checked = false;
            seen.Add($"{keep.Invoke(window, null)} {window.ForAll} {window.ChangedShared == null}");
        });
        Assert.Equal(["True True", "True False True"], seen);
    }

    [Fact]
    public void Every_trigger_has_a_switch_and_starts_as_chosen()
    {
        var changed = new List<string>();
        var texts = new List<string>();
        OreTests.OnUiThread(() =>
        {
            using var window = new SendTriggersWindow(what => what == DiscordEvent.Crash, (what, on) => changed.Add($"{what} {on}"), SystemIcons.Application);
            IEnumerable<Control> All(Control c) => c.Controls.Cast<Control>().SelectMany(x => All(x).Prepend(x));
            var boxes = All(window).OfType<OreCheckBox>().ToList();
            texts.AddRange(boxes.Where(b => b.Checked).Select(b => b.Text).Prepend($"{boxes.Count}"));
            foreach (var box in boxes.Where(b => b.Text is "Server crashes" or "Backup failed")) box.Checked = !box.Checked;
        });
        Assert.Equal(["12", "Server crashes"], texts);
        Assert.Equal(["Crash False", "BackupFailed True"], changed);
    }

    [Fact]
    public void Web_users_with_an_email_address_are_added_once()
    {
        static WebUser User(string name, string? email) => new(name, "", "", default, default, Email: email);
        WebUser[] users = [User("A", "a@example.com"), User("B", null), User("C", "C@example.org"), User("D", "c@example.org"), User("E", "nobody")];
        Assert.Equal(["A@example.com", "x@example.com", "C@example.org"], EmailSender.WithUsers(["A@example.com", "x@example.com"], users));
        Assert.Equal(["a@example.com", "C@example.org"], EmailSender.WithUsers([], users));
        Assert.Empty(EmailSender.WithUsers([], []));
        Assert.False(new AppSettings().EmailWebUsers);
    }

    [Fact]
    public void Queued_emails_go_in_order_and_one_that_fails_does_not_stop_the_rest()
    {
        var (sent, done) = (new List<string>(), new List<bool>());
        using var log = new AppLog(_folder);
        var queue = new EmailQueue(log, async (_, _, _, subject, _) =>
        {
            await Task.Delay(subject == "1" ? 50 : 1);
            if (subject == "2") throw new IOException("no");
            sent.Add(subject);
        });
        foreach (var subject in new[] { "1", "2", "3" }) queue.Add("an email", new(), [], subject, "", done.Add);
        queue.Finish(TimeSpan.FromSeconds(10));
        Assert.Equal(["1", "3"], sent);
        Assert.Equal([true, false, true], done);
    }

    [Fact]
    public void An_instance_has_its_own_mail_server()
    {
        Assert.False(typeof(AppSettings).GetProperty(nameof(AppSettings.OwnSmtp))!.IsDefined(typeof(AppWideAttribute), false));
        Assert.Null(new AppSettings().OwnSmtp);
        Assert.False(new AppSettings().SmtpPerInstance);
    }
}
