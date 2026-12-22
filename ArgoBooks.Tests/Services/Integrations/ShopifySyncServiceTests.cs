using System.Net;
using System.Text;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.Integrations;

public class ShopifySyncServiceTests
{
    private const string Token = "sc_0123456789abcdef0123456789abcdef0123456789abcdef";

    private sealed record Claim(List<string> OrderIds, List<string> RefundIds, List<string> PayoutIds, string Key);

    /// <summary>argorobots.com's Shopify endpoints: hands out the queued pages, and records every claim and release.</summary>
    private sealed class FakeServer : HttpMessageHandler
    {
        public readonly Queue<ShopifyPendingPage> Pages = new();
        public readonly List<string> Requests = [];
        public readonly List<Claim> Claims = [];
        public readonly List<string> Releases = [];

        /// <summary>The answer to each claim in turn, as a status and an errorCode; a success when none is left.</summary>
        public readonly Queue<(HttpStatusCode Status, string Code)> ClaimRefusals = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string path = request.RequestUri!.PathAndQuery;
            Requests.Add(path);
            string body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(ct);

            if (path.Contains("/pending.php"))
                return Json(HttpStatusCode.OK, JsonSerializer.Serialize(Pages.Count > 0 ? Pages.Dequeue() : Page()));

            if (path.Contains("/claim.php"))
            {
                using var doc = JsonDocument.Parse(body);
                List<string> Ids(string name) => doc.RootElement.GetProperty(name).EnumerateArray().Select(e => e.GetString()!).ToList();
                Claims.Add(new Claim(Ids("order_ids"), Ids("refund_ids"), Ids("payout_ids"), doc.RootElement.GetProperty("idempotency_key").GetString()!));
                if (ClaimRefusals.TryDequeue(out var refusal))
                    return Json(refusal.Status, $"{{\"success\":false,\"message\":\"Refused.\",\"errorCode\":\"{refusal.Code}\"}}");
                return Json(HttpStatusCode.OK, $"{{\"success\":true,\"batch_id\":\"sib_{Claims.Count}\"}}");
            }

            if (path.Contains("/release.php"))
            {
                using var doc = JsonDocument.Parse(body);
                Releases.Add(doc.RootElement.GetProperty("batch_id").GetString()!);
                return Json(HttpStatusCode.OK, "{\"success\":true}");
            }

            return Json(HttpStatusCode.OK, "{\"success\":true}");
        }

        private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
            new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    private static ShopifyPendingPage Page(
        IReadOnlyList<ShopifyOrder>? orders = null,
        IReadOnlyList<ShopifyRefund>? refunds = null,
        IReadOnlyList<ShopifyPayout>? payouts = null,
        ShopifyCounts? counts = null,
        bool hasMore = false,
        string? next = null,
        string? plan = null,
        string? key = null) =>
        new(orders ?? [], refunds ?? [], payouts ?? [], counts, hasMore, next, plan, key);

    private readonly FakeServer _server = new();
    private readonly SalesTaxRulesService _rules = ShopifyTestData.Rules();
    private readonly CompanyData _data = Connected();

    private static CompanyData Connected()
    {
        CompanyData data = ShopifyTestData.Ontario();
        data.Settings.Integrations.Shopify.Connected = true;
        data.Settings.Integrations.Shopify.ConnectionToken = Token;
        return data;
    }

    private ShopifySyncService Service() =>
        new(new ShopifyApiClient(new HttpClient(_server)), _rules) { Delay = (_, _) => Task.CompletedTask };

    private (int Revenues, int Expenses, int Customers, int Suppliers, int Products, int Categories, int Returns, int Payments, int TaxCodes, int Payouts) Counts() =>
        (_data.Revenues.Count, _data.Expenses.Count, _data.Customers.Count, _data.Suppliers.Count, _data.Products.Count,
            _data.Categories.Count, _data.Returns.Count, _data.Payments.Count, _data.TaxCodes.Count,
            _data.Settings.Integrations.Shopify.ImportedPayouts.Count);

    private static string CountersJson(CompanyData data) => JsonSerializer.Serialize(data.IdCounters);

    [Fact]
    public async Task Import_ClaimsEverythingItTook()
    {
        ShopifyOrder order = ShopifyTestData.Order();
        ShopifySyncPreview preview = ShopifyTestData.Preview([order], [ShopifyTestData.Refund(order)], [ShopifyTestData.Payout()]);

        ShopifyImportCreation creation = await Service().ImportPreviewAsync(_data, preview);

        Claim claim = Assert.Single(_server.Claims);
        Assert.Equal(new[] { order.Id }, claim.OrderIds);
        Assert.Equal(new[] { "gid://shopify/Refund/1" }, claim.RefundIds);
        Assert.Equal(new[] { "gid://shopify/ShopifyPaymentsPayout/7" }, claim.PayoutIds);
        Assert.True(Guid.TryParse(claim.Key, out _));
        Assert.Equal("sib_1", creation.BatchId);
        Assert.Equal(new[] { "sib_1" }, _data.Settings.Integrations.Shopify.ImportedBatches);
        Assert.NotNull(_data.Settings.Integrations.Shopify.LastSyncTime);
        Assert.Equal(_data.Settings.Integrations.Shopify.LastSyncTime, creation.NewSyncTime);
    }

    [Fact]
    public async Task ClaimFails_BooksUnchanged()
    {
        var before = Counts();
        string counters = CountersJson(_data);
        _server.ClaimRefusals.Enqueue((HttpStatusCode.BadRequest, "INVALID_REQUEST"));
        ShopifyOrder order = ShopifyTestData.Order();
        ShopifySyncPreview preview = ShopifyTestData.Preview(
            [order, ShopifyTestData.Levy()], [ShopifyTestData.Refund(order)], [ShopifyTestData.Payout()]);

        var ex = await Assert.ThrowsAsync<ShopifyApiException>(() => Service().ImportPreviewAsync(_data, preview));

        Assert.Equal("INVALID_REQUEST", ex.Code);
        Assert.Equal(before, Counts());
        Assert.Equal(counters, CountersJson(_data));
        Assert.Null(_data.Settings.Integrations.Shopify.LastSyncTime);
        Assert.Empty(_data.Settings.Integrations.Shopify.ImportedBatches);
    }

    [Fact]
    public async Task LostAnswer_RetriesWithTheSameKey()
    {
        _server.ClaimRefusals.Enqueue((HttpStatusCode.BadGateway, "http_502"));

        ShopifyImportCreation creation = await Service().ImportPreviewAsync(_data, ShopifyTestData.Preview([ShopifyTestData.Order()]));

        Assert.Equal(2, _server.Claims.Count);
        Assert.Equal(_server.Claims[0].Key, _server.Claims[1].Key);
        Assert.Equal("sib_2", creation.BatchId);
        Assert.Single(_data.Revenues);
    }

    [Fact]
    public async Task BatchReleased_ClaimsAgainWithANewKey()
    {
        _server.ClaimRefusals.Enqueue((HttpStatusCode.Conflict, "BATCH_RELEASED"));

        ShopifyImportCreation creation = await Service().ImportPreviewAsync(_data, ShopifyTestData.Preview([ShopifyTestData.Order()]));

        Assert.Equal(2, _server.Claims.Count);
        Assert.NotEqual(_server.Claims[0].Key, _server.Claims[1].Key);
        Assert.Equal("sib_2", creation.BatchId);
    }

    [Fact]
    public async Task AlreadyClaimed_EveryOrderInTheBooks_KeepsTheRows()
    {
        ShopifyOrder order = ShopifyTestData.Order();
        await Service().ImportPreviewAsync(_data, ShopifyTestData.Preview([order]));
        _server.ClaimRefusals.Enqueue((HttpStatusCode.Conflict, "ALREADY_CLAIMED"));

        ShopifyImportCreation again = await Service().ImportPreviewAsync(_data, ShopifyTestData.Preview([order]));

        Assert.Null(again.BatchId);
        Assert.Single(_data.Revenues);
        Assert.Equal(new[] { "sib_1" }, _data.Settings.Integrations.Shopify.ImportedBatches);
    }

    [Fact]
    public async Task AlreadyClaimed_WithNewOrders_RollsBack()
    {
        _server.ClaimRefusals.Enqueue((HttpStatusCode.Conflict, "ALREADY_CLAIMED"));

        var ex = await Assert.ThrowsAsync<ShopifyApiException>(() =>
            Service().ImportPreviewAsync(_data, ShopifyTestData.Preview([ShopifyTestData.Order()])));

        Assert.Equal("ALREADY_CLAIMED", ex.Code);
        Assert.Empty(_data.Revenues);
        Assert.Empty(_data.Customers);
    }

    [Fact]
    public async Task Undo_ReleasesAndRemovesCustomCodes()
    {
        ShopifySyncService service = Service();
        ShopifyImportCreation creation = await service.ImportPreviewAsync(_data, ShopifyTestData.Preview([ShopifyTestData.Levy()]));
        TaxCode code = Assert.Single(creation.TaxCodes);
        Assert.Contains(code, _data.TaxCodes);
        var shopify = _data.Settings.Integrations.Shopify;

        creation.Undo(_data);
        Assert.True(await service.TryReleaseBatchAsync(_data, creation.BatchId!));

        Assert.DoesNotContain(code, _data.TaxCodes);
        Assert.Empty(_data.Revenues);
        Assert.Empty(shopify.ImportedBatches);
        Assert.Null(shopify.LastSyncTime);
        Assert.Equal(new[] { "sib_1" }, _server.Releases);

        creation.Redo(_data);
        Assert.True(await service.TryReclaimBatchAsync(_data, creation));

        Assert.Contains(code, _data.TaxCodes);
        Assert.Single(_data.Revenues);
        Assert.Equal(2, _server.Claims.Count);
        Assert.NotEqual(_server.Claims[0].Key, _server.Claims[1].Key);
        Assert.Equal("sib_2", creation.BatchId);
        Assert.Equal(new[] { "sib_2" }, shopify.ImportedBatches);
        Assert.Equal(creation.NewSyncTime, shopify.LastSyncTime);
    }

    [Fact]
    public async Task UndoOffline_RedoKeepsTheBatchWithoutClaiming()
    {
        ShopifySyncService service = Service();
        ShopifyImportCreation creation = await service.ImportPreviewAsync(_data, ShopifyTestData.Preview([ShopifyTestData.Order()]));
        var offline = new ShopifySyncService(new ShopifyApiClient(new HttpClient(new OfflineHandler())), _rules);

        creation.Undo(_data);
        Assert.False(await offline.TryReleaseBatchAsync(_data, creation.BatchId!));
        Assert.Equal(new[] { "sib_1" }, _data.Settings.Integrations.Shopify.UnreleasedBatches);

        creation.Redo(_data);
        Assert.True(await service.TryReclaimBatchAsync(_data, creation));

        Assert.Single(_server.Claims);
        Assert.Equal("sib_1", creation.BatchId);
        Assert.Empty(_data.Settings.Integrations.Shopify.UnreleasedBatches);
        Assert.Equal(new[] { "sib_1" }, _data.Settings.Integrations.Shopify.ImportedBatches);
    }

    private sealed class OfflineHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            throw new HttpRequestException("No route to host");
    }

    [Fact]
    public async Task UndoThenSyncAgain_NoDuplicates()
    {
        ShopifySyncService service = Service();
        ShopifyOrder order = ShopifyTestData.Order();
        ShopifyImportCreation first = await service.ImportPreviewAsync(_data, ShopifyTestData.Preview([order]));
        first.Undo(_data);
        await service.TryReleaseBatchAsync(_data, first.BatchId!);

        _server.Pages.Enqueue(Page(orders: [order]));
        ShopifySyncPreview preview = await service.PreviewAsync(_data);
        Assert.Equal(order.Id, Assert.Single(preview.Orders).Id);
        await service.ImportPreviewAsync(_data, preview);

        Assert.Single(_data.Revenues, r => r.ReferenceNumber == "#1001");
        Assert.Equal(2, _server.Claims.Count);
    }

    [Fact]
    public async Task FiledPeriod_LeftOutAndNotClaimed()
    {
        _data.SalesTaxFilings.Add(new SalesTaxFiling
        {
            Id = "STX-1", PeriodStart = new DateTime(2027, 1, 1), PeriodEnd = new DateTime(2027, 3, 31), Collected = 100m
        });
        ShopifyOrder filed = ShopifyTestData.Order("#1001");
        ShopifyOrder open = ShopifyTestData.Order("#1002", processedOn: "2027-04-02");
        ShopifySyncPreview preview = ShopifyTestData.Preview(
            [filed, open], [ShopifyTestData.Refund(filed), ShopifyTestData.Refund(open, id: "gid://shopify/Refund/2", createdOn: "2027-04-03")]);

        ShopifySyncPreview kept = preview.WithoutFiledPeriods(_data, out int leftOut);
        await Service().ImportPreviewAsync(_data, kept);

        Assert.Equal(1, leftOut);
        Claim claim = Assert.Single(_server.Claims);
        Assert.Equal(new[] { open.Id }, claim.OrderIds);
        Assert.Equal(new[] { "gid://shopify/Refund/2" }, claim.RefundIds);
        Assert.Equal("#1002", Assert.Single(_data.Revenues).ReferenceNumber);
    }

    [Fact]
    public async Task UnreleasedBatch_ReleasedBeforePreview()
    {
        _data.Settings.Integrations.Shopify.UnreleasedBatches.Add("sib_old");

        await Service().PreviewAsync(_data);

        Assert.Equal(new[] { "sib_old" }, _server.Releases);
        Assert.Contains("/release.php", _server.Requests[0]);
        Assert.Contains("/pending.php", _server.Requests[1]);
        Assert.Empty(_data.Settings.Integrations.Shopify.UnreleasedBatches);
    }

    [Fact]
    public async Task Preview_CarriesHeldCountAndLicenceKey()
    {
        _server.Pages.Enqueue(Page(
            orders: [ShopifyTestData.Order("#1001")], payouts: [ShopifyTestData.Payout()],
            counts: new ShopifyCounts(2, 0, 1, 7), hasMore: true, next: "c2", plan: "premium", key: "KEY-1"));
        _server.Pages.Enqueue(Page(orders: [ShopifyTestData.Order("#1002")], plan: "premium"));

        ShopifySyncPreview preview = await Service().PreviewAsync(_data);

        Assert.Equal(new[] { "#1001", "#1002" }, preview.Orders.Select(o => o.Name));
        Assert.Single(preview.Payouts);
        Assert.Equal(7, preview.HeldForPlan);
        Assert.Equal("premium", preview.Plan);
        Assert.Equal("KEY-1", preview.LicenseKey);
        Assert.True(preview.HasActivity);
        Assert.Contains("cursor=c2", _server.Requests[1]);
        Assert.Equal(2, preview.Sales.Count);
        Assert.Equal(124.30m, preview.Sales[0].Amount);
        Assert.Equal(4.41m, preview.Fees[0].Amount);
    }

    [Fact]
    public async Task Preview_StopsAfterFiftyPages()
    {
        for (int i = 0; i < 60; i++)
            _server.Pages.Enqueue(Page(orders: [ShopifyTestData.Order($"#{2000 + i}")], hasMore: true, next: $"c{i}"));

        ShopifySyncPreview preview = await Service().PreviewAsync(_data);

        Assert.Equal(50, preview.Orders.Count);
    }

    [Fact]
    public async Task NotConnected_PreviewIsEmptyAndAsksNothing()
    {
        _data.Settings.Integrations.Shopify.Connected = false;

        ShopifySyncPreview preview = await Service().PreviewAsync(_data);

        Assert.False(preview.HasActivity);
        Assert.Empty(_server.Requests);
    }

    [Fact]
    public void Disconnect_ClearsTheConnectionAndKeepsPayouts()
    {
        var shopify = _data.Settings.Integrations.Shopify;
        shopify.LastSyncTime = DateTime.Now;
        shopify.ImportedBatches.Add("sib_1");
        shopify.UnreleasedBatches.Add("sib_0");
        shopify.ImportedPayouts.Add(new ArgoBooks.Core.Models.Integrations.ShopifyPayoutRecord { PayoutId = "p1", AmountCents = 100 });

        ShopifySyncService.Disconnect(_data);

        Assert.False(shopify.Connected);
        Assert.Null(shopify.ConnectionToken);
        Assert.Null(shopify.LastSyncTime);
        Assert.Empty(shopify.ImportedBatches);
        Assert.Empty(shopify.UnreleasedBatches);
        Assert.Single(shopify.ImportedPayouts);
        Assert.Equal("disconnected", shopify.EndedReason);
    }

    [Fact]
    public async Task Disconnect_SettingsOnlySave_WritesTheClearedState()
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-shopify-{Guid.NewGuid():N}.argo");
        var footer = new FooterService();
        using var manager = new CompanyManager(
            new FileService(new CompressionService(), footer), new GlobalSettingsService(new TestPlatformService()), footer);
        try
        {
            await manager.CreateCompanyAsync(path, "Maple Books");
            var shopify = manager.CompanyData!.Settings.Integrations.Shopify;
            shopify.Connected = true;
            shopify.ConnectionToken = Token;
            shopify.LastSyncTime = new DateTime(2026, 12, 20, 15, 30, 0, DateTimeKind.Utc);
            shopify.ImportedBatches.Add("sib_1");
            shopify.UnreleasedBatches.Add("sib_0");
            shopify.ImportedPayouts.Add(new ArgoBooks.Core.Models.Integrations.ShopifyPayoutRecord { PayoutId = "p1", AmountCents = 100 });
            await manager.SaveCompanyAsync();

            ShopifySyncService.Disconnect(manager.CompanyData!);
            await manager.SaveSettingsOnlyAsync();
            await manager.CloseCompanyAsync();

            await manager.OpenCompanyAsync(path);
            var reopened = manager.CompanyData!.Settings.Integrations.Shopify;
            Assert.False(reopened.Connected);
            Assert.Null(reopened.ConnectionToken);
            Assert.Null(reopened.LastSyncTime);
            Assert.Empty(reopened.ImportedBatches);
            Assert.Empty(reopened.UnreleasedBatches);
            Assert.Single(reopened.ImportedPayouts);
        }
        finally
        {
            await manager.CloseCompanyAsync();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private sealed class TestPlatformService : IPlatformService
    {
        private readonly string _appDataPath = TestTempFolder.New("ArgoBooks_Test_");

        public PlatformType Platform => PlatformType.Linux;
        public string GetAppDataPath() => _appDataPath;
        public string GetCachePath() => Path.GetTempPath();
        public void EnsureDirectoryExists(string path) => Directory.CreateDirectory(path);
        public bool SupportsFileSystem => true;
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
