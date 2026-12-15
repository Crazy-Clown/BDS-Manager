using System.Text.Json;
using System.Text.RegularExpressions;

namespace BdsManager;

public sealed record ServerRelease(Version Version, string VersionText, Uri DownloadUrl)
{
    public string FileName => Path.GetFileName(DownloadUrl.LocalPath);
}

/// <summary>Finds the latest Windows Bedrock Dedicated Server build published on minecraft.net.</summary>
public static partial class UpdateChecker
{
    public const string DownloadPageUrl = "https://www.minecraft.net/en-us/download/server/bedrock";

    // The download page fills in its links from this endpoint with JavaScript, so it is the primary source.
    private const string LinksApiUrl = "https://net-secondary.web.minecraft-services.net/api/v1.0/download/links";
    private const string WindowsDownloadType = "serverBedrockWindows";

    [GeneratedRegex(@"https://www\.minecraft\.net/bedrockdedicatedserver/bin-win/bedrock-server-(?<v>\d+(?:\.\d+){1,3})\.zip", RegexOptions.IgnoreCase)]
    private static partial Regex WindowsZipUrl();

    public static async Task<ServerRelease> GetLatestAsync(HttpClient http, CancellationToken ct = default)
    {
        string apiProblem;
        try
        {
            var json = await http.GetStringAsync(LinksApiUrl, ct);
            var release = ParseLinksJson(json);
            if (release != null) return release;
            apiProblem = T("no Windows server link in the response");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            apiProblem = ex.Message;
        }

        // Fallback: look for a direct link in the download page itself.
        string pageProblem;
        try
        {
            var html = await http.GetStringAsync(DownloadPageUrl, ct);
            var release = FromUrl(WindowsZipUrl().Match(html).Value);
            if (release != null) return release;
            pageProblem = T("no download link found on the page");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            pageProblem = ex.Message;
        }

        throw new InvalidOperationException(
            T($"Could not find the latest server download.\nDownload API: {apiProblem}\nDownload page: {pageProblem}"));
    }

    public static ServerRelease? ParseLinksJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("result", out var result) ||
            !result.TryGetProperty("links", out var links) ||
            links.ValueKind != JsonValueKind.Array)
            return null;

        foreach (var link in links.EnumerateArray())
        {
            if (link.TryGetProperty("downloadType", out var type) && type.GetString() == WindowsDownloadType &&
                link.TryGetProperty("downloadUrl", out var url))
                return FromUrl(url.GetString());
        }
        return null;
    }

    public static ServerRelease? FromUrl(string? url)
    {
        if (string.IsNullOrEmpty(url)) return null;
        var m = WindowsZipUrl().Match(url);
        if (!m.Success || !Version.TryParse(m.Groups["v"].Value, out var version)) return null;
        return new ServerRelease(version, m.Groups["v"].Value, new Uri(m.Value));
    }
}
