using System.Net;
using System.Text;
using System.Text.Json;
using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;
using Xunit;

namespace ArgoBooks.Tests.Services.Integrations;

public class ShopifyApiClientTests
{
    private const string Token = "sc_0123456789abcdef0123456789abcdef0123456789abcdef";

    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastBody { get; private set; }
        public Action<HttpResponseMessage>? Shape { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            LastRequest = request;
            LastBody = request.Content == null ? null : await request.Content.ReadAsStringAsync(ct);
            var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            Shape?.Invoke(response);
            return response;
        }
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => throw new HttpRequestException("No route to host");
    }

    private static string Error(string code, string message = "Refused.") =>
        $"{{\"success\":false,\"message\":\"{message}\",\"errorCode\":\"{code}\",\"timestamp\":\"2026-12-21T10:00:00+00:00\"}}";

    private const string PairAnswer = """
        {"success":true,"connection_token":"sc_abc","shop":{"domain":"maple.myshopify.com","name":"Maple Goods","currency":"CAD","timezone":"America/Toronto"},
         "import_from":"2026-01-01","plan":"premium","license_key":"KEY-123"}
        """;

    [Fact]
    public async Task ClaimCode_PostsNormalizedCodeAndHeaders()
    {
        var handler = new StubHandler(HttpStatusCode.OK, PairAnswer);
        var client = new ShopifyApiClient(new HttpClient(handler));

        var result = await client.ClaimCodeAsync("k7q-4px", "cmp_1", "Maple Books", "device-1", "KEY-123");

        var request = handler.LastRequest!;
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal($"{ApiConfig.BaseUrl}/api/shopify/pair-claim.php", request.RequestUri!.ToString());
        Assert.Equal("device-1", Assert.Single(request.Headers.GetValues("X-Device-Id")));
        Assert.Equal("KEY-123", Assert.Single(request.Headers.GetValues("X-License-Key")));
        Assert.Null(request.Headers.Authorization);

        using var body = JsonDocument.Parse(handler.LastBody!);
        Assert.Equal("K7Q4PX", body.RootElement.GetProperty("code").GetString());
        Assert.Equal("cmp_1", body.RootElement.GetProperty("company_uid").GetString());
        Assert.Equal("Maple Books", body.RootElement.GetProperty("company_label").GetString());
        Assert.Equal(AppInfo.VersionNumber, body.RootElement.GetProperty("app_version").GetString());

        Assert.Equal("sc_abc", result.ConnectionToken);
        Assert.Equal("maple.myshopify.com", result.ShopDomain);
        Assert.Equal("Maple Goods", result.ShopName);
        Assert.Equal("CAD", result.Currency);
        Assert.Equal("America/Toronto", result.Timezone);
        Assert.Equal(new DateTime(2026, 1, 1), result.ImportFrom);
        Assert.Equal("premium", result.Plan);
        Assert.Equal("KEY-123", result.LicenseKey);
    }

    [Fact]
    public async Task ClaimCode_WithoutLicenseKeySendsNoKeyHeader()
    {
        var handler = new StubHandler(HttpStatusCode.OK, PairAnswer);
        var client = new ShopifyApiClient(new HttpClient(handler));

        await client.ClaimCodeAsync("K7Q4PX", "cmp_1", "Maple Books", "device-1", null);

        Assert.False(handler.LastRequest!.Headers.Contains("X-License-Key"));
    }

    [Fact]
    public async Task ClaimCode_NullImportFromAndFreePlanParse()
    {
        var handler = new StubHandler(HttpStatusCode.OK, """
            {"success":true,"connection_token":"sc_abc","shop":{"domain":"maple.myshopify.com","name":"maple.myshopify.com","currency":null,"timezone":null},
             "import_from":null,"plan":"free","license_key":null}
            """);
        var client = new ShopifyApiClient(new HttpClient(handler));

        var result = await client.ClaimCodeAsync("K7Q4PX", "cmp_1", "Maple Books", "device-1", null);

        Assert.Null(result.ImportFrom);
        Assert.Null(result.Currency);
        Assert.Null(result.Timezone);
        Assert.Equal("free", result.Plan);
        Assert.Null(result.LicenseKey);
    }

    [Fact]
    public async Task ClaimCode_InvalidCodeThrowsWithCode()
    {
        var handler = new StubHandler(HttpStatusCode.BadRequest, Error("INVALID_CODE", "That code didn't work."));
        var client = new ShopifyApiClient(new HttpClient(handler));

        var ex = await Assert.ThrowsAsync<ShopifyApiException>(
            () => client.ClaimCodeAsync("ZZZZZZ", "cmp_1", "Maple Books", "device-1", null));

        Assert.Equal("INVALID_CODE", ex.Code);
        Assert.Equal("That code didn't work.", ex.Message);
    }

    [Fact]
    public async Task Page_ParsesMinorUnitsAndTaxLines()
    {
        var handler = new StubHandler(HttpStatusCode.OK, """
            {"success":true,
             "orders":[{"id":"gid://shopify/Order/123","name":"#1001","processed_on":"2026-12-02","currency":"CAD","taxes_included":false,
                        "customer_name":"Ada Lovelace","country":"CA","region":"ON",
                        "subtotal":11000,"discount":0,"shipping":0,"tax":1430,"total":12430,
                        "lines":[{"title":"Maple syrup","sku":"MS-1","quantity":2,"unit_price":5500,"discount":0,
                                  "tax_lines":[{"title":"HST","rate_percent":13,"amount":1430}]}],
                        "shipping_tax_lines":[{"title":"QST","rate_percent":9.975,"amount":0}],
                        "fees":[{"amount":390,"tax":51}],"fees_unknown":false}],
             "refunds":[{"id":"gid://shopify/Refund/9","order_id":"gid://shopify/Order/100","order_name":"#1000","created_on":"2026-12-03","amount":2260,"tax":260,"currency":"CAD"}],
             "payouts":[{"id":"gid://shopify/ShopifyPaymentsPayout/7","issued_on":"2026-12-04","status":"paid","net":11650,"currency":"CAD","order_count":3}],
             "counts":{"orders":1,"refunds":1,"payouts":1,"held_for_plan":4},
             "has_more":true,"next_cursor":"MjAyNi0xMi0wMiAxMDowMDowMHwx","plan":"free","license_key":null}
            """);
        var client = new ShopifyApiClient(new HttpClient(handler));

        var page = await client.PageAsync(Token, null);

        Assert.Equal("Bearer", handler.LastRequest!.Headers.Authorization!.Scheme);
        Assert.Equal(Token, handler.LastRequest.Headers.Authorization.Parameter);
        Assert.Equal(HttpMethod.Get, handler.LastRequest.Method);
        Assert.Equal($"{ApiConfig.BaseUrl}/api/shopify/pending.php?cursor=&limit=50", handler.LastRequest.RequestUri!.ToString());

        var order = Assert.Single(page.Orders);
        Assert.Equal("gid://shopify/Order/123", order.Id);
        Assert.Equal("#1001", order.Name);
        Assert.Equal("2026-12-02", order.ProcessedOn);
        Assert.False(order.TaxesIncluded);
        Assert.Equal("ON", order.Region);
        Assert.Equal(11000, order.Subtotal);
        Assert.Equal(1430, order.Tax);
        Assert.Equal(12430, order.Total);
        var line = Assert.Single(order.Lines);
        Assert.Equal("MS-1", line.Sku);
        Assert.Equal(2, line.Quantity);
        Assert.Equal(5500, line.UnitPrice);
        var taxLine = Assert.Single(line.TaxLines);
        Assert.Equal("HST", taxLine.Title);
        Assert.Equal(13m, taxLine.RatePercent);
        Assert.Equal(1430, taxLine.Amount);
        Assert.Equal(9.975m, Assert.Single(order.ShippingTaxLines).RatePercent);
        var fee = Assert.Single(order.Fees);
        Assert.Equal(390, fee.Amount);
        Assert.Equal(51, fee.Tax);
        Assert.False(order.FeesUnknown);

        var refund = Assert.Single(page.Refunds);
        Assert.Equal("gid://shopify/Order/100", refund.OrderId);
        Assert.Equal(2260, refund.Amount);
        Assert.Equal(260, refund.Tax);
        var payout = Assert.Single(page.Payouts);
        Assert.Equal(11650, payout.Net);
        Assert.Equal(3, payout.OrderCount);

        Assert.Equal(new ShopifyCounts(1, 1, 1, 4), page.Counts);
        Assert.True(page.HasMore);
        Assert.Equal("MjAyNi0xMi0wMiAxMDowMDowMHwx", page.NextCursor);
        Assert.Equal("free", page.Plan);
        Assert.Null(page.LicenseKey);
    }

    [Fact]
    public async Task Page_CursorPageHasNullCounts()
    {
        var handler = new StubHandler(HttpStatusCode.OK, """
            {"success":true,"orders":[],"refunds":[],"payouts":[],"counts":null,"has_more":false,"next_cursor":null,"plan":"premium","license_key":"KEY-1"}
            """);
        var client = new ShopifyApiClient(new HttpClient(handler));

        var page = await client.PageAsync(Token, "abc-_1");

        Assert.Equal($"{ApiConfig.BaseUrl}/api/shopify/pending.php?cursor=abc-_1&limit=50", handler.LastRequest!.RequestUri!.ToString());
        Assert.Null(page.Counts);
        Assert.False(page.HasMore);
        Assert.Null(page.NextCursor);
        Assert.Equal("KEY-1", page.LicenseKey);
    }

    [Fact]
    public async Task Page_FeeInAnotherCurrencySetsFeesUnknown()
    {
        var handler = new StubHandler(HttpStatusCode.OK, """
            {"success":true,
             "orders":[{"id":"gid://shopify/Order/5","name":"#1005","processed_on":"2026-12-05","currency":"CAD","taxes_included":true,
                        "customer_name":null,"country":null,"region":null,
                        "subtotal":1000,"discount":0,"shipping":0,"tax":0,"total":1000,
                        "lines":[{"title":"Gift card","sku":null,"quantity":1,"unit_price":1000,"discount":0,"tax_lines":[]}],
                        "shipping_tax_lines":[],"fees":[],"fees_unknown":true}],
             "refunds":[],"payouts":[],"counts":null,"has_more":false,"next_cursor":null,"plan":"free","license_key":null}
            """);
        var client = new ShopifyApiClient(new HttpClient(handler));

        var order = Assert.Single((await client.PageAsync(Token, "abc")).Orders);

        Assert.True(order.FeesUnknown);
        Assert.Empty(order.Fees);
        Assert.True(order.TaxesIncluded);
        Assert.Null(order.CustomerName);
        Assert.Null(Assert.Single(order.Lines).Sku);
    }

    [Fact]
    public async Task Page_ReadsGiftCardLines()
    {
        var handler = new StubHandler(HttpStatusCode.OK, """
            {"success":true,
             "orders":[{"id":"gid://shopify/Order/6","name":"#1006","processed_on":"2026-12-05","currency":"CAD","taxes_included":false,
                        "customer_name":null,"country":null,"region":null,
                        "subtotal":7000,"discount":0,"shipping":0,"tax":0,"total":7000,
                        "lines":[{"title":"Gift card","sku":null,"quantity":1,"unit_price":5000,"discount":0,"tax_lines":[],"is_gift_card":true},
                                 {"title":"Mug","sku":"MUG","quantity":1,"unit_price":2000,"discount":0,"tax_lines":[],"is_gift_card":false},
                                 {"title":"Bowl","sku":"BOWL","quantity":1,"unit_price":0,"discount":0,"tax_lines":[]}],
                        "shipping_tax_lines":[],"fees":[],"fees_unknown":false}],
             "refunds":[],"payouts":[],"counts":null,"has_more":false,"next_cursor":null,"plan":"free","license_key":null}
            """);
        var client = new ShopifyApiClient(new HttpClient(handler));

        var order = Assert.Single((await client.PageAsync(Token, "abc")).Orders);

        Assert.Equal([true, false, false], order.Lines.Select(l => l.IsGiftCard));
    }

    [Fact]
    public async Task Counts_ParsesCountsPlanAndLastImport()
    {
        var handler = new StubHandler(HttpStatusCode.OK, """
            {"success":true,"counts":{"orders":12,"refunds":2,"payouts":1,"held_for_plan":0},"plan":"premium-payroll","license_key":"KEY-9","last_import_at":"2026-12-20T15:30:00Z"}
            """);
        var client = new ShopifyApiClient(new HttpClient(handler));

        var counts = await client.CountsAsync(Token);

        Assert.Equal($"{ApiConfig.BaseUrl}/api/shopify/pending.php?count_only=1", handler.LastRequest!.RequestUri!.ToString());
        Assert.Equal(Token, handler.LastRequest.Headers.Authorization!.Parameter);
        Assert.Equal(new ShopifyCounts(12, 2, 1, 0), counts.Counts);
        Assert.Equal("premium-payroll", counts.Plan);
        Assert.Equal("KEY-9", counts.LicenseKey);
        Assert.Equal(new DateTime(2026, 12, 20, 15, 30, 0, DateTimeKind.Utc), counts.LastImportAt);
        Assert.Equal(DateTimeKind.Utc, counts.LastImportAt!.Value.Kind);
    }

    [Fact]
    public async Task Counts_NeverImportedHasNoLastImport()
    {
        var handler = new StubHandler(HttpStatusCode.OK, """
            {"success":true,"counts":{"orders":0,"refunds":0,"payouts":0,"held_for_plan":0},"plan":"free","license_key":null,"last_import_at":null}
            """);
        var client = new ShopifyApiClient(new HttpClient(handler));

        Assert.Null((await client.CountsAsync(Token)).LastImportAt);
    }

    [Fact]
    public async Task Counts_ReplacedConnectionThrows()
    {
        var handler = new StubHandler(HttpStatusCode.Conflict, Error("CONNECTION_REPLACED"));
        var client = new ShopifyApiClient(new HttpClient(handler));

        var ex = await Assert.ThrowsAsync<ShopifyApiException>(() => client.CountsAsync(Token));

        Assert.Equal("CONNECTION_REPLACED", ex.Code);
        Assert.Equal(HttpStatusCode.Conflict, ex.Status);
    }

    [Fact]
    public async Task Counts_UninstalledThrows()
    {
        var handler = new StubHandler(HttpStatusCode.Gone, Error("SHOP_UNINSTALLED"));
        var client = new ShopifyApiClient(new HttpClient(handler));

        var ex = await Assert.ThrowsAsync<ShopifyApiException>(() => client.CountsAsync(Token));

        Assert.Equal("SHOP_UNINSTALLED", ex.Code);
    }

    [Fact]
    public async Task Counts_RateLimitedCarriesRetryAfter()
    {
        var handler = new StubHandler((HttpStatusCode)429, Error("RATE_LIMITED", "Too many requests. Please try again in 1 minute."))
        {
            Shape = r => r.Headers.TryAddWithoutValidation("Retry-After", "60")
        };
        var client = new ShopifyApiClient(new HttpClient(handler));

        var ex = await Assert.ThrowsAsync<ShopifyApiException>(() => client.CountsAsync(Token));

        Assert.Equal("RATE_LIMITED", ex.Code);
        Assert.Equal(TimeSpan.FromSeconds(60), ex.RetryAfter);
    }

    [Fact]
    public async Task Counts_ErrorWithoutJsonBodyUsesTheStatus()
    {
        var handler = new StubHandler(HttpStatusCode.BadGateway, "<html>Bad gateway</html>");
        var client = new ShopifyApiClient(new HttpClient(handler));

        var ex = await Assert.ThrowsAsync<ShopifyApiException>(() => client.CountsAsync(Token));

        Assert.Equal("http_502", ex.Code);
    }

    [Fact]
    public async Task Counts_NetworkFailureThrowsHttpRequestException()
    {
        var client = new ShopifyApiClient(new HttpClient(new ThrowingHandler()));

        await Assert.ThrowsAsync<HttpRequestException>(() => client.CountsAsync(Token));
    }

    [Fact]
    public async Task Claim_PostsIdsAndKeyAndReturnsBatch()
    {
        var handler = new StubHandler(HttpStatusCode.OK, """{"success":true,"batch_id":"sib_0123456789abcdef01234567"}""");
        var client = new ShopifyApiClient(new HttpClient(handler));

        var batch = await client.ClaimAsync(Token, ["gid://shopify/Order/1"], ["gid://shopify/Refund/2"], [], "sync-1");

        Assert.Equal("sib_0123456789abcdef01234567", batch);
        Assert.Equal(HttpMethod.Post, handler.LastRequest!.Method);
        Assert.Equal($"{ApiConfig.BaseUrl}/api/shopify/claim.php", handler.LastRequest.RequestUri!.ToString());
        Assert.Equal(Token, handler.LastRequest.Headers.Authorization!.Parameter);
        using var body = JsonDocument.Parse(handler.LastBody!);
        Assert.Equal("gid://shopify/Order/1", body.RootElement.GetProperty("order_ids")[0].GetString());
        Assert.Equal("gid://shopify/Refund/2", body.RootElement.GetProperty("refund_ids")[0].GetString());
        Assert.Equal(0, body.RootElement.GetProperty("payout_ids").GetArrayLength());
        Assert.Equal("sync-1", body.RootElement.GetProperty("idempotency_key").GetString());
    }

    [Fact]
    public async Task Claim_ReleasedBatchThrowsWithCode()
    {
        var handler = new StubHandler(HttpStatusCode.Conflict, Error("BATCH_RELEASED"));
        var client = new ShopifyApiClient(new HttpClient(handler));

        var ex = await Assert.ThrowsAsync<ShopifyApiException>(
            () => client.ClaimAsync(Token, ["gid://shopify/Order/1"], [], [], "sync-1"));

        Assert.Equal("BATCH_RELEASED", ex.Code);
    }

    [Fact]
    public async Task Release_PostsTheBatchId()
    {
        var handler = new StubHandler(HttpStatusCode.OK, """{"success":true}""");
        var client = new ShopifyApiClient(new HttpClient(handler));

        await client.ReleaseAsync(Token, "sib_0123456789abcdef01234567");

        Assert.Equal($"{ApiConfig.BaseUrl}/api/shopify/release.php", handler.LastRequest!.RequestUri!.ToString());
        Assert.Equal(Token, handler.LastRequest.Headers.Authorization!.Parameter);
        using var body = JsonDocument.Parse(handler.LastBody!);
        Assert.Equal("sib_0123456789abcdef01234567", body.RootElement.GetProperty("batch_id").GetString());
    }

    [Fact]
    public async Task Release_UnknownBatchThrowsNotFound()
    {
        var handler = new StubHandler(HttpStatusCode.NotFound, Error("NOT_FOUND"));
        var client = new ShopifyApiClient(new HttpClient(handler));

        var ex = await Assert.ThrowsAsync<ShopifyApiException>(() => client.ReleaseAsync(Token, "sib_x"));

        Assert.Equal("NOT_FOUND", ex.Code);
    }

    [Fact]
    public async Task Summary_PostsThePayloadAsGiven()
    {
        var handler = new StubHandler(HttpStatusCode.OK, """{"success":true}""");
        var client = new ShopifyApiClient(new HttpClient(handler));

        await client.SendSummaryAsync(Token, new { generated_at = "2026-12-21T10:00:00Z", currency = "CAD" });

        Assert.Equal($"{ApiConfig.BaseUrl}/api/shopify/summary.php", handler.LastRequest!.RequestUri!.ToString());
        Assert.Equal(Token, handler.LastRequest.Headers.Authorization!.Parameter);
        using var body = JsonDocument.Parse(handler.LastBody!);
        Assert.Equal("CAD", body.RootElement.GetProperty("currency").GetString());
    }

    [Fact]
    public async Task Disconnect_PostsWithTheToken()
    {
        var handler = new StubHandler(HttpStatusCode.OK, """{"success":true}""");
        var client = new ShopifyApiClient(new HttpClient(handler));

        await client.DisconnectAsync(Token);

        Assert.Equal(HttpMethod.Post, handler.LastRequest!.Method);
        Assert.Equal($"{ApiConfig.BaseUrl}/api/shopify/disconnect.php", handler.LastRequest.RequestUri!.ToString());
        Assert.Equal(Token, handler.LastRequest.Headers.Authorization!.Parameter);
    }

    [Fact]
    public void ImportTracking_ShopifyNoteCountsAsSync()
    {
        var revenue = new ArgoBooks.Core.Models.Transactions.Revenue { Notes = ImportTracking.ShopifyNote };

        Assert.Equal("Imported from Shopify", ImportTracking.ShopifyNote);
        Assert.Equal("shopify", ImportTracking.Shopify);
        Assert.True(ImportTracking.IsFromSync(revenue));
    }

    private static CompanyManager NewManager()
    {
        var footer = new FooterService();
        return new CompanyManager(
            new FileService(new CompressionService(), footer),
            new GlobalSettingsService(new MockPlatformService()),
            footer);
    }

    private static void FillShopify(ShopifyIntegrationSettings shopify)
    {
        shopify.Connected = true;
        shopify.ShopDomain = "maple.myshopify.com";
        shopify.ShopName = "Maple Goods";
        shopify.ShopCurrency = "CAD";
        shopify.ShopTimezone = "America/Toronto";
        shopify.ConnectionToken = Token;
        shopify.CompanyUid = "cmp_1";
        shopify.ImportFrom = new DateTime(2026, 1, 1);
        shopify.LastSyncTime = new DateTime(2026, 12, 20, 15, 30, 0, DateTimeKind.Utc);
        shopify.ImportedPayouts.Add(new ShopifyPayoutRecord
        {
            PayoutId = "gid://shopify/ShopifyPaymentsPayout/7",
            AmountCents = 11650,
            Currency = "CAD",
            Date = new DateTime(2026, 12, 4)
        });
        shopify.ImportedBatches.Add("sib_0123456789abcdef01234567");
        shopify.UnreleasedBatches.Add("sib_fedcba9876543210fedcba98");
        shopify.Plan = "premium";
        shopify.EndedReason = "replaced";
    }

    [Fact]
    public async Task Settings_RoundTripThroughFileService()
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-shopify-{Guid.NewGuid():N}.argo");
        using var manager = NewManager();
        try
        {
            await manager.CreateCompanyAsync(path, "Maple Books");
            FillShopify(manager.CompanyData!.Settings.Integrations.Shopify);
            await manager.SaveCompanyAsync();
            await manager.CloseCompanyAsync();

            await manager.OpenCompanyAsync(path);
            var shopify = manager.CompanyData!.Settings.Integrations.Shopify;
            Assert.True(shopify.Connected);
            Assert.Equal("maple.myshopify.com", shopify.ShopDomain);
            Assert.Equal("Maple Goods", shopify.ShopName);
            Assert.Equal("CAD", shopify.ShopCurrency);
            Assert.Equal("America/Toronto", shopify.ShopTimezone);
            Assert.Equal(Token, shopify.ConnectionToken);
            Assert.Equal("cmp_1", shopify.CompanyUid);
            Assert.Equal(new DateTime(2026, 1, 1), shopify.ImportFrom);
            Assert.Equal(new DateTime(2026, 12, 20, 15, 30, 0, DateTimeKind.Utc), shopify.LastSyncTime!.Value.ToUniversalTime());
            var payout = Assert.Single(shopify.ImportedPayouts);
            Assert.Equal("gid://shopify/ShopifyPaymentsPayout/7", payout.PayoutId);
            Assert.Equal(11650, payout.AmountCents);
            Assert.Equal("CAD", payout.Currency);
            Assert.Equal(new DateTime(2026, 12, 4), payout.Date);
            Assert.Equal("sib_0123456789abcdef01234567", Assert.Single(shopify.ImportedBatches));
            Assert.Equal("sib_fedcba9876543210fedcba98", Assert.Single(shopify.UnreleasedBatches));
            Assert.Equal("premium", shopify.Plan);
            Assert.Equal("replaced", shopify.EndedReason);
        }
        finally
        {
            await manager.CloseCompanyAsync();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void Settings_UseCamelCaseNames()
    {
        var json = JsonSerializer.Serialize(new ArgoBooks.Core.Models.CompanySettings());

        Assert.Contains("\"shopify\":{", json);
        Assert.Contains("\"shopDomain\"", json);
        Assert.Contains("\"connectionToken\"", json);
        Assert.Contains("\"importedPayouts\"", json);
        Assert.Contains("\"unreleasedBatches\"", json);
        Assert.Contains("\"endedReason\"", json);
    }

    [Fact]
    public async Task SaveSettingsOnly_WhileShopifyStaysConnected_KeepsTheSavedProgress()
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-shopify-{Guid.NewGuid():N}.argo");
        using var manager = NewManager();
        try
        {
            await manager.CreateCompanyAsync(path, "Maple Books");
            var shopify = manager.CompanyData!.Settings.Integrations.Shopify;
            FillShopify(shopify);
            await manager.SaveCompanyAsync();

            shopify.LastSyncTime = new DateTime(2026, 12, 21, 9, 0, 0, DateTimeKind.Utc);
            shopify.ImportedBatches = ["sib_unsaved"];
            shopify.UnreleasedBatches = [];
            shopify.ImportedPayouts = [];
            shopify.Plan = "premium-payroll";
            await manager.SaveSettingsOnlyAsync();
            await manager.CloseCompanyAsync();

            await manager.OpenCompanyAsync(path);
            var reopened = manager.CompanyData!.Settings.Integrations.Shopify;
            Assert.Equal(new DateTime(2026, 12, 20, 15, 30, 0, DateTimeKind.Utc), reopened.LastSyncTime!.Value.ToUniversalTime());
            Assert.Equal("sib_0123456789abcdef01234567", Assert.Single(reopened.ImportedBatches));
            Assert.Single(reopened.UnreleasedBatches);
            Assert.Single(reopened.ImportedPayouts);
            Assert.Equal("premium-payroll", reopened.Plan);
        }
        finally
        {
            await manager.CloseCompanyAsync();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private sealed class MockPlatformService : IPlatformService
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
