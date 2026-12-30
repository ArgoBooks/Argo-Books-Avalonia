using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.India;
using Xunit;
using static ArgoBooks.Tests.Services.India.GstReturnListTests;

namespace ArgoBooks.Tests.Services.India;

/// <summary>GSTR-3B and CMP-08 cases found in review: how credit pays the tax, PMT-06 cash left over, purchases entered after their month was filed, and reverse charge by its tax point.</summary>
[Collection("ExchangeRateSingleton")]
public class Gstr3bReviewTests
{
    private static GstReturnEntry EntryOn(CompanyData data, DateTime today, string returnId, DateTime start) =>
        GstReturnList.For(data, Reg(data), IndiaFinancialYear.StartOf(start), today, Rules, new GstReturnBooks())
            .Single(e => e.Return.Rule.Id == returnId && e.Return.PeriodStart == start);

    private static Gstr3bReturn ReturnOn(CompanyData data, DateTime today, DateTime start)
    {
        var entry = EntryOn(data, today, Gstr3b.ReturnId, start);
        return Gstr3b.Build(new GstReturnQuery(data, entry.Registration, entry.Return, Rules));
    }

    [Fact(DisplayName = "Rule 88A, CBIC circular 98/17/2019 illustration: IGST credit left after IGST pays what CGST and SGST credit can't, so nothing is paid in cash")]
    public void Settlement_SpendsIgstCreditWhereOwnCreditFallsShort()
    {
        var settled = GstSettlement.Settle(new GstHeads(1000m, 300m, 300m), new GstHeads(1300m, 200m, 200m));

        Assert.Equal(new GstHeads(0m, 0m, 0m), settled.Cash);
        Assert.Equal(new GstHeads(1300m, 100m, 200m), settled.CreditUsed);
        Assert.Equal(new GstHeads(0m, 100m, 0m), settled.CreditLeft);
    }

    [Fact(DisplayName = "GSTR-3B: inter-state purchases' IGST credit covers intra-state CGST and SGST together, leaving no cash to pay while CGST credit sits unused")]
    public void Gstr3b_PaysNoCashWhileCreditCoversEveryHead()
    {
        var data = Shop();
        Sale(data, new DateTime(2026, 12, 4), 10_000m, "IN:igst-18").SupplyPlace = new SupplyPlace { Country = "IN", Region = "GA" };
        Sale(data, new DateTime(2026, 12, 5), 10_000m);
        Gstr3bSample.Purchase(data, new DateTime(2026, 12, 8), 15_000m, "IN:igst-18");
        Gstr3bSample.Purchase(data, new DateTime(2026, 12, 9), 5_000m, "IN:cgst-sgst-18");

        var ret = Gstr3bSample.Return(data);

        Assert.Equal(new GstHeads(1_800m, 900m, 900m), ret.Owed);
        Assert.Equal(new GstHeads(2_700m, 450m, 450m), ret.NetCredit);
        Assert.Equal(0m, ret.ToPay);
        Assert.Equal(0m, ret.Settlement.CreditLeft.Total);
    }

    [Fact(DisplayName = "PMT-06 paid beyond the quarter's cash stays in the cash ledger, so the next quarter's GSTR-3B takes it off what is left to pay")]
    public void Pmt06_LeftOver_PaysTheNextQuarter()
    {
        var data = Shop(SalesTaxFrequency.Quarterly);
        Sale(data, new DateTime(2026, 10, 5), 1_00_000m);
        Gstr3bSample.File(data, EntryOn(data, Today, "pmt-06", new DateTime(2026, 10, 1)), new DateTime(2026, 11, 20));
        Gstr3bSample.Purchase(data, new DateTime(2026, 12, 10), 50_000m, "IN:cgst-sgst-18");
        var quarter = EntryOn(data, Today, Gstr3b.ReturnId, new DateTime(2026, 10, 1));
        Assert.Equal(0m, quarter.Figures.Amount);
        Gstr3bSample.File(data, quarter, new DateTime(2027, 1, 20));
        Sale(data, new DateTime(2027, 1, 12), 50_000m);

        var next = ReturnOn(data, new DateTime(2027, 4, 30), new DateTime(2027, 1, 1));

        Assert.Equal(9_000m, next.CashTotal);
        Assert.Equal(9_000m, next.PaidAhead);
        Assert.Equal(0m, next.ToPay);
    }

    [Fact(DisplayName = "QRMP advisory FAQ 12: PMT-06 asks for nothing while the credit the last GSTR-3B left covers the month, and the second month gets what the first didn't use")]
    public void Pmt06_CreditLeftByTheLastGstr3b_CoversTheMonths()
    {
        var data = Shop(SalesTaxFrequency.Quarterly);
        Reg(data).India = new GstRegistrationDetails { PaysSelfAssessed = true };
        Sale(data, new DateTime(2026, 7, 5), 50_000m);
        Gstr3bSample.Purchase(data, new DateTime(2026, 9, 10), 3_00_000m, "IN:cgst-sgst-18");
        Gstr3bSample.File(data, EntryOn(data, Today, Gstr3b.ReturnId, new DateTime(2026, 7, 1)), new DateTime(2026, 10, 20));
        Sale(data, new DateTime(2026, 10, 5), 1_00_000m);
        Sale(data, new DateTime(2026, 11, 5), 2_00_000m);

        var october = EntryOn(data, Today, "pmt-06", new DateTime(2026, 10, 1)).Figures;
        var november = EntryOn(data, Today, "pmt-06", new DateTime(2026, 11, 1)).Figures;

        Assert.Equal((0m, true), (october.Amount, october.IsNil));
        Assert.Equal(18_000m, october.Lines.Single(l => l.Key == "paid.credit").Amount);
        Assert.Equal(9_000m, november.Amount);
    }

    [Fact(DisplayName = "A purchase dated in a month already filed, entered afterwards, is claimed once in the next GSTR-3B from the books")]
    public void LatePurchase_InAFiledMonth_IsClaimedNextMonthOnce()
    {
        var data = Shop();
        Sale(data, new DateTime(2026, 10, 5), 1_00_000m);
        Gstr3bSample.File(data, EntryOn(data, Today, Gstr3b.ReturnId, new DateTime(2026, 10, 1)), new DateTime(2026, 11, 18));
        Sale(data, new DateTime(2026, 11, 5), 50_000m);
        var late = Gstr3bSample.Purchase(data, new DateTime(2026, 10, 20), 20_000m, "IN:cgst-sgst-18");

        var november = ReturnOn(data, Today, new DateTime(2026, 11, 1));
        Assert.Equal(new GstHeads(0m, 1_800m, 1_800m), november.OtherCredit.Tax);
        Assert.Contains(november.Claims, c => c.ExpenseId == late.Id);

        var december = ReturnOn(data, Today, new DateTime(2026, 12, 1));
        Assert.DoesNotContain(december.Claims, c => c.ExpenseId == late.Id);
        Assert.True(december.OtherCredit.IsEmpty);
    }

    [Fact(DisplayName = "CGST Act s.16(4): a purchase from a year whose 30 November has passed isn't claimed when it is entered late")]
    public void LatePurchase_PastTheTimeLimit_IsNotClaimed()
    {
        var data = Shop(SalesTaxFrequency.Quarterly);
        for (var start = new DateTime(2025, 4, 1); start < new DateTime(2026, 10, 1); start = start.AddMonths(3))
        {
            Sale(data, start.AddDays(4), 10_000m);
            Gstr3bSample.File(data, EntryOn(data, Today, Gstr3b.ReturnId, start), start.AddMonths(3).AddDays(15));
        }

        Sale(data, new DateTime(2026, 10, 5), 10_000m);
        var old = Gstr3bSample.Purchase(data, new DateTime(2025, 5, 10), 10_000m, "IN:cgst-sgst-18");
        var recent = Gstr3bSample.Purchase(data, new DateTime(2026, 5, 10), 10_000m, "IN:cgst-sgst-18");

        var ret = ReturnOn(data, Today, new DateTime(2026, 10, 1));

        Assert.DoesNotContain(ret.Claims, c => c.ExpenseId == old.Id);
        Assert.Contains(ret.Claims, c => c.ExpenseId == recent.Id);
        Assert.Equal(new GstHeads(0m, 900m, 900m), ret.OtherCredit.Tax);
    }

    [Fact(DisplayName = "After a switch to quarterly returns, the months filed monthly keep their own record of what they claimed")]
    public void ClaimedBefore_ReadsMonthsFiledBeforeASwitchToQuarterly()
    {
        var data = Shop();
        for (var month = new DateTime(2026, 4, 1); month < new DateTime(2026, 7, 1); month = month.AddMonths(1))
        {
            Sale(data, month.AddDays(4), 10_000m);
            Gstr3bSample.File(data, EntryOn(data, Today, Gstr3b.ReturnId, month), month.AddMonths(1).AddDays(15));
        }

        Reg(data).Frequency = SalesTaxFrequency.Quarterly;
        var late = Gstr3bSample.Purchase(data, new DateTime(2026, 5, 20), 10_000m, "IN:cgst-sgst-18");
        Sale(data, new DateTime(2026, 7, 5), 10_000m);

        var ret = ReturnOn(data, Today, new DateTime(2026, 7, 1));

        Assert.Contains(ret.Claims, c => c.ExpenseId == late.Id);
    }

    [Fact(DisplayName = "CMP-08 row 2 counts a registered supplier's reverse-charge bill in the quarter of its tax point, the day it was paid")]
    public void Cmp08_ReverseCharge_ByTaxPoint()
    {
        var data = Shop(SalesTaxFrequency.Quarterly, "composition");
        Sale(data, new DateTime(2026, 11, 5), 2_00_000m, "IN:composition");
        data.Suppliers.Add(new Supplier
        {
            Id = "SUP-LAW", Name = "Joshi & Associates",
            India = new SupplierIndia { GstStatus = GstStatus.Registered, Gstin = "27AAFFJ6610B1ZS", ReverseCharge = ReverseChargeSupply.LegalServices }
        });
        var bill = Gstr3bSample.Purchase(data, new DateTime(2026, 12, 20), 20_000m, "IN:reverse-charge-cgst-sgst", "SUP-LAW", "JA/26-27/052");
        bill.Total = 20_000m;
        bill.TaxAmount = 0m;
        bill.DueDate = new DateTime(2027, 1, 19);
        bill.PaidDate = new DateTime(2027, 1, 5);

        var december = EntryOn(data, new DateTime(2027, 4, 30), CompositionReturns.Cmp08, new DateTime(2026, 10, 1)).Return;
        var march = EntryOn(data, new DateTime(2027, 4, 30), CompositionReturns.Cmp08, new DateTime(2027, 1, 1)).Return;

        Assert.Equal(default, CompositionReturns.Statement(data, Reg(data), december, Rules).Reverse);
        Assert.Equal(new GstValue(20_000m, new GstHeads(0m, 1_800m, 1_800m)), CompositionReturns.Statement(data, Reg(data), march, Rules).Reverse);
    }

    /// <summary>A shop whose November GSTR-2B lists Gujarat Furniture Works' GFW/1101 while the books don't have it, with November filed without it and December's GSTR-2B imported.</summary>
    private static CompanyData FiledWithoutGfw1101()
    {
        var data = Shop();
        data.Suppliers.Add(new Supplier
        {
            Id = "SUP-1", Name = Gstr2bSample.Suppliers[0].Name,
            India = new SupplierIndia { GstStatus = GstStatus.Registered, Gstin = Gstr2bSample.Suppliers[0].Gstin }
        });
        Sale(data, new DateTime(2026, 11, 5), 1_00_000m);
        Sale(data, new DateTime(2026, 12, 5), 1_00_000m);
        var november = Gstr2bSample.Statement("112026");
        november.Documents.Clear();
        november.Documents.Add(Gstr2bSample.Document(0, "GFW/1101", new DateTime(2026, 11, 25), 50_000m, 18m));
        data.Gstr2bStatements = Gstr2bMatching.WithImported(data, Reg(data), november, Today);
        var december = Gstr2bSample.Statement("122026");
        december.Documents.Clear();
        data.Gstr2bStatements = Gstr2bMatching.WithImported(data, Reg(data), december, Today);
        Gstr3bSample.File(data, Gstr3bSample.Entry(data, 11), new DateTime(2026, 12, 18));
        return data;
    }

    [Fact(DisplayName = "A document November's GSTR-2B listed while it wasn't in the books is claimed once, in December, after the purchase is added")]
    public void Gstr2b_DocumentAddedAfterItsMonthWasFiled_IsClaimedNextOnce()
    {
        var data = FiledWithoutGfw1101();
        var late = Gstr2bSample.Purchase(data, 0, "GFW/1101", new DateTime(2026, 11, 25), 50_000m, 18m);

        var december = Gstr3bSample.Return(data, 12);
        var january = ReturnOn(data, new DateTime(2027, 2, 15), new DateTime(2027, 1, 1));

        Assert.Equal(Gstr3bCreditSource.Gstr2b, december.CreditFrom);
        Assert.Equal(new GstHeads(9_000m, 0m, 0m), december.OtherCredit.Tax);
        Assert.Contains(december.Claims, c => c.ExpenseId == late.Id);
        Assert.Equal(9_000m, december.ClaimedLate);
        Assert.DoesNotContain(january.Claims, c => c.ExpenseId == late.Id);
        Assert.True(january.OtherCredit.IsEmpty);
    }

    [Fact(DisplayName = "CGST Act s.16(4): a document from an earlier GSTR-2B isn't claimed once 30 November after its year has passed")]
    public void Gstr2b_DocumentAddedPastTheTimeLimit_IsNotClaimed()
    {
        var data = FiledWithoutGfw1101();
        var today = new DateTime(2028, 1, 15);
        for (var month = new DateTime(2026, 12, 1); month < new DateTime(2027, 12, 1); month = month.AddMonths(1))
        {
            Gstr3bSample.File(data, EntryOn(data, today, Gstr3b.ReturnId, month), month.AddMonths(1).AddDays(17));
        }

        var statement = Gstr2bSample.Statement("122027");
        statement.Documents.Clear();
        data.Gstr2bStatements = Gstr2bMatching.WithImported(data, Reg(data), statement, today);
        Gstr2bSample.Purchase(data, 0, "GFW/1101", new DateTime(2026, 11, 25), 50_000m, 18m);

        var ret = ReturnOn(data, today, new DateTime(2027, 12, 1));

        Assert.True(ret.OtherCredit.IsEmpty);
        Assert.Equal(0m, ret.ClaimedLate);
    }

    [Fact(DisplayName = "A filed GSTR-3B keeps each table's figures, so its copy gives back the return as it was filed")]
    public void FiledCopy_GivesBackTheReturnAsFiled()
    {
        var data = Gstr3bSample.December();
        var entry = Gstr3bSample.Entry(data, 12);
        var built = Gstr3b.Build(new GstReturnQuery(data, entry.Registration, entry.Return, Rules));
        Gstr3bSample.File(data, entry, new DateTime(2027, 1, 18));

        var copy = Gstr3b.AsFiled(data.GstFiledReturns!.Single(f => f.ReturnId == Gstr3b.ReturnId));

        Assert.NotNull(copy);
        Assert.Equal(Shape(built), Shape(copy));
        Assert.Equal(built.Claims, copy.Claims);
        Assert.Equal(built.Differences, copy.Differences);
        Assert.Empty(GstFilings.Changes(data.GstFiledReturns!.Single(f => f.ReturnId == Gstr3b.ReturnId), Gstr3b.FiguresOf(built)));
    }

    [Fact(DisplayName = "A GSTR-3B copy kept before its tables were recorded gives no return as filed")]
    public void FiledCopy_WithoutTables_GivesNone()
    {
        var copy = new GstFiledReturn { ReturnId = Gstr3b.ReturnId, Lines = [new GstFiledLine { Key = "sales.igst", Label = "IGST on sales", Amount = 100m }] };

        Assert.Null(Gstr3b.AsFiled(copy));
    }

    private static string Shape(Gstr3bReturn r)
    {
        static string Row(Gstr3bRow x) => $"{x.Taxable:0.00}/{Heads(x.Tax)}/{x.Cess:0.00}";
        static string Heads(GstHeads h) => $"{h.Igst:0.00}/{h.Cgst:0.00}/{h.Sgst:0.00}";
        static string Places(IEnumerable<Gstr3bPlaceRow> rows) => string.Join(",", rows.Select(p => $"{p.Place.PlaceOfSupply}:{p.Taxable:0.00}/{p.Igst:0.00}"));
        return string.Join(" | ", r.Gstin, $"{r.PeriodStart:yyyy-MM-dd}", $"{r.PeriodEnd:yyyy-MM-dd}",
            Row(r.Outward), Row(r.ZeroRated), Row(r.NilExempt), Row(r.ReverseCharge), Row(r.NonGst),
            Places(r.ToUnregistered), Places(r.ToComposition), Places(r.ToUin),
            Row(r.ImportGoods), Row(r.ImportServices), Row(r.ReverseChargeCredit), Row(r.FromIsd), Row(r.OtherCredit),
            Row(r.Blocked), Row(r.OtherReversed), Row(r.Reclaimed), Row(r.Ineligible),
            $"{r.ExemptInterState:0.00}/{r.ExemptIntraState:0.00}/{r.NonGstInterState:0.00}/{r.NonGstIntraState:0.00}",
            r.CreditFrom, $"{r.Offered:0.00}", r.NotInBooks, r.ClaimedEarlier, r.Rejected, $"{r.ClaimedLate:0.00}", r.ToCheck,
            Heads(r.Owed), Heads(r.OwedOnCredit), Heads(r.OpeningCredit),
            Heads(r.Settlement.Cash), Heads(r.Settlement.CreditUsed), Heads(r.Settlement.CreditLeft), $"{r.PaidAhead:0.00}", r.Pending, $"{r.ToPay:0.00}");
    }
}
