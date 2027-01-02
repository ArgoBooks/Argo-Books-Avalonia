using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace ArgoBooks.Tests.EndToEnd.Sync;

/// <summary>Keeps every request on the local test server and gives it the rate limits the test asks for.</summary>
internal sealed class HarnessHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    public const string Header = "X-Harness-Env";

    // Every test company shares 127.0.0.1, so the per-address limits are lifted unless a test is about them.
    public const string GenerousLimits =
        "RL_SYNC_PUSH_MAX=1000000,RL_SYNC_PUSH_DEVICE_MAX=1000000,RL_SYNC_REDEEM_MAX=1000000,RL_SYNC_PAIR_MAX=1000000,RL_SYNC_CLAIM_MAX=1000000,"
        + "RL_SYNC_PUSH_DAILY_MAX=1000000,RL_SYNC_SNAPSHOT_MAX=1000000,RL_SYNC_SNAPSHOT_NEW_MAX=1000000,RL_SYNC_RECEIVER_MAX=1000000";

    /// <summary>The X-Harness-Env pairs sent with each request, or null to send none.</summary>
    public string? Limits { get; set; } = GenerousLimits;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri ?? throw new InvalidOperationException("A request without an address.");
        if (uri.Scheme != Uri.UriSchemeHttp || uri.Host != "127.0.0.1")
            throw new InvalidOperationException($"The sync harness only talks to the local test server, never {uri.Host}.");

        request.Headers.Remove(Header);
        if (Limits is { Length: > 0 } limits)
            request.Headers.TryAddWithoutValidation(Header, limits);
        return base.SendAsync(request, cancellationToken);
    }
}

internal enum FaultKind
{
    /// <summary>Throws before anything is sent, as a phone with no connection does.</summary>
    Offline,

    /// <summary>Sends the request, then throws in place of the server's answer.</summary>
    LoseReply,

    /// <summary>Answers with the status and body given, without reaching the server.</summary>
    Answer,

    /// <summary>Waits, then sends the request.</summary>
    Slow
}

/// <summary>Something the fault handler does to the next requests to one endpoint.</summary>
internal sealed class Fault
{
    /// <summary>The endpoint, such as "queue/push"; the request path ends with it, with or without .php.</summary>
    public required string Endpoint { get; init; }

    public required FaultKind Kind { get; init; }

    /// <summary>How many requests it applies to; the first N calls for a flaky endpoint.</summary>
    public int Times { get; set; } = 1;

    public int Status { get; init; } = 500;

    public string Body { get; init; } = string.Empty;

    public string ContentType { get; init; } = "application/json";

    public TimeSpan? RetryAfter { get; init; }

    public TimeSpan Delay { get; init; }

    public static Fault Offline(string endpoint, int times = 1) => new() { Endpoint = endpoint, Kind = FaultKind.Offline, Times = times };

    public static Fault LoseReply(string endpoint, int times = 1) => new() { Endpoint = endpoint, Kind = FaultKind.LoseReply, Times = times };

    public static Fault Slow(string endpoint, TimeSpan delay, int times = 1) =>
        new() { Endpoint = endpoint, Kind = FaultKind.Slow, Delay = delay, Times = times };

    public static Fault Answer(string endpoint, int status, string body, string contentType = "application/json", TimeSpan? retryAfter = null,
        int times = 1) =>
        new() { Endpoint = endpoint, Kind = FaultKind.Answer, Status = status, Body = body, ContentType = contentType, RetryAfter = retryAfter, Times = times };

    public static Fault Busy(string endpoint, TimeSpan retryAfter, int times = 1) => Answer(endpoint, 503,
        "{\"success\":false,\"errorCode\":\"SERVICE_UNAVAILABLE\",\"message\":\"The sync server is busy. Please try again shortly.\"}",
        retryAfter: retryAfter, times: times);

    public static Fault RateLimited(string endpoint, TimeSpan retryAfter, int times = 1) => Answer(endpoint, 429,
        "{\"success\":false,\"errorCode\":\"RATE_LIMITED\",\"message\":\"Too many requests.\"}", retryAfter: retryAfter, times: times);

    // A proxy or the web server itself refuses the size before PHP runs, so there is no JSON.
    public static Fault TooLargeNoJson(string endpoint, int times = 1) =>
        Answer(endpoint, 413, "<html><body><h1>413 Request Entity Too Large</h1></body></html>", "text/html", times: times);

    public static Fault ServerErrorHtml(string endpoint, int times = 1) =>
        Answer(endpoint, 500, "<html><body><h1>500 Internal Server Error</h1></body></html>", "text/html", times: times);
}

/// <summary>One request as the fault handler saw it.</summary>
internal sealed class HttpCall
{
    public required string Endpoint { get; init; }

    /// <summary>The request body when it is small, for checking what was asked.</summary>
    public string? RequestBody { get; init; }

    public long RequestLength { get; init; }

    /// <summary>The status the client got, or 0 when it got an exception.</summary>
    public int Status { get; set; }

    public string? ResponseBody { get; set; }

    public long ResponseLength { get; set; }

    public FaultKind? Fault { get; init; }

    public bool ReachedServer { get; set; }
}

/// <summary>Breaks requests on purpose, as the tests ask: offline, lost replies, injected answers and slow calls, and logs every request.</summary>
internal sealed class FaultHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    private const int KeptBodyLength = 64 * 1024;

    private readonly object _sync = new();
    private readonly List<Fault> _faults = [];
    private readonly ConcurrentQueue<HttpCall> _calls = new();

    /// <summary>Every request fails before it is sent, as when the device has no connection.</summary>
    public bool Offline { get; set; }

    public IReadOnlyList<HttpCall> Calls => _calls.ToList();

    public void Add(Fault fault)
    {
        lock (_sync)
            _faults.Add(fault);
    }

    public void Clear()
    {
        lock (_sync)
            _faults.Clear();
    }

    public void ClearCalls() => _calls.Clear();

    public IReadOnlyList<HttpCall> CallsTo(string endpoint) => Calls.Where(c => c.Endpoint == endpoint).ToList();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var endpoint = EndpointOf(request.RequestUri!);
        string? body = null;
        long length = 0;
        if (request.Content != null)
        {
            var bytes = await request.Content.ReadAsByteArrayAsync(cancellationToken);
            length = bytes.LongLength;
            if (bytes.Length <= KeptBodyLength)
                body = Encoding.UTF8.GetString(bytes);
        }

        var fault = Take(endpoint);
        var call = new HttpCall { Endpoint = endpoint, RequestBody = body, RequestLength = length, Fault = fault?.Kind };
        _calls.Enqueue(call);

        if (Offline || fault?.Kind == FaultKind.Offline)
            throw new HttpRequestException("The harness has taken the connection away.");

        if (fault?.Kind == FaultKind.Answer)
        {
            call.Status = fault.Status;
            call.ResponseBody = fault.Body;
            var answer = new HttpResponseMessage((HttpStatusCode)fault.Status)
            {
                Content = new StringContent(fault.Body, Encoding.UTF8, fault.ContentType),
                RequestMessage = request
            };
            if (fault.RetryAfter is { } wait)
                answer.Headers.RetryAfter = new RetryConditionHeaderValue(wait);
            return answer;
        }

        if (fault?.Kind == FaultKind.Slow)
            await Task.Delay(fault.Delay, cancellationToken);

        var response = await base.SendAsync(request, cancellationToken);
        call.ReachedServer = true;
        await response.Content.LoadIntoBufferAsync(cancellationToken);
        var answerBytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        call.Status = (int)response.StatusCode;
        call.ResponseLength = answerBytes.LongLength;
        if (answerBytes.Length <= KeptBodyLength)
            call.ResponseBody = Encoding.UTF8.GetString(answerBytes);

        if (fault?.Kind == FaultKind.LoseReply)
        {
            call.Status = 0;
            response.Dispose();
            throw new HttpRequestException("The harness lost the server's reply.");
        }

        return response;
    }

    private Fault? Take(string endpoint)
    {
        lock (_sync)
        {
            var fault = _faults.FirstOrDefault(f => f.Endpoint == endpoint && f.Times > 0);
            if (fault == null)
                return null;
            fault.Times--;
            if (fault.Times <= 0)
                _faults.Remove(fault);
            return fault;
        }
    }

    // "/api/sync/queue/push" and "/api/sync/queue/push.php" are both "queue/push".
    private static string EndpointOf(Uri uri)
    {
        var path = uri.AbsolutePath;
        const string prefix = "/api/sync/";
        var at = path.IndexOf(prefix, StringComparison.Ordinal);
        var endpoint = at >= 0 ? path[(at + prefix.Length)..] : path.TrimStart('/');
        return endpoint.EndsWith(".php", StringComparison.Ordinal) ? endpoint[..^4] : endpoint.TrimEnd('/');
    }
}

/// <summary>An HTTP client over the fault and harness handlers, as both the phone and the computer use it in these tests.</summary>
internal static class HarnessClient
{
    public static (HttpClient Http, FaultHandler Faults, HarnessHandler Harness) Create()
    {
        var harness = new HarnessHandler(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(1) });
        var faults = new FaultHandler(harness);
        return (new HttpClient(faults) { Timeout = Timeout.InfiniteTimeSpan }, faults, harness);
    }
}
