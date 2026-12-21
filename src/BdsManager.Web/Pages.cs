using Microsoft.AspNetCore.Antiforgery;

namespace BdsManager.Web;

/// <summary>
/// The pages. Every page needs a signed-in account except /signin and /health (which BDS Manager opens to check the web
/// server works). For now the start page only says who is signed in; the real pages come next.
/// </summary>
internal static class Pages
{
    public static string Version { get; } =
        typeof(Pages).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "?";

    public static void Map(WebApplication app)
    {
        app.MapGet("/health", () => Results.Json(new { ok = true, version = Version }));
        app.MapGet("/", (HttpContext context, IAntiforgery antiforgery) =>
        {
            var token = antiforgery.GetAndStoreTokens(context).RequestToken ?? "";
            var name = context.User.Identity?.Name ?? "";
            var body = $"""
                <main class="card">
                  <h1>BDS Manager</h1>
                  <p class="sub">Signed in as <b>{Html.Encode(name)}</b>.</p>
                  <p class="muted">The Web Management UI is running (version {Version}). The pages for your servers come next.</p>
                  <form method="post" action="/signout" style="display:flex;flex-direction:column">
                    <input type="hidden" name="af" value="{Html.Encode(token)}">
                    <button type="submit">Sign Out</button>
                  </form>
                </main>
                """;
            return Results.Content(Html.Page("Home", body), "text/html; charset=utf-8");
        }).RequireAuthorization();
    }
}
