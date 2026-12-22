using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.Integrations;

public class ShopifySummarySyncTests
{
    private static readonly SalesTaxRulesService Rules = SalesTaxTestRules.Service("CA");

    private static readonly DateTime Today = new(2027, 2, 15);

    private sealed class FakeServer : HttpMessageHandler
    {
        public ConcurrentQueue<(HttpRequestMessage Request, string Body)> Requests { get; } = new();
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public TaskCompletionSource Sent { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Enqueue((request, request.Content == null ? "" : await request.Content.ReadAsStringAsync(ct)));
            Sent.TrySetResult();
            string body = Status == HttpStatusCode.OK
                ? "{\"success\":true}"
                : "{\"success\":false,\"message\":\"Down.\",\"errorCode\":\"SERVER_ERROR\"}";
            return new HttpResponseMessage(Status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private sealed class SpyErrorLogger : IErrorLogger
    {
        public int WarningCount { get; private set; }
        public void LogError(Exception exception, ErrorCategory category, string? context = null, string callerFile = "", int callerLine = 0, string callerMember = "") { }
        public void LogError(string message, ErrorCategory category, string? context = null, string? code = null, string callerFile = "", int callerLine = 0, string callerMember = "") { }
        public void LogWarning(string message, string? context = null, ErrorCategory category = ErrorCategory.Unknown, string? code = null, string callerFile = "", int callerLine = 0, string callerMember = "") => WarningCount++;
        public void LogInfo(string message) { }
        public void LogDebug(string message) { }
        public IReadOnlyList<ErrorLogEntry> GetRecentErrors(int count = 50) => [];
        public event EventHandler<ErrorLogEntry>? ErrorLogged { add { } remove { } }
    }

    /// <summary>A delay each test ends by hand, so the debounce runs without waiting.</summary>
    private sealed class ManualDelay
    {
        public List<(TimeSpan Wait, TaskCompletionSource Done)> Waits { get; } = [];

        public Task Wait(TimeSpan wait, CancellationToken ct)
        {
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (Waits) Waits.Add((wait, done));
            return done.Task.WaitAsync(ct);
        }
    }

    private static CompanyData ConnectedCompany()
    {
        CompanyData data = ShopifyBooksSummaryTests.Company("ON", ShopifyBooksSummaryTests.Registration("CA", "ca-cra"));
        ShopifyBooksSummaryTests.Sale(data, "CA:hst-on", 1000.00m, new DateTime(2027, 1, 15));
        data.Settings.Integrations.Shopify.Connected = true;
        data.Settings.Integrations.Shopify.ConnectionToken = "sc_token";
        return data;
    }

    private static ShopifySummarySync Sync(FakeServer server, CompanyData? data, IErrorLogger? log = null, ManualDelay? delay = null) =>
        new(new ShopifyApiClient(new HttpClient(server)), () => data, log, Rules, () => Today,
            delay == null ? null : delay.Wait);

    [Fact]
    public async Task SummarySync_UnchangedIsNotResent()
    {
        var server = new FakeServer();
        CompanyData data = ConnectedCompany();
        ShopifySummarySync sync = Sync(server, data);

        await sync.FlushAsync();
        await sync.FlushAsync();

        var (request, body) = Assert.Single(server.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.EndsWith("/api/shopify/summary.php", request.RequestUri!.AbsolutePath);
        Assert.Equal("sc_token", request.Headers.Authorization!.Parameter);
        using (JsonDocument doc = JsonDocument.Parse(body))
        {
            Assert.Equal(13000, doc.RootElement.GetProperty("registrations")[0].GetProperty("collected").GetInt64());
        }

        ShopifyBooksSummaryTests.Sale(data, "CA:hst-on", 100.00m, new DateTime(2027, 2, 1));
        await sync.FlushAsync();

        Assert.Equal(2, server.Requests.Count);
    }

    [Fact]
    public async Task SummarySync_NotConnectedSendsNothing()
    {
        var server = new FakeServer();
        CompanyData data = ConnectedCompany();
        data.Settings.Integrations.Shopify.Connected = false;

        await Sync(server, data).FlushAsync();
        await Sync(server, null).FlushAsync();

        data.Settings.Integrations.Shopify.Connected = true;
        data.Settings.Integrations.Shopify.ConnectionToken = null;
        await Sync(server, data).FlushAsync();

        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task SummarySync_FailureLogsAWarningAndIsRetried()
    {
        var server = new FakeServer { Status = HttpStatusCode.InternalServerError };
        var log = new SpyErrorLogger();
        ShopifySummarySync sync = Sync(server, ConnectedCompany(), log);

        await sync.FlushAsync();
        Assert.Equal(1, log.WarningCount);

        server.Status = HttpStatusCode.OK;
        await sync.FlushAsync();
        await sync.FlushAsync();

        Assert.Equal(2, server.Requests.Count);
        Assert.Equal(1, log.WarningCount);
    }

    [Fact]
    public async Task SummarySync_ScheduleIsDebounced()
    {
        var server = new FakeServer();
        var delay = new ManualDelay();
        ShopifySummarySync sync = Sync(server, ConnectedCompany(), delay: delay);

        sync.Schedule();
        sync.Schedule();
        sync.Schedule();

        Assert.Equal(3, delay.Waits.Count);
        Assert.All(delay.Waits, w => Assert.Equal(TimeSpan.FromSeconds(5), w.Wait));
        Assert.Empty(server.Requests);

        foreach (var (_, done) in delay.Waits) done.TrySetResult();
        await server.Sent.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await sync.FlushAsync();

        Assert.Single(server.Requests);
    }
}
