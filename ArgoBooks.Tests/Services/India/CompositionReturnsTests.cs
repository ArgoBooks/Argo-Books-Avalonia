using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;
using static ArgoBooks.Tests.Services.India.GstReturnListTests;

namespace ArgoBooks.Tests.Services.India;

/// <summary>S21: Sai Kirana Stores, a composition trader in Nashik at 1%, on Friday 15 January 2027, with April to September's CMP-08 filed.</summary>
[Collection("ExchangeRateSingleton")]
public class CompositionReturnsTests
{
    private static readonly DateTime Year = new(2026, 4, 1);

    private static readonly (string Name, string Gstin, decimal Taxable)[] Suppliers =
    [
        ("Nashik Wholesale Grocers", "27AAKFN2210C1ZT", 26_40_000m),
        ("Godavari Oil Mills", "27AABCG7781R1ZQ", 10_20_000m),
        ("Sahyadri Dairy Products", "27AAGCS5560L1ZW", 7_60_000m),
    ];

    internal static CompanyData SaiKirana(bool filed = true)
    {
        var data = Shop(SalesTaxFrequency.Quarterly, "composition");
        Sale(data, new DateTime(2026, 5, 15), 15_20_000m, "IN:composition");
        Sale(data, new DateTime(2026, 8, 14), 16_80_000m, "IN:composition");
        Sale(data, new DateTime(2026, 11, 13), 18_60_000m, "IN:composition");
        for (int i = 0; i < Suppliers.Length; i++)
        {
            var supplier = AddSupplier(data, Suppliers[i].Name, GstStatus.Registered, Suppliers[i].Gstin);
            SupplierPurchase(data, supplier, new DateTime(2026, 6 + i * 2, 10), Suppliers[i].Taxable, "IN:cgst-sgst-5");
        }

        if (filed)
        {
            FileQuarter(data, new DateTime(2026, 4, 1), new DateTime(2026, 7, 17));
            FileQuarter(data, new DateTime(2026, 7, 1), new DateTime(2026, 10, 16));
        }

        return data;
    }

    private static Supplier AddSupplier(CompanyData data, string name, GstStatus status, string? gstin = null, string country = "India")
    {
        var supplier = new Supplier
        {
            Id = $"SUP-{data.Suppliers.Count + 1:D3}", Name = name, Address = { Country = country },
            India = new SupplierIndia { GstStatus = status, Gstin = gstin }
        };
        data.Suppliers.Add(supplier);
        return supplier;
    }

    private static Expense SupplierPurchase(CompanyData data, Supplier supplier, DateTime date, decimal taxable, string code)
    {
        var parts = TaxPartMath.Compute(new TaxCodeCatalog(data, Rules).Resolve(code, date)!, taxable, amountIncludesTax: false);
        decimal tax = TaxPartMath.Tax(parts.Where(p => !p.ReverseCharge).ToList());
        var expense = new Expense
        {
            Id = "EXP-" + (data.Expenses.Count + 1), Date = date, SupplierId = supplier.Id, OriginalCurrency = "INR",
            Total = taxable + tax, TotalUSD = taxable + tax, TaxAmount = tax, TaxAmountUSD = tax, TaxCodeId = code, TaxParts = parts
        };
        data.Expenses.Add(expense);
        return expense;
    }

    private static IReadOnlyList<GstReturnEntry> Entries(CompanyData data, DateTime? today = null) =>
        GstReturnList.For(data, Reg(data), Year, today ?? Today, Rules, new GstReturnBooks());

    private static GstReturnEntry Quarter(CompanyData data, int month, DateTime? today = null) =>
        Entries(data, today).Single(e => e.Return.Rule.Id == "cmp-08" && e.Return.PeriodStart == new DateTime(month < 4 ? 2027 : 2026, month, 1));

    private static GstReturnEntry Annual(CompanyData data) =>
        Entries(data).Single(e => e.Return.Rule.Id == "gstr-4" && e.Return.PeriodStart == Year);

    private static void FileQuarter(CompanyData data, DateTime start, DateTime filedOn)
    {
        var entry = Quarter(data, start.Month, filedOn);
        var (filed, payment) = GstFilings.Record(data, entry.Registration, entry.Return, entry.Figures, new GstFilingDetails(filedOn, "AA271026001234"), rules: Rules);
        GstFilings.Add(data, filed, payment);
    }

    private static GstValue Value(decimal value, decimal cgst, decimal sgst, decimal igst = 0m) => new(value, new GstHeads(igst, cgst, sgst));

    [Fact(DisplayName = "S21: October–December's CMP-08 is 18,60,000.00 of sales with 9,300.00 CGST and 9,300.00 SGST, ₹18,600 to pay by 18 January")]
    public void Cmp08_OctoberToDecember()
    {
        var data = SaiKirana();
        var entry = Quarter(data, 10);

        var statement = CompositionReturns.Statement(data, Reg(data), entry.Return, Rules);

        Assert.Equal(Value(18_60_000m, 9_300m, 9_300m), statement.Outward);
        Assert.Equal(default, statement.Reverse);
        Assert.Equal(new GstHeads(0m, 9_300m, 9_300m), statement.Payable);
        Assert.Equal(new DateTime(2027, 1, 18), statement.Due);
        Assert.Equal(default, statement.InterestOn(Today, 18m));
        Assert.Equal((18_600m, GstAmountKind.ToPay, false), (entry.Figures.Amount, entry.Figures.AmountKind, entry.Figures.IsNil));
        Assert.Equal(GstReturnStatus.Due, entry.Status);
    }

    [Fact(DisplayName = "CGST Act s.50(1), N 13/2017-CT: CMP-08 paid 30 days late adds 18% a year on each head, ₹137.59 each")]
    public void Cmp08_InterestAtEighteenPercent()
    {
        var data = SaiKirana();
        var statement = CompositionReturns.Statement(data, Reg(data), Quarter(data, 10).Return, Rules);

        Assert.Equal(new GstHeads(0m, 137.59m, 137.59m), statement.InterestOn(new DateTime(2027, 2, 17), 18m));
        Assert.Equal(18m, Quarter(data, 10).Return.Rule.InterestPercent);
    }

    [Fact(DisplayName = "S21: the page's CMP-08 copy keeps the value, each head and the cash paid, so a filed quarter reads back as filed")]
    public void Cmp08_FiledCopy_ReadsBackAsFiled()
    {
        var data = SaiKirana();
        var first = Quarter(data, 4);

        Assert.True(first.IsFiled);
        Assert.Equal(7_600m * 2, first.FiledAmount);
        var copy = CompositionReturns.AsFiled(first.Filed!, 1m)!;
        Assert.Equal(Value(15_20_000m, 7_600m, 7_600m), copy.Outward);
        Assert.Empty(first.Changes);
    }

    [Fact(DisplayName = "S21: GSTR-4 for 2026-27 lists 4A by GSTIN at 5%, the four quarters and 1% sales of 50,60,000.00 so far")]
    public void Gstr4_TheYearSoFar()
    {
        var data = SaiKirana();
        var entry = Annual(data);

        var annual = CompositionReturns.Annual(data, Reg(data), entry.Return, Today, Rules);

        Assert.Equal(new DateTime(2027, 6, 30), annual.Due);
        Assert.Equal(
        [
            (Gstr4Table.Registered, "27AAKFN2210C1ZT", 5m, Value(26_40_000m, 66_000m, 66_000m)),
            (Gstr4Table.Registered, "27AABCG7781R1ZQ", 5m, Value(10_20_000m, 25_500m, 25_500m)),
            (Gstr4Table.Registered, "27AAGCS5560L1ZW", 5m, Value(7_60_000m, 19_000m, 19_000m)),
        ], annual.Purchases.Select(p => (p.Table, p.Gstin, p.Rate, p.Amount)));
        Assert.Equal(
        [
            (Gstr4QuarterState.Filed, Value(15_20_000m, 7_600m, 7_600m)),
            (Gstr4QuarterState.Filed, Value(16_80_000m, 8_400m, 8_400m)),
            (Gstr4QuarterState.Books, Value(18_60_000m, 9_300m, 9_300m)),
            (Gstr4QuarterState.NotYet, default(GstValue)),
        ], annual.Quarters.Select(q => (q.State, q.Outward)));
        var sales = Assert.Single(annual.Sales);
        Assert.Equal((1m, Value(50_60_000m, 25_300m, 25_300m)), (sales.Rate, sales.Amount));
        Assert.Equal((GstAmountKind.None, (decimal?)null), (entry.Figures.AmountKind, entry.Figures.Amount));
        Assert.Equal(GstReturnStatus.Open, entry.Status);
    }

    [Fact(DisplayName = "CGST Rules r.7: a trader pays the levy on taxable sales only, while row 1 still counts exempt sales")]
    public void Trader_ExemptSalesCountInRowOneButPayNoLevy()
    {
        var data = Shop(SalesTaxFrequency.Quarterly, "composition");
        Sale(data, new DateTime(2026, 11, 2), 1_00_000m, "IN:composition");
        Sale(data, new DateTime(2026, 11, 9), 50_000m, "IN:exempt");

        var statement = CompositionReturns.Statement(data, Reg(data), Quarter(data, 10).Return, Rules);
        var annual = CompositionReturns.Annual(data, Reg(data), Annual(data).Return, Today, Rules);

        Assert.Equal((Value(1_50_000m, 500m, 500m), 50_000m), (statement.Outward, statement.Exempt));
        Assert.Equal([(1m, Value(1_00_000m, 500m, 500m)), (0m, Value(50_000m, 0m, 0m))], annual.Sales.Select(s => (s.Rate, s.Amount)));
    }

    [Theory(DisplayName = "CGST Rules r.7 (N 50/2020-CT): manufacturers 0.5% and restaurants 2.5% of all sales in the state, s.10(2A) services 3% each")]
    [InlineData("manufacturer", 750)]
    [InlineData("restaurant", 3_750)]
    [InlineData("services", 4_500)]
    public void OtherKinds_PayTheLevyOnExemptSalesToo(string kind, int eachHead)
    {
        var data = Shop(SalesTaxFrequency.Quarterly, "composition");
        Reg(data).SchemeOption = kind;
        Sale(data, new DateTime(2026, 11, 2), 1_00_000m, "IN:composition");
        Sale(data, new DateTime(2026, 11, 9), 50_000m, "IN:exempt");

        var statement = CompositionReturns.Statement(data, Reg(data), Quarter(data, 10).Return, Rules);

        Assert.Equal(new GstHeads(0m, eachHead, eachHead), statement.Outward.Tax);
    }

    [Fact(DisplayName = "CMP-08 row 2 and GSTR-4 4B to 4D: reverse charge from a registered and an unregistered supplier and services from abroad")]
    public void ReverseCharge_GoesInRowTwoAndTableFour()
    {
        var data = Shop(SalesTaxFrequency.Quarterly, "composition");
        Sale(data, new DateTime(2026, 10, 5), 2_00_000m, "IN:composition");
        var transporter = AddSupplier(data, "Deccan Roadways", GstStatus.Registered, "27AAHFD3390K1Z6");
        var advocate = AddSupplier(data, "Adv. Kiran Pawar", GstStatus.Unregistered);
        var software = AddSupplier(data, "Cloudly Inc", GstStatus.Overseas, country: "United States");
        SupplierPurchase(data, transporter, new DateTime(2026, 10, 12), 20_000m, "IN:reverse-charge-cgst-sgst");
        SupplierPurchase(data, advocate, new DateTime(2026, 11, 3), 10_000m, "IN:reverse-charge-cgst-sgst");
        SupplierPurchase(data, software, new DateTime(2026, 12, 1), 5_000m, "IN:import-services-igst-18");
        SupplierPurchase(data, advocate, new DateTime(2026, 12, 4), 3_000m, "IN:exempt");

        var entry = Quarter(data, 10);
        var statement = CompositionReturns.Statement(data, Reg(data), entry.Return, Rules);
        var annual = CompositionReturns.Annual(data, Reg(data), Annual(data).Return, Today, Rules);

        Assert.Equal(Value(35_000m, 2_700m, 2_700m, 900m), statement.Reverse);
        Assert.Equal(2_000m + 6_300m, entry.Figures.Amount);
        Assert.Equal(
        [
            (Gstr4Table.RegisteredReverse, true, 18m, Value(20_000m, 1_800m, 1_800m)),
            (Gstr4Table.Unregistered, true, 18m, Value(10_000m, 900m, 900m)),
            (Gstr4Table.Unregistered, false, 0m, Value(3_000m, 0m, 0m)),
            (Gstr4Table.ImportedServices, true, 18m, Value(5_000m, 0m, 0m, 900m)),
        ], annual.Purchases.Select(p => (p.Table, p.ReverseCharge, p.Rate, p.Amount)));
    }

    [Fact(DisplayName = "GSTR-4 4A needs the supplier's GSTIN, so a purchase with GST from a supplier without one is left out and counted")]
    public void PurchaseWithGst_FromASupplierWithoutGstin_IsCounted()
    {
        var data = Shop(SalesTaxFrequency.Quarterly, "composition");
        var supplier = AddSupplier(data, "Local Traders", GstStatus.Registered);
        SupplierPurchase(data, supplier, new DateTime(2026, 9, 3), 10_000m, "IN:cgst-sgst-18");

        var annual = CompositionReturns.Annual(data, Reg(data), Annual(data).Return, Today, Rules);

        Assert.Empty(annual.Purchases);
        Assert.Equal(1, annual.WithoutGstin);
    }

    [Fact(DisplayName = "GSTN SMS FAQ: a quarter with no sales and no reverse charge is a nil CMP-08 that can go by SMS")]
    public void EmptyQuarter_IsNil()
    {
        var data = Shop(SalesTaxFrequency.Quarterly, "composition");
        Sale(data, new DateTime(2026, 5, 2), 1_000m, "IN:composition");

        var entry = Quarter(data, 10);

        Assert.True(entry.Figures.IsNil);
        Assert.Equal(GstReturnStatus.Nil, entry.Status);
        Assert.True(entry.CanFileBySms);
    }

    [Fact(DisplayName = "N 21/2021-CT: GSTR-4's lower late fee is for a year with nil central tax")]
    public void Gstr4_IsNilWhenNoTaxIsPayable()
    {
        var data = Shop(SalesTaxFrequency.Quarterly, "composition");
        Sale(data, new DateTime(2026, 5, 2), 40_000m, "IN:exempt");

        Assert.True(Annual(data).Figures.IsNil);

        Sale(data, new DateTime(2026, 5, 3), 1_000m, "IN:composition");
        Assert.False(Annual(data).Figures.IsNil);
    }

    [Fact(DisplayName = "S9: issued credit notes reduce the sales, drafts don't, and one past the section 34(2) cut-off gives back no GST turnover")]
    public void CreditNotes_ReduceTheSales_UnlessPastTheCutOff()
    {
        var data = IndiaSampleBooks.Books();
        var reg = data.Settings.Company.SalesTaxRegistrations[0];
        var invoice = SentInvoice(data, new DateTime(2026, 12, 8), 1_38_000m);

        var draft = Note(data, invoice, new DateTime(2026, 12, 20));
        CorrectionNotes.AddDraft(data, draft);
        Assert.Equal(1_38_000m, CompositionReturns.SalesBetween(data, reg, new DateTime(2026, 12, 1), new DateTime(2026, 12, 31), Rules).Total);

        CorrectionNotes.Issue(data, invoice, Note(data, invoice, new DateTime(2026, 12, 22)));
        Assert.Equal(1_20_000m, CompositionReturns.SalesBetween(data, reg, new DateTime(2026, 12, 1), new DateTime(2026, 12, 31), Rules).Total);

        CorrectionNotes.Issue(data, invoice, Note(data, invoice, new DateTime(2027, 12, 1)));
        Assert.Equal(0m, CompositionReturns.SalesBetween(data, reg, new DateTime(2027, 12, 1), new DateTime(2027, 12, 31), Rules).Total);
    }

    private static Invoice SentInvoice(CompanyData data, DateTime date, decimal taxable)
    {
        var line = new LineItem { Description = "Office chairs", Quantity = 1, UnitPrice = taxable, TaxCodeId = "IN:cgst-sgst-18", HsnCode = "9401", GstRate = 18m };
        var parts = TaxPartMath.Compute(new TaxCodeCatalog(data, Rules).Resolve("IN:cgst-sgst-18", date)!, taxable, amountIncludesTax: false);
        var tax = TaxPartMath.Tax(parts);
        var invoice = IndiaSampleBooks.Invoice("INV/26-27/0412", IndiaSampleBooks.Cafe, taxable + tax, line);
        invoice.IssueDate = date;
        invoice.TaxAmount = tax;
        invoice.TaxParts = parts;
        invoice.Status = InvoiceStatus.Sent;
        invoice.Series = new SeriesNumber { Kind = DocumentKind.TaxInvoice, Year = 2026, Number = 412 };
        invoice.India = new InvoiceIndia { Kind = DocumentKind.TaxInvoice };
        data.Invoices.Add(invoice);
        InvoiceSendService.BookRevenue(invoice, data);
        return invoice;
    }

    private static CorrectionNote Note(CompanyData data, Invoice invoice, DateTime date)
    {
        var note = CorrectionNotes.Start(data, invoice, DocumentKind.CreditNote, date);
        note.Lines[0].Taxable = 18_000m;
        CorrectionNotes.Figure(data, invoice, note, roundToRupees: true, Rules);
        return note;
    }
}
