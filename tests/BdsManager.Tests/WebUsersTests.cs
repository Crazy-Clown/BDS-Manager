using BdsManager;

namespace BdsManager.Tests;

public sealed class WebUsersTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "bdsm-webusers-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    private static WebUser User(DateTime passwordSet) => new("Admin", "x", "s", passwordSet, passwordSet);

    [Fact]
    public void A_password_matches_its_own_hash_only()
    {
        var hash = WebPasswords.Hash("correct horse", 1000);
        Assert.True(WebPasswords.Verify("correct horse", hash));
        Assert.False(WebPasswords.Verify("Correct horse", hash));
        Assert.False(WebPasswords.Verify("", hash));
        Assert.NotEqual(hash, WebPasswords.Hash("correct horse", 1000)); // a new salt each time
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a hash")]
    [InlineData("pbkdf2-sha256$x$y$z")]
    public void A_broken_hash_matches_nothing(string stored) => Assert.False(WebPasswords.Verify("anything", stored));

    [Theory]
    [InlineData("", "", false)]
    [InlineData("123456789", "123456789", false)]
    [InlineData("1234567890", "1234567890", true)]
    [InlineData("1234567890", "1234567891", false)]
    public void A_new_password_has_ten_characters_and_is_typed_twice(string password, string again, bool good) =>
        Assert.Equal(good, WebUserDialog.PasswordProblem(password, again) == null);

    [Fact]
    public void A_name_without_an_account_is_locked_out_just_like_one_with()
    {
        var unknown = new WebUnknownNames();
        var logon = new WebLogon("Admin");
        for (var i = 1; i <= WebLockout.MaxFailures; i++)
        {
            Assert.Null(unknown.Left("nobody", Now));
            logon = WebLockout.Failed(logon, User(Now.AddDays(-1)), Now);
            Assert.Equal(logon.Failures, unknown.Failed(i % 2 == 0 ? "NOBODY " : "nobody", Now).Failures);
        }
        Assert.Equal(WebLockout.Left(logon, User(Now.AddDays(-1)), Now), unknown.Left("Nobody", Now));
        Assert.Null(unknown.Left("someone else", Now));
        Assert.Null(unknown.Left("nobody", Now + WebLockout.LockedFor));
    }

    [Fact]
    public void Only_so_many_unknown_names_are_kept_and_the_newest_stays()
    {
        var unknown = new WebUnknownNames();
        for (var i = 0; i < WebUnknownNames.Most + 50; i++) unknown.Failed("name" + i, Now.AddSeconds(i));
        Assert.Equal(WebUnknownNames.Most, unknown.Count);
        Assert.Equal(2, unknown.Failed("name" + (WebUnknownNames.Most + 49), Now.AddSeconds(WebUnknownNames.Most + 50)).Failures);
    }

    [Fact]
    public void A_signed_out_session_stays_signed_out_after_a_restart_until_it_would_have_expired()
    {
        var signOuts = new WebSignOuts(_folder);
        Assert.False(signOuts.Contains("a"));
        signOuts.Add("a", Now.AddDays(30), Now);
        Assert.True(signOuts.Contains("a"));
        signOuts = new WebSignOuts(_folder); // the web server was started again
        Assert.True(signOuts.Contains("a"));
        signOuts.Add("b", Now.AddDays(60), Now.AddDays(30));
        Assert.False(signOuts.Contains("a")); // its cookie has expired by now
        Assert.True(new WebSignOuts(_folder).Contains("b"));
    }

    [Fact]
    public void Five_failures_lock_the_account_for_15_minutes()
    {
        var user = User(Now.AddDays(-1));
        var logon = new WebLogon("Admin");
        for (var i = 0; i < WebLockout.MaxFailures - 1; i++) logon = WebLockout.Failed(logon, user, Now.AddSeconds(i));
        Assert.Null(WebLockout.Left(logon, user, Now.AddSeconds(5)));

        logon = WebLockout.Failed(logon, user, Now.AddSeconds(10));
        Assert.Equal(TimeSpan.FromMinutes(15), WebLockout.Left(logon, user, Now.AddSeconds(10)));
        Assert.Equal(TimeSpan.FromMinutes(5), WebLockout.Left(logon, user, Now.AddSeconds(10).AddMinutes(10)));
        Assert.Null(WebLockout.Left(logon, user, Now.AddSeconds(10).AddMinutes(15)));
        Assert.Equal(0, WebLockout.Current(logon, user, Now.AddMinutes(30)).Failures);
    }

    [Fact]
    public void Failures_older_than_the_window_are_forgotten()
    {
        var user = User(Now.AddDays(-1));
        var logon = new WebLogon("Admin");
        for (var i = 0; i < WebLockout.MaxFailures - 1; i++) logon = WebLockout.Failed(logon, user, Now);
        logon = WebLockout.Failed(logon, user, Now + WebLockout.Window + TimeSpan.FromSeconds(1));
        Assert.Equal(1, logon.Failures);
        Assert.Null(logon.LockedUntilUtc);
    }

    [Fact]
    public void A_new_password_ends_a_lockout()
    {
        var logon = new WebLogon("Admin");
        var user = User(Now.AddDays(-1));
        for (var i = 0; i < WebLockout.MaxFailures; i++) logon = WebLockout.Failed(logon, user, Now);
        Assert.NotNull(WebLockout.Left(logon, user, Now.AddMinutes(1)));

        var reset = user with { PasswordSetUtc = Now.AddMinutes(1) };
        Assert.Null(WebLockout.Left(logon, reset, Now.AddMinutes(2)));
        Assert.Equal(0, WebLockout.Current(logon, reset, Now.AddMinutes(2)).Failures);
    }

    [Fact]
    public void An_unlock_ends_a_lockout_but_later_failures_count_again()
    {
        var user = User(Now.AddDays(-1));
        var logon = new WebLogon("Admin");
        for (var i = 0; i < WebLockout.MaxFailures; i++) logon = WebLockout.Failed(logon, user, Now);
        var unlocked = user with { UnlockedUtc = Now.AddMinutes(1) };
        Assert.Null(WebLockout.Left(logon, unlocked, Now.AddMinutes(2)));

        logon = WebLockout.Current(logon, unlocked, Now.AddMinutes(2));
        for (var i = 0; i < WebLockout.MaxFailures; i++) logon = WebLockout.Failed(logon, unlocked, Now.AddMinutes(3));
        Assert.NotNull(WebLockout.Left(logon, unlocked, Now.AddMinutes(4)));
    }

    [Fact]
    public void A_sign_in_that_works_clears_the_failures()
    {
        var user = User(Now.AddDays(-1));
        var logon = WebLockout.Failed(new WebLogon("Admin"), user, Now);
        logon = WebLockout.Succeeded(logon, "203.0.113.5", Now.AddSeconds(3));
        Assert.Equal(0, logon.Failures);
        Assert.Equal(Now.AddSeconds(3), logon.LastLogonUtc);
        Assert.Equal("203.0.113.5", logon.LastAddress);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 4)]
    [InlineData(4, 8)]
    [InlineData(20, 8)]
    public void Answers_slow_down_after_failures(int failures, int seconds) =>
        Assert.Equal(TimeSpan.FromSeconds(seconds), WebLockout.Delay(failures));

    [Fact]
    public void The_store_adds_resets_and_deletes_accounts()
    {
        var store = new WebUserStore(_folder);
        Assert.Empty(store.Users());

        var admin = store.Add(" Admin ", "first", Now);
        Assert.Equal("Admin", admin.Name);
        Assert.True(WebPasswords.Verify("first", store.Find("admin")!.PasswordHash));
        Assert.Equal("taken", WebUserStore.NameProblem("ADMIN", store.Users()));
        Assert.Throws<ArgumentException>(() => store.Add("admin", "x", Now));

        store.SetPassword("Admin", "second", Now.AddHours(1));
        var after = store.Find("Admin")!;
        Assert.NotEqual(admin.Stamp, after.Stamp); // signed-in devices are signed out
        Assert.Equal(Now.AddHours(1), after.PasswordSetUtc);
        Assert.Equal(Now, after.CreatedUtc);
        Assert.True(WebPasswords.Verify("second", after.PasswordHash));
        Assert.False(WebPasswords.Verify("first", after.PasswordHash));

        Assert.True(store.Unlock("admin", Now.AddHours(2)));
        Assert.Equal(Now.AddHours(2), store.Find("Admin")!.UnlockedUtc);
        Assert.Equal(after.Stamp, store.Find("Admin")!.Stamp); // an unlock keeps devices signed in
        Assert.DoesNotContain("FreshSinceUtc", File.ReadAllText(Path.Combine(_folder, WebUserStore.UsersFile)));

        Assert.True(store.Delete("ADMIN"));
        Assert.False(store.Delete("Admin"));
        Assert.Empty(store.Users());
    }

    [Fact]
    public void A_renamed_account_keeps_its_password_and_last_sign_in_but_not_its_sessions()
    {
        var store = new WebUserStore(_folder);
        var admin = store.Add("Admin", "pw", Now, email: "admin@example.com");
        store.Add("Second", "pw", Now);
        store.UpdateLogon("Admin", l => l with { LastLogonUtc = Now.AddHours(1) });
        Assert.Throws<ArgumentException>(() => store.Rename("Admin", "second", Now));
        Assert.Throws<ArgumentException>(() => store.Rename("Admin", " ", Now));

        Assert.Equal(admin.Stamp, store.Rename("Admin", "ADMIN", Now).Stamp); // only other capitals: devices stay signed in
        var owner = store.Rename("admin", " Owner ", Now.AddHours(2));
        Assert.Equal(("Owner", admin.PasswordHash, "admin@example.com", Now), (owner.Name, owner.PasswordHash, owner.Email, owner.CreatedUtc));
        Assert.NotEqual(admin.Stamp, owner.Stamp);
        Assert.Equal(Now.AddHours(1), store.Find("Owner")!.EarlierLogonUtc);
        Assert.Null(store.Find("Admin"));
        Assert.Equal(["Owner", "Second"], store.Users().Select(u => u.Name));

        store.SetEmail("Owner", null);
        Assert.Null(store.Find("Owner")!.Email);
        Assert.Equal(owner.Stamp, store.Find("Owner")!.Stamp);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("name@example.com", true)]
    [InlineData("first.last@mail.example.co.uk", true)]
    [InlineData("name", false)]
    [InlineData("name@example", false)]
    [InlineData("name@example.", false)]
    [InlineData("name@.com", false)]
    [InlineData("@example.com", false)]
    [InlineData("a b@example.com", false)]
    [InlineData("a@b@example.com", false)]
    public void Email_addresses_are_checked(string? email, bool good) => Assert.Equal(good, WebUserDialog.EmailProblem(email) == null);

    [Fact]
    public void Sign_in_records_of_deleted_accounts_are_dropped()
    {
        var store = new WebUserStore(_folder);
        store.Add("Admin", "pw", Now);
        store.Add("Second", "pw", Now);
        store.UpdateLogon("Second", l => l with { Failures = 2 });
        store.Delete("Second");
        store.UpdateLogon("Admin", l => l with { LastLogonUtc = Now });
        Assert.Equal(["Admin"], store.Logons().Select(l => l.Name));
    }

    [Theory]
    [InlineData("", "empty")]
    [InlineData("   ", "empty")]
    [InlineData("a\tb", "control characters")]
    [InlineData("Player One", null)]
    public void Names_are_checked(string name, string? problem) => Assert.Equal(problem, WebUserStore.NameProblem(name, []));

    [Fact]
    public void Names_longer_than_32_characters_are_refused() =>
        Assert.Equal("too long", WebUserStore.NameProblem(new string('a', 33), []));
}
