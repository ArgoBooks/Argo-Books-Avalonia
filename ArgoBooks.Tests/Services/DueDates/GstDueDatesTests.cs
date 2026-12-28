using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.DueDates;

/// <summary>GST dates from India's sales tax rules file, for the sample shop in Pune (India design, section 3) on 15 January 2027.</summary>
[Collection("ExchangeRateSingleton")]
public class GstDueDatesTests
{
    private static readonly SalesTaxRulesService Rules = SalesTaxTestRules.Service("IN");
    private static readonly DateTime Today = new(2027, 1, 15);

    private static CompanyData Shop(SalesTaxFrequency frequency = SalesTaxFrequency.Monthly, string method = "regular", DateTime? firstSale = null)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "India";
        data.Settings.Company.ProvinceState = "Maharashtra";
        data.Settings.Localization.Currency = "INR";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "in", Country = "IN", AgencyId = GstDueDates.AgencyId, Number = "27AKXPD4821M1Z6", Frequency = frequency, YearStartMonth = 4,
            FilingMethodId = method, IsHome = true
        });
        Sale(data, firstSale ?? new DateTime(2026, 12, 5), 0m);
        return data;
    }

    private static void Sale(CompanyData data, DateTime date, decimal amount)
    {
        List<RecordedTaxPart> parts = amount == 0m ? [] : TaxPartMath.Compute(new TaxCodeCatalog(data, Rules).Resolve("IN:cgst-sgst-18", date)!, amount, amountIncludesTax: false);
        var tax = TaxPartMath.Tax(parts);
        data.Revenues.Add(new Revenue
        {
            Id = "REV-" + (data.Revenues.Count + 1), Date = date, OriginalCurrency = "INR", Total = amount + tax, TotalUSD = amount + tax,
            TaxAmount = tax, TaxAmountUSD = tax, TaxCodeId = amount == 0m ? null : "IN:cgst-sgst-18", TaxParts = parts,
            PaymentStatus = RevenuePaymentStatus.Paid
        });
    }

    private static void Filed(CompanyData data, DateTime start, DateTime end, DateTime filedOn, decimal owed) =>
        data.SalesTaxFilings.Add(new SalesTaxFiling
        {
            Id = "STF-" + (data.SalesTaxFilings.Count + 1), Frequency = SalesTaxFrequency.Monthly, PeriodStart = start, PeriodEnd = end,
            DueDate = end.AddDays(20), RegistrationIds = ["in"], Owed = owed, PaidDate = filedOn, Currency = "INR"
        });

    private static IReadOnlyList<DueDateRow> Next60Days(CompanyData data, DateTime? today = null) =>
        new DueDatesService(new GstDueDates(Rules)).Between(data, today ?? Today, (today ?? Today).AddDays(60));

    [Fact]
    public void MonthlyFiler_HasDecembersGstr3bOn20January_AndJanuarysOn20February()
    {
        var rows = Next60Days(Shop());

        Assert.Equal(
        [
            (new DateTime(2027, 1, 20), "GSTR-3B and GST payment", "December", DueDateStatus.Due, DueDateTask.File),
            (new DateTime(2027, 2, 20), "GSTR-3B and GST payment", "January", DueDateStatus.Open, DueDateTask.File),
        ], rows.Select(r => (r.Date, r.What.English, r.For.English, r.Status, r.Task)));
    }

    [Fact]
    public void AnEndedMonth_IsReady_AndOwesWhatItsReturnOwes()
    {
        var data = Shop();
        Sale(data, new DateTime(2026, 12, 21), 36_000m);

        var item = new GstDueDates(Rules).DueDates(new DueDateQuery(data, Today, Today.AddDays(60))).First(i => i.For.English == "December");

        Assert.True(item.IsReady);
        Assert.Equal(6_480m, item.Amount);
    }

    [Fact]
    public void TheRunningMonth_IsNotReady_AndHasNoAmountYet()
    {
        var item = new GstDueDates(Rules).DueDates(new DueDateQuery(Shop(), Today, Today.AddDays(60))).Single(i => i.For.English == "January");

        Assert.False(item.IsReady);
        Assert.Null(item.Amount);
    }

    [Fact]
    public void AFiledReturn_IsDoneOnTheDayItWasFiled()
    {
        var data = Shop();
        Filed(data, new DateTime(2026, 12, 1), new DateTime(2026, 12, 31), new DateTime(2027, 1, 14), 1_27_742m);

        var december = Next60Days(data).Single(r => r.For.English == "December");

        Assert.Equal(DueDateStatus.Done, december.Status);
        Assert.Equal(new DateTime(2027, 1, 14), december.DoneOn);
        Assert.Equal(1_27_742m, december.Amount);
    }

    [Fact]
    public void AReturnFiledBeforeToday_ForAnEarlierDueDate_IsLeftOut()
    {
        var data = Shop(firstSale: new DateTime(2026, 11, 3));
        Filed(data, new DateTime(2026, 11, 1), new DateTime(2026, 11, 30), new DateTime(2026, 12, 19), 1_18_430m);

        Assert.DoesNotContain(Next60Days(data), r => r.For.English == "November");
    }

    [Fact]
    public void AnUnfiledEarlierMonth_IsOverdue()
    {
        var rows = Next60Days(Shop(firstSale: new DateTime(2026, 11, 3)));

        Assert.Equal((new DateTime(2026, 12, 20), "November", DueDateStatus.Overdue), (rows[0].Date, rows[0].For.English, rows[0].Status));
    }

    // GSTN QRMP FAQ: the quarter's GSTR-3B is due on the 22nd in Maharashtra, and each of its first two months is paid by PMT-06 on the 25th.
    [Fact]
    public void QuarterlyFiler_FilesOctToDecOn22January_AndPaysJanuaryOn25February()
    {
        var rows = Next60Days(Shop(SalesTaxFrequency.Quarterly));

        Assert.Equal(
        [
            (new DateTime(2027, 1, 22), "GSTR-3B and GST payment", "Oct–Dec"),
            (new DateTime(2027, 2, 25), "PMT-06: monthly GST payment", "January"),
        ], rows.Select(r => (r.Date, r.What.English, r.For.English)));
    }

    [Fact]
    public void QuarterlyFiler_PassedPmt06Payment_IsNotCalledLate()
    {
        var rows = Next60Days(Shop(SalesTaxFrequency.Quarterly), new DateTime(2027, 3, 1));

        Assert.DoesNotContain(rows, r => r.Date == new DateTime(2027, 2, 25));
        Assert.Contains(rows, r => r.Date == new DateTime(2027, 3, 25) && r.What.English == "PMT-06: monthly GST payment");
    }

    [Fact]
    public void CompositionDealer_PaysCmp08On18January()
    {
        var row = Assert.Single(Next60Days(Shop(SalesTaxFrequency.Quarterly, "composition")));

        Assert.Equal((new DateTime(2027, 1, 18), "CMP-08: quarterly GST payment", "Oct–Dec"), (row.Date, row.What.English, row.For.English));
    }

    [Fact]
    public void ACompanyWithoutGst_HasNoGstDates()
    {
        var data = Shop();
        data.Settings.Company.SalesTaxRegistrations.Clear();

        Assert.Empty(Next60Days(data));
    }
}
