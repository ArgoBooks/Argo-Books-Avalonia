using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;
using static ArgoBooks.Tests.Services.India.GstReturnListTests;

namespace ArgoBooks.Tests.Services.India;

/// <summary>The sample shop's December 2026 as GSTR-3B sees it (India design, section 3 and S20): GSTR-1's sales, rent and legal fees on reverse charge, the 13 purchases and December's GSTR-2B.</summary>
internal static class Gstr3bSample
{
    public static readonly DateTime Year = new(2026, 4, 1);

    public static CompanyData December(bool imported = true)
    {
        var data = Gstr1SampleBooks.DecemberBooks();
        for (var i = 0; i < Gstr2bSample.Suppliers.Length; i++)
        {
            data.Suppliers.Add(new Supplier
            {
                Id = $"SUP-{i + 1}", Name = Gstr2bSample.Suppliers[i].Name,
                India = new SupplierIndia { GstStatus = GstStatus.Registered, Gstin = Gstr2bSample.Suppliers[i].Gstin }
            });
        }

        foreach (var (supplier, number, date, taxable, rate) in Gstr2bSample.Matched)
            Gstr2bSample.Purchase(data, supplier, number, date, taxable, rate);
        Gstr2bSample.Purchase(data, 1, "MTM/26-27/0702", new DateTime(2026, 12, 28), 51_600m, 18m);
        Gstr2bSample.Purchase(data, 2, "SSH/1488", new DateTime(2026, 12, 18), 25_000m, 18m);
        if (imported)
            data.Gstr2bStatements = Gstr2bMatching.WithImported(data, Reg(data), Gstr2bSample.Statement(), Today);

        data.Suppliers.Add(new Supplier { Id = "SUP-LANDLORD", Name = "Suresh Bhosale", India = new SupplierIndia { ReverseCharge = ReverseChargeSupply.ShopRent } });
        data.Suppliers.Add(new Supplier { Id = "SUP-ADVOCATE", Name = "Adv. Kiran Pawar", India = new SupplierIndia { ReverseCharge = ReverseChargeSupply.LegalServices } });
        ReverseCharge(data.Expenses.Single(e => e.Id == "EXP-SI-1"), data, "SUP-LANDLORD", "Shop rent, December", 45_000m);
        ReverseCharge(data.Expenses.Single(e => e.Id == "EXP-SI-2"), data, "SUP-ADVOCATE", "Legal fees", 15_000m);
        data.Expenses.Add(new Expense
        {
            Id = "EXP-FLOWERS", Date = new DateTime(2026, 12, 20), Description = "Fresh flowers for the showroom", OriginalCurrency = "INR",
            Amount = 8_400m, Total = 8_400m, TotalUSD = 8_400m, TaxCodeId = "IN:exempt"
        });
        return data;
    }

    public static List<RecordedTaxPart> Parts(CompanyData data, string codeId, decimal amount, DateTime date) =>
        TaxPartMath.Compute(new TaxCodeCatalog(data, Rules).Resolve(codeId, date)!, amount, amountIncludesTax: false);

    public static void ReverseCharge(Expense expense, CompanyData data, string supplierId, string description, decimal amount, string code = "IN:reverse-charge-cgst-sgst")
    {
        expense.SupplierId = supplierId;
        expense.Description = description;
        expense.TaxCodeId = code;
        expense.TaxParts = Parts(data, code, amount, expense.Date);
        expense.Amount = amount;
        expense.Total = amount;
        expense.TotalUSD = amount;
    }

    /// <summary>A purchase with the GST its code charges, from a supplier if one is given.</summary>
    public static Expense Purchase(CompanyData data, DateTime date, decimal amount, string codeId, string? supplierId = null, string? number = null)
    {
        var parts = Parts(data, codeId, amount, date);
        decimal tax = TaxPartMath.Tax(parts);
        var expense = new Expense
        {
            Id = "EXP-" + (data.Expenses.Count + 1), Date = date, SupplierId = supplierId, Description = "Stock", OriginalCurrency = "INR",
            Amount = amount, Total = amount + tax, TotalUSD = amount + tax, TaxAmount = tax, TaxAmountUSD = tax, TaxCodeId = codeId, TaxParts = parts,
            Gst = number == null ? null : new ExpenseGst { SupplierInvoiceNumber = number }
        };
        data.Expenses.Add(expense);
        return expense;
    }

    public static GstReturnEntry Entry(CompanyData data, int month, string returnId = Gstr3b.ReturnId, int year = 2026) =>
        GstReturnList.For(data, Reg(data), Year, Today, Rules, new GstReturnBooks())
            .Single(e => e.Return.Rule.Id == returnId && e.Return.PeriodStart == new DateTime(year, month, 1));

    public static Gstr3bReturn Return(CompanyData data, int month = 12, int year = 2026)
    {
        var entry = Entry(data, month, year: year);
        return Gstr3b.Build(new GstReturnQuery(data, entry.Registration, entry.Return, Rules));
    }

    public static void File(CompanyData data, GstReturnEntry entry, DateTime filedOn)
    {
        var (filed, payment) = GstFilings.Record(data, entry.Registration, entry.Return, entry.Figures, new GstFilingDetails(filedOn, "AA2701270012345", "CPIN1"), rules: Rules);
        GstFilings.Add(data, filed, payment);
    }
}

[Collection("ExchangeRateSingleton")]
public class Gstr3bTests
{
    private static Gstr3bReturn December => Gstr3bSample.Return(Gstr3bSample.December());

    [Fact(DisplayName = "S20 3.1: GSTR-1's ₹13,05,000 of taxable sales with ₹47,160 IGST and ₹84,445 each of CGST and SGST; (b), (c) and (e) are nil")]
    public void Sales_FromGstr1()
    {
        var ret = December;

        Assert.Equal((13_05_000m, new GstHeads(47_160m, 84_445m, 84_445m), 0m), (ret.Outward.Taxable, ret.Outward.Tax, ret.Outward.Cess));
        Assert.True(ret.ZeroRated.IsEmpty);
        Assert.True(ret.NilExempt.IsEmpty);
        Assert.True(ret.NonGst.IsEmpty);
        Assert.Equal(new GstHeads(47_160m, 84_445m, 84_445m), ret.Owed);
    }

    [Fact(DisplayName = "S20 3.2: Karnataka ₹1,20,000, Goa ₹20,000 and Gujarat ₹12,000 to consumers in other states, largest first")]
    public void OtherStates_ByPlaceOfSupply()
    {
        var ret = December;

        Assert.Equal([("29", 1_20_000m, 21_600m), ("30", 20_000m, 3_600m), ("24", 12_000m, 2_160m)],
            ret.ToUnregistered.Select(r => (r.Place.Code, r.Taxable, r.Igst)));
        Assert.Empty(ret.ToComposition);
    }

    [Fact(DisplayName = "S20 3.1(d): rent ₹45,000 and legal fees ₹15,000 on reverse charge, ₹5,400 each of CGST and SGST, with the two self-invoices")]
    public void ReverseCharge_WithItsSelfInvoices()
    {
        var ret = December;

        Assert.Equal((60_000m, new GstHeads(0m, 5_400m, 5_400m)), (ret.ReverseCharge.Taxable, ret.ReverseCharge.Tax));
        Assert.Equal([("SI/26-27/0010", "Suresh Bhosale", "Shop rent, December", 45_000m, 4_050m), ("SI/26-27/0011", "Adv. Kiran Pawar", "Legal fees", 15_000m, 1_350m)],
            ret.ReverseCharge.Sources.Select(s => (s.Number, s.Party, s.Description, s.Taxable, s.Tax.Cgst)));
        Assert.Equal(new GstHeads(0m, 5_400m, 5_400m), ret.ReverseChargeCredit.Tax);
        Assert.True(ret.ImportServices.IsEmpty);
    }

    [Fact(DisplayName = "S20 4: GSTR-2B's ₹88,308 claimed of ₹90,900, two documents not in the books and ₹72 of difference left out; net credit ₹41,400 IGST and ₹28,854 each of CGST and SGST")]
    public void Credit_FromGstr2b()
    {
        var ret = December;

        Assert.Equal(Gstr3bCreditSource.Gstr2b, ret.CreditFrom);
        Assert.Equal(new GstHeads(41_400m, 23_454m, 23_454m), ret.OtherCredit.Tax);
        Assert.Equal(12, ret.OtherCredit.Sources.Count);
        Assert.Equal(Gstr3bSourceNote.BooksLower, ret.OtherCredit.Sources.Single(s => s.Number == "MTM/26-27/0702").Note);
        Assert.Equal(new GstHeads(0m, 0m, 0m), ret.Reversed);
        Assert.Equal(new GstHeads(41_400m, 28_854m, 28_854m), ret.NetCredit);
        Assert.True(ret.Ineligible.IsEmpty);
        Assert.Equal((90_900m, 88_308m, 2), (ret.Offered, ret.CreditClaimed, ret.NotInBooks));
        Assert.Equal([new Gstr3bDifference("MTM/26-27/0702", 72m)], ret.Differences);
    }

    [Fact(DisplayName = "S20 5: ₹8,400 of exempt purchases within Maharashtra, none from other states")]
    public void ExemptPurchases()
    {
        var ret = December;

        Assert.Equal((0m, 8_400m, 0m, 0m), (ret.ExemptInterState, ret.ExemptIntraState, ret.NonGstInterState, ret.NonGstIntraState));
    }

    [Fact(DisplayName = "S20 6.1: ₹2,26,850 owed, ₹99,108 paid with credit and ₹1,27,742 in cash: IGST ₹5,760, CGST and SGST ₹60,991 each")]
    public void Payment_InSection49sOrder()
    {
        var ret = December;

        Assert.Equal(2_26_850m, ret.TotalOwed.Total);
        Assert.Equal(99_108m, ret.PaidWithCredit);
        Assert.Equal(new GstHeads(5_760m, 60_991m, 60_991m), ret.Cash);
        Assert.Equal(1_27_742m, ret.ToPay);
        Assert.False(ret.IsNil);
    }

    [Fact(DisplayName = "The GST Returns page and the filing window read GSTR-3B's figures: ₹1,27,742 to pay, ₹99,108 of credit, and each purchase claimed")]
    public void Figures_ForThePageAndFiling()
    {
        var data = Gstr3bSample.December();
        var figures = Gstr3bSample.Entry(data, 12).Figures;

        Assert.Equal((1_27_742m, GstAmountKind.ToPay, 99_108m), (figures.Amount, figures.AmountKind, figures.Credit));
        Assert.Equal(1_27_742m, figures.Lines.Single(l => l.Key == "paid.cash").Amount);
        Assert.Equal(99_108m, figures.Lines.Single(l => l.Key == "paid.credit").Amount);
        Assert.Equal(12, figures.Lines.Count(l => l.Key.StartsWith(Gstr3b.ClaimPrefix, StringComparison.Ordinal)));
        Assert.DoesNotContain(figures.Lines, l => l.IsDocument);
    }

    [Fact(DisplayName = "Without December's GSTR-2B the credit comes from the books by the purchase's date, all 13 purchases in full")]
    public void Credit_FromTheBooks_WithoutGstr2b()
    {
        var ret = Gstr3bSample.Return(Gstr3bSample.December(imported: false));

        Assert.Equal(Gstr3bCreditSource.Books, ret.CreditFrom);
        Assert.Null(ret.Offered);
        Assert.Equal(13, ret.OtherCredit.Sources.Count);
        Assert.Equal(new GstHeads(41_400m, 25_704m, 25_704m), ret.OtherCredit.Tax);
    }

    [Fact(DisplayName = "Reverse charge goes by its tax point: a registered supplier's November bill paid on 5 December is in December's 3.1(d)")]
    public void ReverseCharge_ByTaxPoint()
    {
        var data = Shop();
        data.Suppliers.Add(new Supplier
        {
            Id = "SUP-LAW", Name = "Joshi & Associates",
            India = new SupplierIndia { GstStatus = GstStatus.Registered, Gstin = "27AAFFJ6610B1ZS", ReverseCharge = ReverseChargeSupply.LegalServices }
        });
        var bill = Gstr3bSample.Purchase(data, new DateTime(2026, 11, 20), 20_000m, "IN:reverse-charge-cgst-sgst", "SUP-LAW", "JA/26-27/040");
        bill.Total = 20_000m;
        bill.DueDate = new DateTime(2026, 12, 20);
        bill.PaidDate = new DateTime(2026, 12, 5);

        Assert.True(Gstr3bSample.Return(data, 11).ReverseCharge.IsEmpty);
        var december = Gstr3bSample.Return(data, 12);
        Assert.Equal((20_000m, new GstHeads(0m, 1_800m, 1_800m)), (december.ReverseCharge.Taxable, december.ReverseCharge.Tax));
        Assert.Equal(new GstHeads(0m, 1_800m, 1_800m), december.ReverseChargeCredit.Tax);
    }

    [Fact(DisplayName = "Claimed once: a November purchase claimed from the books isn't claimed again when December's GSTR-2B lists it")]
    public void ClaimedOnce_BooksThenGstr2b()
    {
        var data = Gstr3bSample.December(imported: false);
        var late = Gstr2bSample.Purchase(data, 6, "PPC/26-27/201", new DateTime(2026, 11, 25), 10_000m, 18m);
        var statement = Gstr2bSample.Statement();
        statement.Documents.Add(Gstr2bSample.Document(6, "PPC/26-27/201", new DateTime(2026, 11, 25), 10_000m, 18m));
        data.Gstr2bStatements = Gstr2bMatching.WithImported(data, Reg(data), statement, Today);

        Assert.Contains(Gstr3bSample.Return(data, 11).Claims, c => c.ExpenseId == late.Id);
        var december = Gstr3bSample.Return(data);
        Assert.DoesNotContain(december.Claims, c => c.ExpenseId == late.Id);
        Assert.Equal(1, december.ClaimedEarlier);
        Assert.Equal(new GstHeads(41_400m, 23_454m, 23_454m), december.OtherCredit.Tax);
    }

    [Fact(DisplayName = "Claimed once: a purchase dated in December that November's GSTR-2B claimed isn't claimed again from December's books")]
    public void ClaimedOnce_Gstr2bThenBooks()
    {
        var data = Shop();
        data.Suppliers.Add(new Supplier
        {
            Id = "SUP-1", Name = Gstr2bSample.Suppliers[0].Name,
            India = new SupplierIndia { GstStatus = GstStatus.Registered, Gstin = Gstr2bSample.Suppliers[0].Gstin }
        });
        Sale(data, new DateTime(2026, 11, 5), 1_00_000m);
        var early = Gstr2bSample.Purchase(data, 0, "GFW/1101", new DateTime(2026, 12, 1), 50_000m, 18m);
        var november = Gstr2bSample.Statement("112026");
        november.Documents.Clear();
        november.Documents.Add(Gstr2bSample.Document(0, "GFW/1101", new DateTime(2026, 11, 29), 50_000m, 18m));
        data.Gstr2bStatements = Gstr2bMatching.WithImported(data, Reg(data), november, Today);

        Assert.Equal(9_000m, Gstr3bSample.Return(data, 11).OtherCredit.Tax.Igst);
        var december = Gstr3bSample.Return(data, 12);
        Assert.Equal(Gstr3bCreditSource.Books, december.CreditFrom);
        Assert.True(december.OtherCredit.IsEmpty);
        Assert.DoesNotContain(december.Claims, c => c.ExpenseId == early.Id);
    }

    [Fact(DisplayName = "Claimed once: a filed GSTR-3B's own list of purchases decides, even after a purchase's date moves into a later month")]
    public void ClaimedOnce_FiledCopyDecides()
    {
        var data = Shop();
        var moved = Gstr3bSample.Purchase(data, new DateTime(2026, 11, 10), 10_000m, "IN:cgst-sgst-18");
        Sale(data, new DateTime(2026, 11, 5), 1_00_000m);
        Gstr3bSample.File(data, Gstr3bSample.Entry(data, 11), new DateTime(2026, 12, 18));

        moved.Date = new DateTime(2026, 12, 2);

        Assert.True(Gstr3bSample.Return(data, 12).OtherCredit.IsEmpty);
    }

    [Fact(DisplayName = "Credit on food and drink is claimed in 4A and taken back in 4B(1), as section 17(5) blocks it")]
    public void BlockedCredit_TakenBackIn4B1()
    {
        var data = Shop();
        Gstr3bSample.Purchase(data, new DateTime(2026, 12, 8), 10_000m, "IN:meals-cgst-sgst");

        var ret = Gstr3bSample.Return(data);

        Assert.Equal(new GstHeads(0m, 250m, 250m), ret.OtherCredit.Tax);
        Assert.Equal(new GstHeads(0m, 250m, 250m), ret.Blocked.Tax);
        Assert.Equal(Gstr3bSourceNote.Blocked, Assert.Single(ret.Blocked.Sources).Note);
        Assert.Equal(0m, ret.NetCredit.Total);
    }

    [Fact(DisplayName = "A bill unpaid 180 days after its date has its credit taken back in 4B(2), and claimed again in 4A(5) and 4D(1) once it is paid")]
    public void UnpaidBill_ReversedThenReclaimed()
    {
        var data = Shop();
        var bill = Gstr3bSample.Purchase(data, new DateTime(2026, 6, 1), 10_000m, "IN:cgst-sgst-18");
        bill.DueDate = new DateTime(2026, 7, 1);

        Assert.Equal(new GstHeads(0m, 900m, 900m), Gstr3bSample.Return(data, 6).OtherCredit.Tax);
        var november = Gstr3bSample.Return(data, 11);
        Assert.Equal(new GstHeads(0m, 900m, 900m), november.OtherReversed.Tax);
        Assert.Equal(Gstr3bSourceNote.Unpaid180Days, Assert.Single(november.OtherReversed.Sources).Note);

        bill.PaidDate = new DateTime(2026, 12, 10);
        var december = Gstr3bSample.Return(data, 12);
        Assert.Equal(new GstHeads(0m, 900m, 900m), december.OtherCredit.Tax);
        Assert.Equal(new GstHeads(0m, 900m, 900m), december.Reclaimed.Tax);
        Assert.Equal(new GstHeads(0m, 900m, 900m), Gstr3bSample.Return(data, 11).OtherReversed.Tax);
    }

    [Fact(DisplayName = "Credit left unused by a filed GSTR-3B pays the next month's tax")]
    public void LeftOverCredit_PaysTheNextMonth()
    {
        var data = Shop();
        Gstr3bSample.Purchase(data, new DateTime(2026, 11, 10), 1_00_000m, "IN:cgst-sgst-18");
        Gstr3bSample.File(data, Gstr3bSample.Entry(data, 11), new DateTime(2026, 12, 18));
        Sale(data, new DateTime(2026, 12, 5), 50_000m);

        var december = Gstr3bSample.Return(data, 12);

        Assert.Equal(new GstHeads(0m, 9_000m, 9_000m), december.OpeningCredit);
        Assert.Equal(0m, december.ToPay);
        Assert.Equal(new GstHeads(0m, 4_500m, 4_500m), december.Settlement.CreditLeft);
    }

    [Fact(DisplayName = "PMT-06 records a payment that counts as paid without locking October, and the quarter's GSTR-3B records only the rest")]
    public void Pmt06_IsADepositThatLocksNothing()
    {
        var data = Shop(SalesTaxFrequency.Quarterly);
        Sale(data, new DateTime(2026, 10, 5), 1_00_000m);
        Sale(data, new DateTime(2026, 12, 5), 50_000m);
        Gstr3bSample.File(data, Gstr3bSample.Entry(data, 10, "pmt-06"), new DateTime(2026, 11, 20));

        var deposit = Assert.Single(data.SalesTaxFilings);
        Assert.True(deposit.PaidAhead);
        Assert.Equal((18_000m, new DateTime(2026, 10, 1), new DateTime(2026, 10, 31)), (deposit.Amount, deposit.PeriodStart, deposit.PeriodEnd));
        Assert.False(FiledPeriodLock.IsLocked(data, new DateTime(2026, 10, 5)));
        Assert.Empty(SalesTaxPeriods.FilingsOf(data, Reg(data)));
        Assert.Equal(18_000m, SalesTaxPeriods.PaidBetween(data, new DateTime(2026, 11, 1), new DateTime(2026, 11, 30), "INR").Paid);

        var quarter = Gstr3bSample.Entry(data, 10);
        Assert.Equal(9_000m, quarter.Figures.Amount);
        Assert.Equal(27_000m, quarter.Figures.Lines.Single(l => l.Key == "paid.cash").Amount);
        Gstr3bSample.File(data, quarter, new DateTime(2027, 1, 20));
        var payment = data.SalesTaxFilings.Single(f => !f.PaidAhead);
        Assert.Equal(9_000m, payment.Amount);
        Assert.True(FiledPeriodLock.IsLocked(data, new DateTime(2026, 10, 5)));
    }

    [Fact(DisplayName = "Taking back a PMT-06 filing takes its payment out of the books")]
    public void Pmt06_UndoRemovesTheDeposit()
    {
        var data = Shop(SalesTaxFrequency.Quarterly);
        Sale(data, new DateTime(2026, 10, 5), 1_00_000m);
        var entry = Gstr3bSample.Entry(data, 10, "pmt-06");
        var (filed, payment) = GstFilings.Record(data, entry.Registration, entry.Return, entry.Figures, new GstFilingDetails(new DateTime(2026, 11, 20)), rules: Rules);
        GstFilings.Add(data, filed, payment);

        Assert.Equal(payment!.Id, Gstr3bSample.Entry(data, 10, "pmt-06").Payment?.Id);
        GstFilings.Remove(data, filed, payment);
        Assert.Empty(data.SalesTaxFilings);
    }

    [Fact(DisplayName = "The upload file names the GSTIN and period and carries each table under the offline utility's field names")]
    public void UploadFile_FieldNames()
    {
        var ret = December;
        using var json = JsonDocument.Parse(Gstr3bFile.Build(ret));
        var root = json.RootElement;

        Assert.Equal("GSTR3B_27AKXPD4821M1ZM_122026.json", Gstr3bFile.FileName(ret));
        Assert.Equal(("27AKXPD4821M1ZM", "122026"), (root.GetProperty("gstin").GetString(), root.GetProperty("ret_period").GetString()));
        var outward = root.GetProperty("sup_details").GetProperty("osup_det");
        Assert.Equal((1_305_000m, 47_160m, 84_445m, 84_445m, 0m), (outward.GetProperty("txval").GetDecimal(), outward.GetProperty("iamt").GetDecimal(),
            outward.GetProperty("camt").GetDecimal(), outward.GetProperty("samt").GetDecimal(), outward.GetProperty("csamt").GetDecimal()));
        var reverse = root.GetProperty("sup_details").GetProperty("isup_rev");
        Assert.Equal((60_000m, 5_400m), (reverse.GetProperty("txval").GetDecimal(), reverse.GetProperty("camt").GetDecimal()));
        var places = root.GetProperty("inter_sup").GetProperty("unreg_details").EnumerateArray()
            .Select(p => (p.GetProperty("pos").GetString(), p.GetProperty("txval").GetDecimal(), p.GetProperty("iamt").GetDecimal())).ToList();
        Assert.Equal([("29", 1_20_000m, 21_600m), ("30", 20_000m, 3_600m), ("24", 12_000m, 2_160m)], places);
        var available = root.GetProperty("itc_elg").GetProperty("itc_avl").EnumerateArray().ToDictionary(a => a.GetProperty("ty").GetString()!);
        Assert.Equal(["IMPG", "IMPS", "ISRC", "ISD", "OTH"], available.Keys);
        Assert.Equal((5_400m, 41_400m, 23_454m), (available["ISRC"].GetProperty("camt").GetDecimal(), available["OTH"].GetProperty("iamt").GetDecimal(),
            available["OTH"].GetProperty("samt").GetDecimal()));
        Assert.Equal(28_854m, root.GetProperty("itc_elg").GetProperty("itc_net").GetProperty("camt").GetDecimal());
        Assert.Equal(["RUL", "OTH"], root.GetProperty("itc_elg").GetProperty("itc_rev").EnumerateArray().Select(r => r.GetProperty("ty").GetString()));
        var inward = root.GetProperty("inward_sup").GetProperty("isup_details").EnumerateArray().ToList();
        Assert.Equal(("GST", 0m, 8_400m), (inward[0].GetProperty("ty").GetString(), inward[0].GetProperty("inter").GetDecimal(), inward[0].GetProperty("intra").GetDecimal()));
        Assert.Equal(0m, root.GetProperty("intr_ltfee").GetProperty("intr_details").GetProperty("iamt").GetDecimal());
    }

    [Fact(DisplayName = "A GSTR-3B's list of the purchases it claimed is no figure of the return, so a difference in it isn't a change")]
    public void Changes_LeaveOutTheClaimedPurchases()
    {
        var data = Gstr3bSample.December();
        var entry = Gstr3bSample.Entry(data, 12);
        Gstr3bSample.File(data, entry, new DateTime(2027, 1, 19));
        var filed = data.GstFiledReturns!.Single(f => f.ReturnId == Gstr3b.ReturnId);
        filed.Lines.RemoveAll(l => l.Key.StartsWith(Gstr3b.ClaimPrefix, StringComparison.Ordinal));

        Assert.Empty(GstFilings.Changes(filed, Gstr3bSample.Entry(data, 12).Figures));
    }
}
