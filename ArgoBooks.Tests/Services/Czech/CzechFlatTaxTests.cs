using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Czech;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Czech;
using Xunit;

namespace ArgoBooks.Tests.Services.Czech;

/// <summary>The flat tax's bands per year, its due dates across years, the band carried into a new year, the end a VAT registration brings, and the payment record.</summary>
public class CzechFlatTaxTests
{
    internal static CompanyData Company(params (int Year, int Band)[] years)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Czechia";
        data.Settings.Localization.Currency = "CZK";
        data.Settings.Company.Czech = new CompanyCzech
        {
            FlatTax = new CzechFlatTaxSetup
            {
                Activity = CzechFlatTaxActivity.MostlySixtyOrEighty,
                Years = [.. years.Select(y => new CzechFlatTaxYearSetup { Year = y.Year, Band = y.Band })]
            }
        };
        return data;
    }

    internal static void AddIncome(CompanyData data, DateTime date, decimal total) =>
        data.Revenues.Add(new Revenue { Id = $"REV-{data.Revenues.Count + 1}", Date = date, Total = total, OriginalCurrency = "CZK" });

    internal static void MakeVatPayer(CompanyData data, DateTime? from = null)
    {
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "reg-cz", Country = "CZ", AgencyId = CzechIds.VatAgencyId, IsHome = true, Number = "CZ8857121009" });
        data.Settings.Company.Czech!.FlatTax!.VatPayerFrom = from;
    }

    private static DateTime Day(string text) => DateTime.Parse(text, CultureInfo.InvariantCulture);

    [Theory]
    [InlineData(2025, 1, 8_716, 100, 5_473, 3_143)]
    [InlineData(2026, 1, 9_162, 100, 5_756, 3_306)]
    [InlineData(2027, 1, 9_661, 100, 6_073, 3_488)]
    [InlineData(2025, 2, 16_745, 4_963, 8_191, 3_591)]
    [InlineData(2026, 2, 16_745, 4_963, 8_191, 3_591)]
    [InlineData(2027, 2, 16_745, 4_963, 8_191, 3_591)]
    [InlineData(2025, 3, 27_139, 9_320, 12_527, 5_292)]
    [InlineData(2026, 3, 27_139, 9_320, 12_527, 5_292)]
    [InlineData(2027, 3, 27_139, 9_320, 12_527, 5_292)]
    public void BandsFor_GivesTheFinancniSpravaTableForTheYear(int year, int number, int monthly, int tax, int social, int health)
    {
        var band = CzechFlatTax.BandsFor(year).Single(b => b.Number == number);

        Assert.Equal(new CzechFlatTaxBand(number, monthly, tax, social, health), band);
        Assert.Equal(band.Monthly, band.Tax + band.Social + band.Health);
    }

    [Theory]
    [InlineData(2024)]
    [InlineData(2028)]
    public void BandsFor_AYearWithoutOfficialAmounts_IsEmpty(int year)
    {
        Assert.Empty(CzechFlatTax.BandsFor(year));
    }

    [Theory]
    [InlineData(2025, "2025-01-20,2025-02-20,2025-03-20,2025-04-22,2025-05-20,2025-06-20,2025-07-21,2025-08-20,2025-09-22,2025-10-20,2025-11-20,2025-12-22")]
    [InlineData(2026, "2026-01-20,2026-02-20,2026-03-20,2026-04-20,2026-05-20,2026-06-22,2026-07-20,2026-08-20,2026-09-21,2026-10-20,2026-11-20,2026-12-21")]
    [InlineData(2027, "2027-01-20,2027-02-22,2027-03-22,2027-04-20,2027-05-20,2027-06-21,2027-07-20,2027-08-20,2027-09-20,2027-10-20,2027-11-22,2027-12-20")]
    [InlineData(2028, "2028-01-20,2028-02-21,2028-03-20,2028-04-20,2028-05-22,2028-06-20,2028-07-20,2028-08-21,2028-09-20,2028-10-20,2028-11-20,2028-12-20")]
    public void Due_IsThe20thOrTheNextWorkingDay(int year, string expected)
    {
        var days = Enumerable.Range(1, 12).Select(month => CzechFlatTax.Due(year, month).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

        Assert.Equal(expected.Split(','), days);
    }

    [Fact]
    public void Due_April2025_SkipsSundayAndEasterMonday()
    {
        Assert.Equal(new DateTime(2025, 4, 22), CzechFlatTax.Due(2025, 4));
    }

    [Theory]
    [InlineData(2025, "2025-01-10")]
    [InlineData(2026, "2026-01-12")]
    [InlineData(2027, "2027-01-11")]
    [InlineData(2028, "2028-01-10")]
    public void NoticeBy_IsThe10thOfJanuaryOrTheNextWorkingDay(int year, string expected)
    {
        Assert.Equal(Day(expected), CzechFlatTax.NoticeBy(year));
    }

    [Theory]
    [InlineData("2027-06-01", "2027-06-16")]
    [InlineData("2027-03-11", "2027-03-30")]
    [InlineData("2027-12-11", "2027-12-27")]
    public void VatNoticeBy_Is15DaysOnAndAWorkingDay(string from, string expected)
    {
        Assert.Equal(Day(expected), CzechFlatTax.VatNoticeBy(Day(from)));
    }

    [Fact]
    public void For_TheEetOffSurchargeAddsToBand1OnlyFrom2027()
    {
        var data = Company((2026, 1), (2027, 1));
        data.Settings.Company.Czech!.FlatTax!.Years.ForEach(y => y.EetOff = true);

        var y2026 = CzechFlatTax.For(data, 2026, new DateTime(2026, 6, 1))!;
        var y2027 = CzechFlatTax.For(data, 2027, new DateTime(2027, 6, 1))!;

        Assert.Equal((false, 9_162m), (y2026.EetOff, y2026.Band!.Monthly));
        Assert.Equal((true, 11_061m, 1_500m), (y2027.EetOff, y2027.Band!.Monthly, y2027.Band.Tax));
    }

    [Fact]
    public void For_AYearWithoutAmounts_StillHasItsDueDatesAndLimit()
    {
        var data = Company((2028, 2));

        var year = CzechFlatTax.For(data, 2028, new DateTime(2028, 3, 1))!;

        Assert.Null(year.Band);
        Assert.Equal(2_000_000m, year.Limit);
        Assert.All(year.Months, m => Assert.Null(m.Amount));
        Assert.Equal(new DateTime(2028, 2, 21), year.Months[1].Due);
    }

    [Fact]
    public void ChoiceFor_CarriesTheBandIntoTheNextYear()
    {
        var data = Company((2026, 2));

        Assert.Equal(2, CzechFlatTax.ChoiceFor(data, 2027, new DateTime(2027, 2, 1))?.Band);
        Assert.Equal(2, CzechFlatTax.ChoiceFor(data, 2028, new DateTime(2028, 2, 1))?.Band);
        Assert.Null(CzechFlatTax.ChoiceFor(data, 2025, new DateTime(2027, 2, 1)));
    }

    [Fact]
    public void ChoiceFor_StopsAfterAYearOutsideTheFlatTax_OrIncomePastEveryBand()
    {
        var left = Company((2026, 1), (2027, 0));
        Assert.Null(CzechFlatTax.ChoiceFor(left, 2028, new DateTime(2028, 1, 5)));

        var grew = Company((2026, 3));
        AddIncome(grew, new DateTime(2026, 11, 3), 2_100_000m);
        Assert.Null(CzechFlatTax.ChoiceFor(grew, 2027, new DateTime(2027, 1, 5)));
    }

    [Fact]
    public void ChoiceFor_DropsEetOffAfterAYearOverAMillion()
    {
        var data = Company((2027, 1));
        data.Settings.Company.Czech!.FlatTax!.Years[0].EetOff = true;
        AddIncome(data, new DateTime(2027, 5, 1), 1_200_000m);

        var carried = CzechFlatTax.ChoiceFor(data, 2028, new DateTime(2028, 1, 5))!;

        Assert.Equal((1, false), (carried.Band, carried.EetOff));
    }

    [Fact]
    public void BecomingAVatPayer_EndsTheFlatTaxWithThatYear()
    {
        var data = Company((2026, 1));
        MakeVatPayer(data, new DateTime(2027, 6, 1));

        Assert.NotNull(CzechFlatTax.For(data, 2027, new DateTime(2027, 7, 1)));
        Assert.Null(CzechFlatTax.For(data, 2028, new DateTime(2028, 2, 1)));
        Assert.Equal([2026, 2027], CzechFlatTax.Years(data, new DateTime(2028, 2, 1), 2028));
    }

    [Fact]
    public void AVatPayerWhoHasNotSaidWhen_IsTakenToEndThisYear()
    {
        var data = Company((2027, 1));
        MakeVatPayer(data);

        Assert.Equal(2027, CzechFlatTax.LastYear(data, new DateTime(2027, 9, 1)));
        Assert.NotNull(CzechFlatTax.For(data, 2027, new DateTime(2027, 9, 1)));
    }

    [Fact]
    public void For_OverTheBandLimit_AndOverEveryBand()
    {
        var data = Company((2027, 1));
        AddIncome(data, new DateTime(2027, 3, 1), 1_600_000m);

        var over = CzechFlatTax.For(data, 2027, new DateTime(2027, 12, 31))!;
        Assert.Equal((true, false), (over.IsOverLimit, over.IsOverEveryBand));

        AddIncome(data, new DateTime(2027, 4, 1), 500_000m);
        var past = CzechFlatTax.For(data, 2027, new DateTime(2027, 12, 31))!;
        Assert.Equal((true, true), (past.IsOverLimit, past.IsOverEveryBand));
    }

    [Fact]
    public void MarkPaid_RecordsThePaymentAndTakesTheMoneyOutAsOwnerMoney()
    {
        var data = Company((2027, 1));

        var payment = CzechFlatTaxPayments.MarkPaid(data, 2027, 11, 9_661m, new DateTime(2027, 11, 18, 15, 30, 0), "Flat tax for November 2027");

        var entry = Assert.Single(data.OwnerMoney);
        Assert.Equal((OwnerMoneyDirection.Out, 9_661m, "CZK", new DateTime(2027, 11, 18), "Flat tax for November 2027"),
            (entry.Direction, entry.Amount, entry.Currency, entry.Date, entry.Description));
        Assert.Equal((2027, 11, new DateTime(2027, 11, 18), 9_661m, entry.Id), (payment.Year, payment.Month, payment.PaidOn, payment.Amount, payment.OwnerMoneyId));
        Assert.Same(payment, CzechFlatTax.For(data, 2027, new DateTime(2027, 11, 20))!.Months[10].Payment);
    }

    [Fact]
    public void MarkPaid_WithoutAKnownAmount_RecordsTheDateAlone()
    {
        var data = Company((2028, 1));

        var payment = CzechFlatTaxPayments.MarkPaid(data, 2028, 1, null, new DateTime(2028, 1, 19), "Flat tax for January 2028");

        Assert.Empty(data.OwnerMoney);
        Assert.Null(payment.OwnerMoneyId);
    }

    [Fact]
    public void SetDate_MovesThePaymentAndItsOwnerMoney()
    {
        var data = Company((2027, 1));
        var payment = CzechFlatTaxPayments.MarkPaid(data, 2027, 2, 9_661m, new DateTime(2027, 2, 22), "Flat tax");

        CzechFlatTaxPayments.SetDate(data, payment, new DateTime(2027, 2, 19));

        Assert.Equal(new DateTime(2027, 2, 19), payment.PaidOn);
        Assert.Equal(new DateTime(2027, 2, 19), data.OwnerMoney[0].Date);
    }

    [Fact]
    public void RemoveAndRestore_UnmatchesTheBankLineAndMatchesItAgain()
    {
        var data = Company((2027, 1));
        var payment = CzechFlatTaxPayments.MarkPaid(data, 2027, 3, 9_661m, new DateTime(2027, 3, 22), "Flat tax");
        var line = new BankStatementLine
        {
            MatchStatus = BankLineMatchStatus.Matched,
            MatchedRecordType = BookRecordType.OwnerMoney,
            MatchedRecordId = payment.OwnerMoneyId,
            MatchedDate = new DateTime(2027, 3, 25),
            MatchConfidence = 0.9
        };
        data.BankImportSessions.Add(new BankImportSession { Id = "BIS-1", Lines = [line] });

        var removal = CzechFlatTaxPayments.Remove(data, payment);

        Assert.Empty(data.OwnerMoney);
        Assert.Empty(data.Settings.Company.Czech!.FlatTax!.Payments);
        Assert.Equal((BankLineMatchStatus.Unmatched, (string?)null), (line.MatchStatus, line.MatchedRecordId));

        CzechFlatTaxPayments.Restore(data, removal);

        Assert.Single(data.OwnerMoney);
        Assert.Same(payment, Assert.Single(data.Settings.Company.Czech.FlatTax.Payments));
        Assert.Equal((BankLineMatchStatus.Matched, payment.OwnerMoneyId, 0.9), (line.MatchStatus, line.MatchedRecordId, line.MatchConfidence));
    }
}
