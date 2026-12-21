using System.Collections.Concurrent;
using System.Net;
using System.Security.Claims;
using BdsManager;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace BdsManager.Web;

/// <summary>
/// Signing in and out. A session is a cookie: secure, HttpOnly, SameSite=Strict, for this site only; with "Remember this
/// device" it lasts 30 days, otherwise until the browser closes. It ends when its account gets a new password or is deleted.
/// Too many wrong passwords lock the account out for a while (WebLockout); answers come slower after each one, and an
/// address that guesses at many names is held off too.
/// </summary>
internal sealed class SignIn(WebUserStore store, ILogger<SignIn> log)
{
    public const string Cookie = "__Host-bdsm";
    public const string StampClaim = "bdsm:stamp";
    public static readonly TimeSpan Remembered = TimeSpan.FromDays(30);

    // An address that fails this often within the window waits it out, whatever names it tries.
    private const int MaxAddressFailures = 20;
    private readonly ConcurrentDictionary<IPAddress, List<DateTime>> _byAddress = new();
    private readonly SemaphoreSlim _one = new(1, 1); // one sign-in at a time: the hash is slow on purpose

    private IReadOnlyList<WebUser> _users = [];
    private DateTime _usersRead = DateTime.MinValue;

    /// <summary>The accounts, read again whenever BDS Manager changed them.</summary>
    public IReadOnlyList<WebUser> Users
    {
        get
        {
            var changed = store.UsersChanged;
            if (changed != _usersRead) { _users = store.Users(); _usersRead = changed; }
            return _users;
        }
    }

    public static void AddServices(IServiceCollection services, string folder)
    {
        services.AddSingleton(new WebUserStore(folder));
        services.AddSingleton<SignIn>();
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
        {
            o.Cookie.Name = Cookie;
            o.Cookie.HttpOnly = true;
            o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            o.Cookie.SameSite = SameSiteMode.Strict;
            o.Cookie.Path = "/";
            o.LoginPath = "/signin";
            o.LogoutPath = "/signout";
            o.ExpireTimeSpan = Remembered;
            o.SlidingExpiration = false;
            o.Events.OnValidatePrincipal = context =>
            {
                // Still an account, with the password the session was made with.
                var signIn = context.HttpContext.RequestServices.GetRequiredService<SignIn>();
                var name = context.Principal?.Identity?.Name;
                var stamp = context.Principal?.FindFirst(StampClaim)?.Value;
                var user = name == null ? null : signIn.Users.FirstOrDefault(u => WebUserStore.SameName(u.Name, name));
                if (user == null || user.Stamp != stamp) context.RejectPrincipal();
                return Task.CompletedTask;
            };
        });
        services.AddAuthorization();
        services.AddAntiforgery(o =>
        {
            o.Cookie.Name = "__Host-bdsm-af";
            o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            o.Cookie.SameSite = SameSiteMode.Strict;
            o.FormFieldName = "af";
            o.HeaderName = Api.TokenHeader; // the JSON requests of the pages
        });
    }

    public static void Map(WebApplication app)
    {
        app.MapGet("/signin", (HttpContext context, IAntiforgery antiforgery) =>
            context.User.Identity?.IsAuthenticated == true ? Results.Redirect("/") : Page(context, antiforgery, null, ""));
        app.MapPost("/signin", async (HttpContext context, IAntiforgery antiforgery, SignIn signIn) => await signIn.PostAsync(context, antiforgery))
            .DisableAntiforgery(); // checked by hand, to show the form again instead of an error page
        app.MapPost("/signout", async (HttpContext context, IAntiforgery antiforgery) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest();
            await context.SignOutAsync();
            return Results.Redirect("/signin");
        }).DisableAntiforgery();
    }

    private async Task<IResult> PostAsync(HttpContext context, IAntiforgery antiforgery)
    {
        if (!await antiforgery.IsRequestValidAsync(context)) return Page(context, antiforgery, "webui.signin-expired", "");
        var form = await context.Request.ReadFormAsync();
        var name = form["name"].ToString().Trim();
        var password = form["password"].ToString();
        var remember = form["remember"] == "on";
        var address = context.Connection.RemoteIpAddress ?? IPAddress.None;
        var now = DateTime.UtcNow;

        if (AddressHeldOff(address, now))
        {
            log.LogWarning("Sign-in refused: {Address} failed too often and must wait.", address);
            return Page(context, antiforgery, "webui.signin-device-wait", name);
        }

        TimeSpan delay;
        await _one.WaitAsync();
        try
        {
            var user = Users.FirstOrDefault(u => WebUserStore.SameName(u.Name, name));
            var logon = user == null ? null : store.Logons().FirstOrDefault(l => WebUserStore.SameName(l.Name, user.Name)) ?? new WebLogon(user.Name);
            if (user != null && WebLockout.Left(logon!, user, now) is { } left)
            {
                log.LogWarning("Sign-in refused: {Name} is locked out for {Minutes} more minutes ({Address}).", user.Name, Math.Ceiling(left.TotalMinutes), address);
                return Page(context, antiforgery, "webui.signin-locked", name, ("minutes", $"{Math.Ceiling(left.TotalMinutes)}"));
            }
            var right = WebPasswords.Verify(password, user?.PasswordHash ?? WebPasswords.Decoy);
            if (user != null && right)
            {
                store.UpdateLogon(user.Name, l => WebLockout.Succeeded(l, address.ToString(), now));
                ForgetAddress(address);
                var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, user.Name), new Claim(StampClaim, user.Stamp)], CookieAuthenticationDefaults.AuthenticationScheme);
                await context.SignInAsync(new ClaimsPrincipal(identity), new AuthenticationProperties
                {
                    IsPersistent = remember,
                    ExpiresUtc = remember ? DateTimeOffset.UtcNow + Remembered : null,
                });
                log.LogInformation("{Name} signed in from {Address}{Remembered}.", user.Name, address, remember ? " (this device is remembered for 30 days)" : "");
                return Results.Redirect("/");
            }

            var failures = NoteAddressFailure(address, now);
            if (user != null)
            {
                WebLogon? after = null;
                store.UpdateLogon(user.Name, l => after = WebLockout.Failed(l, user, now));
                failures = after!.Failures;
                if (after.LockedUntilUtc != null)
                    log.LogWarning("{Name} is locked out for {Minutes} minutes after {Count} failed sign-ins (last from {Address}).", user.Name, WebLockout.LockedFor.TotalMinutes, after.Failures, address);
                else log.LogWarning("Failed sign-in for {Name} from {Address} ({Count} in a row).", user.Name, address, after.Failures);
            }
            else log.LogWarning("Failed sign-in for an unknown name from {Address}.", address);
            delay = WebLockout.Delay(failures);
        }
        finally { _one.Release(); }
        // The wait comes after the lock, so wrong passwords for one account don't hold up sign-ins for others.
        await Task.Delay(delay);
        return Page(context, antiforgery, "webui.signin-wrong", name);
    }

    private bool AddressHeldOff(IPAddress address, DateTime now)
    {
        if (!_byAddress.TryGetValue(address, out var times)) return false;
        lock (times)
        {
            times.RemoveAll(t => now - t > WebLockout.Window);
            return times.Count >= MaxAddressFailures;
        }
    }

    private int NoteAddressFailure(IPAddress address, DateTime now)
    {
        var times = _byAddress.GetOrAdd(address, _ => []);
        lock (times)
        {
            times.RemoveAll(t => now - t > WebLockout.Window);
            times.Add(now);
            return times.Count;
        }
    }

    private void ForgetAddress(IPAddress address) => _byAddress.TryRemove(address, out _);

    /// <param name="problem">The key of what went wrong (webui.signin-…), with its values; null for none.</param>
    private static IResult Page(HttpContext context, IAntiforgery antiforgery, string? problem, string name, params (string Name, string Value)[] values)
    {
        var token = antiforgery.GetAndStoreTokens(context).RequestToken ?? "";
        var (text, bridge) = (context.RequestServices.GetRequiredService<WebText>(), context.RequestServices.GetRequiredService<Bridge>());
        var language = bridge.Settings?.Language;
        string T(string key, params (string, string)[] v) => Html.Encode(text.Get(language, key, v));
        var body = $"""
            <form method="post" action="/signin" class="signin card" autocomplete="on">
              <h1 class="brand">BDS Manager</h1>
              <p class="sub">{T("webui.signin-sub")}</p>
              {(problem == null ? "" : $"<p class=\"notice bad\" role=\"alert\">{T(problem, values)}</p>")}
              <input type="hidden" name="af" value="{Html.Encode(token)}">
              <label for="name">{T("webui.name")}</label>
              <input class="field" id="name" name="name" autocomplete="username" required maxlength="{WebUserStore.MaxNameLength}" value="{Html.Encode(name)}" {(name.Length == 0 ? "autofocus" : "")}>
              <label for="password">{T("webui.password")}</label>
              <input class="field" id="password" name="password" type="password" autocomplete="current-password" required {(name.Length > 0 ? "autofocus" : "")}>
              <label class="check"><input type="checkbox" name="remember"> {T("webui.remember")}</label>
              <button class="btn green" type="submit">{T("webui.signin")}</button>
            </form>
            """;
        return Results.Content(Html.Page(text.Get(language, "webui.signin"), body, bridge.Settings?.Flat == true), "text/html; charset=utf-8");
    }
}
