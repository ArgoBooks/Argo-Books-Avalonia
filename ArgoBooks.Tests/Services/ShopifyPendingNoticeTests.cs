using System.Net;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Services;
using ArgoBooks.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>The notice that the store has orders waiting, checked when a company opens and on every visit to the Revenue page.</summary>
[Collection("ModalViewModels")]
public class ShopifyPendingNoticeTests
{
    private sealed class CountsHandler : HttpMessageHandler
    {
        public int Orders { get; set; }

        public string? LicenseKey { get; set; }

        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            var key = LicenseKey == null ? "null" : $"\"{LicenseKey}\"";
            var body = $$$"""{"counts":{"orders":{{{Orders}}},"refunds":2,"payouts":1,"held_for_plan":0},"plan":"premium","license_key":{{{key}}},"last_import_at":null}""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private static CompanyData Company(string token)
    {
        var data = new CompanyData();
        var shopify = data.Settings.Integrations.Shopify;
        shopify.Connected = true;
        shopify.ConnectionToken = token;
        return data;
    }

    private static ShopifyLicenseAdoption Adoption(List<(string Key, string? Plan)> saved) => new(
        () => null,
        () => PlanTier.Free,
        () => Task.FromResult(LicenseValidationStatus.InvalidKey),
        (key, plan) =>
        {
            saved.Add((key, plan));
            return Task.CompletedTask;
        },
        (_, _) => { });

    [Fact]
    public async Task NotifiesOncePerCount()
    {
        ShopifyPendingNotice.Forget();
        var handler = new CountsHandler { Orders = 18 };
        var http = new HttpClient(handler);
        var told = 0;
        void Tell() => told++;

        Assert.Equal(21, await ShopifyPendingNotice.CheckAsync(Company("sc_one"), http, Tell));
        Assert.Equal(1, told);

        await ShopifyPendingNotice.CheckAsync(Company("sc_one"), http, Tell);
        Assert.Equal(1, told);

        handler.Orders = 20;
        Assert.Equal(23, await ShopifyPendingNotice.CheckAsync(Company("sc_one"), http, Tell));
        Assert.Equal(2, told);

        ShopifyPendingNotice.Forget();
        await ShopifyPendingNotice.CheckAsync(Company("sc_one"), http, Tell);
        Assert.Equal(3, told);
    }

    [Fact]
    public async Task NotConnected_ReturnsNull()
    {
        var handler = new CountsHandler { Orders = 3 };
        var told = 0;

        Assert.Null(await ShopifyPendingNotice.CheckAsync(new CompanyData(), new HttpClient(handler), () => told++));
        Assert.Equal(0, told);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task CarriedKey_Adopted()
    {
        ShopifyPendingNotice.Forget();
        var saved = new List<(string Key, string? Plan)>();
        var http = new HttpClient(new CountsHandler { Orders = 1, LicenseKey = "SHOP-KEY-1" });

        await ShopifyPendingNotice.CheckAsync(Company("sc_key"), http, () => { }, Adoption(saved));

        Assert.Equal([("SHOP-KEY-1", (string?)"premium")], saved);
    }
}
