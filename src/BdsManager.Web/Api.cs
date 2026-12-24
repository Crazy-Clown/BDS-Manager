using BdsManager;
using Microsoft.AspNetCore.Antiforgery;

namespace BdsManager.Web;

/// <summary>
/// What the pages read and ask for, as JSON, for a signed-in account only. Reading needs nothing more; every change (start,
/// stop, restart, a console command) also needs the anti-forgery token in the X-BDSM-AF header, so another site can't make a
/// signed-in browser send one. What is asked goes to BDS Manager, which checks it again and answers.
/// </summary>
internal static class Api
{
    public const string TokenHeader = "X-BDSM-AF";

    private sealed record CommandBody(string? Command, string? Kind, string? Colour, string? To);
    private sealed record SetBody(string? Key, string? Value);
    private sealed record DoBody(string? Key, string? Value);

    public static void Map(WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();

        // Who is signed in, and the token for changes (pages get it in their HTML too).
        api.MapGet("/session", (HttpContext context, IAntiforgery antiforgery) =>
            Results.Json(new { user = context.User.Identity?.Name, token = antiforgery.GetAndStoreTokens(context).RequestToken }));

        api.MapGet("/instances", (Bridge bridge) => Results.Json(new { connected = bridge.Connected, instances = bridge.Instances }));

        // What BDS Manager says, as it says it (server-sent events): "settings" (the palette) and "instances" whenever they change;
        // with ?instance=name&page=summary, updates or recovery that instance's Server page ("page") whenever it changes, and with page=console its
        // console: all of it first, then each new line; with page=worlds, summary or instances the worlds of every instance ("worlds"),
        // with page=players or page=summary the players of every instance ("players"),
        // with page=player-logs today's visits to every instance ("playerlogs"),
        // whenever they change. The browser reconnects by itself if it breaks.
        api.MapGet("/events", Events);

        api.MapGet("/instances/{name}/console", (string name, Bridge bridge) =>
            bridge.Find(name) is null ? Results.NotFound() : Results.Json(new { lines = bridge.Console(name) }));

        api.MapPost("/instances/{name}/command", async (string name, CommandBody body, HttpContext context, IAntiforgery antiforgery, Bridge bridge) =>
        {
            if (await Refused(context, antiforgery) is { } refused) return refused;
            if (bridge.Find(name) is null) return Results.NotFound();
            if (WebBridge.CommandProblem(body.Command) is { } problem) return Answer(new WebMessage(WebMessage.Reply) { Error = problem });
            if (body.Kind is { } kind && !WebBridge.Kinds.Contains(kind)) return Results.NotFound();
            return Answer(await bridge.AskAsync(User(context), WebBridge.Command, name, body.Command!.Trim(), context.RequestAborted,
                key: body.Kind, value: body.Colour, to: body.To));
        });

        // A setting of a page (WebField with Kind switch, choice, duration) and a button of a page.
        api.MapPost("/instances/{name}/set", async (string name, SetBody body, HttpContext context, IAntiforgery antiforgery, Bridge bridge) =>
        {
            if (await Refused(context, antiforgery) is { } refused) return refused;
            if (bridge.Find(name) is null || string.IsNullOrEmpty(body.Key)) return Results.NotFound();
            return Answer(await bridge.AskAsync(User(context), WebBridge.Set, name, ct: context.RequestAborted, key: body.Key, value: body.Value));
        });
        api.MapPost("/instances/{name}/do", async (string name, DoBody body, HttpContext context, IAntiforgery antiforgery, Bridge bridge) =>
        {
            if (await Refused(context, antiforgery) is { } refused) return refused;
            if (bridge.Find(name) is null || string.IsNullOrEmpty(body.Key)) return Results.NotFound();
            return Answer(await bridge.AskAsync(User(context), WebBridge.Do, name, ct: context.RequestAborted, key: body.Key, value: body.Value));
        });

        api.MapPost("/instances/{name}/{action}", async (string name, string action, HttpContext context, IAntiforgery antiforgery, Bridge bridge) =>
        {
            if (await Refused(context, antiforgery) is { } refused) return refused;
            if (action is not (WebBridge.Start or WebBridge.Stop or WebBridge.Restart) || bridge.Find(name) is null) return Results.NotFound();
            return Answer(await bridge.AskAsync(User(context), action, name, ct: context.RequestAborted));
        });
    }

    private static readonly System.Text.Json.JsonSerializerOptions Json = new(System.Text.Json.JsonSerializerDefaults.Web);

    private static async Task Events(HttpContext context, Bridge bridge, IHostApplicationLifetime lifetime, SignIn signIn, string? instance, string? page)
    {
        var console = page == "console" ? instance : null;
        // The Server page BDS Manager sends is shown in parts: its status on Summary, its updater on Updates, its restart settings on Recovery.
        var pageOf = page is "summary" or "updates" or "recovery" ? instance : null;
        var worlds = page is "worlds" or "instances"; // the worlds of every instance (on Instances, for the cards' Worlds pop-up)
        var players = page == "players"; // the players of every instance
        var playerLogs = page == "player-logs"; // today's visits to every instance
        context.Response.ContentType = "text/event-stream";
        context.Response.Headers.CacheControl = "no-cache";
        // What is to be sent, in its order; a browser that can't keep up loses the oldest lines, not the page.
        var queue = System.Threading.Channels.Channel.CreateBounded<string>(
            new System.Threading.Channels.BoundedChannelOptions(2000) { FullMode = System.Threading.Channels.BoundedChannelFullMode.DropOldest });
        string Event(string name, object data) => $"event: {name}\ndata: {System.Text.Json.JsonSerializer.Serialize(data, Json)}\n\n";
        void Instances() => queue.Writer.TryWrite(Event("instances", new { connected = bridge.Connected, instances = bridge.Instances }));
        void Line(string instance, string line)
        {
            if (console != null && string.Equals(instance, console, StringComparison.OrdinalIgnoreCase))
                queue.Writer.TryWrite(Event("console", new { lines = new[] { line } }));
        }
        void Page(string of, string name)
        {
            if (pageOf != null && name == "server" && string.Equals(of, pageOf, StringComparison.OrdinalIgnoreCase))
                queue.Writer.TryWrite(Event("page", new { sections = bridge.Page(of, name) }));
        }
        void Settings() => queue.Writer.TryWrite(Event("settings", new { palette = bridge.Settings?.Palette ?? [], consoleHelp = bridge.Settings?.ConsoleHelp }));
        void Worlds(string _) => queue.Writer.TryWrite(Event("worlds", new { instances = bridge.Worlds().Select(w => new { name = w.Instance, worlds = w.Worlds }) }));
        void Players(string _) => queue.Writer.TryWrite(Event("players", new { instances = bridge.Players().Select(p => new { name = p.Instance, players = p.Players }) }));
        void PlayerLogs(string _) => queue.Writer.TryWrite(Event("playerlogs", new { instances = bridge.PlayerLogs().Select(l => new { name = l.Instance, log = l.Log }) }));
        bridge.InstancesChanged += Instances;
        bridge.ConsoleLine += Line;
        bridge.PageChanged += Page;
        bridge.SettingsChanged += Settings;
        if (worlds) bridge.WorldsChanged += Worlds;
        if (players) bridge.PlayersChanged += Players;
        if (playerLogs) bridge.PlayerLogsChanged += PlayerLogs;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, lifetime.ApplicationStopping);
        try
        {
            Settings();
            Instances();
            if (pageOf != null) Page(pageOf, "server");
            if (worlds) Worlds("");
            if (players) Players("");
            if (playerLogs) PlayerLogs("");
            if (console != null) queue.Writer.TryWrite(Event("console", new { lines = bridge.Console(console), reset = true }));
            // The session is looked at again before anything is sent, and every 5 seconds: once it is signed out, or its account
            // has a new password or is gone, the stream ends, and the page goes to the sign-in page.
            Task<bool>? waiting = null;
            for (var quiet = 0; signIn.StillValid(context.User); )
            {
                stop.Token.ThrowIfCancellationRequested();
                waiting ??= queue.Reader.WaitToReadAsync(stop.Token).AsTask();
                if (await Task.WhenAny(waiting, Task.Delay(TimeSpan.FromSeconds(5), stop.Token)) != waiting)
                {
                    if (++quiet % 5 != 0) continue;
                    await context.Response.WriteAsync(": still here\n\n", stop.Token); // keeps proxies and phones from closing it
                    await context.Response.Body.FlushAsync(stop.Token);
                    continue;
                }
                waiting = null;
                quiet = 0;
                if (!signIn.StillValid(context.User)) break;
                while (queue.Reader.TryRead(out var next)) await context.Response.WriteAsync(next, stop.Token);
                await context.Response.Body.FlushAsync(stop.Token);
            }
        }
        catch (OperationCanceledException) { } // the page was closed, or the web server stops
        finally
        {
            bridge.InstancesChanged -= Instances;
            bridge.ConsoleLine -= Line;
            bridge.PageChanged -= Page;
            bridge.SettingsChanged -= Settings;
            bridge.WorldsChanged -= Worlds;
            bridge.PlayersChanged -= Players;
            bridge.PlayerLogsChanged -= PlayerLogs;
        }
    }

    private static string User(HttpContext context) => context.User.Identity?.Name ?? "";

    /// <summary>A 400 if the anti-forgery token is missing or wrong; null if the request may go on.</summary>
    private static async Task<IResult?> Refused(HttpContext context, IAntiforgery antiforgery)
    {
        try { await antiforgery.ValidateRequestAsync(context); return null; }
        catch (AntiforgeryValidationException) { return Results.Json(new { ok = false, error = "The page is out of date. Load it again." }, statusCode: 400); }
    }

    /// <summary>BDS Manager's answer: 200 if done, 409 with the reason if not.</summary>
    private static IResult Answer(WebMessage reply) =>
        reply.Ok ? Results.Json(new { ok = true, warning = reply.Warning, info = reply.Info }) : Results.Json(new { ok = false, error = reply.Error ?? "It wasn't done." }, statusCode: 409);
}
