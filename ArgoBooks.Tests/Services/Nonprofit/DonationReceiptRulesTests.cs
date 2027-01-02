using System.Globalization;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Services.Nonprofit;
using ArgoBooks.Core.Services.Nonprofit.CountryRules;
using Xunit;

namespace ArgoBooks.Tests.Services.Nonprofit;

/// <summary>Which gifts get a receipt or acknowledgment, and for how much, with the design's sample figures as the expected values.</summary>
public class DonationReceiptRulesTests
{
    private static readonly DateTime Gala = new(2026, 10, 3);

    [Fact]
    public void CanadianGalaTicket_ReceiptsTheGiftLessTheDinner()
    {
        var books = new NonprofitTestBooks("Canada", "CAD");
        var donor = books.Donor("Margaret A. Thompson");
        books.Gift(Gala, donor, 150m, advantage: 60m);

        var row = Assert.Single(DonationReceipts.For(books.Data, 2026));

        Assert.Equal((DonationReceiptKind.Single, 150m, 60m, 90m, ReceiptState.Ready), (row.Kind, row.Amount, row.Advantage, row.Eligible, row.State));
    }

    [Fact]
    public void CanadianSilentAuctionWorthOverEightyPercent_GetsNoReceipt()
    {
        var books = new NonprofitTestBooks("Canada", "CAD");
        books.Gift(Gala, books.Donor("Daniel Fehr"), 180m, advantage: 170m);

        var row = Assert.Single(DonationReceipts.For(books.Data, 2026));

        Assert.Equal(ReceiptState.NotAllowed, row.State);
        Assert.Equal(0m, row.Eligible);
    }

    [Theory]
    [InlineData(500, 50, 500)]
    [InlineData(500, 51, 449)]
    [InlineData(1000, 75, 1000)]
    [InlineData(1000, 76, 924)]
    [InlineData(100, 80, 20)]
    public void CanadianAdvantage_UnderTheLesserOf75AndTenPercentIsLeftOff(decimal gift, decimal advantage, decimal eligible) =>
        Assert.Equal(eligible, CanadaNonprofitRules.Eligible(gift, advantage));

    [Fact]
    public void CanadianCashGifts_GoOnOneAnnualReceipt_AndPropertyOnItsOwn()
    {
        var books = new NonprofitTestBooks("Canada", "CAD");
        var donor = books.Donor("Gordon Whitehorse");
        books.Gift(new DateTime(2026, 2, 1), donor, 100m);
        books.Gift(new DateTime(2026, 6, 1), donor, 250m);
        books.Gift(new DateTime(2026, 3, 14), donor, 2_400m, nonCash: true);

        var rows = DonationReceipts.For(books.Data, 2026);

        var annual = Assert.Single(rows, r => r.Kind == DonationReceiptKind.Annual);
        Assert.Equal(350m, annual.Eligible);
        var property = Assert.Single(rows, r => r.Kind == DonationReceiptKind.NonCash);
        Assert.Equal(2_400m, property.Eligible);
    }

    [Fact]
    public void CanadianDonorWithoutAnAddress_WaitsForOne()
    {
        var books = new NonprofitTestBooks("Canada", "CAD");
        books.Gift(Gala, books.Donor("No Address", street: ""), 40m);

        Assert.Equal(ReceiptState.MissingDetail, Assert.Single(DonationReceipts.For(books.Data, 2026)).State);
    }

    [Fact]
    public void MinimumGift_LeavesOutDonorsWhoseYearComesToLess()
    {
        var books = new NonprofitTestBooks("Canada", "CAD");
        books.Setup.MinimumToReceipt = 20m;
        var small = books.Donor("Small Giver");
        books.Gift(new DateTime(2026, 4, 1), small, 10m);
        books.Gift(new DateTime(2026, 5, 1), small, 5m);
        var enough = books.Donor("Enough Giver");
        books.Gift(new DateTime(2026, 4, 1), enough, 20m);

        var rows = DonationReceipts.For(books.Data, 2026);

        Assert.Equal(ReceiptState.NotRequired, rows.Single(r => r.Donor == small).State);
        Assert.Equal(ReceiptState.Ready, rows.Single(r => r.Donor == enough).State);
    }

    [Fact]
    public void OnlyPaidGifts_AreReceipted_LessWhatWasRefunded()
    {
        var books = new NonprofitTestBooks("Canada", "CAD");
        var donor = books.Donor("Gordon Whitehorse");
        books.Gift(new DateTime(2026, 2, 1), donor, 100m);
        books.Gift(new DateTime(2026, 3, 1), donor, 40m).PaymentStatus = RevenuePaymentStatus.Unpaid;
        books.Gift(new DateTime(2026, 4, 1), donor, 60m).PaymentStatus = RevenuePaymentStatus.Partial;
        var returned = books.Gift(new DateTime(2026, 5, 1), donor, 200m);
        var halfBack = books.Gift(new DateTime(2026, 6, 1), donor, 80m);
        books.Data.Returns.Add(new Return { Id = "RET-1", OriginalTransactionId = returned.Id, RefundAmount = 200m, Status = ReturnStatus.Completed });
        books.Data.Returns.Add(new Return { Id = "RET-2", OriginalTransactionId = halfBack.Id, RefundAmount = 30m, Status = ReturnStatus.Completed });

        var row = Assert.Single(DonationReceipts.For(books.Data, 2026));

        Assert.Equal((DonationReceiptKind.Annual, 2, 150m, 150m), (row.Kind, row.Gifts.Count, row.Amount, row.Eligible));
    }

    [Fact]
    public void MinimumGift_CountsTheDonorsWholeYear()
    {
        var books = new NonprofitTestBooks("Canada", "CAD");
        books.Setup.MinimumToReceipt = 20m;
        var donor = books.Donor("Gordon Whitehorse");
        books.Gift(new DateTime(2026, 2, 1), donor, 10m);
        books.Gift(new DateTime(2026, 3, 14), donor, 15m, nonCash: true);

        var rows = DonationReceipts.For(books.Data, 2026);

        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Equal(ReceiptState.Ready, r.State));
    }

    [Fact]
    public void UsGiftOfProperty_IsDescribedWithoutAValue()
    {
        var books = new NonprofitTestBooks("United States");
        var donor = books.Donor("Jennifer L. Vasquez");
        books.Gift(new DateTime(2026, 5, 15), donor, 300m);
        var refrigerator = books.Gift(new DateTime(2026, 8, 1), donor, 900m, nonCash: true);

        var row = Assert.Single(DonationReceipts.For(books.Data, 2026));
        var letter = AcknowledgedGift.From(refrigerator, new NonprofitLedger(books.Data));

        Assert.Equal((300m, 300m, ReceiptState.Ready), (row.Amount, row.Eligible, row.State));
        Assert.Equal((0m, "Two-door refrigerator", true), (letter.Amount, letter.Property, letter.IsProperty));
    }

    [Fact]
    public void UsBanquetTable_DisclosesTheDinnersAndDeductsTheRest()
    {
        var books = new NonprofitTestBooks("United States");
        books.Gift(new DateTime(2026, 3, 1), books.Donor("Hawkeye Realty"), 1_200m, advantage: 280m);

        var row = Assert.Single(DonationReceipts.For(books.Data, 2026));

        Assert.Equal((1_200m, 280m, 920m, true, ReceiptState.Ready), (row.Amount, row.Advantage, row.Eligible, row.HasQuidProQuo, row.State));
    }

    [Fact]
    public void UsAnnualLetter_ListsEveryGiftWhenOneReaches250()
    {
        var books = new NonprofitTestBooks("United States");
        var donor = books.Donor("Jennifer L. Vasquez");
        books.Gift(new DateTime(2026, 1, 15), donor, 100m);
        books.Gift(new DateTime(2026, 5, 15), donor, 300m);
        books.Gift(new DateTime(2026, 12, 15), donor, 750m);

        var row = Assert.Single(DonationReceipts.For(books.Data, 2026));

        Assert.Equal((DonationReceiptKind.Annual, 1_150m, 1_150m, ReceiptState.Ready), (row.Kind, row.Amount, row.Eligible, row.State));
    }

    [Fact]
    public void UsGiftsUnder250_AreNotAddedTogether()
    {
        var books = new NonprofitTestBooks("United States");
        var donor = books.Donor("Monthly Giver");
        for (var month = 1; month <= 12; month++)
            books.Gift(new DateTime(2026, month, 1), donor, 50m);

        Assert.Equal(ReceiptState.NotRequired, Assert.Single(DonationReceipts.For(books.Data, 2026)).State);
    }

    [Theory]
    [InlineData("50", "1", true)]
    [InlineData("50", "1.01", false)]
    [InlineData("10000", "139", true)]
    [InlineData("10000", "140", false)]
    [InlineData("69.50", "13.90", true)]
    [InlineData("69.49", "13.90", false)]
    public void UsInsubstantialBenefits_FollowThe2026Limits(string payment, string benefit, bool insubstantial) =>
        Assert.Equal(insubstantial, UnitedStatesNonprofitRules.Insubstantial(decimal.Parse(payment, CultureInfo.InvariantCulture),
            decimal.Parse(benefit, CultureInfo.InvariantCulture)));

    [Fact]
    public void UsNonprofit_HasNoMinimumGift_SoEveryLetterTheIrsAsksForIsListed()
    {
        var books = new NonprofitTestBooks("United States");
        books.Setup.MinimumToReceipt = 500m;
        books.Gift(new DateTime(2026, 3, 1), books.Donor("Big Single Gift"), 300m);

        Assert.False(NonprofitCountries.For(books.Data).Sections.MinimumGift);
        Assert.Equal(ReceiptState.Ready, Assert.Single(DonationReceipts.For(books.Data, 2026)).State);
    }

    [Fact]
    public void CountryRules_PickTheSectionsEachCountryNeeds()
    {
        Assert.True(NonprofitCountries.For("United Kingdom").Sections.GiftAid);
        Assert.False(NonprofitCountries.For("Canada").Sections.GiftAid);
        Assert.True(NonprofitCountries.For("United States").AnalysesExpensesByFunction);
        Assert.False(NonprofitCountries.For("Canada").AnalysesExpensesByFunction);
        Assert.Same(NonprofitCountries.General, NonprofitCountries.For("Japan"));
        Assert.True(NonprofitCountries.General.Sections.MinimumGift);
        Assert.True(NonprofitCountries.For("Australia").Sections is { MinimumGift: false, MinimumByTaxYear: true });
    }
}
