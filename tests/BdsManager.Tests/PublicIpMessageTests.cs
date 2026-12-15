using System.Net;
using BdsManager;
using Xunit;

namespace BdsManager.Tests;

public class PublicIpMessageTests
{
    private sealed class NoAnswer : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            throw new HttpRequestException("no data of the requested type was found");
    }

    [Theory]
    [InlineData(true, "No public IPv6 address found.\n\nYour internet provider may not offer IPv6. Choose IPv4 instead.")]
    [InlineData(false, "No public IPv4 address found.\n\nCheck your internet connection and try again.")]
    public async Task Failed_detection_is_short_and_keeps_the_details_for_the_log(bool ipv6, string expected)
    {
        using var http = new HttpClient(new NoAnswer());
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => NetworkInfo.GetPublicIpAsync(http, ipv6));
        Assert.Equal(expected, ex.Message);
        Assert.Contains("no data of the requested type", ex.InnerException!.Message);
    }
}
