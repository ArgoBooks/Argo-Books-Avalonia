using System.Reflection;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Nonprofit;
using ArgoBooks.Tests.Mobile.V2;
using Xunit;

namespace ArgoBooks.Tests.Services.Nonprofit;

/// <summary>A gift in another currency is receipted, claimed and counted in the charity's own currency at the rate for its day.</summary>
[Collection("ExchangeRateSingleton")]
public sealed class NonprofitCurrencyTests : IDisposable
{
    private static readonly PropertyInfo Instance =
        typeof(ExchangeRateService).GetProperty(nameof(ExchangeRateService.Instance), BindingFlags.Public | BindingFlags.Static)!;

    private static readonly DateTime GiftDay = new(2026, 6, 1);

    private readonly object? _prior = Instance.GetValue(null);

    public NonprofitCurrencyTests() => SnapshotV2TestSupport.UseRates("CAD", [(GiftDay, 1.25m)]);

    public void Dispose() => Instance.SetValue(null, _prior);

    private static Revenue InUsDollars(Revenue gift, decimal dollars)
    {
        gift.OriginalCurrency = "USD";
        gift.Total = gift.Subtotal = gift.Amount = gift.UnitPrice = dollars;
        gift.TotalUSD = dollars;
        return gift;
    }

    [Fact]
    public void GiftInUsDollars_IsReceiptedInCanadianDollars()
    {
        var books = new NonprofitTestBooks("Canada", "CAD");
        var donations = books.Category(CategoryType.Revenue, "Donations");
        var donor = books.Donor("Margaret A. Thompson");
        var gala = InUsDollars(books.Gift(GiftDay, donor, 500m, donations, advantage: 200m), 500m);
        var ledger = new NonprofitLedger(books.Data);

        var row = Assert.Single(DonationReceipts.For(books.Data, 2026));

        Assert.Equal((625m, 250m, 375m), (row.Amount, row.Advantage, row.Eligible));
        Assert.Equal(625m, ledger.Activity(books.General, new DateTime(2026, 1, 1), new DateTime(2026, 12, 31)).Income);
        Assert.Equal(625m, ledger.GiftAmount(gala));
    }

    [Fact]
    public void GiftOnADayWithNoRate_WaitsForOne()
    {
        var books = new NonprofitTestBooks("Canada", "CAD");
        var donor = books.Donor("Robert Chen");
        books.Gift(new DateTime(2026, 3, 1), donor, 100m);
        InUsDollars(books.Gift(new DateTime(2026, 7, 1), donor, 80m), 80m);

        var row = Assert.Single(DonationReceipts.For(books.Data, 2026));

        Assert.Equal(ReceiptState.MissingDetail, row.State);
        Assert.Equal("Waiting for a rate", row.Problem?.Status);
    }

    [Fact]
    public void GiftAidClaim_ListsADollarGiftInPounds()
    {
        SnapshotV2TestSupport.UseRates("GBP", [(GiftDay, 0.8m)]);
        var books = new NonprofitTestBooks("United Kingdom", "GBP");
        var jane = books.Donor("Mrs Jane Smith-Jones", street: "152A High Street", city: "London", zip: "SW1A 1AA", country: "United Kingdom");
        books.Books.GiftAidDeclarations.Add(new() { DonorId = jane.Id, MadeOn = new DateTime(2026, 5, 1), CoversAll = true });
        InUsDollars(books.Gift(GiftDay, jane, 100m), 100m);

        var donation = Assert.Single(GiftAid.Unclaimed(books.Data, new DateTime(2026, 12, 31), new DateTime(2027, 1, 15)));

        Assert.Equal((80m, 20m), (donation.Amount, GiftAid.TaxOn(donation.Amount)));
    }
}
