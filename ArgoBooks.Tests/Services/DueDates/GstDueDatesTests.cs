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

    private static bool Is3b(DueDateRow row) => row.What.English == "GSTR-3B and GST payment";

    private static void GstFiled(CompanyData data, string returnId, DateTime start, DateTime end, DateTime filedOn) =>
        (data.GstFiledReturns ??= []).Add(new GstFiledReturn
        {
            Id = "GST-" + (data.GstFiledReturns.Count + 1), ReturnId = returnId, Name = returnId.ToUpperInvariant(), RegistrationId = "in",
            PeriodStart = start, PeriodEnd = end, FiledOn = filedOn
        });

    // GSTN: GSTR-1 is due on the 11th and GSTR-3B on the 20th of the next month; December's GSTR-1, still to file on 15 January, is overdue.
    [Fact]
    public void MonthlyFiler_HasGstr1On11th_AndGstr3bOn20th()
    {
        var rows = Next60Days(Shop());

        Assert.Equal(
        [
            (new DateTime(2027, 1, 11), "GSTR-1", "December", DueDateStatus.Overdue, DueDateTask.File),
            (new DateTime(2027, 1, 20), "GSTR-3B and GST payment", "December", DueDateStatus.Due, DueDateTask.File),
            (new DateTime(2027, 2, 11), "GSTR-1", "January", DueDateStatus.Open, DueDateTask.File),
            (new DateTime(2027, 2, 20), "GSTR-3B and GST payment", "January", DueDateStatus.Open, DueDateTask.File),
        ], rows.Select(r => (r.Date, r.What.English, r.For.English, r.Status, r.Task)));
    }

    [Fact]
    public void AnEndedMonth_IsReady_AndOwesWhatItsReturnOwes()
    {
        var data = Shop();
        Sale(data, new DateTime(2026, 12, 21), 36_000m);

        var items = new GstDueDates(Rules).DueDates(new DueDateQuery(data, Today, Today.AddDays(60))).Where(i => i.For.English == "December").ToList();

        var gstr3b = items.Single(i => i.What.English == "GSTR-3B and GST payment");
        Assert.True(gstr3b.IsReady);
        Assert.Equal(6_480m, gstr3b.Amount);
        Assert.Null(items.Single(i => i.What.English == "GSTR-1").Amount);
    }

    [Fact]
    public void TheRunningMonth_IsNotReady_AndHasNoAmountYet()
    {
        var items = new GstDueDates(Rules).DueDates(new DueDateQuery(Shop(), Today, Today.AddDays(60))).Where(i => i.For.English == "January").ToList();

        Assert.Equal(2, items.Count);
        Assert.All(items, i => Assert.False(i.IsReady));
        Assert.All(items, i => Assert.Null(i.Amount));
    }

    [Fact]
    public void AFiledReturn_IsDoneOnTheDayItWasFiled()
    {
        var data = Shop();
        Filed(data, new DateTime(2026, 12, 1), new DateTime(2026, 12, 31), new DateTime(2027, 1, 14), 1_27_742m);

        var december = Next60Days(data).Single(r => r.For.English == "December" && Is3b(r));

        Assert.Equal(DueDateStatus.Done, december.Status);
        Assert.Equal(new DateTime(2027, 1, 14), december.DoneOn);
        Assert.Equal(1_27_742m, december.Amount);
    }

    [Fact]
    public void AGstr1MarkedFiledOnTheGstReturnsPage_IsDone()
    {
        var data = Shop();
        GstFiled(data, "gstr-1", new DateTime(2027, 1, 1), new DateTime(2027, 1, 31), new DateTime(2027, 2, 9));

        var january = Next60Days(data).Single(r => r.For.English == "January" && r.What.English == "GSTR-1");

        Assert.Equal((DueDateStatus.Done, new DateTime(2027, 2, 9)), (january.Status, january.DoneOn));
    }

    [Fact]
    public void AReturnFiledBeforeToday_ForAnEarlierDueDate_IsLeftOut()
    {
        var data = Shop(firstSale: new DateTime(2026, 11, 3));
        Filed(data, new DateTime(2026, 11, 1), new DateTime(2026, 11, 30), new DateTime(2026, 12, 19), 1_18_430m);
        GstFiled(data, "gstr-1", new DateTime(2026, 11, 1), new DateTime(2026, 11, 30), new DateTime(2026, 12, 10));

        Assert.DoesNotContain(Next60Days(data), r => r.For.English == "November");
    }

    [Fact]
    public void AnUnfiledEarlierMonth_IsOverdue()
    {
        var rows = Next60Days(Shop(firstSale: new DateTime(2026, 11, 3)));

        Assert.Equal(
        [
            (new DateTime(2026, 12, 11), "GSTR-1", "November", DueDateStatus.Overdue),
            (new DateTime(2026, 12, 20), "GSTR-3B and GST payment", "November", DueDateStatus.Overdue),
        ], rows.Take(2).Select(r => (r.Date, r.What.English, r.For.English, r.Status)));
    }

    // GSTN QRMP FAQ: the quarter's GSTR-1 is due on the 13th and GSTR-3B on the 22nd in Maharashtra; the IFF and PMT-06 for its first two months fall on the 13th and 25th.
    [Fact]
    public void QuarterlyFiler_FilesOctToDec_AndHasJanuarysIffAndPmt06()
    {
        var rows = Next60Days(Shop(SalesTaxFrequency.Quarterly));

        Assert.Equal(
        [
            (new DateTime(2027, 1, 13), "GSTR-1", "Oct–Dec", DueDateTask.File),
            (new DateTime(2027, 1, 22), "GSTR-3B and GST payment", "Oct–Dec", DueDateTask.File),
            (new DateTime(2027, 2, 13), "IFF: invoices to businesses (optional)", "January", DueDateTask.File),
            (new DateTime(2027, 2, 25), "PMT-06: monthly GST payment", "January", DueDateTask.Pay),
        ], rows.Select(r => (r.Date, r.What.English, r.For.English, r.Task)));
    }

    [Fact]
    public void QuarterlyFiler_PassedIff_AndPmt06WithNothingToPay_AreLeftOut()
    {
        var rows = Next60Days(Shop(SalesTaxFrequency.Quarterly), new DateTime(2027, 3, 1));

        Assert.DoesNotContain(rows, r => r.Date == new DateTime(2027, 2, 13) || r.Date == new DateTime(2027, 2, 25) || r.Date == new DateTime(2027, 3, 25));
    }

    [Fact]
    public void QuarterlyFiler_UnpaidPmt06WithTaxToPay_IsOverdue()
    {
        var data = Shop(SalesTaxFrequency.Quarterly);
        Sale(data, new DateTime(2027, 1, 12), 10_000m);

        var pmt06 = Next60Days(data, new DateTime(2027, 3, 1)).Single(r => r.Date == new DateTime(2027, 2, 25));

        Assert.Equal((DueDateStatus.Overdue, 1_800m, DueDateTask.Pay), (pmt06.Status, pmt06.Amount, pmt06.Task));
    }

    [Fact]
    public void CompositionDealer_PaysCmp08On18January()
    {
        var row = Assert.Single(Next60Days(Shop(SalesTaxFrequency.Quarterly, "composition")));

        Assert.Equal((new DateTime(2027, 1, 18), "CMP-08: quarterly GST payment", "Oct–Dec"), (row.Date, row.What.English, row.For.English));
    }

    // CGST rule 80: GSTR-9 is due on 31 December after the year, for turnover above ₹2 crore.
    [Fact]
    public void ABusinessAboveTwoCrore_HasGstr9On31December()
    {
        var data = Shop(firstSale: new DateTime(2025, 6, 2));
        Sale(data, new DateTime(2025, 7, 2), 2_50_00_000m);

        var gstr9 = new DueDatesService(new GstDueDates(Rules)).Between(data, new DateTime(2026, 12, 1), new DateTime(2026, 12, 31))
            .Single(r => r.What.English == "GSTR-9: annual return");

        Assert.Equal((new DateTime(2026, 12, 31), "2025-26", DueDateTask.File), (gstr9.Date, gstr9.For.English is "{0}" ? (string)gstr9.For.Args[0] : gstr9.For.English, gstr9.Task));
    }

    [Fact]
    public void ACompanyWithoutGst_HasNoGstDates()
    {
        var data = Shop();
        data.Settings.Company.SalesTaxRegistrations.Clear();

        Assert.Empty(Next60Days(data));
    }
}
