using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Assets;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.SalesTax;
using ClosedXML.Excel;
using Xunit;
using static ArgoBooks.Tests.Services.India.IndiaSampleBooks;
using Rules = ArgoBooks.Tests.Services.India.GstReturnListTests;

namespace ArgoBooks.Tests.Services.India;

/// <summary>The sample shop's 2025-26 as GSTR-9 sees it (India design, S22), with each month's GSTR-1 and GSTR-3B filed in turn.</summary>
internal static class Gstr9Sample
{
    public static readonly DateTime Year = new(2025, 4, 1);
    public static readonly DateTime YearEnd = new(2026, 3, 31);
    public static readonly DateTime Today = new(2026, 12, 29);

    public const string Kothari = Gstr1SampleBooks.Kothari;
    public const string WalkIn = Gstr1SampleBooks.WalkIn;
    public const string Wholesaler = "SUP-BLR";
    public const string Local = "SUP-PUNE";
    public const string Accountants = "SUP-JOSHI";
    public const string Landlord = "SUP-LANDLORD";
    public const string Advocate = "SUP-ADVOCATE";

    public static CompanyData Books(bool file = true)
    {
        var data = IndiaSampleBooks.Books();
        data.Customers.Add(new Customer
        {
            Id = Kothari, Name = "Kothari Developers LLP", TaxNumber = "27AAKFK3302L1ZA",
            Address = new Address { Street = "Baner Road", City = "Pune", State = "MH", ZipCode = "411045", Country = "India" }
        });
        data.Customers.Add(new Customer { Id = WalkIn, Name = "Walk-in customer", Address = new Address { City = "Pune", State = "MH", Country = "India" } });
        data.Suppliers.Add(new Supplier { Id = Wholesaler, Name = "Bengaluru Furniture Wholesale" });
        data.Suppliers.Add(new Supplier { Id = Local, Name = "Pune Timber Mart" });
        data.Suppliers.Add(new Supplier { Id = Accountants, Name = "Joshi & Associates" });
        data.Suppliers.Add(new Supplier { Id = Landlord, Name = "Suresh Bhosale", India = new SupplierIndia { ReverseCharge = ReverseChargeSupply.ShopRent } });
        data.Suppliers.Add(new Supplier { Id = Advocate, Name = "Adv. Kiran Pawar", India = new SupplierIndia { ReverseCharge = ReverseChargeSupply.LegalServices } });

        int number = 1;
        for (int m = 0; m < 12; m++)
        {
            DateTime month = Year.AddMonths(m);
            DateTime On(int day) => month.AddDays(day - 1);

            Sell(data, number++, On(10), WalkIn, m == 11
                ? [Line(data, Table, 15), Line(data, Chair, 50), Line(data, Fitting, 1, 40_000m)]
                : [Line(data, Table, 15), Line(data, Chair, 50)]);
            if (m < 8)
                Sell(data, number++, On(10), WalkIn, Line(data, Curtain, 80, 1_250m, "IN:cgst-sgst-5"));
            Sell(data, number++, On(12), Ravi, Line(data, Table, 2, code: "IN:igst-18"), Line(data, Chair, 10, code: "IN:igst-18"),
                Line(data, Fitting, 1, 10_000m, "IN:igst-18"));
            var kothari = Sell(data, number++, On(14), Kothari, Line(data, Table, 10), Line(data, Chair, 50), Line(data, Fitting, 1, 10_000m));
            Sell(data, number++, On(16), Goa, Line(data, Table, 4, code: "IN:igst-18"), Line(data, Chair, 7, code: "IN:igst-18"),
                Line(data, Fitting, 1, 3_200m, "IN:igst-18"));
            if (m is 5 or 10)
                CreditNote(data, kothari, On(20));

            ReverseCharge(data, On(1), Landlord, "Shop rent", 45_000m);
            ReverseCharge(data, On(1), Advocate, "Legal fees", 15_000m);
            Gstr3bSample.Purchase(data, On(5), 2_00_000m, "IN:igst-18", Wholesaler);
            Gstr3bSample.Purchase(data, On(5), 80_000m, "IN:igst-5", Wholesaler);
            if (m < 10)
                Gstr3bSample.Purchase(data, On(6), 2_00_000m, "IN:cgst-sgst-18", Local);
            if (m < 8)
                Gstr3bSample.Purchase(data, On(7), 2_00_000m, "IN:cgst-sgst-5", Local);
            if (m < 7)
            {
                var fees = Gstr3bSample.Purchase(data, On(8), 40_000m, "IN:cgst-sgst-18", Accountants);
                fees.Description = "Accounting fees";
                fees.LineItems = [new LineItem { Description = "Accounting services", Quantity = 1, UnitPrice = 40_000m, HsnCode = "998222", TaxCodeId = "IN:cgst-sgst-18" }];
            }
        }

        if (file)
            File(data);
        return data;
    }

    public static TaxRegistration Reg(CompanyData data) => IndiaCompany.GstRegistration(data)!;

    public static IReadOnlyList<ScheduledReturn> Schedule(CompanyData data, DateTime from, DateTime to) =>
        SalesTaxReturnSchedule.EndingBetween(data, Reg(data), from, to, Rules.Rules);

    public static ScheduledReturn Annual(CompanyData data) => Schedule(data, YearEnd, YearEnd).Single(r => r.Rule.Id == Gstr9.ReturnId);

    public static Gstr9Return Build(CompanyData data) => Gstr9.Build(new GstReturnQuery(data, Reg(data), Annual(data), Rules.Rules));

    /// <summary>Files each month's GSTR-1 on the 11th and GSTR-3B on the 20th of the month after, in order.</summary>
    public static void File(CompanyData data, DateTime? from = null, DateTime? to = null)
    {
        var reg = Reg(data);
        foreach (var period in Schedule(data, from ?? Year, to ?? YearEnd).Where(r => r.Rule.Id is Gstr1.ReturnId or Gstr3b.ReturnId)
                     .OrderBy(r => r.PeriodStart).ThenBy(r => r.Rule.Id == Gstr1.ReturnId ? 0 : 1))
        {
            var query = new GstReturnQuery(data, reg, period, Rules.Rules);
            bool sales = period.Rule.Id == Gstr1.ReturnId;
            var figures = sales ? Gstr1.Figures(query) : Gstr3b.Figures(query);
            var (filed, payment) = GstFilings.Record(data, reg, period, figures,
                new GstFilingDetails(period.PeriodEnd.AddDays(sales ? 11 : 20), "AA2725260012345", sales ? null : "CPIN1"), rules: Rules.Rules);
            GstFilings.Add(data, filed, payment);
        }
    }

    /// <summary>Records the books' GSTR-1 of a month, as they are now, as amendments filed on the given day.</summary>
    public static void Amend(CompanyData data, DateTime month, DateTime filedOn)
    {
        var reg = Reg(data);
        var period = Schedule(data, month, month.AddMonths(1).AddDays(-1)).Single(r => r.Rule.Id == Gstr1.ReturnId);
        var figures = Gstr1.Figures(new GstReturnQuery(data, reg, period, Rules.Rules));
        var (copy, _) = GstFilings.Record(data, reg, period, figures, new GstFilingDetails(filedOn), rules: Rules.Rules);
        copy.ReturnId = Gstr1Amendments.AmendedId;
        copy.CreatedAt = data.GstFiledReturns!.Max(f => f.CreatedAt).AddMinutes(1);
        GstFilings.Add(data, copy, null);
    }

    public static Invoice Sell(CompanyData data, int number, DateTime date, string customerId, params LineItem[] lines)
    {
        decimal total = lines.Sum(l => Math.Round(l.Subtotal * (1m + (IndiaInvoices.RateInCode(l.TaxCodeId) ?? 0m) / 100m), 2));
        var invoice = Invoice($"INV/25-26/{number:D4}", customerId, total, lines);
        invoice.IssueDate = date;
        invoice.DueDate = date.AddDays(15);
        invoice.Status = InvoiceStatus.Sent;
        invoice.Series = new SeriesNumber { Kind = DocumentKind.TaxInvoice, Year = 2025, Number = number };
        data.Invoices.Add(invoice);
        InvoiceSendService.CreateRevenueFromInvoice(invoice, data);
        var catalog = new TaxCodeCatalog(data, Rules.Rules);
        var sale = data.Revenues[^1];
        sale.TaxParts = [.. lines.GroupBy(l => l.TaxCodeId!)
            .SelectMany(g => TaxPartMath.Compute(catalog.Resolve(g.Key, date)!, g.Sum(l => l.Subtotal), amountIncludesTax: false))];
        sale.TaxAmount = TaxPartMath.Tax(sale.TaxParts);
        return invoice;
    }

    public static Invoice Sale(CompanyData data, string customerId, int month, int year) =>
        data.Invoices.Single(i => i.CustomerId == customerId && i.IssueDate.Month == month && i.IssueDate.Year == year);

    /// <summary>A credit note of ₹1,20,000 and ₹21,600 GST to Kothari: a table, 12 chairs and ₹5,200 of fitting.</summary>
    private static void CreditNote(CompanyData data, Invoice invoice, DateTime date)
    {
        int number = (data.CorrectionNotes?.Count ?? 0) + 1;
        (data.CorrectionNotes ??= []).Add(new CorrectionNote
        {
            Id = $"CN/25-26/{number:D4}", Number = $"CN/25-26/{number:D4}", Kind = DocumentKind.CreditNote, Date = date,
            InvoiceId = invoice.Id, CustomerId = Kothari, Status = CorrectionNoteStatus.Issued,
            Series = new SeriesNumber { Kind = DocumentKind.CreditNote, Year = 2025, Number = number },
            Lines =
            [
                new CorrectionNoteLine { LineIndex = 0, Hsn = "9403", GstUnit = "NOS", GstRate = 18m, TaxCodeId = "IN:cgst-sgst-18", Quantity = 1, Taxable = 38_000m },
                new CorrectionNoteLine { LineIndex = 1, Hsn = "9401", GstUnit = "NOS", GstRate = 18m, TaxCodeId = "IN:cgst-sgst-18", Quantity = 12, Taxable = 76_800m },
                new CorrectionNoteLine { LineIndex = 2, Hsn = "9987", GstRate = 18m, TaxCodeId = "IN:cgst-sgst-18", Taxable = 5_200m }
            ],
            Taxable = 1_20_000m, Tax = 21_600m, Total = 1_41_600m
        });
    }

    private static void ReverseCharge(CompanyData data, DateTime date, string supplierId, string description, decimal amount)
    {
        var expense = new Expense { Id = "EXP-" + (data.Expenses.Count + 1), Date = date, PaidDate = date, OriginalCurrency = "INR" };
        data.Expenses.Add(expense);
        Gstr3bSample.ReverseCharge(expense, data, supplierId, description, amount);
    }
}

[Collection("ExchangeRateSingleton")]
public class Gstr9Tests
{
    private static Gstr9Amounts Amounts(decimal taxable, decimal igst, decimal cgst, decimal sgst) => new(taxable, new GstHeads(igst, cgst, sgst));

    private static Gstr9Amounts Tax(decimal igst, decimal cgst, decimal sgst) => new(0m, new GstHeads(igst, cgst, sgst));

    [Fact(DisplayName = "S22: 2025-26's sales from the filed GSTR-1s and GSTR-3Bs: 4A, 4B, 4G, 4I, 4N and ₹2,40,00,000 of turnover")]
    public void Sales_FromTheFiledReturns()
    {
        var ret = Gstr9Sample.Build(Gstr9Sample.Books());

        Assert.Equal(Amounts(1_33_20_000m, 3_24_000m, 9_84_800m, 9_84_800m), ret.Row("4A").Filed);
        Assert.Equal(Amounts(1_09_20_000m, 4_32_000m, 7_66_800m, 7_66_800m), ret.Row("4B").Filed);
        Assert.Equal(Amounts(7_20_000m, 0m, 64_800m, 64_800m), ret.Row("4G").Filed);
        Assert.Equal(Amounts(-2_40_000m, 0m, -21_600m, -21_600m), ret.Row("4I").Filed);
        Assert.Equal(Amounts(2_47_20_000m, 7_56_000m, 17_94_800m, 17_94_800m), ret.Row("4N").Filed);
        Assert.Equal(2_40_00_000m, ret.Turnover);
        Assert.Equal(["4A", "4B", "4G", "4H", "4I", "4M", "4N"], ret.Rows.Keys.Where(k => k.StartsWith('4')).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(ret.Rows.Values, r => r.Differs);
        Assert.False(ret.UsesBooks);
        Assert.False(ret.Pending);
    }

    [Fact(DisplayName = "S22: credit by kind: 6A ₹4,80,000 IGST and ₹3,10,000 each of CGST and SGST, made of inputs, input services and 6C reverse charge")]
    public void Credit_ByKind()
    {
        var ret = Gstr9Sample.Build(Gstr9Sample.Books());

        Assert.Equal(Tax(4_80_000m, 3_10_000m, 3_10_000m), ret.Row("6A").Filed);
        Assert.Equal(Tax(4_80_000m, 2_20_000m, 2_20_000m), ret.Row("6B:inputs").Filed);
        Assert.Equal(Tax(0m, 25_200m, 25_200m), ret.Row("6B:services").Filed);
        Assert.Equal(Tax(0m, 64_800m, 64_800m), ret.Row("6C:services").Filed);
        Assert.Equal(ret.Row("6A").Filed, ret.Row("6O").Filed);
        Assert.True(ret.Row("6J").IsEmpty);
        Assert.Equal(ret.Row("6O").Filed, ret.Row("7J").Filed);
        Assert.Equal(Tax(4_80_000m, 2_45_200m, 2_45_200m), ret.Row("8B").Filed);
        Assert.True(ret.Row("8A").IsEmpty);
    }

    [Fact(DisplayName = "S22: Part IV pays IGST ₹4,80,000 and CGST and SGST ₹3,10,000 each with credit, the rest in cash")]
    public void TaxPaid_FromTheFiledGstr3bs()
    {
        var ret = Gstr9Sample.Build(Gstr9Sample.Books());

        Assert.Equal(new Gstr9Payment(7_56_000m, 2_76_000m, 4_80_000m, 0m, 0m), ret.Paid.Igst);
        Assert.Equal(new Gstr9Payment(17_94_800m, 14_84_800m, 0m, 3_10_000m, 0m), ret.Paid.Cgst);
        Assert.Equal(new Gstr9Payment(17_94_800m, 14_84_800m, 0m, 0m, 3_10_000m), ret.Paid.Sgst);
        Assert.True(ret.Paid.SameAs(ret.PaidInBooks));
    }

    [Theory(DisplayName = "Table 9 spends credit in the order GstSettlement.Settle does")]
    [InlineData(47_160, 84_445, 84_445, 41_400, 28_854, 28_854)]
    [InlineData(10_000, 5_000, 5_000, 30_000, 0, 0)]
    [InlineData(50_000, 1_000, 1_000, 0, 20_000, 40_000)]
    [InlineData(0, 0, 0, 5_000, 5_000, 5_000)]
    public void Pay_MatchesSettle(int igst, int cgst, int sgst, int igstCredit, int cgstCredit, int sgstCredit)
    {
        var owed = new GstHeads(igst, cgst, sgst);
        var credit = new GstHeads(igstCredit, cgstCredit, sgstCredit);

        var paid = Gstr9.Pay(owed, credit, new GstHeads(0m, 900m, 900m));
        var settled = GstSettlement.Settle(owed, credit);

        Assert.Equal(settled.Cash + new GstHeads(0m, 900m, 900m), new GstHeads(paid.Igst.Cash, paid.Cgst.Cash, paid.Sgst.Cash));
        Assert.Equal(settled.CreditUsed, new GstHeads(paid.Igst.FromIgst + paid.Cgst.FromIgst + paid.Sgst.FromIgst,
            paid.Igst.FromCgst + paid.Cgst.FromCgst + paid.Sgst.FromCgst, paid.Igst.FromSgst + paid.Cgst.FromSgst + paid.Sgst.FromSgst));
        Assert.Equal(owed.Cgst + 900m, paid.Cgst.Payable);
    }

    [Fact(DisplayName = "S22: a sale added to a filed month shows both figures: Filed as reported, Books as the books are now")]
    public void ASaleAfterFiling_ShowsBothFigures()
    {
        var data = Gstr9Sample.Books();
        Gstr9Sample.Sell(data, 900, new DateTime(2026, 2, 25), Gstr9Sample.WalkIn, Line(data, Lamp, 10));

        var ret = Gstr9Sample.Build(data);

        var row = ret.Row("4A");
        Assert.True(row.Differs);
        Assert.Equal(Amounts(1_33_20_000m, 3_24_000m, 9_84_800m, 9_84_800m), row.Filed);
        Assert.Equal(Amounts(1_33_52_000m, 3_24_000m, 9_87_680m, 9_87_680m), row.Books);
        Assert.Equal(2_40_00_000m, ret.Turnover);
        Assert.False(ret.Row("4B").Differs);
    }

    [Fact(DisplayName = "S22: months not filed through Argo Books come from the books, so Filed and Books agree")]
    public void UnfiledMonths_ComeFromTheBooks()
    {
        var ret = Gstr9Sample.Build(Gstr9Sample.Books(file: false));

        Assert.True(ret.UsesBooks);
        Assert.Equal(Amounts(2_47_20_000m, 7_56_000m, 17_94_800m, 17_94_800m), ret.Row("4N").Filed);
        Assert.Equal(Tax(4_80_000m, 3_10_000m, 3_10_000m), ret.Row("6A").Filed);
        Assert.DoesNotContain(ret.Rows.Values, r => r.Differs);
        Assert.Equal(new Gstr9Payment(7_56_000m, 2_76_000m, 4_80_000m, 0m, 0m), ret.Paid.Igst);
    }

    [Fact(DisplayName = "Instructions to tables 4 and 10: an amendment in the year's own GSTR-1s goes in 4K or 4L; one in May 2026 goes in table 10, with its tax in 14")]
    public void Amendments_GoIn4KAnd4L_OrPartV()
    {
        var data = Gstr9Sample.Books();
        var january = Gstr9Sample.Sale(data, Gstr9Sample.Kothari, 1, 2026);
        january.LineItems[2].UnitPrice = 4_000m;
        Gstr9Sample.Amend(data, new DateTime(2026, 1, 1), new DateTime(2026, 3, 11));
        var february = Gstr9Sample.Sale(data, Goa, 2, 2026);
        february.LineItems[2].UnitPrice = 23_200m;
        Gstr9Sample.Amend(data, new DateTime(2026, 2, 1), new DateTime(2026, 5, 11));

        var ret = Gstr9Sample.Build(data);

        Assert.Equal(Amounts(1_09_20_000m, 4_32_000m, 7_66_800m, 7_66_800m), ret.Row("4B").Filed);
        Assert.Equal(Amounts(-6_000m, 0m, -540m, -540m), ret.Row("4L").Filed);
        Assert.Equal(Amounts(20_000m, 3_600m, 0m, 0m), ret.Row("10").Filed);
        Assert.Equal(Tax(3_600m, 0m, 0m), ret.Row("14").Filed);
        Assert.Equal(Amounts(2_47_14_000m, 7_56_000m, 17_94_260m, 17_94_260m), ret.Row("4N").Filed);
        Assert.DoesNotContain(ret.Rows.Values, r => r.Differs);
    }

    [Fact(DisplayName = "An amendment filed after 30 November of the next year is left out")]
    public void AmendmentsAfterNovember_AreLeftOut()
    {
        var data = Gstr9Sample.Books();
        Gstr9Sample.Sale(data, Goa, 2, 2026).LineItems[2].UnitPrice = 23_200m;
        Gstr9Sample.Amend(data, new DateTime(2026, 2, 1), new DateTime(2026, 12, 11));

        var ret = Gstr9Sample.Build(data);

        Assert.True(ret.Row("10").IsEmpty);
        Assert.Equal(Amounts(1_09_20_000m, 4_32_000m, 7_66_800m, 7_66_800m), ret.Row("4B").Filed);
        Assert.Equal(Amounts(1_09_40_000m, 4_35_600m, 7_66_800m, 7_66_800m), ret.Row("4B").Books);
    }

    [Fact(DisplayName = "Table 12: credit on a December bill still unpaid 180 days on is taken back in June 2026's GSTR-3B")]
    public void UnpaidBill_TakenBackNextYear()
    {
        var data = Gstr9Sample.Books(file: false);
        var bill = Gstr3bSample.Purchase(data, new DateTime(2025, 12, 15), 1_00_000m, "IN:cgst-sgst-18", Gstr9Sample.Local, "PTM/1188");
        bill.DueDate = new DateTime(2026, 1, 14);
        Gstr9Sample.File(data);

        var ret = Gstr9Sample.Build(data);

        Assert.Equal(Tax(4_80_000m, 2_29_000m, 2_29_000m), ret.Row("6B:inputs").Filed);
        Assert.Equal(Tax(0m, 9_000m, 9_000m), ret.Row("12").Filed);
        Assert.True(ret.Row("7A").IsEmpty);
    }

    [Fact(DisplayName = "6B: a purchase recorded as an asset is capital goods")]
    public void AnAssetPurchase_IsCapitalGoods()
    {
        var data = Gstr9Sample.Books();
        var van = data.Expenses.First(e => e.TaxCodeId == "IN:igst-18");
        data.Assets.Add(new FixedAsset { Id = "AST-1", Name = "Delivery van", ExpenseId = van.Id });

        var ret = Gstr9Sample.Build(data);

        Assert.Equal(Tax(36_000m, 0m, 0m), ret.Row("6B:capital").Filed);
        Assert.Equal(Tax(4_44_000m, 2_20_000m, 2_20_000m), ret.Row("6B:inputs").Filed);
    }

    [Fact(DisplayName = "Table 17 lists the year's sales by HSN, unit and rate")]
    public void Hsn_FromTheYearsSales()
    {
        var ret = Gstr9Sample.Build(Gstr9Sample.Books());

        Assert.Equal(["6303", "9401", "9403", "9987"], ret.Hsn.Select(h => h.Hsn).Distinct());
        var curtains = Assert.Single(ret.Hsn, h => h.Hsn == "6303");
        Assert.Equal(("NOS", 640m, 5m, 8_00_000m), (curtains.Unit, curtains.Quantity, curtains.Rate, curtains.Taxable));
        Assert.Equal(2_40_00_000m, ret.Hsn.Sum(h => h.Taxable));
    }

    [Fact(DisplayName = "The filed copy keeps each row other than the totals and table 9, and gives them back as filed")]
    public void Figures_KeepTheRows_AndComeBackAsFiled()
    {
        var data = Gstr9Sample.Books();
        var ret = Gstr9Sample.Build(data);
        var figures = Gstr9.FiguresOf(ret);

        Assert.Contains(figures.Lines, l => l is { Key: "4A.taxable", Amount: 1_33_20_000m });
        Assert.Contains(figures.Lines, l => l is { Key: "9.cgst.cash", Amount: 14_84_800m });
        Assert.DoesNotContain(figures.Lines, l => l.Key.StartsWith("4N.", StringComparison.Ordinal));
        Assert.Equal(GstAmountKind.None, figures.AmountKind);
        Assert.False(figures.IsNil);

        var (filed, _) = GstFilings.Record(data, Gstr9Sample.Reg(data), Gstr9Sample.Annual(data), figures, new GstFilingDetails(new DateTime(2026, 12, 29)),
            rules: Rules.Rules);
        GstFilings.Add(data, filed, null);
        Gstr9Sample.Sell(data, 900, new DateTime(2026, 3, 25), Gstr9Sample.WalkIn, Line(data, Lamp, 10));

        var asFiled = Gstr9.AsFiled(Gstr9Sample.Build(data), filed);

        Assert.Equal(ret.Row("4N").Filed, asFiled.Row("4N").Filed);
        Assert.Equal(ret.Turnover, asFiled.Turnover);
        Assert.True(asFiled.Paid.SameAs(ret.Paid));
        Assert.True(asFiled.Row("4A").Differs);
        Assert.Equal(new DateTime(2026, 12, 29), asFiled.FiledOn);
    }

    [Fact(DisplayName = "S14: the GST Returns page lists GSTR-9 for 2025-26 with its figures and no GSTR-9C under ₹5 crore")]
    public void TheReturnsPage_ListsGstr9()
    {
        var data = Gstr9Sample.Books();

        var list = GstReturnList.For(data, Gstr9Sample.Reg(data), Gstr9Sample.Year, Gstr9Sample.Today, Rules.Rules, new GstReturnBooks());

        var entry = Assert.Single(list, e => e.Return.Rule.Id == Gstr9.ReturnId);
        Assert.Equal((new DateTime(2026, 12, 31), GstReturnStatus.Due), (entry.Return.Due, entry.Status));
        Assert.Contains(entry.Figures.Lines, l => l is { Key: "4B.taxable", Amount: 1_09_20_000m });
        Assert.DoesNotContain(list, e => e.Return.Rule.Id == Gstr9.ReconciliationId);
    }

    [Fact(DisplayName = "A year with no sales, credit or tax is a nil GSTR-9")]
    public void AnEmptyYear_IsNil()
    {
        var data = IndiaSampleBooks.Books();

        var ret = Gstr9Sample.Build(data);

        Assert.True(ret.IsNil);
        Assert.True(Gstr9.FiguresOf(ret).IsNil);
    }

    [Fact(DisplayName = "The Excel download follows GSTN's offline tool: its sheets, rows in the form's order and Central tax first")]
    public void Workbook_FollowsTheOfflineTool()
    {
        var ret = Gstr9Sample.Build(Gstr9Sample.Books());

        using var stream = new MemoryStream(Gstr9Workbook.Write(ret, "Copy each sheet's rows into GSTN's GSTR-9 offline tool."));
        using var workbook = new XLWorkbook(stream);

        Assert.Equal(["Home", "4 Outward", "5 Outward", "6 ITC availed", "7 ITC Rev", "8 Other ITC", "9 Tax Paid", "10 PY trans in current FY",
            "14 Differential tax", "17 HSN Outward"], workbook.Worksheets.Select(s => s.Name));
        var home = workbook.Worksheet("Home");
        Assert.Equal((IndiaSampleBooks.Gstin, "2025-26"), (home.Cell(1, 2).GetString(), home.Cell(2, 2).GetString()));

        var outward = workbook.Worksheet("4 Outward");
        Assert.Equal(["Table", "Nature of supplies", "Taxable value", "Central tax", "State/UT tax", "Integrated tax", "Cess"],
            outward.Row(1).CellsUsed().Select(c => c.GetString()));
        Assert.Equal(Gstr9.SalesRows, outward.Column(1).CellsUsed().Skip(1).Select(c => c.GetString()));
        var a = outward.Row(2);
        Assert.Equal(("4A", 1_33_20_000m, 9_84_800m, 9_84_800m, 3_24_000m), (a.Cell(1).GetString(), a.Cell(3).GetValue<decimal>(), a.Cell(4).GetValue<decimal>(),
            a.Cell(5).GetValue<decimal>(), a.Cell(6).GetValue<decimal>()));
        Assert.Equal(("4I", 2_40_000m, 21_600m), (outward.Row(11).Cell(1).GetString(), outward.Row(11).Cell(3).GetValue<decimal>(), outward.Row(11).Cell(4).GetValue<decimal>()));
        Assert.Equal(("4M", -2_40_000m), (outward.Row(15).Cell(1).GetString(), outward.Row(15).Cell(3).GetValue<decimal>()));

        var credit = workbook.Worksheet("6 ITC availed");
        var services = credit.RowsUsed().Single(r => r.Cell(1).GetString() == "6B" && r.Cell(3).GetString() == "Input Services");
        Assert.Equal(25_200m, services.Cell(4).GetValue<decimal>());
        var portal = workbook.Worksheet("8 Other ITC").RowsUsed().Single(r => r.Cell(1).GetString() == "8A");
        Assert.True(portal.Cell(3).IsEmpty());

        var paid = workbook.Worksheet("9 Tax Paid").Row(4);
        Assert.Equal(("State/UT tax", 17_94_800m, 14_84_800m, 0m, 3_10_000m, 0m), (paid.Cell(1).GetString(), paid.Cell(2).GetValue<decimal>(),
            paid.Cell(3).GetValue<decimal>(), paid.Cell(4).GetValue<decimal>(), paid.Cell(5).GetValue<decimal>(), paid.Cell(6).GetValue<decimal>()));

        var hsn = workbook.Worksheet("17 HSN Outward");
        Assert.Equal(ret.Hsn.Count + 1, hsn.RowsUsed().Count());
    }

    [Fact(DisplayName = "GSTN's offline tool manual: rows the form marks (−) go in the Excel as amounts above zero, as the tool subtracts them itself")]
    public void Workbook_SubtractedRows_AreAboveZero()
    {
        var data = Gstr9Sample.Books();
        Gstr9Sample.Sale(data, Gstr9Sample.Kothari, 1, 2026).LineItems[2].UnitPrice = 4_000m;
        Gstr9Sample.Amend(data, new DateTime(2026, 1, 1), new DateTime(2026, 3, 11));
        Gstr9Sample.Sale(data, Goa, 2, 2026).LineItems[2].UnitPrice = 1_200m;
        Gstr9Sample.Amend(data, new DateTime(2026, 2, 1), new DateTime(2026, 5, 11));
        var ret = Gstr9Sample.Build(data);

        using var stream = new MemoryStream(Gstr9Workbook.Write(ret, "Guide"));
        using var workbook = new XLWorkbook(stream);

        Assert.Equal(Amounts(-6_000m, 0m, -540m, -540m), ret.Row("4L").Filed);
        var outward = workbook.Worksheet("4 Outward").RowsUsed().ToDictionary(r => r.Cell(1).GetString());
        Assert.Equal((6_000m, 540m, 540m), (outward["4L"].Cell(3).GetValue<decimal>(), outward["4L"].Cell(4).GetValue<decimal>(), outward["4L"].Cell(5).GetValue<decimal>()));
        Assert.Equal(-2_46_000m, outward["4M"].Cell(3).GetValue<decimal>());
        Assert.Equal(Amounts(-2_000m, -360m, 0m, 0m), ret.Row("11").Filed);
        var reduced = workbook.Worksheet("10 PY trans in current FY").RowsUsed().Single(r => r.Cell(1).GetString() == "11");
        Assert.Equal((2_000m, 360m), (reduced.Cell(3).GetValue<decimal>(), reduced.Cell(6).GetValue<decimal>()));
    }

    [Fact(DisplayName = "GSTN's offline tool manual: table 17 takes units from the tool's list, such as NOS-NUMBERS, and none for a service code")]
    public void Workbook_HsnUnits_FollowTheTool()
    {
        var ret = Gstr9Sample.Build(Gstr9Sample.Books());

        using var stream = new MemoryStream(Gstr9Workbook.Write(ret, "Guide"));
        using var workbook = new XLWorkbook(stream);

        var rows = workbook.Worksheet("17 HSN Outward").RowsUsed().Skip(1).ToList();
        var curtains = rows.Single(r => r.Cell(1).GetString() == "6303");
        Assert.Equal(("NOS-NUMBERS", 640d, ""), (curtains.Cell(3).GetString(), curtains.Cell(4).GetDouble(), curtains.Cell(6).GetString()));
        var fitting = rows.First(r => r.Cell(1).GetString() == "9987");
        Assert.Equal(("", ""), (fitting.Cell(3).GetString(), fitting.Cell(4).GetString()));
    }
}
