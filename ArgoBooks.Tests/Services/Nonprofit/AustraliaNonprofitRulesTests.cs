using System.Text;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Nonprofit;
using ArgoBooks.Core.Services.Nonprofit.CountryRules;
using QuestPDF.Helpers;
using Xunit;

namespace ArgoBooks.Tests.Services.Nonprofit;

/// <summary>Australian receipts follow ITAA 1997 s 30-228 and the fund-raising event tests, and the AIS figures follow the ACNC's 2026 guide, with the research's Saltbush Community Pantry as expected values.</summary>
public class AustraliaNonprofitRulesTests
{
    private static NonprofitTestBooks Saltbush()
    {
        var books = new NonprofitTestBooks("Australia", "AUD");
        books.Setup.RegistrationNumber = "53 736 184 925";
        books.Setup.SetField(AustraliaNonprofitRules.DgrFromKey, "1/03/2019");
        books.Setup.SignatoryName = "Helen Marchetti";
        books.Setup.SignatoryTitle = "Treasurer";
        books.Setup.ReceiptPrefix = "2026-";
        books.Setup.NextReceiptNumber = 355;
        return books;
    }

    private static bool IsPdf(byte[] bytes) => bytes.Length > 4 && Encoding.ASCII.GetString(bytes, 0, 4) == "%PDF";

    [Fact]
    public void Registry_PicksTheAustralianRules()
    {
        Assert.IsType<AustraliaNonprofitRules>(NonprofitCountries.For("Australia"));
        Assert.IsType<AustraliaNonprofitRules>(NonprofitCountries.For("AU"));
    }

    [Theory]
    [InlineData("53 736 184 925", true)]
    [InlineData("53736184925", true)]
    [InlineData("53 736 184 926", false)]
    [InlineData("5373618492", false)]
    [InlineData("", false)]
    public void Abn_PassesTheRegistrarsCheck(string abn, bool valid) => Assert.Equal(valid, AustraliaNonprofitRules.IsAbn(abn));

    [Fact]
    public void Abn_PrintsInTheAtosGroups() => Assert.Equal("53 736 184 925", AustraliaNonprofitRules.FormatAbn("53736184925"));

    [Fact]
    public void Setup_NeedsTheAbnAndTheDgrDate()
    {
        var rules = NonprofitCountries.For("Australia");
        Assert.Equal(2, rules.MissingForIssue(new NonprofitSetup(), DefaultTranslationProvider.Instance).Count);

        var setup = Saltbush().Setup;
        Assert.Empty(rules.MissingForIssue(setup, DefaultTranslationProvider.Instance));
        setup.RegistrationNumber = "53 736 184 926";
        Assert.Single(rules.MissingForIssue(setup, DefaultTranslationProvider.Instance));
    }

    [Theory]
    [InlineData(500, 90, 410)]
    [InlineData(420, 80, 340)]
    [InlineData(160, 45, null)]
    [InlineData(120, 10, null)]
    [InlineData(150, 0, null)]
    [InlineData(1000, 150, 850)]
    [InlineData(1000, 151, null)]
    public void FundRaisingContribution_IsDeductibleOnlyOver150_WithLittleBack(int paid, int value, int? deductible)
    {
        var figures = AustralianGiftFigures.For(new DateTime(2026, 5, 2));
        Assert.Equal(deductible, AustraliaNonprofitRules.Deductible(paid, value, figures) is { } d ? (int)d : null);
    }

    [Fact]
    public void BenefitLimit_IsTheLesserOf20PercentAnd150()
    {
        var figures = AustralianGiftFigures.For(new DateTime(2026, 5, 2));
        Assert.Equal(32m, AustraliaNonprofitRules.BenefitLimit(160m, figures));
        Assert.Equal(100m, AustraliaNonprofitRules.BenefitLimit(500m, figures));
        Assert.Equal(150m, AustraliaNonprofitRules.BenefitLimit(2000m, figures));
    }

    [Fact]
    public void TwoDollarMinimum_EndsForGiftsFromJuly2024()
    {
        Assert.Equal(2m, AustralianGiftFigures.For(new DateTime(2024, 6, 30)).MinimumGift);
        Assert.Equal(0m, AustralianGiftFigures.For(new DateTime(2024, 7, 1)).MinimumGift);
    }

    [Fact]
    public void IncomeYear_RunsFromJulyToJune()
    {
        Assert.Equal("2025-26", AustraliaNonprofitRules.IncomeYearName(new DateTime(2025, 7, 1)));
        Assert.Equal("2025-26", AustraliaNonprofitRules.IncomeYearName(new DateTime(2026, 6, 30)));
        Assert.Equal("2026-27", AustraliaNonprofitRules.IncomeYearName(new DateTime(2026, 7, 1)));
    }

    [Fact]
    public void MonthlyGifts_MakeOneReceiptForTheIncomeYear_FromEitherCalendarYear()
    {
        var books = Saltbush();
        var margaret = books.Donor("Margaret A. O'Connell", "14 Berner Street", "Merewether", "2291");
        for (var month = 0; month < 12; month++)
            books.Gift(new DateTime(2025, 7, 15).AddMonths(month), margaret, 50m);
        books.Gift(new DateTime(2026, 7, 15), margaret, 50m);

        foreach (var year in new[] { 2025, 2026 })
        {
            var rows = DonationReceipts.For(books.Data, year).Where(r => r.Gifts.Count == 12).ToList();
            var row = Assert.Single(rows);
            Assert.Equal(600m, row.Eligible);
            Assert.Equal(DonationReceiptKind.Annual, row.Kind);
            Assert.Equal(ReceiptState.Ready, row.State);
        }
        var july = Assert.Single(DonationReceipts.For(books.Data, 2026), r => r.Gifts.Count == 1);
        Assert.Equal(new DateTime(2026, 7, 15), july.Gifts[0].Date);
    }

    [Fact]
    public void IssuedYearlyReceipt_LeavesNothingOpenOnTheOtherPage()
    {
        var books = Saltbush();
        var margaret = books.Donor("Margaret A. O'Connell", "14 Berner Street", "Merewether", "2291");
        for (var month = 0; month < 12; month++)
            books.Gift(new DateTime(2025, 7, 15).AddMonths(month), margaret, 50m);

        var row = Assert.Single(DonationReceipts.For(books.Data, 2026));
        NonprofitIssuing.Record(books.Data, NonprofitIssuing.Prepare(books.Data, [row], 2026, new DateTime(2026, 7, 3), signature: null));

        Assert.Equal(ReceiptState.Issued, Assert.Single(DonationReceipts.For(books.Data, 2026)).State);
        Assert.Empty(DonationReceipts.For(books.Data, 2025));
    }

    [Fact]
    public void OtherCalendarYear_LendsOnlyPlainGiftsOfMoney_AndTheMinimumCountsTheIncomeYear()
    {
        var books = Saltbush();
        books.Setup.MinimumToReceipt = 20m;
        var margaret = books.Donor("Margaret A. O'Connell", "14 Berner Street", "Merewether", "2291");
        books.Gift(new DateTime(2025, 10, 3), margaret, 0m, nonCash: true);
        books.Gift(new DateTime(2025, 11, 8), margaret, 500m, advantage: 90m);
        books.Gift(new DateTime(2025, 12, 1), margaret, 500m);
        books.Gift(new DateTime(2026, 1, 5), margaret, 10m);
        books.Gift(new DateTime(2026, 2, 1), books.Donor("Robert Tan"), 15m);

        var page = DonationReceipts.For(books.Data, 2026);

        var yearly = Assert.Single(page, r => r.Donor.Name == margaret.Name);
        Assert.Equal((510m, 2, ReceiptState.Ready), (yearly.Eligible, yearly.Gifts.Count, yearly.State));
        var robert = page.Single(r => r.Donor.Name == "Robert Tan");
        Assert.Equal((ReceiptState.NotRequired, "Under the minimum"), (robert.State, robert.Problem?.Status));
        Assert.Equal(3, DonationReceipts.For(books.Data, 2025).Count);
    }

    [Fact]
    public void GalaTickets_GetAContributionReceipt_OrNone()
    {
        var books = Saltbush();
        books.Gift(new DateTime(2026, 5, 2), books.Donor("James Nguyen", "3/41 Darby Street", "Cooks Hill", "2300"), 500m, advantage: 90m);
        books.Gift(new DateTime(2026, 4, 10), books.Donor("Priya Sharma", "22 Lindsay Street", "Hamilton", "2303"), 160m, advantage: 45m);

        var rows = DonationReceipts.For(books.Data, 2026);

        var james = rows.Single(r => r.Donor.Name == "James Nguyen");
        Assert.Equal((500m, 90m, 410m, ReceiptState.Ready), (james.Amount, james.Advantage, james.Eligible, james.State));
        Assert.True(james.HasQuidProQuo);
        var priya = rows.Single(r => r.Donor.Name == "Priya Sharma");
        Assert.Equal((0m, ReceiptState.NotAllowed), (priya.Eligible, priya.State));
        Assert.Equal("No tax receipt", priya.Problem!.Status);
    }

    [Fact]
    public void GiftOfProperty_IsReceiptedWithNoValue_AndNoAddressIsNeeded()
    {
        var books = Saltbush();
        books.Gift(new DateTime(2026, 3, 14), books.Donor("Hunter Appliance Centre Pty Ltd"), 0m, nonCash: true);
        books.Gift(new DateTime(2026, 6, 28), books.Donor("Robert Tan", street: "", city: "", zip: ""), 1000m);

        var rows = DonationReceipts.For(books.Data, 2026);

        var freezer = rows.Single(r => r.Kind == DonationReceiptKind.NonCash);
        Assert.Equal((0m, ReceiptState.Ready), (freezer.Eligible, freezer.State));
        Assert.Equal(ReceiptState.Ready, rows.Single(r => r.Donor.Name == "Robert Tan").State);
    }

    [Fact]
    public void GiftBeforeDgrStatus_GetsNoReceipt()
    {
        var books = Saltbush();
        books.Setup.SetField(AustraliaNonprofitRules.DgrFromKey, "1/06/2026");
        var donor = books.Donor("Anne Lee");
        books.Gift(new DateTime(2026, 5, 31), donor, 100m);
        books.Gift(new DateTime(2026, 6, 1), donor, 100m);

        var rows = DonationReceipts.For(books.Data, 2026);

        Assert.Equal(ReceiptState.NotAllowed, rows.Single(r => r.Gifts[0].Date.Day == 31).State);
        Assert.Equal(100m, rows.Single(r => r.State == ReceiptState.Ready).Eligible);
    }

    [Fact]
    public void GiftCard_ExplainsTheBenefitLimit()
    {
        var rules = NonprofitCountries.For("Australia");
        string Money(decimal value) => value.ToString("C2", System.Globalization.CultureInfo.GetCultureInfo("en-AU"));

        Assert.Equal(410m, rules.CheckGift(500m, 90m, Money, DefaultTranslationProvider.Instance).Eligible);
        var refused = rules.CheckGift(160m, 45m, Money, DefaultTranslationProvider.Instance);
        Assert.Null(refused.Eligible);
        Assert.Contains("$32.00", refused.Hint);
    }

    [Fact]
    public void ReceiptWording_FollowsItems7And8()
    {
        Assert.StartsWith("This receipt is for a contribution made in return for a right to attend, or participate in, a fund-raising event",
            AustraliaReceiptPdf.EventStatement("Gala dinner"));
        Assert.Contains("successful bidder at an auction", AustraliaReceiptPdf.AuctionStatement("Signed jersey"));
        Assert.True(AustraliaNonprofitRules.IsAuction("Auction item: signed jersey"));
        Assert.False(AustraliaNonprofitRules.IsAuction("Gala dinner ticket"));
    }

    [Fact]
    public void Receipts_PrintOnA4()
    {
        var books = Saltbush();
        books.Gift(new DateTime(2026, 5, 2), books.Donor("James Nguyen"), 500m, advantage: 90m);
        books.Gift(new DateTime(2026, 3, 14), books.Donor("Hunter Appliance Centre Pty Ltd"), 0m, nonCash: true);
        books.Gift(new DateTime(2026, 6, 28), books.Donor("Robert Tan"), 1000m);

        var documents = NonprofitIssuing.Prepare(books.Data, DonationReceipts.For(books.Data, 2026), 2026, new DateTime(2027, 1, 15), signature: null);

        Assert.Equal(3, documents.Count);
        Assert.All(documents, d => Assert.True(IsPdf(d.Pdf)));
        var size = NonprofitIssuing.PageSizeOf(documents[0].Pdf);
        Assert.True(Math.Abs(size.Width - PageSizes.A4.Width) < 1);
        Assert.Equal("Receipt-2026-0355.pdf", NonprofitCountries.For("Australia").FileName(
            new ReceiptPrint(books.Data, DonationReceipts.For(books.Data, 2026)[0], 2026, ReceiptIssuer.From(books.Data.Settings, null), documents[0].Receipt, "en",
                DefaultTranslationProvider.Instance)));
    }

    private static NonprofitTestBooks SaltbushYear()
    {
        var books = Saltbush();
        books.General.OpeningBalance = 38_240.60m;
        books.General.OpeningDate = new DateTime(2025, 7, 1);
        var nsw = books.Donor("NSW Department of Communities and Justice");
        nsw.Tags.Add(AustralianAis.GovernmentTag);
        var grant = books.Income(new DateTime(2025, 9, 1), 42_000m, books.Category(CategoryType.Revenue, "Community food grant"));
        grant.CustomerId = nsw.Id;

        var donations = books.Category(CategoryType.Revenue, "Donations");
        books.Gift(new DateTime(2025, 12, 6), books.Donor("General donors"), 96_850m, donations);
        var tickets = books.Category(CategoryType.Revenue, "Gala dinner tickets");
        books.Gift(new DateTime(2026, 6, 20), books.Donor("Gala guests"), 15_500m, tickets, advantage: 2_790m);
        books.Gift(new DateTime(2026, 4, 10), books.Donor("Early ticket buyers"), 800m, tickets, advantage: 225m);
        books.Income(new DateTime(2026, 6, 20), 2_100m, books.Category(CategoryType.Revenue, "Auction sales"));
        books.Income(new DateTime(2026, 6, 30), 1_235.40m, books.Category(CategoryType.Revenue, "Term deposit interest"));

        books.Cost(new DateTime(2026, 6, 30), 61_200m, books.Category(CategoryType.Expense, "Wages and superannuation"));
        books.Cost(new DateTime(2026, 2, 1), 4_000m, books.Category(CategoryType.Expense, "Grants to school breakfast clubs"));
        books.Cost(new DateTime(2026, 6, 30), 79_615.40m, books.Category(CategoryType.Expense, "Food and running costs"));
        // Outside the year, so the AIS leaves it out.
        books.Cost(new DateTime(2026, 7, 1), 999m, books.Category(CategoryType.Expense, "Rent"));
        return books;
    }

    [Fact]
    public void Ais_PutsEachRevenueAndExpenseOnTheGuidesLine()
    {
        var figures = AustralianAis.For(SaltbushYear().Data, 2026);

        Assert.Equal(new DateTime(2025, 7, 1), figures.From);
        Assert.Equal(new DateTime(2026, 6, 30), figures.To);
        var expected = new Dictionary<string, long>
        {
            ["a"] = 42000, ["b"] = 96850, ["c"] = 18400, ["d"] = 1235, ["e"] = 0, ["f"] = 158485, ["g"] = 0, ["h"] = 158485,
            ["i"] = 61200, ["k"] = 4000, ["l"] = 0, ["m"] = 79615, ["n"] = 144815, ["o"] = 13670,
            ["v"] = 51911, ["aa"] = 0, ["ab"] = 51911
        };
        foreach (var (letter, dollars) in expected)
            Assert.True(dollars == figures[letter].Dollars, $"Line {letter}: expected {dollars}, got {figures[letter].Dollars}");
        Assert.Equal(158_485.40m, figures["f"].Books);
        Assert.Equal("Small", figures.Size);
        Assert.Equal("53 736 184 925", figures.Abn);
    }

    [Fact]
    public void Ais_TotalsAddTheRoundedParts()
    {
        var books = Saltbush();
        books.Income(new DateTime(2026, 1, 1), 10.50m, books.Category(CategoryType.Revenue, "Bank interest"));
        books.Income(new DateTime(2026, 1, 1), 10.50m, books.Category(CategoryType.Revenue, "Sales of preserves"));

        var figures = AustralianAis.For(books.Data, 2026);

        Assert.Equal((11L, 11L), (figures["d"].Dollars, figures["c"].Dollars));
        Assert.Equal(22L, figures["f"].Dollars);
    }

    [Fact]
    public void Ais_GrantsMadeOverseasGoInLineL()
    {
        var books = Saltbush();
        books.Cost(new DateTime(2026, 1, 1), 500m, books.Category(CategoryType.Expense, "Grants to overseas partners"));

        Assert.Equal(500L, AustralianAis.For(books.Data, 2026)["l"].Dollars);
    }

    [Fact]
    public void Ais_DueDates_FollowTheSixMonthRuleAndThe2026Extension()
    {
        Assert.Equal(new DateTime(2027, 1, 31), AustralianAis.DueDate(2026));
        Assert.Equal(new DateTime(2027, 12, 31), AustralianAis.DueDate(2027));
        Assert.Equal(new DateTime(2027, 6, 30), AisForm.For(2026).DueAfter(new DateTime(2026, 12, 31)));
        Assert.Equal(new DateTime(2027, 1, 31), AustralianAis.For(SaltbushYear().Data, 2026).DueDate);
    }

    [Fact]
    public void Ais_FiguresPrint()
    {
        var report = NonprofitCountries.For("Australia").YearlyReport(DefaultTranslationProvider.Instance)!;

        Assert.True(IsPdf(report.Export(SaltbushYear().Data, 2026)));
        Assert.Equal("AIS-2026-figures.pdf", report.FileName(2026));
    }
}
