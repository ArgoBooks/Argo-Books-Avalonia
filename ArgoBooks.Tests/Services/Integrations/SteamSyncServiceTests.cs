using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Inventory;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;
using Xunit;

namespace ArgoBooks.Tests.Services.Integrations;

[Collection("ExchangeRateSingleton")]
public class SteamSyncServiceTests
{
    private const string FirstWatermark = "1841518117865";
    private const string SecondWatermark = "1841518120000";
    private static readonly DateTime Dec1 = new(2026, 12, 1);
    private static readonly DateTime Dec3 = new(2026, 12, 3);

    private readonly CompanyData _data = Connected();
    private readonly SteamFakeHandler _handler = SteamFixtures.Handler();

    private static CompanyData Connected()
    {
        var data = ShopifyTestData.Ontario();
        var steam = data.Settings.Integrations.Steam;
        steam.ApiKey = "TESTKEY";
        steam.Connected = true;
        steam.AccountLabel = "Slow Pine Games";
        steam.ImportFrom = new DateTime(2026, 1, 1);
        return data;
    }

    private SteamSyncService Service(int parallelDays = 4) => new(SteamFixtures.Client(_handler), parallelDays);

    private async Task<SteamImportCreation> SyncAsync()
    {
        var preview = await Service().PreviewAsync(_data);
        return Service().ImportPreview(_data, preview);
    }

    private sealed class Recorder<T> : IProgress<T>
    {
        public List<T> Reports { get; } = [];

        public void Report(T value)
        {
            lock (Reports) Reports.Add(value);
        }
    }

    private Revenue StoreSale(DateTime date) =>
        _data.Revenues.Single(r => r.ReferenceNumber == "STEAM-" + date.ToString("yyyyMMdd") + "-1000");

    private Return RefundOf(Revenue revenue) =>
        _data.Returns.Single(r => r.OriginalTransactionId == revenue.Id);

    private (int Revenues, int Expenses, int Returns, int Customers, int Suppliers, int Products) Counts() =>
        (_data.Revenues.Count, _data.Expenses.Count, _data.Returns.Count, _data.Customers.Count, _data.Suppliers.Count, _data.Products.Count);

    private List<string?> FirstPagesRead() =>
        _handler.Requests.Where(r => r.Method == "GetDetailedSales" && r.HighwatermarkId == "0").Select(r => r.Date).ToList();

    [Fact]
    public async Task FirstSync_SkipsDaysBeforeImportFrom()
    {
        var preview = await Service().PreviewAsync(_data);

        var dates = _handler.Requests.Where(r => r.Method == "GetDetailedSales").Select(r => r.Date).Distinct().ToList();
        Assert.Contains("2026/12/01", dates);
        Assert.Contains("2026/12/03", dates);
        Assert.DoesNotContain("2025/06/01", dates);
        Assert.Equal([Dec1, Dec3], preview.Days.Select(d => d.Date));
        Assert.Equal("0", _handler.Requests.First(r => r.Method == "GetChangedDatesForPartner").Highwatermark);
    }

    [Fact]
    public async Task FirstSync_ReadsEachDayOnceWithProgress()
    {
        var progress = new Recorder<(int Done, int Total)>();

        await Service().PreviewAsync(_data, progress);

        Assert.Equal(["2026/12/01", "2026/12/03"], FirstPagesRead().Order(StringComparer.Ordinal));
        Assert.Equal(2, progress.Reports.Count);
        Assert.Contains((1, 2), progress.Reports);
        Assert.Contains((2, 2), progress.Reports);
    }

    [Fact]
    public async Task RepeatedChangedDate_ReadAndImportedOnce()
    {
        _handler.ChangedDatesFixture = "changed-dates-repeated";

        var preview = await Service().PreviewAsync(_data);
        Service().ImportPreview(_data, preview);

        Assert.Equal(["2026/12/01", "2026/12/03"], FirstPagesRead().Order(StringComparer.Ordinal));
        Assert.Equal([Dec1, Dec3], preview.Days.Select(d => d.Date));
        Assert.Single(_data.Revenues, r => r.ReferenceNumber == "STEAM-20261201-1000");
    }

    [Fact]
    public void ImportPreview_RefusesADayGivenTwice()
    {
        var day = new SteamDay(Dec1, []);
        var preview = new SteamSyncPreview([day, day], FirstWatermark, 0);

        Assert.Throws<ArgumentException>(() => Service().ImportPreview(_data, preview));
        Assert.Null(_data.Settings.Integrations.Steam.Highwatermark);
    }

    [Fact]
    public async Task Import_StoresWatermarkAndSyncTime()
    {
        var before = DateTime.Now;

        var creation = await SyncAsync();

        var steam = _data.Settings.Integrations.Steam;
        Assert.Equal(FirstWatermark, steam.Highwatermark);
        Assert.NotNull(steam.LastSyncTime);
        Assert.InRange(steam.LastSyncTime!.Value, before, DateTime.Now);
        Assert.Null(creation.PreviousHighwatermark);
        Assert.Null(creation.PreviousSyncTime);
        Assert.Equal(FirstWatermark, creation.NewHighwatermark);
        Assert.Equal(steam.LastSyncTime, creation.NewSyncTime);
        Assert.Equal(285.00m, StoreSale(Dec1).Total);
        Assert.True(_data.Settings.ChangesMade);
    }

    [Fact]
    public async Task CancelledPreview_ChangesNothing()
    {
        var preview = await Service().PreviewAsync(_data);

        Assert.True(preview.HasActivity);
        Assert.Null(_data.Settings.Integrations.Steam.Highwatermark);
        Assert.Null(_data.Settings.Integrations.Steam.LastSyncTime);
        Assert.Empty(_data.Revenues);
        Assert.Empty(_data.Expenses);
        Assert.Empty(_data.Returns);
    }

    [Fact]
    public async Task ChangedDay_ReplacesEarlierImport()
    {
        await SyncAsync();
        _handler.ChangedDatesFixture = "changed-dates-again";
        _handler.SetDay("2026/12/01", "sales-2026-12-01-updated");

        var preview = await Service().PreviewAsync(_data);
        var creation = Service().ImportPreview(_data, preview);

        Assert.Equal(FirstWatermark, _handler.Requests.Last(r => r.Method == "GetChangedDatesForPartner").Highwatermark);
        Assert.Equal(1, preview.UpdatedDays);
        Assert.Equal(1, creation.UpdatedDays);
        var sale = Assert.Single(_data.Revenues, r => r.ReferenceNumber == "STEAM-20261201-1000");
        Assert.Equal(33.50m, RefundOf(sale).RefundAmount);
        Assert.Equal(SecondWatermark, _data.Settings.Integrations.Steam.Highwatermark);
    }

    [Fact]
    public async Task UndoSecondSync_RestoresFirstSyncsDayAndWatermark()
    {
        var first = await SyncAsync();
        _handler.ChangedDatesFixture = "changed-dates-again";
        _handler.SetDay("2026/12/01", "sales-2026-12-01-updated");
        var second = await SyncAsync();

        second.Undo(_data);

        var sale = Assert.Single(_data.Revenues, r => r.ReferenceNumber == "STEAM-20261201-1000");
        Assert.Equal(13.50m, RefundOf(sale).RefundAmount);
        Assert.Equal(FirstWatermark, _data.Settings.Integrations.Steam.Highwatermark);
        Assert.Equal(first.NewSyncTime, _data.Settings.Integrations.Steam.LastSyncTime);
    }

    [Fact]
    public async Task Reconnect_ReplacesInsteadOfDuplicating()
    {
        await SyncAsync();
        var steam = _data.Settings.Integrations.Steam;
        steam.Highwatermark = null;
        steam.LastSyncTime = null;

        var preview = await Service().PreviewAsync(_data);
        Service().ImportPreview(_data, preview);

        Assert.Equal(2, preview.UpdatedDays);
        Assert.All(_data.Revenues.GroupBy(r => r.ReferenceNumber), g => Assert.Single(g));
        Assert.All(_data.Expenses.GroupBy(e => (e.ReferenceNumber, e.Description)), g => Assert.Single(g));
        Assert.Single(_data.Returns);
        Assert.Equal(2, _data.Revenues.Count);
    }

    [Fact]
    public async Task FiledDay_LeftOutAndUntouched()
    {
        _data.SalesTaxFilings.Add(new SalesTaxFiling
        {
            Id = "STX-1", PeriodStart = new DateTime(2026, 12, 1), PeriodEnd = new DateTime(2026, 12, 31), Collected = 100m
        });

        var preview = (await Service().PreviewAsync(_data)).WithoutFiledPeriods(_data, out var leftOut);
        Service().ImportPreview(_data, preview);

        Assert.Equal(2, leftOut);
        Assert.False(preview.HasActivity);
        Assert.Empty(_data.Revenues);
        Assert.Empty(_data.Expenses);
        Assert.Empty(_data.Returns);
        Assert.Null(_data.Settings.Integrations.Steam.Highwatermark);
    }

    [Fact]
    public async Task Forbidden_ThrowsAndChangesNothing()
    {
        await SyncAsync();
        var counts = Counts();
        _handler.Fail = r => r.Method == "GetChangedDatesForPartner" ? HttpStatusCode.Forbidden : null;

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => Service().PreviewAsync(_data));

        Assert.Equal(HttpStatusCode.Forbidden, ex.StatusCode);
        Assert.Equal(counts, Counts());
        Assert.Equal(FirstWatermark, _data.Settings.Integrations.Steam.Highwatermark);
    }

    [Fact]
    public async Task DayFails_StopsTheOtherReads()
    {
        _handler.Fail = r => r.Method == "GetDetailedSales" && r.Date == "2026/12/01" ? HttpStatusCode.InternalServerError : null;

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => Service(parallelDays: 1).PreviewAsync(_data));

        Assert.Equal(HttpStatusCode.InternalServerError, ex.StatusCode);
        Assert.Equal(3, _handler.Requests.Count(r => r.Date == "2026/12/01"));
        Assert.DoesNotContain(_handler.Requests, r => r.Date == "2026/12/03");
        Assert.Null(_data.Settings.Integrations.Steam.Highwatermark);
    }

    [Fact]
    public async Task CallerCancels_ThrowsCancelled()
    {
        using var cancel = new CancellationTokenSource();
        var progress = new CancelOnReport<(int Done, int Total)>(cancel);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service(parallelDays: 1).PreviewAsync(_data, progress, cancel.Token));

        Assert.DoesNotContain(_handler.Requests, r => r.Date == "2026/12/03");
    }

    private sealed class CancelOnReport<T>(CancellationTokenSource cancel) : IProgress<T>
    {
        public void Report(T value) => cancel.Cancel();
    }

    [Fact]
    public async Task ChangedDaysWithNoMoney_StoreWatermarkSoNothingWaits()
    {
        _handler.ChangedDatesFixture = "changed-dates-no-money";

        var preview = await Service().PreviewAsync(_data);
        var creation = Service().ImportPreview(_data, preview);

        Assert.False(preview.HasActivity);
        Assert.Equal("1841518130000", _data.Settings.Integrations.Steam.Highwatermark);
        Assert.Equal("1841518130000", creation.NewHighwatermark);
        Assert.Empty(_data.Revenues);
        Assert.Empty(_data.Expenses);

        _handler.ChangedDatesFixture = "changed-dates-none";
        Assert.Equal(0, await Service().CountWaitingDaysAsync(_data));
        Assert.Equal("1841518130000", _handler.Requests.Last().Highwatermark);

        creation.Undo(_data);
        Assert.Null(_data.Settings.Integrations.Steam.Highwatermark);
    }

    [Fact]
    public async Task CountWaitingDays_ReadsOnlyChangedDates()
    {
        var waiting = await Service().CountWaitingDaysAsync(_data);

        Assert.Equal(2, waiting);
        var request = Assert.Single(_handler.Requests);
        Assert.Equal("GetChangedDatesForPartner", request.Method);
    }

    [Fact]
    public async Task NotConnected_IsEmpty()
    {
        _data.Settings.Integrations.Steam.Connected = false;

        var preview = await Service().PreviewAsync(_data);
        var waiting = await Service().CountWaitingDaysAsync(_data);

        Assert.False(preview.HasActivity);
        Assert.Equal(0, waiting);
        Assert.Empty(_handler.Requests);
    }

    [Fact]
    public async Task Preview_TotalsTheDaysAmounts()
    {
        var preview = await Service().PreviewAsync(_data);

        Assert.Equal(285.00m + 7.20m + 0.00m, preview.Sales.Sum(a => a.Amount));
        Assert.All(preview.Sales.Concat(preview.Fees).Concat(preview.Refunds), a => Assert.Equal("USD", a.Currency));
        Assert.Equal([81.45m, 2.16m, -8.18m], preview.Fees.Select(a => a.Amount));
        Assert.Equal([13.50m, 27.27m], preview.Refunds.Select(a => a.Amount));
        Assert.Equal(23.00m + 0.80m - 2.73m, preview.SteamTax);
    }

    [Fact]
    public async Task MatchedStockProduct_FirstImportAndRedoMoveTheSameStock()
    {
        _data.Locations.Add(new Location { Id = "LOC-1", Name = "Shop" });
        _data.Products.Add(new Product { Id = "PRD-1", Name = "Maple Quest", TrackInventory = true, CostPrice = 4m });
        _data.Inventory.Add(new InventoryItem { Id = "INV-1", ProductId = "PRD-1", LocationId = "LOC-1", InStock = 10, UnitCost = 4m });
        var item = _data.Inventory.Single();

        var creation = await SyncAsync();
        var afterImport = item.InStock;
        creation.Undo(_data);
        var afterUndo = item.InStock;
        creation.Redo(_data);

        Assert.Equal(9, afterImport);
        Assert.Equal(10, afterUndo);
        Assert.Equal(afterImport, item.InStock);
    }

    [Fact]
    public async Task MatchedStockProduct_ChangedDayMovesStockOnce()
    {
        _data.Locations.Add(new Location { Id = "LOC-1", Name = "Shop" });
        _data.Products.Add(new Product { Id = "PRD-1", Name = "Maple Quest", TrackInventory = true, CostPrice = 4m });
        _data.Inventory.Add(new InventoryItem { Id = "INV-1", ProductId = "PRD-1", LocationId = "LOC-1", InStock = 10, UnitCost = 4m });
        var item = _data.Inventory.Single();

        await SyncAsync();
        _handler.ChangedDatesFixture = "changed-dates-again";
        _handler.SetDay("2026/12/01", "sales-2026-12-01-updated");
        var second = await SyncAsync();
        var afterSecond = item.InStock;
        second.Undo(_data);

        Assert.Equal(9, afterSecond);
        Assert.Equal(9, item.InStock);
    }

    [Fact]
    public async Task RatesFetchedForUsdWhenDisplayIsCad()
    {
        var server = new RateServer();
        var prior = SetRateService(new ExchangeRateService(new NoDiskPlatform(), new HttpClient(server)));
        try
        {
            var preview = await Service().PreviewAsync(_data);
            await Service().ImportPreviewAsync(_data, preview);
        }
        finally
        {
            SetRateService(prior);
        }

        Assert.Equal(["2026-12-01", "2026-12-03"], server.Dates.Distinct().Order(StringComparer.Ordinal));
        Assert.Equal(285.00m, StoreSale(Dec1).Total);
    }

    private static ExchangeRateService? SetRateService(ExchangeRateService? service)
    {
        var prop = typeof(ExchangeRateService).GetProperty(nameof(ExchangeRateService.Instance), BindingFlags.Public | BindingFlags.Static)!;
        var prior = (ExchangeRateService?)prop.GetValue(null);
        prop.SetValue(null, service);
        return prior;
    }

    /// <summary>The rates server: prices every date it is asked for and records which.</summary>
    private sealed class RateServer : HttpMessageHandler
    {
        public List<string> Dates { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            List<string> dates;
            if (request.RequestUri!.AbsolutePath.EndsWith("exchange-rates-batch.php", StringComparison.Ordinal))
            {
                using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
                dates = body.RootElement.GetProperty("dates").EnumerateArray().Select(d => d.GetString()!).ToList();
            }
            else
            {
                dates = [System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query)["date"] ?? ""];
            }

            lock (Dates) Dates.AddRange(dates);
            var results = string.Join(",", dates.Select(d => $"\"{d}\": {{ \"EUR\": 0.9, \"CAD\": 1.4 }}"));
            var json = $$"""{ "success": true, "base": "USD", "rates": { "EUR": 0.9, "CAD": 1.4 }, "results": { {{results}} }, "failed": [] }""";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    private sealed class NoDiskPlatform : IPlatformService
    {
        public PlatformType Platform => PlatformType.Linux;
        public string GetAppDataPath() => Path.GetTempPath();
        public string GetCachePath() => Path.GetTempPath();
        public void EnsureDirectoryExists(string path) { }
        public bool SupportsFileSystem => false;
        public bool SupportsNativeDialogs => false;
        public bool SupportsBiometrics => false;
        public Task<bool> IsBiometricAvailableAsync() => Task.FromResult(false);
        public Task<string> GetBiometricAvailabilityDetailsAsync() => Task.FromResult("Not supported");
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
