using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;

namespace BdsManager.Web;

/// <summary>
/// The pages. Every page needs a signed-in account except /signin and /health (which BDS Manager opens to check the web
/// server works). Each page is the same frame, like BDS Manager's window: the bar at the top, the menu on the left (tabs on a
/// phone) and the page itself, which app.js fills in from the stream of events. The frame is centred and at most 1920
/// pixels of the screen wide (whatever its scaling), so a very wide screen shows background on both sides instead of a stretched page.
///   /instances  every instance as a card (the first page)   /updates  the Bedrock server updater of one
///   /players  the players of every instance   /player-logs  who was on today, on every instance   /worlds  the worlds of every instance, as tiles   /console  its console
///   /recovery  its restart and recovery settings   /summary  its status, and a tile for each page
/// The instance a page is about is chosen in the page (?i=name) and remembered in the browser: it never changes the
/// instance that is open in BDS Manager on the PC.
/// </summary>
internal static class Pages
{
    public static string Version { get; } =
        typeof(Pages).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "?";

    /// <summary>The pages of the menu, in its order: the path, the text's key.</summary>
    private static readonly (string Page, string Key)[] Menu =
    [
        ("instances", "webui.menu-instances"), ("updates", "webui.menu-updates"), ("players", "webui.menu-players"),
        ("player-logs", "webui.menu-player-logs"), ("worlds", "webui.menu-worlds"),
        ("console", "webui.menu-console"), ("recovery", "webui.menu-recovery"), ("summary", "webui.menu-summary"),
    ];

    public static void Map(WebApplication app)
    {
        app.MapGet("/health", () => Results.Json(new { ok = true, version = Version }));
        app.MapGet("/", () => Results.Redirect("/instances"));
        app.MapGet("/server", (HttpContext context) => Results.Redirect("/summary" + context.Request.QueryString)); // the Server page's parts are on Summary, Updates and Recovery now
        app.MapGet("/console/{name}", (string name) => Results.Redirect("/console?i=" + Uri.EscapeDataString(name))); // the first pages' address
        foreach (var (page, key) in Menu)
            app.MapGet("/" + page, (HttpContext context, IAntiforgery antiforgery, Bridge bridge, WebText text) =>
                Frame(context, antiforgery, bridge, text, page, text.Get(bridge.Settings?.Language, key)))
                .RequireAuthorization();
    }

    private static IResult Frame(HttpContext context, IAntiforgery antiforgery, Bridge bridge, WebText text, string page, string title)
    {
        var token = antiforgery.GetAndStoreTokens(context).RequestToken ?? "";
        var language = bridge.Settings?.Language;
        var user = context.User.Identity?.Name ?? "";
        // A <script type="application/json"> is data, not run (and the security policy allows no script in the page);
        // the serializer writes < and > as \u003C and \u003E, so a text can't end the element.
        var texts = JsonSerializer.Serialize(text.All(language));
        var menu = string.Concat(Menu.Select(m =>
            $"""<a class="menu-item{(m.Page == page ? " on" : "")}" href="/{m.Page}" data-page="{m.Page}"{(m.Page == page ? " aria-current=\"page\"" : "")}>{Html.Encode(text.Get(language, m.Key))}</a>"""));
        var html = $"""
            <!DOCTYPE html>
            <html>
            <head>
            {Html.Head(title)}
            <script type="application/json" id="texts">{texts}</script>
            <script src="/assets/app.js?v={Version}" defer></script>
            </head>
            <body{(bridge.Settings?.Flat == true ? " class=\"flat\"" : "")} data-page="{page}" data-token="{Html.Encode(token)}">
            <div class="frame">
              <header class="top">
                <button class="menu-button" type="button" aria-controls="menu" aria-expanded="false" aria-label="{Html.Encode(text.Get(language, "webui.menu"))}"><span></span><span></span><span></span></button>
                <a class="brand" href="/instances">BDS Manager</a>
                <span class="who">{Html.Encode(text.Get(language, "webui.signed-in-as", ("name", user)))}</span>
                <form method="post" action="/signout">
                  <input type="hidden" name="af" value="{Html.Encode(token)}">
                  <button class="btn small" type="submit">{Html.Encode(text.Get(language, "webui.sign-out"))}</button>
                </form>
              </header>
              <div class="body">
                <nav class="menu" id="menu" aria-label="{Html.Encode(text.Get(language, "webui.menu"))}">{menu}</nav>
                <main id="app"></main>
              </div>
            </div>
            </body>
            </html>
            """;
        return Results.Content(html, "text/html; charset=utf-8");
    }
}
