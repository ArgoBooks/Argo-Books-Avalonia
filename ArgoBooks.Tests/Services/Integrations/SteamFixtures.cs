using System.Net;
using System.Text;
using System.Web;
using ArgoBooks.Core.Services.Integrations;

namespace ArgoBooks.Tests.Services.Integrations;

/// <summary>One request the fake Steam handler received.</summary>
public sealed record SteamRequest(string Method, string? Date, string? Highwatermark, string? HighwatermarkId, string? Key, Uri Uri);

/// <summary>Answers Steam's two Partner Financials methods from the fixtures in Fixtures/Steam and records every request.</summary>
public sealed class SteamFakeHandler : HttpMessageHandler
{
    private readonly Dictionary<(string Date, string Id), string> _pages = new()
    {
        [("2026/12/01", "0")] = "sales-2026-12-01-p1",
        [("2026/12/01", "500")] = "sales-2026-12-01-p2",
        [("2026/12/02", "0")] = "sales-2026-12-02",
        [("2026/12/03", "0")] = "sales-2026-12-03",
    };

    public List<SteamRequest> Requests { get; } = [];

    /// <summary>The fixture GetChangedDatesForPartner answers with.</summary>
    public string ChangedDatesFixture { get; set; } = "changed-dates";

    /// <summary>Statuses answered, in order, before any request is routed to a fixture.</summary>
    public Queue<HttpStatusCode> NextStatuses { get; } = new();

    /// <summary>A status to answer every matching request with, for a failure that does not go away.</summary>
    public Func<SteamRequest, HttpStatusCode?>? Fail { get; set; }

    /// <summary>When set, every request fails as if the network were down.</summary>
    public bool Offline { get; set; }

    /// <summary>Answers the day's first page with a single fixture and drops its other pages.</summary>
    public void SetDay(string rawDate, string fixture)
    {
        foreach (var key in _pages.Keys.Where(k => k.Date == rawDate).ToList())
            _pages.Remove(key);
        _pages[(rawDate, "0")] = fixture;
    }

    public void SetPage(string rawDate, string highwatermarkId, string fixture) => _pages[(rawDate, highwatermarkId)] = fixture;

    public int RequestsFor(string method) => Requests.Count(r => r.Method == method);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var uri = request.RequestUri!;
        var query = HttpUtility.ParseQueryString(uri.Query);
        var method = uri.AbsolutePath.Contains("GetChangedDatesForPartner") ? "GetChangedDatesForPartner"
            : uri.AbsolutePath.Contains("GetDetailedSales") ? "GetDetailedSales"
            : uri.AbsolutePath;
        var key = request.Headers.TryGetValues("x-webapi-key", out var values) ? values.FirstOrDefault() : null;
        var recorded = new SteamRequest(method, query["date"], query["highwatermark"], query["highwatermark_id"], key, uri);
        // The sync service reads several days at once.
        lock (Requests) Requests.Add(recorded);

        if (Offline)
            throw new HttpRequestException("No route to host");
        HttpStatusCode? next;
        lock (NextStatuses) next = NextStatuses.TryDequeue(out var queued) ? queued : null;
        if (next is { } status)
            return Task.FromResult(Status(status));
        if (Fail?.Invoke(recorded) is { } failure)
            return Task.FromResult(Status(failure));

        if (method == "GetChangedDatesForPartner")
            return Task.FromResult(Json(SteamFixtures.Read(ChangedDatesFixture)));

        var date = recorded.Date ?? "";
        var id = recorded.HighwatermarkId ?? "0";
        return Task.FromResult(_pages.TryGetValue((date, id), out var fixture)
            ? Json(SteamFixtures.Read(fixture))
            : Json($$$"""{"response":{"results":[],"max_id":"{{{id}}}"}}"""));
    }

    private static HttpResponseMessage Status(HttpStatusCode status) =>
        new(status) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
}

/// <summary>The Steam JSON fixtures and a client wired to the fake handler.</summary>
public static class SteamFixtures
{
    public static string Read(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Steam", $"{name}.json"));

    /// <summary>A fake handler that answers the given statuses first, then the fixtures.</summary>
    public static SteamFakeHandler Handler(params HttpStatusCode[] statusesFirst)
    {
        var handler = new SteamFakeHandler();
        foreach (var status in statusesFirst)
            handler.NextStatuses.Enqueue(status);
        return handler;
    }

    /// <summary>A client on the handler whose waits are recorded and skipped.</summary>
    public static SteamApiClient Client(SteamFakeHandler handler, List<TimeSpan>? delays = null) =>
        new(new HttpClient(handler), (wait, _) =>
        {
            delays?.Add(wait);
            return Task.CompletedTask;
        });

    /// <summary>A day's sales read through the client, every page merged, as the importer receives them.</summary>
    public static Task<SteamDaySales> DayAsync(string rawDate, SteamFakeHandler? handler = null) =>
        Client(handler ?? Handler()).GetDaySalesAsync("TESTKEY", rawDate);
}
