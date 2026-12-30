using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Tests.Services.India;
using ArgoBooks.ViewModels;
using Xunit;
using Sample = ArgoBooks.Tests.Services.India.GstReturnListTests;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The GST Returns page (S14), its Mark as filed window and the nil return SMS window (S24), for the sample shop on 15 January 2027.</summary>
public class GstReturnsPageViewModelTests : ModalViewModelTestBase
{
    private CompanyData Use(CompanyData data)
    {
        data.Settings.Localization.DateFormat = "DD/MM/YYYY";
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(data));
        return data;
    }

    private static GstReturnsPageViewModel Page(CompanyData data) =>
        new(() => data, () => Sample.Today, Sample.Rules, new GstReturnBooks());

    private static List<GstReturnRowItem> RowsOf(GstReturnsPageViewModel page) => page.Rows.OfType<GstReturnRowItem>().ToList();

    private static GstReturnEntry Entry(CompanyData data, string returnId, int month) =>
        GstReturnList.For(data, Sample.Reg(data), new DateTime(2026, 4, 1), Sample.Today, Sample.Rules, new GstReturnBooks())
            .Single(e => e.Return.Rule.Id == returnId && e.Return.PeriodStart.Month == month);

    [Fact(DisplayName = "S14: December's returns in a heading band, with the amounts, statuses and actions the design shows")]
    public void S14_RowsAndCards()
    {
        var data = Use(Sample.December());

        var page = Page(data);

        Assert.Equal(["December 2026"], page.Rows.OfType<GstReturnGroupItem>().Select(g => g.Title));
        Assert.Equal(
        [
            ("GSTR-1", "Sales", "Dec 2026", "11/01/2027", "Overdue", "₹2,16,050 on sales"),
            ("GSTR-2B", "Purchases", "Dec 2026", "14/01/2027", "Ready", ""),
            ("GSTR-3B", "Summary and payment", "Dec 2026", "20/01/2027", "Due", "₹1,27,742 to pay"),
        ], RowsOf(page).Select(r => (r.Return, r.What, r.Period, r.Due, r.Status, r.Amount)));
        var gstr1 = RowsOf(page)[0];
        Assert.Equal("Late fee so far ₹200", gstr1.Note);
        Assert.Contains("₹50 a day, ₹20 for a nil return", gstr1.NoteTip);
        Assert.True(RowsOf(page)[2].CanMarkFiled);
        Assert.False(RowsOf(page)[1].CanMarkFiled);

        Assert.Equal(("₹1,27,742", "GSTR-3B, December"), (page.OwedNow, page.OwedNowDetail));
        Assert.Equal(("GSTR-1 · 11/01/2027", "Overdue by 4 days"), (page.NextFilingDue, page.NextFilingDueDetail));
        Assert.Equal(("₹99,108", "December, from your purchases"), (page.ThirdCardValue, page.ThirdCardDetail));
        Assert.False(page.ShowsTabs);
        Assert.Equal(["2026-27"], page.Years);
    }

    [Fact(DisplayName = "S20: Mark as filed on GSTR-3B records ₹1,27,742 paid in cash, with undo and redo")]
    public void MarkFiled_Gstr3b_RecordsThePayment()
    {
        var data = Use(Sample.December());
        var window = new GstFileModalViewModel(() => data, Sample.Rules);

        window.Open(Entry(data, "gstr-3b", 12));
        window.FiledOn = new DateTimeOffset(2027, 1, 19, 0, 0, 0, TimeSpan.Zero);
        window.Challan = "27011900012345";
        window.Arn = "AA271226001234B";

        Assert.Equal("File GSTR-3B Dec 2026", window.Title);
        Assert.Equal(["Tax owed", "Paid with credit"], window.Lines.Select(l => l.Label));
        Assert.Contains("2,26,850", window.Lines[0].Amount);
        Assert.Contains("99,108", window.Lines[1].Amount);
        Assert.Contains("1,27,742", window.NetText);

        window.ConfirmCommand.Execute(null);

        Assert.False(window.IsOpen);
        var filed = Assert.Single(data.GstFiledReturns!);
        Assert.Equal(("AA271226001234B", "27011900012345", 1_27_742m), (filed.Arn, filed.Challan, filed.Amount!.Value));
        Assert.Equal(1_27_742m, Assert.Single(data.SalesTaxFilings).Owed);
        Assert.Equal(("Filed", "₹1,27,742 paid"), RowsOf(Page(data)).Where(r => r.Return == "GSTR-3B").Select(r => (r.Status, r.Amount)).Single());

        Undo();
        Assert.Null(data.GstFiledReturns);
        Assert.Empty(data.SalesTaxFilings);

        Redo();
        Assert.Single(data.GstFiledReturns!);
        Assert.Single(data.SalesTaxFilings);
    }

    [Fact(DisplayName = "CGST Act s.50(1): a CMP-08 paid 30 days late records ₹275.18 of interest as an expense on the day it was paid, with undo and redo")]
    public void MarkPaid_LateCmp08_RecordsTheInterest()
    {
        var data = Use(CompositionReturnsTests.SaiKirana());
        var window = new GstFileModalViewModel(() => data, Sample.Rules);

        window.Open(Entry(data, "cmp-08", 10));
        window.FiledOn = new DateTimeOffset(new DateTime(2027, 1, 18));
        Assert.Equal(["Tax owed"], window.Lines.Select(l => l.Label));
        window.FiledOn = new DateTimeOffset(new DateTime(2027, 2, 17));
        window.Challan = "27021700012345";

        Assert.Equal(["Tax owed", "Interest for paying late"], window.Lines.Select(l => l.Label));
        Assert.Contains("275.18", window.Lines[1].Amount);
        Assert.Contains("18,875.18", window.NetText);

        window.ConfirmCommand.Execute(null);

        var filed = data.GstFiledReturns!.Single(f => f.ReturnId == "cmp-08" && f.PeriodStart == new DateTime(2026, 10, 1));
        var interest = data.Expenses.Single(e => e.Id == filed.InterestExpenseId);
        Assert.Equal((275.18m, new DateTime(2027, 2, 17), "Interest on late CMP-08, Oct 2026 to Dec 2026"), (interest.Total, interest.Date, interest.Description));
        var product = data.Products.Single(p => p.Id == interest.LineItems[0].ProductId);
        Assert.Equal(("GST Interest", "GST Interest"), (product.Name, data.Categories.Single(c => c.Id == product.CategoryId).Name));
        Assert.Equal(18_600m, data.SalesTaxFilings.Single(f => f.Id == filed.SalesTaxFilingId).Owed);

        Undo();
        Assert.DoesNotContain(interest, data.Expenses);
        Assert.DoesNotContain(product, data.Products);

        Redo();
        Assert.Contains(interest, data.Expenses);
        Assert.Contains(product, data.Products);

        GstFileModalViewModel.UndoFiling(Entry(data, "cmp-08", 10));
        Assert.DoesNotContain(interest, data.Expenses);

        Undo();
        Assert.Contains(interest, data.Expenses);
    }

    [Fact]
    public void MarkFiled_BeforeThePeriodEnds_AsksForALaterDate()
    {
        var data = Use(Sample.December());
        var window = new GstFileModalViewModel(() => data, Sample.Rules);

        window.Open(Entry(data, "gstr-1", 12));
        window.FiledOn = new DateTimeOffset(2026, 12, 31, 0, 0, 0, TimeSpan.Zero);
        window.ConfirmCommand.Execute(null);

        Assert.True(window.IsOpen);
        Assert.NotEmpty(window.DateError);
        Assert.False(window.PaysTax);
        Assert.Null(data.GstFiledReturns);
    }

    [Fact(DisplayName = "S24: a nil GSTR-3B is filed by SMS to 14409 and marked filed with its ARN")]
    public void S24_NilGstr3bBySms()
    {
        var data = Use(Sample.Shop());
        Sample.Sale(data, new DateTime(2026, 11, 3), 1_00_000m);
        var page = Page(data);
        var nil = RowsOf(page).Single(r => r.Return == "GSTR-3B" && r.Period == "Dec 2026");
        Assert.Equal(("Nil", true), (nil.Status, nil.CanFileBySms));
        var window = new NilReturnSmsModalViewModel(() => data, Sample.Rules);

        window.Open(nil.Entry);

        Assert.Equal("File a nil GSTR-3B by SMS", window.Title);
        Assert.Equal("NIL 3B 27AKXPD4821M1ZM 122026", window.Message);
        Assert.Equal("CNF 3B <code>", window.Reply);
        Assert.Contains("14409", window.Intro);
        Assert.Contains("Dec 2026", window.Intro);

        window.Arn = "AA271226009876Z";
        window.FiledOn = new DateTimeOffset(2027, 1, 16, 0, 0, 0, TimeSpan.Zero);
        window.MarkFiledCommand.Execute(null);

        var filed = Assert.Single(data.GstFiledReturns!);
        Assert.Equal((true, true, "AA271226009876Z"), (filed.Nil, filed.BySms, filed.Arn));
        Assert.Equal(0m, Assert.Single(data.SalesTaxFilings).Owed);
    }

    [Fact]
    public void UndoFiling_TakesTheReturnAndItsPaymentBack_WithUndo()
    {
        var data = Use(Sample.December());
        GstFileModalViewModel.Record(data, Entry(data, "gstr-3b", 12), new GstFilingDetails(new DateTime(2027, 1, 19)), nil: false, Sample.Rules);
        App.UndoRedoManager.Clear();

        GstFileModalViewModel.UndoFiling(Entry(data, "gstr-3b", 12));

        Assert.Null(data.GstFiledReturns);
        Assert.Empty(data.SalesTaxFilings);
        Undo();
        Assert.Single(data.GstFiledReturns!);
        Assert.Single(data.SalesTaxFilings);
    }

    [Fact]
    public void TheGstReturnsPage_IsForAnIndianCompanyWithGst()
    {
        var india = Sample.Shop();
        var none = Sample.Shop();
        none.Settings.Company.SalesTaxRegistrations.Clear();

        Assert.True(GstReturnsPageViewModel.AppliesTo(india));
        Assert.False(GstReturnsPageViewModel.AppliesTo(none));
        Assert.False(GstReturnsPageViewModel.AppliesTo(null));
    }

    [Fact]
    public void ACompositionDealer_SeesSalesThisYearAndTheCompositionRate()
    {
        var data = Use(Sample.Shop(SalesTaxFrequency.Quarterly, "composition"));
        Sample.Sale(data, new DateTime(2026, 11, 5), 2_00_000m, "IN:composition");

        var page = Page(data);

        Assert.True(page.IsComposition);
        Assert.Equal(("₹2,00,000", "Composition limit ₹1,50,00,000"), (page.ThirdCardValue, page.ThirdCardDetail));
        Assert.Equal(("1%", "0.5% CGST, 0.5% SGST"), (page.FourthCardValue, page.FourthCardDetail));
        Assert.Equal(("₹2,000", "CMP-08, Oct–Dec"), (page.OwedNow, page.OwedNowDetail));
        Assert.Equal(["October–December 2026", "Annual"], page.Rows.OfType<GstReturnGroupItem>().Select(g => g.Title));
    }
}
