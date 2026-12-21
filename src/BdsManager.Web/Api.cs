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

    private sealed record CommandBody(string? Command);

    public static void Map(WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();

        // Who is signed in, and the token for changes (pages get it in their HTML too).
        api.MapGet("/session", (HttpContext context, IAntiforgery antiforgery) =>
            Results.Json(new { user = context.User.Identity?.Name, token = antiforgery.GetAndStoreTokens(context).RequestToken }));

        api.MapGet("/instances", (Bridge bridge) => Results.Json(new { connected = bridge.Connected, instances = bridge.Instances }));

        api.MapGet("/instances/{name}/console", (string name, Bridge bridge) =>
            bridge.Find(name) is null ? Results.NotFound() : Results.Json(new { lines = bridge.Console(name) }));

        api.MapPost("/instances/{name}/command", async (string name, CommandBody body, HttpContext context, IAntiforgery antiforgery, Bridge bridge) =>
        {
            if (await Refused(context, antiforgery) is { } refused) return refused;
            if (bridge.Find(name) is null) return Results.NotFound();
            if (WebBridge.CommandProblem(body.Command) is { } problem) return Answer(new WebMessage(WebMessage.Reply) { Error = problem });
            return Answer(await bridge.AskAsync(User(context), WebBridge.Command, name, body.Command!.Trim(), context.RequestAborted));
        });

        api.MapPost("/instances/{name}/{action}", async (string name, string action, HttpContext context, IAntiforgery antiforgery, Bridge bridge) =>
        {
            if (await Refused(context, antiforgery) is { } refused) return refused;
            if (action is not (WebBridge.Start or WebBridge.Stop or WebBridge.Restart) || bridge.Find(name) is null) return Results.NotFound();
            return Answer(await bridge.AskAsync(User(context), action, name, ct: context.RequestAborted));
        });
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
        reply.Ok ? Results.Json(new { ok = true }) : Results.Json(new { ok = false, error = reply.Error ?? "It wasn't done." }, statusCode: 409);
}
