using System.Net;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;
using static ArgoBooks.Tests.Services.Integrations.SquareFeedFixtures;

namespace ArgoBooks.Tests.Services.Integrations;

public class SquareFeedSyncTests
{
    private static readonly TimeSpan Pst = TimeSpan.FromHours(-8);
    private static readonly DateTimeOffset Dec29Morning = new(2026, 12, 29, 10, 0, 0, Pst);
    private static readonly DateTimeOffset Dec30Morning = new(2026, 12, 30, 10, 0, 0, Pst);
    private static readonly DateTimeOffset Jan4Morning = new(2027, 1, 4, 8, 20, 0, Pst);

    private readonly CompanyData _data = Cafe();
    private readonly SalesTaxRulesService _rules = Rules();
    private readonly SquareFeedFakeHandler _handler = new();

    private SquareFeedSync Sync() => new(_handler.Client(), _rules);

    private Task<SquareSyncPreview> CheckAsync(DateTimeOffset now) => Sync().CheckAsync(_data, now);

    private SquareImportCreation Import(SquareSyncPreview preview, DateTimeOffset now) =>
        SquareFeedSync.Import(_data, preview, now.DateTime, _rules);

    [Fact]
    public async Task Check_ReadsEachIncludedLocationsLocalDays_UpToYesterday()
    {
        _handler.Orders.AddRange([.. Dec28Orders(), .. Dec29Orders()]);
        _handler.Payments.AddRange([.. Dec28Payments(), .. Dec29Payments()]);

        var preview = await CheckAsync(Dec29Morning);

        var day = Assert.Single(preview.Days);
        Assert.Equal((Dec28, 1418.50m, 36.40m, 69.11m, 112.35m, 41.43m), (day.Date, day.GrossSales, day.Discounts, day.Tax, day.Tips, day.CardFees));
        Assert.False(day.Detail!.Replaces);
        Assert.Equal("CAD", preview.Currency);

        var orders = _handler.Requests.Where(r => r.Op == "orders").ToList();
        // Three orders at two a page take two reads, the second with the cursor.
        Assert.Equal(2, orders.Count);
        Assert.Equal("2", orders[1].Params.GetProperty("cursor").GetString());
        Assert.Equal([Fort], orders[0].Params.GetProperty("location_ids").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal("2026-12-28T08:00:00Z", orders[0].Params.GetProperty("closed_from").GetString());
        Assert.Equal("2026-12-29T08:00:00Z", orders[0].Params.GetProperty("closed_to").GetString());
        Assert.DoesNotContain(_handler.Requests, r => r.Params.ToString().Contains(Market, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Check_AddsSquaresTaxes_MappedToTheCompanysCodeOfTheSameRate()
    {
        _handler.Orders.AddRange(Dec28Orders());

        var preview = await CheckAsync(Dec29Morning);

        Assert.Equal(1, preview.TaxesAdded);
        var tax = Assert.Single(_data.Settings.Integrations.Square.TaxCodes);
        Assert.Equal(("GST-5", "GST", 5m, "CA:gst"), (tax.SquareTaxId, tax.SquareName, tax.Percentage, tax.TaxCodeId));

        Assert.Equal(0, (await CheckAsync(Dec29Morning)).TaxesAdded);
    }

    [Fact]
    public async Task Check_MapsPstToTheProvincesCode()
    {
        var pstOrder = Order("ord-pst", "2026-12-28T20:00:00Z", 0, [new("Travel mug", 1, 2000, 0, 240)])
            .Replace("\"uid\":\"tax-gst\",\"catalog_object_id\":\"GST-5\",\"catalog_version\":1,\"name\":\"GST\",\"percentage\":\"5.0\"",
                "\"uid\":\"tax-gst\",\"catalog_object_id\":\"PST-7\",\"catalog_version\":1,\"name\":\"PST\",\"percentage\":\"7.0\"");
        _handler.Orders.Add(pstOrder);

        await CheckAsync(Dec29Morning);

        Assert.Equal("CA:pst-bc", Assert.Single(_data.Settings.Integrations.Square.TaxCodes).TaxCodeId);
    }

    [Fact]
    public async Task ImportedDay_IsLeftOutWhileUnchanged_AndOfferedAgainWhenALateOrderArrives()
    {
        MapGst(_data);
        _handler.Orders.AddRange([.. Dec28Orders(), .. Dec29Orders()]);
        _handler.Payments.AddRange([.. Dec28Payments(), .. Dec29Payments()]);
        _handler.Refunds.AddRange(Dec29Refunds());
        Import(await CheckAsync(Dec29Morning), Dec29Morning);
        var first = Assert.Single(_data.Revenues);

        Assert.False((await CheckAsync(Dec29Morning)).HasActivity);

        // An order taken offline on the 28th reaches Square a day later.
        _handler.Orders.Add(Order("ord-1228-late", "2026-12-28T23:00:00Z", 0, [new("Latte", 4, 525, 0, 105)]));
        var preview = await CheckAsync(Dec30Morning);

        Assert.Equal([Dec28, Dec29], preview.Days.Select(d => d.Date));
        Assert.True(preview.Days[0].Detail!.Replaces);
        Assert.False(preview.Days[1].Detail!.Replaces);
        Assert.Equal(1, preview.UpdatedDays);
        Assert.Equal(1439.50m, preview.Days[0].GrossSales);

        var creation = Import(preview, Dec30Morning);

        var dec28 = _data.Revenues.Single(r => r.Date == Dec28);
        Assert.Equal(first.Id, dec28.Id);
        Assert.Equal(1563.56m + 22.05m, dec28.Total);
        Assert.Equal(2, _data.Revenues.Count);
        Assert.False((await CheckAsync(Dec30Morning)).HasActivity);

        creation.Undo(_data);

        Assert.Same(first, Assert.Single(_data.Revenues));
        Assert.True((await CheckAsync(Dec30Morning)).Days[0].Detail!.Replaces);
    }

    [Fact]
    public async Task Check_StartsThreeDaysBeforeTheLastImportedDay()
    {
        _data.Settings.Integrations.Square.ImportedDays.Add(new SquareImportedDay { LocationId = Fort, Date = new DateTime(2027, 1, 2), Fingerprint = "x" });

        await CheckAsync(Jan4Morning);

        var orders = _handler.Requests.First(r => r.Op == "orders");
        Assert.Equal("2026-12-30T08:00:00Z", orders.Params.GetProperty("closed_from").GetString());
        Assert.Equal("2027-01-04T08:00:00Z", orders.Params.GetProperty("closed_to").GetString());
    }

    [Fact]
    public async Task Check_ListsTheDaysWithNoSales()
    {
        _handler.Orders.AddRange(Dec28Orders());

        var preview = await CheckAsync(new DateTimeOffset(2026, 12, 31, 9, 0, 0, Pst));

        Assert.Equal([Dec29, Dec30], preview.ClosedDays!);
    }

    [Fact]
    public async Task Payouts_AreMatchedToBankDeposits_OrWaitForTheStatement()
    {
        AddStatement(_data,
            Deposit(Dec29, 1522.13m),
            Deposit(new DateTime(2026, 12, 31), 88.00m, "COFFEE SUPPLIER REFUND"));
        _handler.Payouts.AddRange(
        [
            Payout("po-1229", "PAID", 152213, "2026-12-29", "2026-12-29T10:00:00Z"),
            Payout("po-1230", "PAID", 158973, "2026-12-30", "2026-12-30T10:00:00Z"),
            Payout("po-0104", "SENT", 487031, "2027-01-04", "2027-01-02T10:00:00Z"),
            Payout("po-fail", "FAILED", 10000, "2027-01-02", "2027-01-01T10:00:00Z"),
            Payout("po-wait", "IN_PROGRESS", 20000, "2027-01-05", "2027-01-03T10:00:00Z")
        ]);

        var preview = await CheckAsync(Jan4Morning);

        Assert.Equal(["po-1229", "po-1230", "po-0104"], preview.Payouts.Select(p => p.Id));
        var matched = preview.Payouts[0];
        Assert.Equal((SquarePayoutMatch.Matched, 1522.13m, "SQUARE CANADA DEPOSIT"), (matched.Match, matched.Amount, matched.BankLineDescription));
        Assert.Equal(Dec29, matched.BankLineDate);
        Assert.Equal(SquarePayoutMatch.NotFound, preview.Payouts[1].Match);
        Assert.Equal(SquarePayoutMatch.AwaitingStatement, preview.Payouts[2].Match);
        Assert.True(preview.HasActivity);

        Import(preview, Jan4Morning);

        Assert.Equal(3, _data.Settings.Integrations.Square.ImportedPayouts.Count);
        Assert.Empty((await CheckAsync(Jan4Morning)).Payouts);
    }

    [Fact]
    public async Task ImportedPayout_SetsItsBankDepositAside()
    {
        _handler.Payouts.Add(Payout("po-0104", "SENT", 487031, "2027-01-04", "2027-01-02T10:00:00Z"));
        Import(await CheckAsync(Jan4Morning), Jan4Morning);
        var deposit = Deposit(new DateTime(2027, 1, 5), 4870.31m);
        var other = Deposit(new DateTime(2027, 1, 5), 4870.31m, "SQUARE CANADA DEPOSIT 2");

        new BankMatchingService().MatchDeterministic([deposit, other], _data, new BankMatchingOptions());

        Assert.Equal(BankLineMatchStatus.Ignored, deposit.MatchStatus);
        Assert.Equal("Square payout (already imported)", deposit.IgnoreReason);
        Assert.Equal(BankMatchingService.SquarePayoutIgnoreReason, deposit.IgnoreReason);
        Assert.Equal("po-0104", deposit.SquarePayoutId);
        // One payout accounts for one deposit.
        Assert.NotEqual(BankLineMatchStatus.Ignored, other.MatchStatus);
        Assert.Null(other.SquarePayoutId);
    }

    [Fact]
    public async Task RevokedConnection_EndsItInTheCompanyFile()
    {
        _handler.Failure = (HttpStatusCode.Gone,
            """{"success":false,"errorCode":"CONNECTION_ENDED","reason":"revoked","message":"The business removed access in Square."}""");

        var ex = await Assert.ThrowsAsync<FeedApiException>(() => CheckAsync(Dec29Morning));
        var now = new DateTime(2027, 1, 8, 9, 0, 0);
        var reason = FeedConnectionEnd.TryEnd(_data.Settings.Integrations.Square, ex, now);

        var square = _data.Settings.Integrations.Square;
        Assert.Equal("revoked", reason);
        Assert.False(square.Connected);
        Assert.Null(square.ConnectionToken);
        Assert.Equal("revoked", square.EndedReason);
        Assert.Equal(now, square.EndedAt);
        Assert.Equal("ended", square.SyncHistory.Last().Outcome);
        Assert.Equal("Kettle & Crumb Café", square.MerchantName);
    }

    [Fact]
    public async Task UnreachableSquare_IsNotAnEnding()
    {
        _handler.Failure = (HttpStatusCode.BadGateway, """{"success":false,"errorCode":"PROVIDER_UNAVAILABLE","message":"Square did not answer."}""");

        var ex = await Assert.ThrowsAsync<FeedApiException>(() => CheckAsync(Dec29Morning));

        Assert.Null(FeedConnectionEnd.TryEnd(_data.Settings.Integrations.Square, ex, DateTime.Now));
        Assert.True(_data.Settings.Integrations.Square.Connected);
    }

    [Fact]
    public async Task ReadMerchant_KeepsEarlierChoices_IncludesNewLocations_AndSetsCategories()
    {
        var square = _data.Settings.Integrations.Square;
        square.MerchantName = null;
        square.Currency = null;
        _handler.Locations = """
            {"locations":[
              {"id":"LFORT8QZ3","name":"Fort Street","timezone":"America/Vancouver","status":"ACTIVE"},
              {"id":"LMKT5N2WD","name":"Market stall","timezone":"America/Vancouver","status":"ACTIVE"},
              {"id":"LAIR7TT01","name":"Airport kiosk","timezone":"America/Vancouver","status":"ACTIVE"},
              {"id":"LOLD0000X","name":"Old shop","timezone":"America/Vancouver","status":"INACTIVE"}]}
            """;

        await Sync().ReadMerchantAsync(_data);

        Assert.Equal(("Kettle & Crumb Café", "MLKC123", "CAD"), (square.MerchantName, square.MerchantId, square.Currency));
        Assert.Equal([("LFORT8QZ3", true), ("LMKT5N2WD", false), ("LAIR7TT01", true), ("LOLD0000X", false)],
            square.Locations.Select(l => (l.Id, l.Included)));
        Assert.Equal("America/Vancouver", square.Locations[2].Timezone);
        Assert.Equal(("Square sales", CategoryType.Revenue), Category(square.SalesCategoryId));
        Assert.Equal(("Tips", CategoryType.Revenue), Category(square.TipsCategoryId));
        Assert.Equal(("Card processing fees", CategoryType.Expense), Category(square.FeesCategoryId));
    }

    private (string, CategoryType) Category(string? id)
    {
        var category = _data.Categories.Single(c => c.Id == id);
        return (category.Name, category.Type);
    }
}
