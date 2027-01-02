using System.Text;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Nonprofit;
using ArgoBooks.Core.Services.Nonprofit.CountryRules;
using Xunit;

namespace ArgoBooks.Tests.Services.Nonprofit;

/// <summary>New Zealand receipts follow IR255 and the $5 rule, and the Tier 4 cash statement and Form 4B figures follow the research's Maitai Valley Food Rescue Trust.</summary>
public class NewZealandNonprofitRulesTests
{
    private static NonprofitTestBooks Maitai()
    {
        var books = new NonprofitTestBooks("New Zealand", "NZD");
        books.Setup.RegistrationNumber = "CC61847";
        books.Setup.SetField(NewZealandNonprofitRules.IrdKey, "139-418-623");
        books.Setup.SetField(NewZealandNonprofitRules.DoneeFromKey, "1/07/2021");
        books.Setup.SignatoryName = "Ngaire Thompson";
        books.Setup.SignatoryTitle = "Treasurer";
        books.Setup.ReceiptPrefix = "2026-";
        books.Setup.NextReceiptNumber = 64;
        return books;
    }

    private static bool IsPdf(byte[] bytes) => bytes.Length > 4 && Encoding.ASCII.GetString(bytes, 0, 4) == "%PDF";

    [Fact]
    public void Registry_PicksTheNewZealandRules() => Assert.IsType<NewZealandNonprofitRules>(NonprofitCountries.For("New Zealand"));

    [Theory]
    [InlineData("49091850", true)]
    [InlineData("35901981", true)]
    [InlineData("136410132", true)]
    [InlineData("9125568", false)]
    [InlineData("139418623", true)]
    [InlineData("139-418-623", true)]
    [InlineData("139418624", false)]
    [InlineData("200000001", false)]
    [InlineData("ABC", false)]
    public void IrdNumber_PassesInlandRevenuesCheckDigit(string number, bool valid) => Assert.Equal(valid, NewZealandNonprofitRules.IsIrdNumber(number));

    [Fact]
    public void IrdNumber_PrintsInGroupsOfThree()
    {
        Assert.Equal("139-418-623", NewZealandNonprofitRules.FormatIrd("139418623"));
        Assert.Equal("49-091-850", NewZealandNonprofitRules.FormatIrd("49091850"));
    }

    [Theory]
    [InlineData("CC61847", true)]
    [InlineData("cc61847", true)]
    [InlineData("CC6184", false)]
    [InlineData("61847", false)]
    public void CharitiesNumber_IsCcAndDigits(string number, bool valid) => Assert.Equal(valid, NewZealandNonprofitRules.IsCharitiesNumber(number));

    [Fact]
    public void Setup_NeedsTheIrdNumberAndDoneeDate_NotTheCharitiesNumber()
    {
        var rules = NonprofitCountries.For("New Zealand");
        Assert.Equal(2, rules.MissingForIssue(new NonprofitSetup(), DefaultTranslationProvider.Instance).Count);
        Assert.Empty(rules.MissingForIssue(Maitai().Setup, DefaultTranslationProvider.Instance));
    }

    [Fact]
    public void TaxYear_RunsFromAprilToMarch()
    {
        Assert.Equal(new DateTime(2025, 4, 1), NewZealandNonprofitRules.TaxYearStart(new DateTime(2026, 3, 31)));
        Assert.Equal(new DateTime(2026, 4, 1), NewZealandNonprofitRules.TaxYearStart(new DateTime(2026, 4, 1)));
        Assert.Equal("the year ended 31 March 2026", NewZealandNonprofitRules.TaxYearName(new DateTime(2025, 8, 2)));
    }

    [Fact]
    public void MonthlyGifts_MakeOneReceiptForTheTaxYear()
    {
        var books = Maitai();
        var aroha = books.Donor("Aroha Walker", "17 Tasman Street", "Nelson", "7010");
        for (var month = 0; month < 12; month++)
            books.Gift(new DateTime(2025, 4, 1).AddMonths(month), aroha, 40m);

        foreach (var year in new[] { 2025, 2026 })
        {
            var row = Assert.Single(DonationReceipts.For(books.Data, year));
            Assert.Equal((480m, 12, DonationReceiptKind.Annual, ReceiptState.Ready), (row.Eligible, row.Gifts.Count, row.Kind, row.State));
        }
    }

    [Fact]
    public void IssuedYearlyReceipt_PrintsTheGiftsFromBothCalendarYears()
    {
        var books = Maitai();
        var aroha = books.Donor("Aroha Walker", "17 Tasman Street", "Nelson", "7010");
        for (var month = 0; month < 12; month++)
            books.Gift(new DateTime(2025, 4, 1).AddMonths(month), aroha, 40m);
        NonprofitIssuing.Record(books.Data, NonprofitIssuing.Prepare(books.Data, DonationReceipts.For(books.Data, 2026), 2026, new DateTime(2026, 4, 7), signature: null));

        var issued = Assert.Single(DonationReceipts.For(books.Data, 2026));
        var gifts = TaxYearGifts.OnReceipt(NonprofitDocuments.Prepare(books.Data, issued, 2026, signature: null));

        Assert.Equal(ReceiptState.Issued, issued.State);
        Assert.Equal((12, 480m), (gifts.Count, gifts.Sum(g => g.Total)));
        Assert.Equal(new DateTime(2025, 4, 1), gifts[0].Date);
    }

    [Fact]
    public void GiftsUnderFive_CountOnlyUnderAnInstalmentArrangement()
    {
        var books = Maitai();
        var grace = books.Donor("Grace Liu", "9 Brougham Street", "Nelson", "7010");
        for (var week = 0; week < 52; week++)
            books.Gift(new DateTime(2025, 4, 6).AddDays(7 * week), grace, 2m);
        books.Gift(new DateTime(2026, 2, 14), books.Donor("Tom Hayes"), 3m);

        var refused = DonationReceipts.For(books.Data, 2026);
        Assert.All(refused, r => Assert.Equal(ReceiptState.NotAllowed, r.State));
        Assert.Contains(refused, r => r.Donor.Name == "Tom Hayes");

        grace.Tags.Add(NewZealandNonprofitRules.InstalmentTag);
        var rows = DonationReceipts.For(books.Data, 2026);
        var yearly = rows.Single(r => r.Donor.Name == "Grace Liu");
        Assert.Equal((104m, 52, ReceiptState.Ready), (yearly.Eligible, yearly.Gifts.Count, yearly.State));
        Assert.Equal(ReceiptState.NotAllowed, rows.Single(r => r.Donor.Name == "Tom Hayes").State);
    }

    [Fact]
    public void TicketPaidSeparately_IsLeftOutOfTheDonation_AndATicketInThePriceGetsNoReceipt()
    {
        var books = Maitai();
        books.Gift(new DateTime(2026, 1, 30), books.Donor("Hemi Tane", "4 Collingwood Street", "Nelson", "7010"), 200m, advantage: 120m);
        books.Gift(new DateTime(2026, 1, 30), books.Donor("Sarah Bennett"), 150m, advantage: 150m);

        var rows = DonationReceipts.For(books.Data, 2026);

        var hemi = rows.Single(r => r.Donor.Name == "Hemi Tane");
        Assert.Equal((200m, 120m, 80m, ReceiptState.Ready), (hemi.Amount, hemi.Advantage, hemi.Eligible, hemi.State));
        var sarah = rows.Single(r => r.Donor.Name == "Sarah Bennett");
        Assert.Equal(ReceiptState.NotAllowed, sarah.State);
    }

    [Fact]
    public void GiftOfGoods_GetsAnAcknowledgmentWithNoAmount()
    {
        var books = Maitai();
        books.Gift(new DateTime(2026, 2, 18), books.Donor("Stoke Fresh Produce Limited"), 0m, nonCash: true);

        var row = Assert.Single(DonationReceipts.For(books.Data, 2026));

        Assert.Equal((DonationReceiptKind.NonCash, 0m, ReceiptState.Ready), (row.Kind, row.Eligible, row.State));
    }

    [Fact]
    public void PaymentWithNoName_WaitsForTheDonor_AndNoSignerWaitsToo()
    {
        var books = Maitai();
        books.Gift(new DateTime(2026, 1, 20), books.Donor("Unknown payer"), 150m);

        Assert.Equal("Needs the donor's name", Assert.Single(DonationReceipts.For(books.Data, 2026)).Problem!.Status);

        books.Gift(new DateTime(2026, 1, 21), books.Donor("Aroha Walker"), 40m);
        books.Setup.SignatoryName = null;
        var row = DonationReceipts.For(books.Data, 2026).Single(r => r.Donor.Name == "Aroha Walker");
        Assert.Equal((ReceiptState.MissingDetail, "Needs a signer"), (row.State, row.Problem!.Status));
    }

    [Fact]
    public void Signer_NeedsADesignation_AndASignatureForEmailedReceipts()
    {
        var books = Maitai();
        books.Gift(new DateTime(2026, 1, 21), books.Donor("Aroha Walker"), 40m);
        books.Gift(new DateTime(2026, 1, 22), books.Donor("Hemi Tane", email: "hemi@example.nz"), 40m);

        var rows = DonationReceipts.For(books.Data, 2026);
        Assert.Equal(ReceiptState.Ready, rows.Single(r => r.Donor.Name == "Aroha Walker").State);
        Assert.Equal("Needs a signer", rows.Single(r => r.Donor.Name == "Hemi Tane").Problem?.Status);

        books.Setup.SignatureFileName = "nonprofit-signature.png";
        Assert.All(DonationReceipts.For(books.Data, 2026), r => Assert.Equal(ReceiptState.Ready, r.State));

        books.Setup.SignatoryTitle = null;
        Assert.All(DonationReceipts.For(books.Data, 2026), r => Assert.Equal("Needs a signer", r.Problem?.Status));
    }

    [Fact]
    public void OtherCalendarYear_LendsOnlyPlainGiftsOfMoney_AndTheMinimumCountsTheTaxYear()
    {
        var books = Maitai();
        books.Setup.MinimumToReceipt = 20m;
        var aroha = books.Donor("Aroha Walker", "17 Tasman Street", "Nelson", "7010");
        books.Gift(new DateTime(2025, 9, 1), aroha, 3m);
        books.Gift(new DateTime(2025, 10, 3), aroha, 0m, nonCash: true);
        books.Gift(new DateTime(2025, 11, 8), aroha, 200m, advantage: 120m);
        books.Gift(new DateTime(2025, 12, 1), aroha, 500m);
        books.Gift(new DateTime(2026, 1, 5), aroha, 10m);
        books.Gift(new DateTime(2026, 2, 1), books.Donor("Tom Hayes"), 15m);

        var page = DonationReceipts.For(books.Data, 2026);

        var yearly = Assert.Single(page, r => r.Donor.Name == "Aroha Walker");
        Assert.Equal((510m, 2, ReceiptState.Ready), (yearly.Eligible, yearly.Gifts.Count, yearly.State));
        var tom = page.Single(r => r.Donor.Name == "Tom Hayes");
        Assert.Equal((ReceiptState.NotRequired, "Under the minimum"), (tom.State, tom.Problem?.Status));
        Assert.Equal(4, DonationReceipts.For(books.Data, 2025).Count(r => r.Donor.Name == "Aroha Walker"));
    }

    [Fact]
    public void DonationBeforeDoneeStatus_GetsNoReceipt_AndThatYearsDonationsAreReceiptedOneByOne()
    {
        var books = Maitai();
        books.Setup.SetField(NewZealandNonprofitRules.DoneeFromKey, "1/10/2025");
        var donor = books.Donor("Peter Aldous");
        books.Gift(new DateTime(2025, 9, 1), donor, 50m);
        books.Gift(new DateTime(2025, 11, 1), donor, 50m);
        books.Gift(new DateTime(2025, 12, 1), donor, 50m);

        var rows = DonationReceipts.For(books.Data, 2025);

        Assert.Single(rows, r => r.State == ReceiptState.NotAllowed);
        Assert.Equal(2, rows.Count(r => r.State == ReceiptState.Ready && r.Kind == DonationReceiptKind.Single));
    }

    [Fact]
    public void GiftCard_SplitsTheTicketFromTheDonation()
    {
        var rules = NonprofitCountries.For("New Zealand");
        string Money(decimal value) => "$" + value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(80m, rules.CheckGift(200m, 120m, Money, DefaultTranslationProvider.Instance).Eligible);
        Assert.Null(rules.CheckGift(150m, 150m, Money, DefaultTranslationProvider.Instance).Eligible);
        Assert.Null(rules.CheckGift(124m, 120m, Money, DefaultTranslationProvider.Instance).Eligible);
    }

    [Fact]
    public void Receipts_Print()
    {
        var books = Maitai();
        books.Gift(new DateTime(2026, 1, 30), books.Donor("Hemi Tane"), 200m, advantage: 120m);
        books.Gift(new DateTime(2026, 2, 18), books.Donor("Stoke Fresh Produce Limited"), 0m, nonCash: true);

        var documents = NonprofitIssuing.Prepare(books.Data, DonationReceipts.For(books.Data, 2026), 2026, new DateTime(2027, 1, 15), signature: null);

        Assert.Equal(2, documents.Count);
        Assert.All(documents, d => Assert.True(IsPdf(d.Pdf)));
        Assert.Equal("This receipt is for a donation. Nothing was given to the donor in return.", NewZealandReceiptPdf.DonationStatement);
    }

    private static NonprofitTestBooks MaitaiYear()
    {
        var books = Maitai();
        books.General.OpeningBalance = 24_310.55m;
        books.General.OpeningDate = new DateTime(2025, 4, 1);
        books.Data.Settings.OpeningBalance = new OpeningBalance { Amount = 24_310.55m, Currency = "NZD", Date = new DateTime(2025, 4, 1) };
        books.Restricted.OpeningDate = new DateTime(2025, 4, 1);
        books.Restricted.Name = "Chiller expansion";
        var funder = books.Donor("Nelson Bays Community Fund");
        books.Books.Grants.Add(new Grant { Id = "GRT-001", Name = "Chiller expansion", FunderId = funder.Id, FundId = books.Restricted.Id, Amount = 25_000m });

        books.Gift(new DateTime(2025, 6, 1), books.Donor("Supporters"), 33_620m, books.Category(CategoryType.Revenue, "Donations"));
        books.Income(new DateTime(2025, 8, 2), 4_800m, books.Category(CategoryType.Revenue, "Dinner tickets"));
        books.Income(new DateTime(2025, 7, 1), 25_000m, books.Category(CategoryType.Revenue, "Grants received"), books.Restricted, "GRT-001");
        books.Income(new DateTime(2026, 3, 31), 612.40m, books.Category(CategoryType.Revenue, "Interest received"));

        books.Cost(new DateTime(2025, 8, 2), 3_150m, books.Category(CategoryType.Expense, "Fundraising dinner costs"));
        books.Cost(new DateTime(2025, 12, 1), 1_240m, books.Category(CategoryType.Expense, "Volunteer costs"));
        books.Cost(new DateTime(2026, 3, 1), 49_870.35m, books.Category(CategoryType.Expense, "Food rescue operations"));
        books.Cost(new DateTime(2026, 2, 1), 1_000m, books.Category(CategoryType.Expense, "Grants and donations paid"));
        var chiller = books.Category(CategoryType.Expense, "Chiller panels");
        chiller.PurchaseKind = "capital";
        books.Cost(new DateTime(2025, 10, 1), 6_480m, chiller, books.Restricted);
        // After the balance date, so this return leaves it out.
        books.Cost(new DateTime(2026, 4, 1), 500m, books.Category(CategoryType.Expense, "Rent"));
        return books;
    }

    [Fact]
    public void AnnualReturn_FollowsTable1_InWholeDollarsWithTheCentsDropped()
    {
        var figures = NewZealandAnnualReturn.For(MaitaiYear().Data, 2026);

        Assert.Equal((new DateTime(2025, 4, 1), new DateTime(2026, 3, 31)), (figures.From, figures.To));
        var expected = new Dictionary<string, long>
        {
            ["donations"] = 38420, ["generalGrants"] = 25000, ["serviceGrants"] = 0, ["interest"] = 612, ["totalReceived"] = 64032,
            ["fundraising"] = 3150, ["volunteers"] = 1240, ["delivery"] = 49870, ["grantsPaid"] = 1000, ["totalPaid"] = 55260,
            ["gst"] = 0, ["operating"] = 8772, ["buyAssets"] = 6480, ["totalOtherPaid"] = 6480, ["other"] = -6480, ["increase"] = 2292,
            [AnnualReturnForm.Bank] = 26602
        };
        foreach (var (key, dollars) in expected)
            Assert.True(dollars == figures[key].Dollars, $"{key}: expected {dollars}, got {figures[key].Dollars}");
        Assert.Equal(64_032.40m, figures["totalReceived"].Current);
        Assert.Equal(55_260.35m, figures["totalPaid"].Current);
        Assert.Equal(24_310.55m, figures.Opening);
        Assert.Equal(26_602.60m, figures.Closing);
        Assert.True(figures.Tier4);
        Assert.True(figures.FeeDue);
    }

    [Fact]
    public void AnnualReturn_CountsOnlyMoney_AndOpensWithTheBankBalanceWhenThereAreNoFunds()
    {
        var books = Maitai();
        books.Books.Funds.Clear();
        books.Data.Settings.OpeningBalance = new OpeningBalance { Amount = 12_000m, Currency = "NZD", Date = new DateTime(2025, 4, 1) };
        books.Gift(new DateTime(2025, 6, 1), books.Donor("Aroha Walker"), 500m);
        books.Gift(new DateTime(2025, 11, 12), books.Donor("Stoke Fresh Produce Limited"), 800m, nonCash: true);

        var figures = NewZealandAnnualReturn.For(books.Data, 2026);

        Assert.Equal((12_000m, 500m, 12_500m), (figures.Opening, figures["donations"].Current, figures.Closing));
    }

    [Fact]
    public void AnnualReturn_OpensWithTheBalanceSheetCashOfTheDayBefore_LessGiftsOfGoods()
    {
        // Books kept in US dollars, so the balance sheet needs no exchange rate.
        var books = new NonprofitTestBooks("New Zealand", "USD");
        books.Data.Settings.OpeningBalance = new OpeningBalance { Amount = 10_000m, Currency = "USD", Date = new DateTime(2024, 4, 1) };
        books.Gift(new DateTime(2024, 6, 1), books.Donor("Aroha Walker"), 2_000m);
        books.Gift(new DateTime(2024, 9, 1), books.Donor("Stoke Fresh Produce Limited"), 800m, nonCash: true);
        books.Cost(new DateTime(2025, 1, 10), 500m, books.Category(CategoryType.Expense, "Rent"));
        books.Gift(new DateTime(2025, 5, 1), books.Donor("Grace Liu"), 1_000m);

        var figures = NewZealandAnnualReturn.For(books.Data, 2026);

        Assert.Equal((10_000m, 11_500m), (figures.PreviousOpening, figures.PreviousClosing));
        Assert.Equal((11_500m, 12_500m), (figures.Opening, figures.Closing));
    }

    [Fact]
    public void AnnualReturnFee_CountsOperatingReceiptsOnly()
    {
        var books = Maitai();
        books.Gift(new DateTime(2025, 6, 1), books.Donor("Supporters"), 6_000m);
        books.Income(new DateTime(2025, 7, 1), 10_000m, books.Category(CategoryType.Revenue, "Bank loan"));

        var figures = NewZealandAnnualReturn.For(books.Data, 2026);

        Assert.Equal((6_000m, 10_000m), (figures["totalReceived"].Current, figures["totalOtherReceived"].Current));
        Assert.False(figures.FeeDue);
    }

    [Fact]
    public void AnnualReturn_NotesTheUnspentGrant()
    {
        var restricted = Assert.Single(NewZealandAnnualReturn.For(MaitaiYear().Data, 2026).Restricted);

        Assert.Equal((25_000m, 6_480m, 18_520m), (restricted.Received, restricted.Spent, restricted.Unspent));
    }

    [Fact]
    public void AnnualReturn_IsDueSixMonthsAfterTheBalanceDate_AndPrints()
    {
        Assert.Equal(new DateTime(2026, 9, 30), NewZealandAnnualReturn.DueDate(2026));
        var report = NonprofitCountries.For("New Zealand").YearlyReport(DefaultTranslationProvider.Instance)!;

        Assert.True(IsPdf(report.Export(MaitaiYear().Data, 2026)));
        Assert.Equal("Annual-return-2026-figures.pdf", report.FileName(2026));
    }
}
