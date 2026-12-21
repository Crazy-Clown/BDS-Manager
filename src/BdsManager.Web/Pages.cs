using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;

namespace BdsManager.Web;

/// <summary>
/// The pages. Every page needs a signed-in account except /signin and /health (which BDS Manager opens to check the web
/// server works). Each page is a frame: the bar at the top, the texts in the chosen language, and app.js, which fills it in
/// from the stream of events and asks BDS Manager for what is clicked.
///   /                 Servers: every instance as a card, with Start, Stop, Restart and its console
///   /console/{name}   one instance with its live console and a command box
/// </summary>
internal static class Pages
{
    public static string Version { get; } =
        typeof(Pages).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "?";

    public static void Map(WebApplication app)
    {
        app.MapGet("/health", () => Results.Json(new { ok = true, version = Version }));
        app.MapGet("/", (HttpContext context, IAntiforgery antiforgery, Bridge bridge, WebText text) =>
            Frame(context, antiforgery, bridge, text, "servers", null, text.Get(bridge.Settings?.Language, "webui.servers")))
            .RequireAuthorization();
        app.MapGet("/console/{name}", (string name, HttpContext context, IAntiforgery antiforgery, Bridge bridge, WebText text) =>
            Frame(context, antiforgery, bridge, text, "console", name, name))
            .RequireAuthorization();
    }

    private static IResult Frame(HttpContext context, IAntiforgery antiforgery, Bridge bridge, WebText text, string page, string? instance, string title)
    {
        var token = antiforgery.GetAndStoreTokens(context).RequestToken ?? "";
        var language = bridge.Settings?.Language;
        var user = context.User.Identity?.Name ?? "";
        // A <script type="application/json"> is data, not run (and the security policy allows no script in the page);
        // the serializer writes < and > as \u003C and \u003E, so a text can't end the element.
        var texts = JsonSerializer.Serialize(text.All(language));
        var flat = bridge.Settings?.Flat == true ? " class=\"flat\"" : "";
        var html = $"""
            <!DOCTYPE html>
            <html>
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <meta name="referrer" content="no-referrer">
            <title>{Html.Encode(title)} · BDS Manager</title>
            <link rel="stylesheet" href="/assets/theme.css">
            <link rel="stylesheet" href="/assets/app.css?v={Version}">
            <script type="application/json" id="texts">{texts}</script>
            <script src="/assets/app.js?v={Version}" defer></script>
            </head>
            <body{flat} data-page="{page}" data-instance="{Html.Encode(instance ?? "")}" data-token="{Html.Encode(token)}">
            <header class="top">
              <a class="brand" href="/">BDS Manager</a>
              <span class="who">{Html.Encode(text.Get(language, "webui.signed-in-as", ("name", user)))}</span>
              <form method="post" action="/signout">
                <input type="hidden" name="af" value="{Html.Encode(token)}">
                <button class="btn small" type="submit">{Html.Encode(text.Get(language, "webui.sign-out"))}</button>
              </form>
            </header>
            <main id="app"></main>
            </body>
            </html>
            """;
        return Results.Content(html, "text/html; charset=utf-8");
    }
}
