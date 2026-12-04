using System.Net;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.Integrations;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// Undoing an API import hands its objects back to the server's queue. When the server can't be
/// reached the undo still takes them out of the books, so the hand-back is kept and made on the
/// next sync, or the objects would stay marked imported and never be offered again.
/// </summary>
public class ArgoApiOwedReleaseTests
{
    private const string Batch = "ibat_1";

    private static CompanyData Company()
    {
        var data = new CompanyData();
        var api = data.Settings.Integrations.ArgoApi;
        api.Enabled = true;
        api.CompanyUid = "uid";
        api.DesktopKey = "ab_test";
        return data;
    }

    /// <summary>Answers a batch revert as the test sets, and every queue read with an empty list.</summary>
    private sealed class Server(Func<HttpResponseMessage> revert) : HttpMessageHandler
    {
        public readonly List<string> Calls = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.ToString();
            Calls.Add(url);
            if (url.Contains("/revert"))
                return Task.FromResult(revert());
            return Task.FromResult(Json(HttpStatusCode.OK, "{\"object\":\"list\",\"data\":[],\"has_more\":false}"));
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Reverted() =>
        Json(HttpStatusCode.OK, $"{{\"id\":\"{Batch}\",\"object\":\"import_batch\",\"status\":\"reverted\"}}");

    private static HttpResponseMessage Offline() => throw new HttpRequestException("No route to host");

    private static ArgoApiSyncService Service(Server server) => new(new ArgoApiClient(new HttpClient(server)));

    [Fact]
    public async Task ReleaseThatCannotReachTheServer_IsKeptOwed()
    {
        var data = Company();

        var released = await Service(new Server(Offline)).TryReleaseBatchAsync(data, Batch);

        Assert.False(released);
        Assert.Equal([Batch], data.Settings.Integrations.ArgoApi.UnreleasedBatches);
    }

    [Fact]
    public async Task OwedRelease_IsMadeBeforeTheNextSyncReadsTheQueue()
    {
        var data = Company();
        data.Settings.Integrations.ArgoApi.UnreleasedBatches.Add(Batch);
        var server = new Server(Reverted);

        await Service(server).PreviewAsync(data);

        Assert.Contains("/revert", server.Calls[0]);
        Assert.Empty(data.Settings.Integrations.ArgoApi.UnreleasedBatches);
    }

    [Fact]
    public async Task OwedReleaseOfABatchTheServerDoesNotHave_IsDropped()
    {
        var data = Company();
        data.Settings.Integrations.ArgoApi.UnreleasedBatches.Add(Batch);
        var server = new Server(() => Json(HttpStatusCode.NotFound,
            "{\"error\":{\"type\":\"invalid_request_error\",\"code\":\"resource_missing\",\"message\":\"No such import_batch.\",\"param\":null}}"));

        await Service(server).PreviewAsync(data);

        Assert.Empty(data.Settings.Integrations.ArgoApi.UnreleasedBatches);
    }

    [Fact]
    public async Task OwedReleaseStillUnreachable_StaysOwed()
    {
        var data = Company();
        var api = data.Settings.Integrations.ArgoApi;
        api.UnreleasedBatches.Add(Batch);

        await Service(new Server(() => Json(HttpStatusCode.ServiceUnavailable, "{}"))).TryReleaseBatchAsync(data, Batch);

        Assert.Equal([Batch], api.UnreleasedBatches);
    }
}
