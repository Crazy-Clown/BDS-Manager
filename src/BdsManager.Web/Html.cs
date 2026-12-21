using System.Net;

namespace BdsManager.Web;

/// <summary>The frame of every page. The real Ore look (theme colours, fonts) comes with the first real pages.</summary>
internal static class Html
{
    public static string Encode(string text) => WebUtility.HtmlEncode(text);

    public static string Page(string title, string body) => $$"""
        <!DOCTYPE html>
        <html lang="en">
        <head>
        <meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <meta name="referrer" content="no-referrer">
        <title>{{Encode(title)}} · BDS Manager</title>
        <style>
          * { box-sizing: border-box; }
          body { margin: 0; min-height: 100vh; display: grid; place-items: center; background: #313233; color: #fff;
                 font-family: system-ui, sans-serif; font-size: 16px; }
          .card { background: #48494a; border: 2px solid #1e1e1f; box-shadow: inset 0 -4px 0 #3a3b3c; padding: 24px 28px;
                  width: min(380px, calc(100vw - 32px)); display: flex; flex-direction: column; }
          h1 { margin: 0 0 4px; font-size: 24px; }
          .sub { margin: 0 0 16px; color: #c6c6c6; }
          label { margin: 10px 0 4px; color: #e6e6e6; }
          input:not([type=checkbox]) { font: inherit; padding: 10px; background: #1e1e1f; color: #fff; border: 2px solid #8b8b8b; }
          input:focus { outline: 2px solid #fff; outline-offset: 1px; }
          .check { display: flex; gap: 8px; align-items: center; margin-top: 14px; }
          .check input { width: 18px; height: 18px; }
          button { font: inherit; margin-top: 18px; padding: 12px; background: #3c8527; color: #fff; border: 2px solid #1e1e1f;
                   box-shadow: inset 0 -4px 0 #1d4d13; cursor: pointer; }
          button:hover { background: #2a641c; }
          .problem { margin: 0 0 6px; padding: 10px; background: #5a1e1e; border: 2px solid #e05050; }
          .muted { color: #c6c6c6; }
        </style>
        </head>
        <body>
        {{body}}
        </body>
        </html>
        """;
}
