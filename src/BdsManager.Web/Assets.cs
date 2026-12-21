using System.Reflection;

namespace BdsManager.Web;

/// <summary>
/// The files of the pages, all inside this program: the stylesheet and the script (Assets), BDS Manager's pixel fonts with
/// their licences (from its Fonts folder), and theme.css, the colours of the theme chosen in BDS Manager. They are the same
/// for everyone, so they need no account (the sign-in page uses them too).
/// </summary>
internal static class Assets
{
    private static readonly Assembly Self = typeof(Assets).Assembly;

    /// <summary>The fonts the pages may ask for: BDS Manager's own, each with its licence.</summary>
    private static readonly IReadOnlySet<string> Fonts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "PixelifySans.ttf", "Jersey10-Regular.ttf", "Monocraft.ttf", "PixelifySans-OFL.txt", "Jersey10-OFL.txt", "Monocraft-OFL.txt",
    };

    public static void Map(WebApplication app)
    {
        app.MapGet("/assets/app.css", () => File("app.css", "text/css; charset=utf-8"));
        app.MapGet("/assets/app.js", () => File("app.js", "text/javascript; charset=utf-8"));
        app.MapGet("/assets/theme.css", (Bridge bridge) => Results.Text(ThemeCss(bridge.Settings), "text/css; charset=utf-8"));
        app.MapGet("/assets/fonts/{file}", (string file, HttpContext context) =>
        {
            if (!Fonts.Contains(file)) return Results.NotFound();
            context.Response.Headers.CacheControl = "public, max-age=604800"; // a week: they only change with a new version
            return File("fonts." + file, file.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ? "text/plain; charset=utf-8" : "font/ttf");
        });
    }

    private static IResult File(string name, string type) =>
        Self.GetManifestResourceStream("BdsManager.Web.Assets." + name) is { } stream ? Results.Stream(stream, type) : Results.NotFound();

    /// <summary>The theme's colours and fonts. Until BDS Manager has sent its theme, Bedrock's colours, as BDS Manager starts with.</summary>
    internal static string ThemeCss(BdsManager.WebMessage? settings)
    {
        var font = settings?.Font is { } f && Fonts.Contains(f) && f.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) ? f : "PixelifySans.ttf";
        return $$"""
            @font-face { font-family: "BDS Pixel"; src: url("/assets/fonts/{{font}}") format("truetype"); font-display: swap; }
            @font-face { font-family: "BDS Hero"; src: url("/assets/fonts/Jersey10-Regular.ttf") format("truetype"); font-display: swap; }
            {{settings?.Css ?? BedrockCss}}
            """;
    }

    /// <summary>Bedrock's colours, written out (BDS Manager's first theme), for the moments before BDS Manager sends its own.</summary>
    private const string BedrockCss = ":root { --outline: #1e1e1f; --page: #313233; --page-light: #454647; --panel: #48494a; --panel-hover: #535456; " +
        "--panel-light: #5a5b5c; --panel-dark: #333334; --field-shade: #242425; --header: #e6e8eb; --header-lip: #8c8d90; --header-ink: #000000; " +
        "--row: #3a3b3c; --text: #ffffff; --muted: #c6c7ca; --faint: #9a9b9e; --focus: #ffffff; --green: #86d562; --orange: #ffbb4d; --red: #ff9c9c; " +
        "--blue: #8fb8ff; --btn-green-face: #3c8527; --btn-green-light: #639d52; --btn-green-lip: #1d4d13; --btn-green-ink: #ffffff; " +
        "--btn-green-hover-face: #2a641c; --btn-green-hover-light: #558449; --btn-green-hover-lip: #153a0e; --btn-green-hover-ink: #ffffff; " +
        "--btn-grey-face: #d0d1d4; --btn-grey-light: #ecedee; --btn-grey-lip: #58585a; --btn-grey-ink: #1e1e1f; --btn-grey-hover-face: #b1b2b5; " +
        "--btn-grey-hover-light: #d8d9db; --btn-grey-hover-lip: #48494a; --btn-grey-hover-ink: #1e1e1f; --btn-red-face: #ca3636; --btn-red-light: #d55e5e; " +
        "--btn-red-lip: #ad1d1d; --btn-red-ink: #ffffff; --btn-red-hover-face: #a62b2b; --btn-red-hover-light: #bc5555; --btn-red-hover-lip: #7e1515; " +
        "--btn-red-hover-ink: #ffffff; --btn-off-face: #5e5f61; --btn-off-light: #6c6d6f; --btn-off-lip: #3c3d3e; --btn-off-ink: #a9aaad; color-scheme: dark; }";
}
