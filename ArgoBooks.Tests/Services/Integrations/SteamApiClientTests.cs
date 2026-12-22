using System.Net;
using System.Text;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;
using Xunit;

namespace ArgoBooks.Tests.Services.Integrations;

public class SteamApiClientTests
{
    private const string ForbiddenMessage =
        "Steam turned that key down. Copy the key from your Financial API group again, and if the group lists IP addresses, add this computer's.";

    [Fact]
    public async Task ChangedDates_ReadsDatesAndWatermark()
    {
        var handler = SteamFixtures.Handler();
        var client = SteamFixtures.Client(handler);

        var changed = await client.GetChangedDatesAsync("TESTKEY", "0");

        Assert.Equal(["2026/12/01", "2026/12/03", "2025/06/01"], changed.Dates);
        Assert.Equal("1841518117865", changed.Highwatermark);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("GetChangedDatesForPartner", request.Method);
        Assert.Equal("0", request.Highwatermark);
    }

    [Fact]
    public async Task DaySales_FollowsMaxIdUntilItRepeats()
    {
        var handler = SteamFixtures.Handler();

        var day = await SteamFixtures.DayAsync("2026/12/01", handler);

        Assert.Equal(["0", "500", "900"], handler.Requests.Select(r => r.HighwatermarkId));
        Assert.All(handler.Requests, r => Assert.Equal("2026/12/01", r.Date));
        Assert.Equal("2026/12/01", day.RawDate);
        Assert.Equal(5, day.Rows.Count);
        Assert.Equal("Maple Quest Deluxe Edition", day.Packages[2001]);
        Assert.Equal("Maple Quest", day.Packages[2000]);
        Assert.Equal("Maple Quest", day.Apps[1000]);
        var item = Assert.Single(day.GameItems);
        Assert.Equal((1000L, 1L, "Golden Maple Leaf"), (item.AppId, item.GameItemId, item.Description));
        Assert.Equal("Slow Pine Games", day.PartnerName);
    }

    [Fact]
    public async Task Parse_AcceptsNumbersAsStringsOrNumbers()
    {
        var day = await SteamFixtures.DayAsync("2026/12/01");

        var r1 = day.Rows[0];
        Assert.Equal(150.0000m, r1.GrossSalesUsd);
        Assert.Equal(-15.0000m, r1.GrossReturnsUsd);
        Assert.Equal(13.5000m, r1.NetTaxUsd);
        Assert.Equal(121.5000m, r1.NetSalesUsd);
        Assert.Equal(2000, r1.PackageId);
        Assert.Equal(1000, r1.PrimaryAppId);
        Assert.Equal(-1, r1.GrossUnitsReturned);
        Assert.Equal("Package", r1.LineItemType);
        Assert.Equal("Steam", r1.PackageSaleType);
        Assert.Equal("CA", r1.CountryCode);

        var retail = day.Rows[4];
        Assert.Equal("Retail", retail.PackageSaleType);
        Assert.Equal(0m, retail.GrossSalesUsd);
        Assert.Equal(0m, retail.NetSalesUsd);
        Assert.Equal(0, retail.GrossUnitsSold);
        Assert.Equal(0, retail.RevenueShareTier);

        // The same row with the types swapped: amounts as numbers, ids and counts as strings.
        var swapped = """
            {"response":{"results":[{"date":"2026/12/05","line_item_type":"Package","packageid":"2000","primary_appid":"1000","package_sale_type":"Steam",
              "gross_units_sold":"10","gross_units_returned":"-1","gross_sales_usd":150.0000,"gross_returns_usd":-15.0000,"net_tax_usd":13.5,
              "net_units_sold":9,"net_sales_usd":121.5,"additional_revenue_share_tier":"1"}],"max_id":"7"}}
            """;
        var client = new SteamApiClient(new HttpClient(new FixedHandler(swapped)), (_, _) => Task.CompletedTask);
        var row = Assert.Single((await client.GetDaySalesAsync("TESTKEY", "2026/12/05")).Rows);
        Assert.Equal(150.0000m, row.GrossSalesUsd);
        Assert.Equal(-15m, row.GrossReturnsUsd);
        Assert.Equal(121.5m, row.NetSalesUsd);
        Assert.Equal(2000, row.PackageId);
        Assert.Equal(-1, row.GrossUnitsReturned);
        Assert.Equal(1, row.RevenueShareTier);
    }

    [Fact]
    public async Task SendsKeyInHeaderNotAddress()
    {
        var handler = SteamFixtures.Handler();
        var client = SteamFixtures.Client(handler);

        await client.ValidateKeyAsync("TESTKEY");

        Assert.Contains(handler.Requests, r => r.Method == "GetChangedDatesForPartner");
        Assert.Contains(handler.Requests, r => r.Method == "GetDetailedSales");
        Assert.All(handler.Requests, r =>
        {
            Assert.Equal("TESTKEY", r.Key);
            Assert.DoesNotContain("TESTKEY", r.Uri.ToString());
            Assert.DoesNotContain("include_view_grants", r.Uri.ToString());
            Assert.StartsWith("https://partner.steam-api.com/IPartnerFinancialsService/", r.Uri.ToString());
        });
    }

    [Fact]
    public async Task Busy_RetriesThenSucceeds()
    {
        var handler = SteamFixtures.Handler(HttpStatusCode.ServiceUnavailable, HttpStatusCode.ServiceUnavailable);
        var delays = new List<TimeSpan>();
        var client = SteamFixtures.Client(handler, delays);

        var changed = await client.GetChangedDatesAsync("TESTKEY", "0");

        Assert.Equal("1841518117865", changed.Highwatermark);
        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal([TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)], delays);
    }

    [Fact]
    public async Task Busy_GivesUpAfterTwoRetries()
    {
        var handler = SteamFixtures.Handler();
        handler.Fail = _ => HttpStatusCode.TooManyRequests;
        var delays = new List<TimeSpan>();
        var client = SteamFixtures.Client(handler, delays);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetChangedDatesAsync("TESTKEY", "0"));

        Assert.Equal(HttpStatusCode.TooManyRequests, ex.StatusCode);
        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal(2, delays.Count);
    }

    [Fact]
    public async Task Forbidden_ThrowsWithStatus()
    {
        var handler = SteamFixtures.Handler(HttpStatusCode.Forbidden);
        var delays = new List<TimeSpan>();
        var client = SteamFixtures.Client(handler, delays);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetChangedDatesAsync("TESTKEY", "0"));

        Assert.Equal(HttpStatusCode.Forbidden, ex.StatusCode);
        Assert.Single(handler.Requests);
        Assert.Empty(delays);
    }

    [Fact]
    public async Task Validate_ForbiddenGivesKeyMessage()
    {
        var handler = SteamFixtures.Handler(HttpStatusCode.Forbidden);
        var client = SteamFixtures.Client(handler);

        var result = await client.ValidateKeyAsync("TESTKEY");

        Assert.False(result.Ok);
        Assert.Null(result.AccountLabel);
        Assert.Equal(ForbiddenMessage, result.ErrorMessage);
    }

    [Fact]
    public async Task Validate_LabelIsPartnerName()
    {
        var handler = SteamFixtures.Handler();
        var client = SteamFixtures.Client(handler);

        var result = await client.ValidateKeyAsync("  TESTKEY  ");

        Assert.True(result.Ok);
        Assert.Equal("Slow Pine Games", result.AccountLabel);
        Assert.Null(result.ErrorMessage);
        var changed = Assert.Single(handler.Requests, r => r.Method == "GetChangedDatesForPartner");
        Assert.Equal("0", changed.Highwatermark);
        Assert.All(handler.Requests.Where(r => r.Method == "GetDetailedSales"), r => Assert.Equal("2026/12/03", r.Date));
        Assert.All(handler.Requests, r => Assert.Equal("TESTKEY", r.Key));
    }

    [Fact]
    public async Task Validate_NoSalesYetGivesGenericLabel()
    {
        var handler = SteamFixtures.Handler();
        handler.ChangedDatesFixture = "changed-dates-none";
        var client = SteamFixtures.Client(handler);

        var result = await client.ValidateKeyAsync("TESTKEY");

        Assert.True(result.Ok);
        Assert.Equal("Steamworks partner", result.AccountLabel);
        Assert.Equal(0, handler.RequestsFor("GetDetailedSales"));
    }

    [Fact]
    public async Task Validate_EmptyKeyAsksForOne()
    {
        var handler = SteamFixtures.Handler();
        var client = SteamFixtures.Client(handler);

        var result = await client.ValidateKeyAsync("   ");

        Assert.False(result.Ok);
        Assert.Equal("Enter your Steam key first.", result.ErrorMessage);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Validate_OfflineGivesConnectionMessage()
    {
        var handler = SteamFixtures.Handler();
        handler.Offline = true;
        var client = SteamFixtures.Client(handler);

        var result = await client.ValidateKeyAsync("TESTKEY");

        Assert.False(result.Ok);
        Assert.Equal("Could not reach Steam. Check your internet connection and try again.", result.ErrorMessage);
    }

    [Fact]
    public async Task Validate_OtherStatusGivesUnexpectedMessage()
    {
        var handler = SteamFixtures.Handler(HttpStatusCode.NotFound);
        var client = SteamFixtures.Client(handler);

        var result = await client.ValidateKeyAsync("TESTKEY");

        Assert.False(result.Ok);
        Assert.Equal("Steam returned an unexpected error (HTTP 404).", result.ErrorMessage);
    }

    [Fact]
    public void IsFromSync_TrueForSteamNote()
    {
        Assert.Equal("steam", ImportTracking.Steam);
        Assert.Equal("Imported from Steam", ImportTracking.SteamNote);
        Assert.True(ImportTracking.IsFromSync(new Revenue { Notes = ImportTracking.SteamNote }));
        Assert.False(ImportTracking.IsFromSync(new Revenue { Notes = "Steam" }));
    }

    /// <summary>Answers the first page with the given body and every later page with no rows and the same max_id.</summary>
    private sealed class FixedHandler(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var first = request.RequestUri!.Query.Contains("highwatermark_id=0");
            var answer = first ? body : """{"response":{"results":[],"max_id":"7"}}""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer, Encoding.UTF8, "application/json") });
        }
    }
}
