using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// How the app asks for exchange rates when an import needs many dates, against a fake server that
/// refuses over 500 dates per batch and prices only so many new ones per request, like the real one.
/// </summary>
public class ExchangeRateFetchTests : IDisposable
{
    private static readonly System.Reflection.PropertyInfo SharedInstance = typeof(ExchangeRateService).GetProperty(nameof(ExchangeRateService.Instance))!;
    private readonly ExchangeRateService? _sharedBefore = ExchangeRateService.Instance;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"argo-rates-{Guid.NewGuid():N}");

    public void Dispose()
    {
        SharedInstance.SetValue(null, _sharedBefore);
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    private static List<DateTime> Days(int count) =>
        Enumerable.Range(0, count).Select(i => new DateTime(2015, 1, 1).AddDays(i)).ToList();

    [Fact]
    public async Task ManyDates_AreSentInBatchesTheServerAccepts()
    {
        var server = new FakeRateServer();
        var service = new ExchangeRateService(new TempPlatform(_folder, onDisk: false), new HttpClient(server));

        await service.PreloadRatesAsync(Days(1200));

        Assert.Equal(3, server.BatchRequests);
        Assert.Equal(0, server.SingleDateRequests);
        Assert.True(service.GetExchangeRate("USD", "EUR", new DateTime(2018, 4, 14)) > 0);
    }

    [Fact]
    public async Task DatesTheServerLeavesForLater_AreAskedForInAnotherBatch()
    {
        var server = new FakeRateServer { NewDatesPricedPerRequest = 150 };
        var service = new ExchangeRateService(new TempPlatform(_folder, onDisk: false), new HttpClient(server));

        await service.PreloadRatesAsync(Days(400));

        Assert.Equal(3, server.BatchRequests);
        Assert.Equal(0, server.SingleDateRequests);
        Assert.True(service.GetExchangeRate("USD", "EUR", new DateTime(2016, 2, 4)) > 0);
    }

    [Fact]
    public async Task DateTheServerCannotPrice_IsAskedForOnce()
    {
        var server = new FakeRateServer { SingleDateAnswer = (HttpStatusCode.BadGateway, """{ "success": false, "errorCode": "UPSTREAM_ERROR" }""") };
        var service = new ExchangeRateService(new TempPlatform(_folder, onDisk: false), new HttpClient(server));

        var rate = await service.GetExchangeRateAsync("USD", "EUR", new DateTime(2010, 7, 28));

        Assert.Equal(-1m, rate);
        Assert.Equal(1, server.SingleDateRequests);
    }

    [Fact]
    public async Task RatesThatArrivedBeforeTheServerSaidStop_AreKeptOnDisk()
    {
        var server = new FakeRateServer { RefusesBatches = true, RateLimitsAfterFirstSingleDate = true };
        var dates = Days(20);
        var service = new ExchangeRateService(new TempPlatform(_folder, onDisk: true), new HttpClient(server));

        await Assert.ThrowsAsync<RateLimitedException>(() => service.PreloadRatesAsync(dates));

        var afterRestart = new ExchangeRateService(new TempPlatform(_folder, onDisk: true), new HttpClient(server));
        await afterRestart.InitializeAsync();
        Assert.Contains(dates, date => afterRestart.GetExchangeRate("USD", "EUR", date) > 0);
    }

    /// <summary>Without a connection every request fails, so asking date by date after the batch only piles up failures.</summary>
    [Fact]
    public async Task NoConnection_StopsAfterTheBatch()
    {
        var server = new FakeRateServer { Offline = true };
        var service = new ExchangeRateService(new TempPlatform(_folder, onDisk: false), new HttpClient(server));

        await service.PreloadRatesAsync(Days(150));

        Assert.Equal(1, server.BatchRequests);
        Assert.Equal(0, server.SingleDateRequests);
    }

    [Fact]
    public async Task NoConnection_OneFailedDateStopsTheDatesAfterIt()
    {
        var server = new FakeRateServer { Offline = true };
        var service = new ExchangeRateService(new TempPlatform(_folder, onDisk: false), new HttpClient(server));

        foreach (var date in Days(5))
            Assert.True(await service.GetExchangeRateAsync("USD", "EUR", date) <= 0);

        Assert.Equal(1, server.SingleDateRequests);
    }

    [Fact]
    public async Task NoConnection_AFailedBatchStopsTheSingleDatesAfterIt()
    {
        var server = new FakeRateServer { Offline = true };
        var service = new ExchangeRateService(new TempPlatform(_folder, onDisk: false), new HttpClient(server));

        await service.PreloadRatesAsync(Days(150));
        await service.GetExchangeRateAsync("USD", "EUR", Days(1)[0]);

        Assert.Equal(1, server.BatchRequests);
        Assert.Equal(0, server.SingleDateRequests);
    }

    [Fact]
    public async Task NoConnection_IsTriedAgainOnceThePauseIsOver()
    {
        var server = new FakeRateServer { Offline = true };
        var service = new ExchangeRateService(new TempPlatform(_folder, onDisk: false), new HttpClient(server))
        {
            NoConnectionPause = TimeSpan.Zero
        };

        await service.GetExchangeRateAsync("USD", "EUR", Days(1)[0]);
        await service.GetExchangeRateAsync("USD", "EUR", Days(1)[0]);

        Assert.Equal(2, server.SingleDateRequests);
    }

    /// <summary>Records waiting for a rate are each asked for on their own once the batch is done, which offline is one failure per date.</summary>
    [Fact]
    public async Task NoConnection_APassOverWaitingRecordsSendsOneRequest()
    {
        var server = new FakeRateServer { Offline = true };
        var service = new ExchangeRateService(new TempPlatform(_folder, onDisk: false), new HttpClient(server));
        var data = new CompanyData();
        foreach (var (date, i) in Days(5).Select((d, i) => (d, i)))
        {
            var payment = new Payment { Id = $"PAY-{i}", Amount = 10m, OriginalCurrency = "EUR", Date = date, IsPendingConversion = true };
            data.Payments.Add(payment);
            UsdConversion.Apply(data, payment, rate: null);
        }
        var pending = new PendingConversionService(exchangeRateService: service);
        pending.ReconcileWithCompanyData(data);

        await pending.ProcessPendingConversionsAsync(data);

        Assert.Equal(1, server.BatchRequests + server.SingleDateRequests);
        Assert.Equal(5, data.PendingConversions.Count);
    }

    /// <summary>A fake of the two rate endpoints, keyed on the request path.</summary>
    private sealed class FakeRateServer : HttpMessageHandler
    {
        private const string Priced = """{ "success": true, "base": "USD", "rates": { "EUR": 0.9 } }""";
        private int _batchRequests;
        private int _singleDateRequests;

        public int NewDatesPricedPerRequest { get; init; } = int.MaxValue;
        public bool RefusesBatches { get; init; }
        public (HttpStatusCode Status, string Body) SingleDateAnswer { get; init; } = (HttpStatusCode.OK, Priced);
        public bool RateLimitsAfterFirstSingleDate { get; init; }
        public bool Offline { get; init; }
        public int BatchRequests => _batchRequests;
        public int SingleDateRequests => _singleDateRequests;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (!request.RequestUri!.AbsolutePath.EndsWith("exchange-rates-batch.php", StringComparison.Ordinal))
            {
                var number = Interlocked.Increment(ref _singleDateRequests);
                if (Offline)
                    throw new HttpRequestException(HttpRequestError.NameResolutionError, "No such host is known.");
                if (RateLimitsAfterFirstSingleDate && number > 1)
                    return Json(HttpStatusCode.TooManyRequests, """{ "success": false, "errorCode": "RATE_LIMITED" }""");
                return Json(SingleDateAnswer.Status, SingleDateAnswer.Body);
            }

            Interlocked.Increment(ref _batchRequests);
            if (Offline)
                throw new HttpRequestException(HttpRequestError.NameResolutionError, "No such host is known.");
            if (RefusesBatches)
                return Json(HttpStatusCode.InternalServerError, """{ "success": false, "errorCode": "DB_ERROR" }""");
            var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var dates = body.RootElement.GetProperty("dates").EnumerateArray().Select(d => d.GetString()!).ToList();
            if (dates.Count > 500)
                return Json(HttpStatusCode.BadRequest, """{ "success": false, "errorCode": "TOO_MANY_DATES" }""");

            var priced = dates.Take(NewDatesPricedPerRequest).ToList();
            var results = string.Join(",", priced.Select(d => $"\"{d}\": {{ \"EUR\": 0.9 }}"));
            var failed = string.Join(",", dates.Skip(priced.Count).Select(d => $"\"{d}\""));
            return Json(HttpStatusCode.OK, $$"""{ "success": true, "base": "USD", "results": { {{results}} }, "failed": [ {{failed}} ] }""");
        }

        private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
            new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    private sealed class TempPlatform(string folder, bool onDisk) : IPlatformService
    {
        public PlatformType Platform => PlatformType.Linux;
        public string GetAppDataPath() => folder;
        public string GetCachePath() => folder;
        public void EnsureDirectoryExists(string path) => Directory.CreateDirectory(path);
        public bool SupportsFileSystem => onDisk;
        public bool SupportsNativeDialogs => false;
        public bool SupportsBiometrics => false;
        public Task<bool> IsBiometricAvailableAsync() => Task.FromResult(false);
        public Task<string> GetBiometricAvailabilityDetailsAsync() => Task.FromResult("");
        public Task<bool> AuthenticateWithBiometricAsync(string reason) => Task.FromResult(false);
        public void StorePasswordForBiometric(string fileId, string password) { }
        public string? GetPasswordForBiometric(string fileId) => null;
        public void ClearPasswordForBiometric(string fileId) { }
        public bool SupportsAutoUpdate => false;
        public int MaxRecentCompanies => 10;
        public string NormalizePath(string path) => path;
        public string CombinePaths(params string[] paths) => Path.Combine(paths);
        public string GetMachineId() => "test-machine-id";
        public StringComparer PathComparer => StringComparer.Ordinal;
    }
}
