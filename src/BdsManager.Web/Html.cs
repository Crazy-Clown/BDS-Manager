using System.Net;

namespace BdsManager.Web;

/// <summary>What every page shares: encoding, and the head with the theme's colours, the fonts and the stylesheet.</summary>
internal static class Html
{
    public static string Encode(string text) => WebUtility.HtmlEncode(text);

    public static string Head(string title) => $"""
        <meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <meta name="referrer" content="no-referrer">
        <title>{Encode(title)} · BDS Manager</title>
        <link rel="stylesheet" href="/assets/theme.css">
        <link rel="stylesheet" href="/assets/app.css?v={Pages.Version}">
        """;

    /// <summary>A page without the frame (the sign-in page): the head, and the body centred on the screen.</summary>
    public static string Page(string title, string body, bool flat) => $"""
        <!DOCTYPE html>
        <html>
        <head>
        {Head(title)}
        </head>
        <body class="alone{(flat ? " flat" : "")}">
        {body}
        </body>
        </html>
        """;
}
