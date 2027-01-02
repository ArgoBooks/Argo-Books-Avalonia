using System.Net;
using System.Text;
using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.Core.Services.Integrations;
using Xunit;

namespace ArgoBooks.Tests.Services.Integrations;

/// <summary>The app's side of argorobots.com's feed endpoints: requests, waits when asked to slow down, and endings.</summary>
public class FeedApiClientTests
{
    private sealed class Answers(params (HttpStatusCode Status, string Body, TimeSpan? RetryAfter)[] answers) : HttpMessageHandler
    {
        private int _next;

        public List<(HttpRequestMessage Request, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add((request, request.Content == null ? "" : await request.Content.ReadAsStringAsync(ct)));
            var (status, body, retryAfter) = answers[Math.Min(_next++, answers.Length - 1)];
            var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            if (retryAfter is { } wait)
                response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(wait);
            return response;
        }
    }

    private static (HttpStatusCode, string, TimeSpan?) Ok(string body) => (HttpStatusCode.OK, body, null);

    private static (HttpStatusCode, string, TimeSpan?) Busy(TimeSpan? retryAfter = null) =>
        ((HttpStatusCode)429, """{"success":false,"message":"Square is busy right now.","errorCode":"PROVIDER_RATE_LIMITED"}""", retryAfter);

    private static (HttpStatusCode, string, TimeSpan?) Ended(string reason) =>
        (HttpStatusCode.Gone, $$"""{"success":false,"message":"Square stopped sharing.","errorCode":"CONNECTION_ENDED","reason":"{{reason}}"}""", null);

    [Fact]
    public async Task ARead_SendsTheOpAndParamsWithTheConnectionToken_AndReturnsTheProvidersAnswer()
    {
        var handler = new Answers(Ok("""{"success":true,"data":{"merchant":{"business_name":"Kettle & Crumb Café"}}}"""));
        var data = await new FeedApiClient(new HttpClient(handler)).ReadAsync("fc_abc", "orders", new { location_ids = new[] { "L1" } });

        Assert.Equal("Kettle & Crumb Café", data.GetProperty("merchant").GetProperty("business_name").GetString());
        var (request, body) = handler.Requests.Single();
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.EndsWith("/api/feeds/read.php", request.RequestUri!.AbsolutePath);
        Assert.Equal(("Bearer", "fc_abc"), (request.Headers.Authorization!.Scheme, request.Headers.Authorization.Parameter));
        Assert.Equal("""{"op":"orders","params":{"location_ids":["L1"]}}""", body);
    }

    [Fact]
    public async Task ARateLimitedRead_WaitsLongerEachTime_ThenSucceeds()
    {
        var waits = new List<TimeSpan>();
        var handler = new Answers(Busy(), Busy(), Busy(TimeSpan.FromSeconds(30)), Ok("""{"success":true,"data":[]}"""));
        var client = new FeedApiClient(new HttpClient(handler), (wait, _) => { waits.Add(wait); return Task.CompletedTask; });

        await client.ReadAsync("fc_abc", "payouts");

        Assert.Equal(4, handler.Requests.Count);
        Assert.InRange(waits[0].TotalMilliseconds, 1000, 1500);
        Assert.InRange(waits[1].TotalMilliseconds, 2000, 3000);
        Assert.Equal(TimeSpan.FromSeconds(30), waits[2]);
    }

    [Fact]
    public async Task AReadStillLimitedAfterFiveTries_GivesUp()
    {
        var handler = new Answers(Busy());
        var client = new FeedApiClient(new HttpClient(handler), (_, _) => Task.CompletedTask);

        var ex = await Assert.ThrowsAsync<FeedApiException>(() => client.ReadAsync("fc_abc", "orders"));

        Assert.Equal("PROVIDER_RATE_LIMITED", ex.Code);
        Assert.Equal(FeedApiClient.MaxAttempts, handler.Requests.Count);
    }

    [Fact]
    public async Task ArgorobotsOwnLimit_IsNotWaitedOut()
    {
        var waits = new List<TimeSpan>();
        var handler = new Answers(((HttpStatusCode)429, """{"success":false,"message":"Too many requests.","errorCode":"RATE_LIMITED"}""", TimeSpan.FromHours(1)));
        var client = new FeedApiClient(new HttpClient(handler), (wait, _) => { waits.Add(wait); return Task.CompletedTask; });

        var ex = await Assert.ThrowsAsync<FeedApiException>(() => client.ReadAsync("fc_abc", "orders"));

        Assert.Equal("RATE_LIMITED", ex.Code);
        Assert.Single(handler.Requests);
        Assert.Empty(waits);
    }

    [Fact]
    public async Task AProviderAskingForMoreThanAMinute_GivesUpWithoutWaiting()
    {
        var waits = new List<TimeSpan>();
        var handler = new Answers(Busy(TimeSpan.FromHours(1)));
        var client = new FeedApiClient(new HttpClient(handler), (wait, _) => { waits.Add(wait); return Task.CompletedTask; });

        var ex = await Assert.ThrowsAsync<FeedApiException>(() => client.ReadAsync("fc_abc", "orders"));

        Assert.Equal("PROVIDER_RATE_LIMITED", ex.Code);
        Assert.Single(handler.Requests);
        Assert.Empty(waits);
    }

    [Theory]
    [InlineData(5, null)]
    [InlineData(8, null)]
    [InlineData(1, 60)]
    public void Backoff_NeverWaitsPastAMinute(int attempt, int? retryAfterSeconds)
    {
        var asked = retryAfterSeconds is { } seconds ? TimeSpan.FromSeconds(seconds) : (TimeSpan?)null;
        for (var i = 0; i < 50; i++)
            Assert.True(FeedApiClient.Backoff(attempt, asked) <= FeedApiClient.MaxWait);
    }

    [Theory]
    [InlineData(1, 1000, 1500)]
    [InlineData(3, 4000, 6000)]
    [InlineData(4, 8000, 12000)]
    public void Backoff_DoublesWithUpToHalfAgainOfJitter(int attempt, double min, double max)
    {
        var random = new Random(7);
        for (var i = 0; i < 50; i++)
            Assert.InRange(FeedApiClient.Backoff(attempt, null, random).TotalMilliseconds, min, max);
    }

    [Fact]
    public async Task ARemovedConnection_EndsItInTheFile_AndKeepsWhatCameIn()
    {
        var now = new DateTime(2027, 1, 11, 8, 0, 0);
        var square = new SquareIntegrationSettings { Connected = true, ConnectionToken = "fc_abc", MerchantName = "Kettle & Crumb Café" };
        square.ImportedPayouts.Add(new SquarePayoutRecord { PayoutId = "po_1", AmountCents = 152213, ArrivalDate = new DateTime(2026, 12, 29) });
        var client = new FeedApiClient(new HttpClient(new Answers(Ended("revoked"))));

        var ex = await Assert.ThrowsAsync<FeedApiException>(() => client.ReadAsync("fc_abc", "orders"));

        Assert.True(ex.ConnectionEnded);
        Assert.Equal("revoked", FeedConnectionEnd.TryEnd(square, ex, now));
        Assert.Equal((false, null, "revoked", (DateTime?)now), (square.Connected, square.ConnectionToken, square.EndedReason, square.EndedAt));
        Assert.Equal("ended", square.SyncHistory.Single().Outcome);
        Assert.Single(square.ImportedPayouts);
    }

    [Fact]
    public void AConnectionQontoExpired_ShowsTheEndedPanel()
    {
        var qonto = new BankFeedSettings { Connected = true, ConnectionToken = "fc_q" };
        var ended = new FeedApiException("CONNECTION_ENDED", "Qonto ended the connection.", HttpStatusCode.Gone, reason: "expired");

        Assert.Equal("expired", FeedConnectionEnd.TryEnd(qonto, ended, new DateTime(2026, 12, 30)));
        Assert.Equal(("expired", false), (qonto.EndedReason, qonto.Connected));
    }

    [Fact]
    public void AConnectionDisconnectedElsewhere_GoesBackToNotConnected()
    {
        var qonto = new BankFeedSettings { Connected = true, ConnectionToken = "fc_q" };
        var unknown = new FeedApiException("INVALID_CONNECTION", "This company isn't connected.", HttpStatusCode.Unauthorized);

        Assert.Equal("disconnected", FeedConnectionEnd.TryEnd(qonto, unknown, new DateTime(2027, 1, 4)));
        Assert.Equal((false, null, null), (qonto.Connected, qonto.ConnectionToken, qonto.EndedReason));
        Assert.Empty(qonto.SyncHistory);
    }

    [Fact]
    public void AnOutageIsNotAnEnding()
    {
        var qonto = new BankFeedSettings { Connected = true, ConnectionToken = "fc_q" };
        Assert.Null(FeedConnectionEnd.TryEnd(qonto, new FeedApiException("PROVIDER_UNAVAILABLE", "Couldn't reach Qonto."), DateTime.Now));
        Assert.Null(FeedConnectionEnd.TryEnd(qonto, new HttpRequestException("offline"), DateTime.Now));
        Assert.True(qonto.Connected);
    }

    [Fact]
    public void TheStatusListKeepsTheLatestFiftySyncs()
    {
        var history = new List<FeedSyncRecord>();
        for (var i = 0; i < 60; i++)
            FeedConnectionEnd.AddHistory(history, new FeedSyncRecord { At = new DateTime(2027, 1, 1).AddHours(i), Outcome = "nothing" });

        Assert.Equal(FeedConnectionEnd.HistoryLimit, history.Count);
        Assert.Equal(new DateTime(2027, 1, 1).AddHours(10), history[0].At);
    }
}
