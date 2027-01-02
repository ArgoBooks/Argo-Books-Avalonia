using System.Net;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Services;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

[Collection("ModalViewModels")]
public class SettingsShopifyTests
{
    private const string Token = "sc_0123456789abcdef0123456789abcdef0123456789abcdef";

    /// <summary>argorobots.com's Shopify endpoints: one answer per endpoint, and every path asked for.</summary>
    private sealed class FakeServer : HttpMessageHandler
    {
        public readonly Dictionary<string, (HttpStatusCode Status, string Body)> Answers = [];
        public readonly List<string> Requests = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            Requests.Add(path);
            var (status, body) = Answers.FirstOrDefault(a => path.EndsWith(a.Key)).Value;
            return Task.FromResult(new HttpResponseMessage(status == 0 ? HttpStatusCode.OK : status)
            {
                Content = new StringContent(body ?? """{"success":true}""", Encoding.UTF8, "application/json")
            });
        }
    }

    private readonly FakeServer _server = new();
    private readonly CompanyData _data = new();

    public SettingsShopifyTests()
    {
        _data.Settings.Company.Name = "Maple Books";
    }

    private ShopifyApiClient Client() => new(new HttpClient(_server));

    private void Connected()
    {
        var shopify = _data.Settings.Integrations.Shopify;
        shopify.Connected = true;
        shopify.ConnectionToken = Token;
        shopify.ShopDomain = "maple.myshopify.com";
        shopify.ShopName = "Maple Goods";
        shopify.LastSyncTime = new DateTime(2026, 12, 20, 15, 30, 0);
        shopify.ImportedBatches.Add("sib_0123456789abcdef01234567");
    }

    [Fact]
    public async Task Connect_StoresConnection()
    {
        _data.Settings.Integrations.ArgoApi.CompanyUid = "cmp_api";
        _server.Answers["/pair-claim.php"] = (HttpStatusCode.OK, $$"""
            {"success":true,"connection_token":"{{Token}}",
             "shop":{"domain":"maple.myshopify.com","name":"Maple Goods","currency":"CAD","timezone":"America/Toronto"},
             "import_from":"2026-01-01","plan":"free","license_key":null}
            """);
        var vm = new SettingsModalViewModel { ShopifyCodeInput = "k7q-4px" };

        Assert.True(await vm.TryConnectShopifyAsync(Client(), _data));

        var shopify = _data.Settings.Integrations.Shopify;
        Assert.True(shopify.Connected);
        Assert.Equal(Token, shopify.ConnectionToken);
        Assert.Equal("Maple Goods", shopify.ShopName);
        Assert.Equal("maple.myshopify.com", shopify.ShopDomain);
        Assert.Equal("CAD", shopify.ShopCurrency);
        Assert.Equal("America/Toronto", shopify.ShopTimezone);
        Assert.Equal(new DateTime(2026, 1, 1), shopify.ImportFrom);
        Assert.Equal("free", shopify.Plan);
        Assert.Equal("cmp_api", shopify.CompanyUid);
        Assert.Null(shopify.EndedReason);
        Assert.True(vm.ShopifyConnected);
        Assert.Equal("Maple Goods", vm.ShopifyShopName);
        Assert.Equal(string.Empty, vm.ShopifyCodeInput);
        Assert.Null(vm.ShopifyError);
        Assert.False(vm.IsConnectingShopify);
    }

    [Fact]
    public async Task Connect_HandsKeyAndPlanToAdoption()
    {
        _server.Answers["/pair-claim.php"] = (HttpStatusCode.OK, $$"""
            {"success":true,"connection_token":"{{Token}}","shop":{"domain":"maple.myshopify.com","name":"Maple Goods"},
             "plan":"premium-payroll","license_key":"SHOP-KEY-1234"}
            """);
        string? savedKey = null, savedPlan = null;
        PlanTier? applied = null;
        var adoption = new ShopifyLicenseAdoption(
            () => null,
            () => PlanTier.Free,
            () => Task.FromResult(LicenseValidationStatus.InvalidKey),
            (key, plan) =>
            {
                savedKey = key;
                savedPlan = plan;
                return Task.CompletedTask;
            },
            (tier, _) => applied = tier);
        var vm = new SettingsModalViewModel { ShopifyCodeInput = "k7q-4px" };

        Assert.True(await vm.TryConnectShopifyAsync(Client(), _data, adoption));

        Assert.Equal("SHOP-KEY-1234", savedKey);
        Assert.Equal("premium_payroll", savedPlan);
        Assert.Equal(PlanTier.PremiumPayroll, applied);
    }

    [Fact]
    public async Task Connect_WithoutCompanyUid_SharesANewOneWithTheApi()
    {
        _server.Answers["/pair-claim.php"] = (HttpStatusCode.OK, $$"""
            {"success":true,"connection_token":"{{Token}}","shop":{"domain":"maple.myshopify.com","name":"Maple Goods"},"plan":"free"}
            """);
        var vm = new SettingsModalViewModel { ShopifyCodeInput = "K7Q4PX" };

        await vm.TryConnectShopifyAsync(Client(), _data);

        var uid = _data.Settings.Integrations.Shopify.CompanyUid;
        Assert.False(string.IsNullOrEmpty(uid));
        Assert.Equal(uid, _data.Settings.Integrations.ArgoApi.CompanyUid);
    }

    [Fact]
    public async Task Connect_BadCodeShowsServerMessage()
    {
        _server.Answers["/pair-claim.php"] = (HttpStatusCode.BadRequest,
            """{"success":false,"message":"That code didn't work. Check it in Shopify or get a new one.","errorCode":"INVALID_CODE"}""");
        var vm = new SettingsModalViewModel { ShopifyCodeInput = "AAA-AAA" };

        Assert.False(await vm.TryConnectShopifyAsync(Client(), _data));

        Assert.Equal("That code didn't work. Check it in Shopify or get a new one.", vm.ShopifyError);
        Assert.False(vm.ShopifyConnected);
        Assert.False(_data.Settings.Integrations.Shopify.Connected);
        Assert.Null(_data.Settings.Integrations.Shopify.ConnectionToken);
        Assert.Equal("AAA-AAA", vm.ShopifyCodeInput);
    }

    [Fact]
    public async Task Disconnect_KeepsImportedRecords()
    {
        Connected();
        _data.Revenues.Add(new Revenue { Id = "REV-1", ReferenceNumber = "#1001" });
        _data.Settings.Integrations.Shopify.ImportedPayouts.Add(new ShopifyPayoutRecord
        {
            PayoutId = "gid://shopify/ShopifyPaymentsPayout/7",
            AmountCents = 11650,
            Currency = "CAD",
            Date = new DateTime(2026, 12, 4)
        });
        var vm = new SettingsModalViewModel { ShopifyConnected = true };

        await vm.DisconnectShopifyAsync(new ShopifySyncService(Client()), _data);

        var shopify = _data.Settings.Integrations.Shopify;
        Assert.Contains(_server.Requests, r => r.EndsWith("/disconnect.php"));
        Assert.False(shopify.Connected);
        Assert.Null(shopify.ConnectionToken);
        Assert.Null(shopify.LastSyncTime);
        Assert.Empty(shopify.ImportedBatches);
        Assert.Single(shopify.ImportedPayouts);
        Assert.Single(_data.Revenues);
        Assert.False(vm.ShopifyConnected);
        Assert.Null(vm.ShopifyLastSyncText);
    }

    [Theory]
    [InlineData(HttpStatusCode.Gone, "SHOP_UNINSTALLED", "uninstalled", "Your store uninstalled Argo Books. Install it again to reconnect.")]
    [InlineData(HttpStatusCode.Conflict, "CONNECTION_REPLACED", "replaced", "This store is now connected to another company.")]
    [InlineData(HttpStatusCode.Conflict, "DISCONNECTED", "disconnected", "Disconnected from Shopify.")]
    [InlineData(HttpStatusCode.Unauthorized, "INVALID_CONNECTION", "ended", "Your Shopify connection has ended. Type a new code from the app in Shopify to reconnect.")]
    public async Task EndedConnection_ShowsEndedText(HttpStatusCode status, string code, string reason, string text)
    {
        Connected();
        _server.Answers["/pending.php"] = (status, $$"""{"success":false,"message":"Ended.","errorCode":"{{code}}"}""");
        var vm = new SettingsModalViewModel { ShopifyConnected = true };

        await vm.RefreshShopifyAsync(Client(), _data);

        var shopify = _data.Settings.Integrations.Shopify;
        Assert.False(shopify.Connected);
        Assert.Null(shopify.ConnectionToken);
        Assert.Equal(reason, shopify.EndedReason);
        Assert.False(vm.ShopifyConnected);
        Assert.Equal(text, vm.ShopifyEndedText);
    }

    [Fact]
    public async Task Uninstalled_ShowsEndedText()
    {
        Connected();
        _server.Answers["/pending.php"] = (HttpStatusCode.Gone,
            """{"success":false,"message":"The store uninstalled the app.","errorCode":"SHOP_UNINSTALLED"}""");
        var vm = new SettingsModalViewModel { ShopifyConnected = true };

        await vm.RefreshShopifyAsync(Client(), _data);

        Assert.False(_data.Settings.Integrations.Shopify.Connected);
        Assert.Equal("uninstalled", _data.Settings.Integrations.Shopify.EndedReason);
        Assert.Equal("Your store uninstalled Argo Books. Install it again to reconnect.", vm.ShopifyEndedText);
    }

    [Fact]
    public async Task Refresh_Offline_KeepsTheConnection()
    {
        Connected();
        _server.Answers["/pending.php"] = (HttpStatusCode.BadGateway, "");
        var vm = new SettingsModalViewModel { ShopifyConnected = true };

        await vm.RefreshShopifyAsync(Client(), _data);

        Assert.True(_data.Settings.Integrations.Shopify.Connected);
        Assert.Equal(Token, _data.Settings.Integrations.Shopify.ConnectionToken);
        Assert.True(vm.ShopifyConnected);
        Assert.Null(vm.ShopifyEndedText);
    }
}
