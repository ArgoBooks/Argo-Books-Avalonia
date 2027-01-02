using System.Net;
using System.Text;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>A refusal from the server turning the API on is reported with what the server said, so a failure names its cause.</summary>
public class ArgoApiControlErrorTests
{
    private sealed class CannedHandler(HttpStatusCode status, string body, string mediaType) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, mediaType) });
    }

    private static async Task<ArgoApiException> EnableFailsWith(HttpStatusCode status, string body, string mediaType)
    {
        var client = new ArgoApiClient(new HttpClient(new CannedHandler(status, body, mediaType)));
        return await Assert.ThrowsAsync<ArgoApiException>(
            () => client.EnsureAccountAsync("uid", "Slow Sunday Games", "", "device"));
    }

    [Fact]
    public async Task APageFromTheHosting_IsReportedWithItsStatus()
    {
        var refusal = await EnableFailsWith(HttpStatusCode.InternalServerError, "<html><body>Internal Server Error</body></html>", "text/html");
        var logger = new ErrorLogger(maxEntries: 10);

        logger.LogError(refusal, ErrorCategory.Api, "Enabling the Argo Books API failed");

        Assert.Equal("http_500", refusal.Code);
        Assert.Equal("Enabling the Argo Books API failed (http_500)", logger.GetRecentErrors().Single().Context);
    }

    [Fact]
    public async Task ARefusalFromTheSite_KeepsTheSitesCode()
    {
        var refusal = await EnableFailsWith(
            HttpStatusCode.Conflict,
            """{"success":false,"message":"There is already a key called 'Argo Books desktop'.","errorCode":"KEY_LABEL_TAKEN"}""",
            "application/json");

        Assert.Equal("KEY_LABEL_TAKEN", refusal.Code);
        Assert.Equal("There is already a key called 'Argo Books desktop'.", refusal.Message);
    }
}
