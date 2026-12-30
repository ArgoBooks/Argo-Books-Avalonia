using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.India;

/// <summary>The GST Returns page's list for the sample shop in Pune (India design, section 3 and S14) on Friday 15 January 2027.</summary>
[Collection("ExchangeRateSingleton")]
public class GstReturnListTests
{
    internal static readonly SalesTaxRulesService Rules = SalesTaxTestRules.Service("IN");
    internal static readonly DateTime Today = new(2027, 1, 15);
    private static readonly DateTime Year = new(2026, 4, 1);
    private const string Gstin = "27AKXPD4821M1ZM";

    internal static CompanyData Shop(SalesTaxFrequency frequency = SalesTaxFrequency.Monthly, string method = "regular")
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "India";
        data.Settings.Company.ProvinceState = "Maharashtra";
        data.Settings.Localization.Currency = "INR";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "in", Country = "IN", AgencyId = GstReturnList.AgencyId, Number = Gstin, Frequency = frequency, YearStartMonth = 4,
            FilingMethodId = method, SchemeOption = method == "composition" ? "trader" : null, IsHome = true
        });
        return data;
    }

    internal static TaxRegistration Reg(CompanyData data) => data.Settings.Company.SalesTaxRegistrations[0];

    private static List<RecordedTaxPart> Parts(CompanyData data, string codeId, decimal amount, DateTime date) =>
        TaxPartMath.Compute(new TaxCodeCatalog(data, Rules).Resolve(codeId, date)!, amount, amountIncludesTax: false);

    internal static Revenue Sale(CompanyData data, DateTime date, decimal amount, string codeId = "IN:cgst-sgst-18")
    {
        List<RecordedTaxPart> parts = Parts(data, codeId, amount, date);
        decimal tax = TaxPartMath.Tax(parts);
        var sale = new Revenue
        {
            Id = "REV-" + (data.Revenues.Count + 1), Date = date, OriginalCurrency = "INR", Total = amount + tax, TotalUSD = amount + tax,
            TaxAmount = tax, TaxAmountUSD = tax, TaxCodeId = codeId, TaxParts = parts, PaymentStatus = RevenuePaymentStatus.Paid
        };
        data.Revenues.Add(sale);
        return sale;
    }

    internal static void Purchase(CompanyData data, DateTime date, decimal amount, string codeId)
    {
        List<RecordedTaxPart> parts = Parts(data, codeId, amount, date);
        decimal tax = TaxPartMath.Tax(parts);
        data.Expenses.Add(new Expense
        {
            Id = "EXP-" + (data.Expenses.Count + 1), Date = date, OriginalCurrency = "INR", Total = amount + tax, TotalUSD = amount + tax,
            TaxAmount = tax, TaxAmountUSD = tax, TaxCodeId = codeId, TaxParts = parts
        });
    }

    /// <summary>December 2026 as section 3 gives it: ₹47,160 IGST and ₹84,445 each of CGST and SGST on sales; ₹99,108 of credit with ₹10,800 of reverse charge.</summary>
    internal static CompanyData December()
    {
        var data = Shop();
        Sale(data, new DateTime(2026, 12, 4), 8_00_000m);
        Sale(data, new DateTime(2026, 12, 9), 4_97_800m, "IN:cgst-sgst-5");
        Sale(data, new DateTime(2026, 12, 18), 2_62_000m, "IN:igst-18").SupplyPlace = new SupplyPlace { Country = "IN", Region = "GA" };
        Purchase(data, new DateTime(2026, 12, 3), 2_60_600m, "IN:cgst-sgst-18");
        Purchase(data, new DateTime(2026, 12, 10), 2_30_000m, "IN:igst-18");
        Purchase(data, new DateTime(2026, 12, 15), 60_000m, "IN:reverse-charge-cgst-sgst");
        return data;
    }

    private static IReadOnlyList<GstReturnEntry> List(CompanyData data, DateTime? today = null, DateTime? year = null) =>
        GstReturnList.For(data, Reg(data), year ?? Year, today ?? Today, Rules, new GstReturnBooks());

    private static GstReturnEntry Entry(IReadOnlyList<GstReturnEntry> list, string returnId, int month, int year = 2026) =>
        list.Single(e => e.Return.Rule.Id == returnId && e.Return.PeriodStart == new DateTime(year, month, 1));

    private static void File(CompanyData data, GstReturnEntry entry, DateTime filedOn)
    {
        var (filed, payment) = GstFilings.Record(data, entry.Registration, entry.Return, entry.Figures, new GstFilingDetails(filedOn, "AA2712260012345"), rules: Rules);
        GstFilings.Add(data, filed, payment);
    }

    [Fact(DisplayName = "S20: credit pays IGST, CGST, SGST in section 49's order; ₹99,108 of credit and ₹1,27,742 in cash with reverse charge")]
    public void Settle_SectionThreeDecember()
    {
        var settled = GstSettlement.Settle(new GstHeads(47_160m, 84_445m, 84_445m), new GstHeads(41_400m, 28_854m, 28_854m));

        Assert.Equal(new GstHeads(5_760m, 55_591m, 55_591m), settled.Cash);
        Assert.Equal(99_108m, settled.CreditUsed.Total);
        Assert.Equal(1_27_742m, settled.Cash.Total + 10_800m);
    }

    [Fact]
    public void Settle_SpareIgstCreditPaysCgstThenSgst_AndSpareCgstCreditPaysIgst()
    {
        var spareIgst = GstSettlement.Settle(new GstHeads(1_000m, 500m, 500m), new GstHeads(1_800m, 0m, 0m));
        var spareCgst = GstSettlement.Settle(new GstHeads(1_000m, 500m, 500m), new GstHeads(0m, 900m, 0m));

        Assert.Equal(new GstHeads(0m, 0m, 200m), spareIgst.Cash);
        Assert.Equal(new GstHeads(0m, 0m, 0m), spareIgst.CreditLeft);
        Assert.Equal(new GstHeads(600m, 0m, 500m), spareCgst.Cash);
    }

    [Fact(DisplayName = "S14: December's GSTR-1 shows ₹2,16,050 on sales")]
    public void Gstr1_TaxOnSales()
    {
        var gstr1 = Entry(List(December()), "gstr-1", 12);

        Assert.Equal(2_16_050m, gstr1.Figures.Amount);
        Assert.Equal(GstAmountKind.OnSales, gstr1.Figures.AmountKind);
        Assert.Equal(15_59_800m, gstr1.Figures.Lines.Single(l => l.Key == "sales.taxable").Amount);
        Assert.Equal(3, gstr1.Figures.Lines.Count(l => l.IsDocument));
        Assert.False(gstr1.Figures.IsNil);
    }

    [Fact(DisplayName = "S14 and S20: December's GSTR-3B is due on 20 January with ₹1,27,742 to pay and ₹99,108 of credit")]
    public void Gstr3b_ToPay()
    {
        var gstr3b = Entry(List(December()), "gstr-3b", 12);

        Assert.Equal((GstReturnStatus.Due, new DateTime(2027, 1, 20)), (gstr3b.Status, gstr3b.Return.Due));
        Assert.Equal(1_27_742m, gstr3b.Figures.Amount);
        Assert.Equal(99_108m, gstr3b.Figures.Credit);
        Assert.Equal(10_800m, gstr3b.Figures.Lines.Where(l => l.Key.StartsWith("reverse.", StringComparison.Ordinal)).Sum(l => l.Amount));
        Assert.True(gstr3b.CanMarkFiled);
    }

    [Fact(DisplayName = "S14: on 15 January, November is filed, December's GSTR-1 is filed with 1 change, GSTR-2B is ready and GSTR-3B is due")]
    public void Statuses_On15January()
    {
        var data = December();
        Sale(data, new DateTime(2026, 11, 3), 1_00_000m);
        var before = List(data);
        File(data, Entry(before, "gstr-1", 11), new DateTime(2026, 12, 10));
        File(data, Entry(before, "gstr-3b", 11), new DateTime(2026, 12, 19));
        File(data, Entry(before, "gstr-1", 12), new DateTime(2027, 1, 10));
        Sale(data, new DateTime(2026, 12, 28), 10_000m);

        var list = List(data);

        Assert.Equal(
        [
            ("gstr-1", 11, GstReturnStatus.Filed), ("gstr-2b", 11, GstReturnStatus.Ready), ("gstr-3b", 11, GstReturnStatus.Filed),
            ("gstr-1", 12, GstReturnStatus.Filed), ("gstr-2b", 12, GstReturnStatus.Ready), ("gstr-3b", 12, GstReturnStatus.Due),
        ], list.OrderBy(e => e.Return.PeriodStart).ThenBy(e => e.Return.Due).Select(e => (e.Return.Rule.Id, e.Return.PeriodStart.Month, e.Status)));
        var december = Entry(list, "gstr-1", 12);
        Assert.Equal(1, december.ChangeCount);
        Assert.Equal(GstChangeKind.Added, december.Changes.First().Kind);
        Assert.Equal(new DateTime(2027, 1, 10), december.FiledOn);
        Assert.Equal(0, Entry(list, "gstr-1", 11).ChangeCount);
    }

    [Fact]
    public void Groups_NewestMonthFirst_ThenAnnual()
    {
        var data = December();
        Sale(data, new DateTime(2026, 11, 3), 5_50_00_000m);

        var groups = GstReturnList.Groups(List(data), Reg(data));

        Assert.Equal([new DateTime(2026, 12, 1), new DateTime(2026, 11, 1), new DateTime(2026, 4, 1)], groups.Select(g => g.Start));
        Assert.True(groups[^1].IsAnnual);
        Assert.Equal(["gstr-9", "gstr-9c"], groups[^1].Entries.Select(e => e.Return.Rule.Id));
        Assert.Equal(GstReturnStatus.Open, groups[^1].Entries[0].Status);
        Assert.Equal(["gstr-1", "gstr-2b", "gstr-3b"], groups[0].Entries.Select(e => e.Return.Rule.Id));
    }

    [Fact(DisplayName = "S14: GSTR-9 shows only above ₹2 crore of turnover")]
    public void Gstr9_OnlyAboveTwoCrore()
    {
        Assert.DoesNotContain(List(December()), e => e.Return.Rule.Id == "gstr-9");
    }

    [Fact(DisplayName = "S24: a month with nothing in it is a nil GSTR-3B that can be filed by SMS before its due date")]
    public void NilMonth_FilesBySms()
    {
        var data = Shop();
        Sale(data, new DateTime(2026, 11, 3), 1_00_000m);

        var list = List(data);
        var gstr3b = Entry(list, "gstr-3b", 12);
        var gstr1 = Entry(list, "gstr-1", 12);

        Assert.Equal(GstReturnStatus.Nil, gstr3b.Status);
        Assert.True(gstr3b.CanFileBySms);
        Assert.Equal((GstReturnStatus.Overdue, 4, 80m), (gstr1.Status, gstr1.DaysLate, gstr1.LateFee));
        Assert.False(gstr1.CanFileBySms);
    }

    [Fact]
    public void APurchaseWithCredit_IsNotANilGstr3b()
    {
        var data = Shop();
        Sale(data, new DateTime(2026, 11, 3), 1_00_000m);
        Purchase(data, new DateTime(2026, 12, 3), 10_000m, "IN:cgst-sgst-18");

        var list = List(data);

        Assert.Equal(GstReturnStatus.Due, Entry(list, "gstr-3b", 12).Status);
        Assert.Equal(GstReturnStatus.Overdue, Entry(list, "gstr-1", 12).Status);
        Assert.True(Entry(list, "gstr-1", 12).Figures.IsNil);
    }

    [Theory(DisplayName = "Section 13 item 9: GSTN's SMS format, NIL <R1|3B|C8> <GSTIN> <MMYYYY>, a quarter named by its last month")]
    [InlineData("gstr-3b", "2026-05-31", "NIL 3B 27AKXPD4821M1ZM 052026")]
    [InlineData("gstr-1", "2026-06-30", "NIL R1 27AKXPD4821M1ZM 062026")]
    [InlineData("cmp-08", "2026-12-31", "NIL C8 27AKXPD4821M1ZM 122026")]
    [InlineData("iff", "2026-05-31", null)]
    [InlineData("gstr-9", "2026-03-31", null)]
    public void NilSms_Message(string returnId, string periodEnd, string? message)
    {
        Assert.Equal(message, GstNilSms.Message(returnId, Gstin, DateTime.Parse(periodEnd, System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal(message == null ? null : "CNF " + message.Split(' ')[1], GstNilSms.Confirmation(returnId));
    }

    [Fact(DisplayName = "N 19/2021-CT: an unfiled November runs up ₹50 a day, GSTR-1 from 11 December and GSTR-3B from 20 December")]
    public void Overdue_LateFeeSoFar()
    {
        var data = Shop();
        Sale(data, new DateTime(2026, 11, 3), 1_00_000m);

        var list = List(data);

        Assert.Equal((GstReturnStatus.Overdue, 35, 1_750m), (Entry(list, "gstr-1", 11).Status, Entry(list, "gstr-1", 11).DaysLate, Entry(list, "gstr-1", 11).LateFee));
        Assert.Equal((26, 1_300m), (Entry(list, "gstr-3b", 11).DaysLate, Entry(list, "gstr-3b", 11).LateFee));
    }

    [Fact]
    public void MarkingGstr3bFiled_RecordsThePaymentThatLocksThePeriod_AndRemovingTakesBoth()
    {
        var data = December();
        var gstr3b = Entry(List(data), "gstr-3b", 12);

        var (filed, payment) = GstFilings.Record(data, gstr3b.Registration, gstr3b.Return, gstr3b.Figures,
            new GstFilingDetails(new DateTime(2027, 1, 19), "AA271226001", "27011900012345"), rules: Rules);
        GstFilings.Add(data, filed, payment);

        Assert.Equal("GST-001", filed.Id);
        var recorded = Assert.Single(data.SalesTaxFilings);
        Assert.Equal((1_27_742m, new DateTime(2027, 1, 19), "27011900012345"), (recorded.Owed!.Value, recorded.PaidDate, recorded.ConfirmationNumber));
        Assert.Equal(recorded.Id, filed.SalesTaxFilingId);
        Assert.True(FiledPeriodLock.IsLocked(data, new DateTime(2026, 12, 9)));
        var now = Entry(List(data), "gstr-3b", 12);
        Assert.Equal((GstReturnStatus.Filed, 1_27_742m), (now.Status, now.FiledAmount));

        GstFilings.Remove(data, filed, payment);

        Assert.Null(data.GstFiledReturns);
        Assert.Empty(data.SalesTaxFilings);
    }

    [Fact]
    public void APaymentRecordedOnTheSalesTaxPage_CountsTheGstr3bAsFiled()
    {
        var data = December();
        data.SalesTaxFilings.Add(new SalesTaxFiling
        {
            Id = "STX-001", Frequency = SalesTaxFrequency.Monthly, PeriodStart = new DateTime(2026, 12, 1), PeriodEnd = new DateTime(2026, 12, 31),
            RegistrationIds = ["in"], Owed = 1_27_742m, PaidDate = new DateTime(2027, 1, 18), Currency = "INR"
        });

        var gstr3b = Entry(List(data), "gstr-3b", 12);

        Assert.Equal((GstReturnStatus.Filed, new DateTime(2027, 1, 18)), (gstr3b.Status, gstr3b.FiledOn));
        Assert.False(gstr3b.CanMarkFiled);
    }

    [Fact]
    public void ChangesSinceFiled_CountDocumentsAddedRemovedAndChanged()
    {
        var data = December();
        File(data, Entry(List(data), "gstr-1", 12), new DateTime(2027, 1, 10));

        data.Revenues[0].TaxParts = Parts(data, "IN:cgst-sgst-18", 7_90_000m, data.Revenues[0].Date);
        data.Revenues.RemoveAt(2);
        Sale(data, new DateTime(2026, 12, 30), 5_000m).Id = "REV-9";

        var changes = Entry(List(data), "gstr-1", 12).Changes.Where(c => c.IsDocument).ToList();

        Assert.Equal([GstChangeKind.Changed, GstChangeKind.Added, GstChangeKind.Removed], changes.Select(c => c.Kind));
        Assert.Equal((1_44_000m, 1_42_200m), (changes[0].Filed!.Value, changes[0].Now!.Value));
    }

    [Fact(DisplayName = "S14: a quarterly filer's quarter has optional IFF rows and PMT-06 payments for its first two months, nil when nothing is owed")]
    public void QuarterlyFiler_QuarterGroup()
    {
        var data = Shop(SalesTaxFrequency.Quarterly);
        Sale(data, new DateTime(2026, 10, 5), 1_00_000m);

        var list = List(data);
        var quarter = Assert.Single(GstReturnList.Groups(list, Reg(data)));

        Assert.Equal((new DateTime(2026, 10, 1), new DateTime(2026, 12, 31)), (quarter.Start, quarter.End));
        Assert.Equal(
        [
            ("iff", 10, GstReturnStatus.NotFiled), ("pmt-06", 10, GstReturnStatus.Overdue), ("iff", 11, GstReturnStatus.NotFiled),
            ("pmt-06", 11, GstReturnStatus.Nil), ("gstr-1", 10, GstReturnStatus.Overdue), ("gstr-3b", 10, GstReturnStatus.Due),
        ], quarter.Entries.Where(e => !e.IsStatement).Select(e => (e.Return.Rule.Id, e.Return.PeriodStart.Month, e.Status)));
        Assert.Null(Entry(list, "pmt-06", 10).LateFee);
        Assert.Equal(18_000m, Entry(list, "pmt-06", 10).Figures.Amount);
        Assert.Equal(new DateTime(2027, 1, 22), Entry(list, "gstr-3b", 10).Return.Due);
    }

    [Fact]
    public void AnIffPastItsDueDate_IsNotFiled_EvenWithSomethingToFix()
    {
        var data = IndiaSampleBooks.Books();
        Reg(data).Frequency = SalesTaxFrequency.Quarterly;
        data.Customers.Add(new Customer { Id = "CUS-SHAH", Name = "Shah Traders", India = new CustomerIndia { GstStatus = GstStatus.Registered } });
        var invoice = Gstr1SampleBooks.Sale(data, 1, 4, "CUS-SHAH", IndiaSampleBooks.Line(data, IndiaSampleBooks.Chair, 1));
        invoice.IssueDate = new DateTime(2026, 10, 4);
        data.Revenues.Add(new Revenue { Id = "REV-1", Date = invoice.IssueDate, InvoiceId = invoice.Id, OriginalCurrency = "INR", Total = invoice.Total, TotalUSD = invoice.Total });

        var open = Entry(List(data, new DateTime(2026, 11, 10)), "iff", 10);
        var expired = Entry(List(data, new DateTime(2026, 11, 20)), "iff", 10);

        Assert.Equal(GstReturnStatus.NeedsFixing, open.Status);
        Assert.Equal((GstReturnStatus.NotFiled, false), (expired.Status, expired.CanMarkFiled));
        Assert.DoesNotContain(GstReturnList.StillToFile(data, Reg(data), new DateTime(2026, 11, 20), Rules, new GstReturnBooks()), e => e.Return.Rule.Id == "iff");
    }

    [Fact]
    public void Pmt06Paid_ComesOffTheQuartersGstr3b()
    {
        var data = Shop(SalesTaxFrequency.Quarterly);
        Sale(data, new DateTime(2026, 10, 5), 1_00_000m);
        Sale(data, new DateTime(2026, 12, 5), 50_000m);
        File(data, Entry(List(data), "pmt-06", 10), new DateTime(2026, 11, 20));

        var gstr3b = Entry(List(data), "gstr-3b", 10);

        Assert.Equal(9_000m, gstr3b.Figures.Amount);
        Assert.Equal(18_000m, gstr3b.Figures.Lines.Single(l => l.Key == "paid.pmt06").Amount);
        Assert.True(Assert.Single(data.SalesTaxFilings).PaidAhead);
    }

    [Fact(DisplayName = "S21: a composition dealer pays CMP-08 on 18 January and files GSTR-4 for the year")]
    public void Composition_Cmp08AndGstr4()
    {
        var data = Shop(SalesTaxFrequency.Quarterly, "composition");
        Sale(data, new DateTime(2026, 11, 5), 2_00_000m, "IN:composition");

        var groups = GstReturnList.Groups(List(data), Reg(data));

        var cmp08 = Assert.Single(groups[0].Entries);
        Assert.Equal(("cmp-08", GstReturnStatus.Due, new DateTime(2027, 1, 18), 2_000m), (cmp08.Return.Rule.Id, cmp08.Status, cmp08.Return.Due, cmp08.Figures.Amount));
        var gstr4 = Assert.Single(groups[1].Entries);
        Assert.Equal(("gstr-4", GstReturnStatus.Open, new DateTime(2027, 6, 30)), (gstr4.Return.Rule.Id, gstr4.Status, gstr4.Return.Due));
    }

    [Fact(DisplayName = "S14: last year's filed GSTR-9 shows in the annual band, while a filed month of last year stays in last year")]
    public void AFiledAnnualReturnOfTheYearBefore_ShowsInTheAnnualBand()
    {
        var data = December();
        data.GstFiledReturns =
        [
            new GstFiledReturn { Id = "GST-001", ReturnId = "gstr-9", Name = "GSTR-9", RegistrationId = "in", PeriodStart = new DateTime(2025, 4, 1),
                PeriodEnd = new DateTime(2026, 3, 31), DueDate = new DateTime(2026, 12, 31), FiledOn = new DateTime(2026, 12, 22) },
            new GstFiledReturn { Id = "GST-002", ReturnId = "gstr-1", Name = "GSTR-1", RegistrationId = "in", PeriodStart = new DateTime(2026, 3, 1),
                PeriodEnd = new DateTime(2026, 3, 31), DueDate = new DateTime(2026, 4, 11), FiledOn = new DateTime(2026, 4, 10) },
        ];

        var annual = GstReturnList.Groups(List(data), Reg(data))[^1];

        Assert.True(annual.IsAnnual);
        var gstr9 = Assert.Single(annual.Entries);
        Assert.Equal(("gstr-9", GstReturnStatus.Filed, new DateTime(2025, 4, 1)), (gstr9.Return.Rule.Id, gstr9.Status, gstr9.Return.PeriodStart));
        Assert.DoesNotContain(List(data), e => e.Return.Rule.Id == "gstr-1" && e.Return.PeriodStart.Year == 2026 && e.Return.PeriodStart.Month == 3);
    }

    [Fact]
    public void Years_FromTheFirstRecordToToday_NewestFirst()
    {
        var data = Shop();
        Sale(data, new DateTime(2025, 2, 3), 1_000m);

        Assert.Equal([new DateTime(2026, 4, 1), new DateTime(2025, 4, 1), new DateTime(2024, 4, 1)], GstReturnList.Years(data, Today));
    }

    [Fact]
    public void ARegisteredBuilder_TakesThePlaceOfTheBooksFigures()
    {
        var books = new GstReturnBooks();
        books.Register("gstr-1", q => new GstReturnFigures { Amount = 42m, AmountKind = GstAmountKind.OnSales });
        var data = December();

        var gstr1 = GstReturnList.For(data, Reg(data), Year, Today, Rules, books).Single(e => e.Return.Rule.Id == "gstr-1");

        Assert.Equal(42m, gstr1.Figures.Amount);
    }
}

/// <summary>Filed GST returns survive a save and a reopen, and a company that never filed one writes no file for them.</summary>
public class GstFiledReturnsPersistenceTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"argo-gst-{Guid.NewGuid():N}.argo");
    private readonly List<string> _temps = [];

    private static FileService Service() => new(new CompressionService(), new FooterService(), new EncryptionService());

    private async Task<string> Open(FileService service)
    {
        string temp = await service.OpenCompanyAsync(_file);
        _temps.Add(temp);
        return temp;
    }

    [Fact]
    public async Task FiledReturns_SurviveASaveAndReopen_AndNoneWritesNoFile()
    {
        FileService service = Service();
        await service.CreateCompanyAsync(_file, "GST Co");
        string temp = await Open(service);
        string path = Path.Combine(temp, "gstFiledReturns.json");
        CompanyData data = await service.LoadCompanyDataAsync(temp);
        Assert.Null(data.GstFiledReturns);

        data.GstFiledReturns =
        [
            new GstFiledReturn
            {
                Id = "GST-001", ReturnId = "gstr-1", Name = "GSTR-1", RegistrationId = "in", PeriodStart = new DateTime(2026, 12, 1),
                PeriodEnd = new DateTime(2026, 12, 31), FiledOn = new DateTime(2027, 1, 10), Arn = "AA2712260012345", Amount = 2_16_050m,
                Lines =
                [
                    new GstFiledLine
                    {
                        Key = "doc:REV-1", Label = "INV-0042", Amount = 1_44_000m, Taxable = 8_00_000m, Document = true,
                        Facts = new GstFiledFacts { Table = "4A", Number = "INV-0042", Date = new DateTime(2026, 12, 4), PlaceOfSupply = "27" }
                    }
                ]
            }
        ];
        await service.SaveCompanyDataAsync(temp, data);
        await service.SaveCompanyAsync(_file, temp);
        Assert.True(File.Exists(path));

        FileService reopened = Service();
        CompanyData loaded = await reopened.LoadCompanyDataAsync(await Open(reopened));
        GstFiledReturn filed = Assert.Single(loaded.GstFiledReturns!);
        Assert.Equal(("AA2712260012345", 2_16_050m, 8_00_000m), (filed.Arn, filed.Amount!.Value, filed.Lines[0].Taxable!.Value));
        Assert.Equal(("INV-0042", new DateTime(2026, 12, 4)), (filed.Lines[0].Facts!.Number, filed.Lines[0].Facts!.Date!.Value));

        data.GstFiledReturns = null;
        await service.SaveCompanyDataAsync(temp, data);
        Assert.False(File.Exists(path));
    }

    public void Dispose()
    {
        foreach (string temp in _temps)
        {
            try { Directory.Delete(temp, recursive: true); } catch { /* best effort */ }
        }

        try { File.Delete(_file); } catch { /* best effort */ }

        GC.SuppressFinalize(this);
    }
}
