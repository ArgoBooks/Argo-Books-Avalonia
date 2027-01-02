using ArgoBooks.Core.Services.Integrations;
using Xunit;

namespace ArgoBooks.Tests.Services.Integrations;

public class SteamDayBuilderTests
{
    private static async Task<SteamDay> BuildAsync(string rawDate, string? updatedFixture = null)
    {
        var handler = SteamFixtures.Handler();
        if (updatedFixture != null)
            handler.SetDay(rawDate, updatedFixture);
        return SteamDayBuilder.Build(await SteamFixtures.DayAsync(rawDate, handler));
    }

    [Fact]
    public async Task StoreSales_OneGroupPerGame()
    {
        var day = await BuildAsync("2026/12/01");

        var game = day.Games.Single(g => g.Kind == SteamRevenueKind.GameSales);
        Assert.Equal("1000", game.GroupId);
        Assert.Equal("Maple Quest", game.GameName);
        Assert.Equal(["Maple Quest", "Maple Quest Deluxe Edition"], game.Lines.Select(l => l.Name));
        Assert.Equal([235.00m, 50.00m], game.Lines.Select(l => l.Sales));
        Assert.Equal([15, 2], game.Lines.Select(l => l.UnitsSold));
        Assert.Equal(285.00m, game.Sales);
        Assert.Equal(13.50m, game.Refunds);
        Assert.Equal(23.00m, game.SteamTax);
        Assert.Equal(81.45m, game.Fee);
        Assert.Equal(17, game.UnitsSold);
        Assert.Equal(1, game.UnitsRefunded);
    }

    [Fact]
    public async Task InGamePurchases_ApartFromStoreSales()
    {
        var day = await BuildAsync("2026/12/01");

        var game = day.Games.Single(g => g.Kind == SteamRevenueKind.InGamePurchases);
        Assert.Equal("1000", game.GroupId);
        Assert.Equal("Maple Quest", game.GameName);
        var line = Assert.Single(game.Lines);
        Assert.Equal("Golden Maple Leaf", line.Name);
        Assert.Equal(4, line.UnitsSold);
        Assert.Equal(7.20m, line.Sales);
        Assert.Equal(7.20m, game.Sales);
        Assert.Equal(0m, game.Refunds);
        Assert.Equal(0.80m, game.SteamTax);
        Assert.Equal(2.16m, game.Fee);
    }

    [Fact]
    public async Task RetailActivations_Skipped()
    {
        var sales = await SteamFixtures.DayAsync("2026/12/01");
        Assert.Contains(sales.Rows, r => r.PackageSaleType == "Retail");

        var game = SteamDayBuilder.Build(sales).Games.Single(g => g.Kind == SteamRevenueKind.GameSales);

        Assert.Equal(17, game.UnitsSold);
    }

    [Fact]
    public async Task RefundTaxComesOutPerRow()
    {
        var sales = await SteamFixtures.DayAsync("2026/12/01");
        var r1 = sales with { Rows = sales.Rows.Where(r => r.NetSalesUsd == 121.5m).ToList() };

        var game = Assert.Single(SteamDayBuilder.Build(r1).Games);

        Assert.Equal(13.50m, game.Refunds);
        Assert.Equal(135.00m, game.Sales);
    }

    [Fact]
    public async Task RefundOnlyDay()
    {
        var game = Assert.Single((await BuildAsync("2026/12/03")).Games);

        Assert.Equal(0.00m, game.Sales);
        Assert.Equal(27.27m, game.Refunds);
        Assert.Equal(-8.18m, game.Fee);
        Assert.Empty(game.Lines);
    }

    [Theory]
    [InlineData("2026/12/01", null)]
    [InlineData("2026/12/01", "sales-2026-12-01-updated")]
    [InlineData("2026/12/02", null)]
    [InlineData("2026/12/03", null)]
    public async Task NetIsExactToTheCent(string rawDate, string? updatedFixture)
    {
        var handler = SteamFixtures.Handler();
        if (updatedFixture != null)
            handler.SetDay(rawDate, updatedFixture);
        var sales = await SteamFixtures.DayAsync(rawDate, handler);

        foreach (var game in SteamDayBuilder.Build(sales).Games)
        {
            var rows = sales.Rows.Where(r => game.Kind == SteamRevenueKind.InGamePurchases
                ? r.LineItemType == "MicroTxn" && r.AppId.ToString() == game.GroupId
                : r.LineItemType == "Package" && r.PackageSaleType == "Steam"
                  && (r.PrimaryAppId > 0 ? r.PrimaryAppId.ToString() : "p" + r.PackageId) == game.GroupId);
            Assert.Equal(Math.Round(rows.Sum(r => r.NetSalesUsd), 2, MidpointRounding.AwayFromZero), game.Sales - game.Refunds);
            Assert.Equal(game.Sales, game.Lines.Sum(l => l.Sales));
        }
    }

    [Fact]
    public async Task UpdatedDay_RefundsAndShareFollowTheNewRows()
    {
        var game = (await BuildAsync("2026/12/01", "sales-2026-12-01-updated")).Games
            .Single(g => g.Kind == SteamRevenueKind.GameSales);

        Assert.Equal(285.00m, game.Sales);
        Assert.Equal(33.50m, game.Refunds);
        Assert.Equal(75.45m, game.Fee);
    }

    [Fact]
    public async Task ShareFollowsTier()
    {
        var day = await BuildAsync("2026/12/02");

        var pine = day.Games.Single(g => g.GroupId == "1001");
        Assert.Equal("Pine Rally", pine.GameName);
        Assert.Equal(2000.00m, pine.Sales);
        Assert.Equal(450.00m, pine.Fee);
        Assert.Equal(0.30m, SteamDayBuilder.ShareRate(0));
        Assert.Equal(0.25m, SteamDayBuilder.ShareRate(1));
        Assert.Equal(0.20m, SteamDayBuilder.ShareRate(2));
        Assert.Equal(0.30m, SteamDayBuilder.ShareRate(7));
    }

    [Fact]
    public async Task NoPrimaryApp_GroupsByPackageWithFallbackName()
    {
        var day = await BuildAsync("2026/12/02");

        var game = day.Games.Single(g => g.GroupId == "p2200");
        Assert.Equal("Steam package 2200", game.GameName);
        Assert.Equal("STEAM-20261202-p2200", game.Reference);
        Assert.Equal(20.00m, game.Sales);
        Assert.Equal(6.00m, game.Fee);
    }

    [Theory]
    [InlineData("2026/12/01")]
    [InlineData("2026-12-01")]
    [InlineData("20261201")]
    public void ParsesAllThreeDateFormats(string raw)
    {
        Assert.Equal(new DateTime(2026, 12, 1), SteamDayBuilder.ParseDate(raw));
    }

    [Fact]
    public void ParseDate_RejectsOtherFormats()
    {
        Assert.Throws<FormatException>(() => SteamDayBuilder.ParseDate("12/01/2026"));
    }

    [Fact]
    public async Task Reference_Format()
    {
        var day = await BuildAsync("2026/12/01");

        Assert.Equal(["STEAM-20261201-1000", "STEAM-20261201-1000-IAP"], day.Games.Select(g => g.Reference));
        Assert.Equal("STEAM-20261201-", SteamDayBuilder.DayPrefix(new DateTime(2026, 12, 1)));
    }

    [Fact]
    public void ZeroGroup_IsDropped()
    {
        var sales = new SteamDaySales("2026/12/01",
            [new SteamSalesRow("2026-12-01", "Package", "Steam", 1, 0, 5, 0, "US", 0, 0, 0m, 0m, 0m, 0, 0m, 0)],
            new Dictionary<long, string>(), new Dictionary<long, string>(), [], null);

        Assert.Empty(SteamDayBuilder.Build(sales).Games);
    }
}
