using System.Text.Json;
using System.Text.RegularExpressions;

namespace BdsManager;

public sealed record ServerRelease(Version Version, string VersionText, Uri DownloadUrl, bool Preview = false)
{
    /// <summary>The version as shown everywhere: a Preview version always says so.</summary>
    public string DisplayText => Preview ? $"{VersionText} (Preview)" : VersionText;

    /// <summary>What the download is called here. A Preview version says so, so it is never taken for a full release.</summary>
    public string FileName => Preview ? $"bedrock-server-preview-{VersionText}.zip" : Path.GetFileName(DownloadUrl.LocalPath);
}

/// <summary>Finds the latest Windows Bedrock Dedicated Server build published on minecraft.net: the full release, or the Preview version.</summary>
public static partial class UpdateChecker
{
    public const string DownloadPageUrl = "https://www.minecraft.net/en-us/download/server/bedrock";

    // The download page fills in its links from this endpoint with JavaScript, so it is the primary source.
    private const string LinksApiUrl = "https://net-secondary.web.minecraft-services.net/api/v1.0/download/links";
    private const string WindowsDownloadType = "serverBedrockWindows", WindowsPreviewType = "serverBedrockPreviewWindows";

    [GeneratedRegex(@"https://www\.minecraft\.net/bedrockdedicatedserver/bin-win/bedrock-server-(?<v>\d+(?:\.\d+){1,3})\.zip", RegexOptions.IgnoreCase)]
    private static partial Regex WindowsZipUrl();

    [GeneratedRegex(@"https://www\.minecraft\.net/bedrockdedicatedserver/bin-win-preview/bedrock-server-(?<v>\d+(?:\.\d+){1,3})\.zip", RegexOptions.IgnoreCase)]
    private static partial Regex WindowsPreviewZipUrl();

    public static async Task<ServerRelease> GetLatestAsync(HttpClient http, bool preview = false, CancellationToken ct = default)
    {
        string apiProblem;
        try
        {
            var json = await http.GetStringAsync(LinksApiUrl, ct);
            var release = ParseLinksJson(json, preview);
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
            var release = FromUrl((preview ? WindowsPreviewZipUrl() : WindowsZipUrl()).Match(html).Value, preview);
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

    public static ServerRelease? ParseLinksJson(string json, bool preview = false)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("result", out var result) ||
            !result.TryGetProperty("links", out var links) ||
            links.ValueKind != JsonValueKind.Array)
            return null;

        foreach (var link in links.EnumerateArray())
        {
            if (link.TryGetProperty("downloadType", out var type) && type.GetString() == (preview ? WindowsPreviewType : WindowsDownloadType) &&
                link.TryGetProperty("downloadUrl", out var url))
                return FromUrl(url.GetString(), preview);
        }
        return null;
    }

    /// <summary>The release a version of the server has on minecraft.net.</summary>
    public static ServerRelease? FromVersion(string version, bool preview) =>
        FromUrl($"https://www.minecraft.net/bedrockdedicatedserver/bin-win{(preview ? "-preview" : "")}/bedrock-server-{version}.zip", preview);

    /// <summary>The release in a file that was downloaded earlier, by its name, or null if it isn't one of that kind.</summary>
    public static ServerRelease? FromFileName(string fileName, bool preview)
    {
        var start = preview ? "bedrock-server-preview-" : "bedrock-server-";
        return fileName.StartsWith(start, StringComparison.OrdinalIgnoreCase) ? FromVersion(Path.GetFileNameWithoutExtension(fileName)[start.Length..], preview) : null;
    }

    public static ServerRelease? FromUrl(string? url, bool preview = false)
    {
        if (string.IsNullOrEmpty(url)) return null;
        var m = (preview ? WindowsPreviewZipUrl() : WindowsZipUrl()).Match(url);
        if (!m.Success || !Version.TryParse(m.Groups["v"].Value, out var version)) return null;
        return new ServerRelease(version, m.Groups["v"].Value, new Uri(m.Value), preview);
    }
}
