using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.ViewModels;
using ClosedXML.Excel;
using Xunit;
using Books = ArgoBooks.Tests.Services.India.CompositionReturnsTests;
using Sample = ArgoBooks.Tests.Services.India.GstReturnListTests;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The CMP-08 and GSTR-4 window (S21) for Sai Kirana Stores on 15 January 2027.</summary>
public class CompositionReturnModalViewModelTests : ModalViewModelTestBase
{
    private readonly List<GstReturnEntry> _marked = [];
    private bool _premium = true;
    private int _blocked;
    private string? _savedTo;

    private CompositionReturnModalViewModel Window(CompanyData data)
    {
        data.Settings.Localization.DateFormat = "DD/MM/YYYY";
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(data));
        return new CompositionReturnModalViewModel(() => data, () => Sample.Today, Sample.Rules, new GstReturnBooks(), () => _premium,
            () => _blocked++, (_, extension) => Task.FromResult<string?>(_savedTo = Path.Combine(Path.GetTempPath(), $"r6-{Guid.NewGuid():N}.{extension}")),
            _marked.Add);
    }

    private static GstReturnEntry Entry(CompanyData data, string returnId, int month) =>
        GstReturnList.For(data, Sample.Reg(data), new DateTime(2026, 4, 1), Sample.Today, Sample.Rules, new GstReturnBooks())
            .Single(e => e.Return.Rule.Id == returnId && e.Return.PeriodStart.Month == month);

    private static List<(string, string, string, string, string)> Rows(CompositionCard card) =>
        card.Lines.Select(l => (l.Number, l.Label, l.Value, l.Cgst, l.Sgst)).ToList();

    [Fact(DisplayName = "S21: CMP-08 for October–December shows table 3, ₹18,600.00 to pay in cash, the rate and the limit")]
    public void Cmp08_ShowsTheQuarter()
    {
        var data = Books.SaiKirana();
        var window = Window(data);

        window.Open(Entry(data, "cmp-08", 10));

        Assert.True(window.IsOpen);
        Assert.True(window.IsCmp08Tab);
        Assert.Equal(("CMP-08 · October–December 2026", "Quarterly payment for composition dealers. Due 18/01/2027."), (window.Title, window.Subtitle));
        var card = Assert.Single(window.Cmp08Cards);
        Assert.False(card.ShowsIgst);
        Assert.Equal(
        [
            ("1", "Sales, including exempt", "18,60,000.00", "9,300.00", "9,300.00"),
            ("2", "Purchases where you pay the GST (reverse charge)", "0.00", "0.00", "0.00"),
            ("3", "Tax to pay (1+2)", "", "9,300.00", "9,300.00"),
            ("4", "Interest", "", "0.00", "0.00"),
            ("5", "Tax and interest (3+4)", "", "9,300.00", "9,300.00"),
        ], Rows(card));
        Assert.Equal("₹18,600.00", window.PayInCash);
        Assert.Equal("Composition is 1% of sales: 0.5% CGST and 0.5% SGST. You've sold ₹50,60,000 this year, under the ₹1.5\u00A0crore limit.", window.Note);
        Assert.False(window.HasWarning);
        Assert.Equal("On gst.gov.in, open Returns Dashboard, choose 2026-27 and the quarter, and open CMP-08 › Prepare Online.", window.Cmp08Steps[0].Text);
        Assert.True(window.CanMarkFiled);
    }

    [Fact(DisplayName = "S21: GSTR-4 for 2026-27 shows 4A by supplier, the four quarters, 1% sales so far and TDS from the portal")]
    public void Gstr4_ShowsTheYear()
    {
        var data = Books.SaiKirana();
        var window = Window(data);

        window.Open(Entry(data, "gstr-4", 4));

        Assert.True(window.IsGstr4Tab);
        Assert.Equal(("GSTR-4 · 2026-27", "Annual return for composition dealers. Due 30/06/2027."), (window.Title, window.Subtitle));
        Assert.Equal(["4", "5", "6", "7"], window.Gstr4Cards.Select(c => c.Number));
        Assert.Equal(
        [
            ("4A", "Nashik Wholesale Grocers", "26,40,000.00", "66,000.00", "66,000.00"),
            ("4A", "Godavari Oil Mills", "10,20,000.00", "25,500.00", "25,500.00"),
            ("4A", "Sahyadri Dairy Products", "7,60,000.00", "19,000.00", "19,000.00"),
            ("4B", "Reverse charge, from registered suppliers", "0.00", "0.00", "0.00"),
            ("4C", "From unregistered suppliers", "0.00", "0.00", "0.00"),
            ("4D", "Imported services", "0.00", "0.00", "0.00"),
        ], Rows(window.Gstr4Cards[0]));
        Assert.Equal("27AAKFN2210C1ZT", window.Gstr4Cards[0].Lines[0].Detail);
        Assert.Equal(
        [
            ("Q1", "April–June", "15,20,000.00", "7,600.00", "7,600.00"),
            ("Q2", "July–September", "16,80,000.00", "8,400.00", "8,400.00"),
            ("Q3", "October–December", "18,60,000.00", "9,300.00", "9,300.00"),
            ("Q4", "January–March", "not yet", "", ""),
        ], Rows(window.Gstr4Cards[1]));
        Assert.Equal([("", "1%, so far", "50,60,000.00", "25,300.00", "25,300.00")], Rows(window.Gstr4Cards[2]));
        Assert.False(window.Gstr4Cards[3].HasHeadings);
        Assert.False(window.CanMarkFiled);
        Assert.NotEmpty(window.Cmp08Cards);
    }

    [Fact(DisplayName = "S21: a filed quarter says when it was filed and can't be marked filed again")]
    public void FiledQuarter_ShowsItsFilingDate()
    {
        var data = Books.SaiKirana();
        var window = Window(data);

        window.Open(Entry(data, "cmp-08", 7));

        Assert.Equal("Quarterly payment for composition dealers. Filed 16/10/2026.", window.Subtitle);
        Assert.False(window.CanMarkFiled);
        Assert.Equal("₹16,800.00", window.PayInCash);
    }

    [Fact(DisplayName = "S21: Mark as filed opens the File window for the tab's return")]
    public void MarkAsFiled_OpensTheFileWindow()
    {
        var data = Books.SaiKirana();
        var window = Window(data);
        window.Open(Entry(data, "cmp-08", 10));

        window.MarkAsFiledCommand.Execute(null);

        var marked = Assert.Single(_marked);
        Assert.Equal(("cmp-08", new DateTime(2026, 10, 1)), (marked.Return.Rule.Id, marked.Return.PeriodStart));
    }

    [Fact(DisplayName = "At 90% of the ₹1.5 crore limit, a warning says to leave composition past it")]
    public void NearTheLimit_Warns()
    {
        var data = Sample.Shop(SalesTaxFrequency.Quarterly, "composition");
        Sample.Sale(data, new DateTime(2026, 6, 2), 1_40_00_000m, "IN:composition");
        var window = Window(data);

        window.Open(Entry(data, "cmp-08", 10));

        Assert.Equal("You've sold ₹1,40,00,000 this year. Past ₹1.5\u00A0crore you must leave composition and register for regular GST.", window.Warning);
    }

    [Fact(DisplayName = "Section 2: the Excel download is Premium and opens the upgrade window without it")]
    public async Task Excel_IsPremium()
    {
        var data = Books.SaiKirana();
        var window = Window(data);
        window.Open(Entry(data, "gstr-4", 4));
        _premium = false;

        await window.DownloadExcelCommand.ExecuteAsync(null);

        Assert.Equal(1, _blocked);
        Assert.Null(_savedTo);
    }

    [Fact(DisplayName = "GSTN's GSTR-4 offline tool: the Excel has its sheets, with 4A by GSTIN and table 6's 1% row")]
    public async Task Excel_FollowsTheOfflineTool()
    {
        var data = Books.SaiKirana();
        var window = Window(data);
        window.Open(Entry(data, "gstr-4", 4));

        await window.DownloadExcelCommand.ExecuteAsync(null);

        try
        {
            using var workbook = new XLWorkbook(_savedTo!);
            Assert.Equal(["Home", "4A. B2B", "4B. B2BRC", "4C. URP", "4D. IMPS", "5. CMP-08", "6. Inward outward supplies"],
                workbook.Worksheets.Select(s => s.Name));
            var b2b = workbook.Worksheet("4A. B2B");
            Assert.Equal(("27AAKFN2210C1ZT", "27-Maharashtra", "Intra-State", 26_40_000d, 5d, 66_000d),
                (b2b.Cell(2, 1).GetString(), b2b.Cell(2, 2).GetString(), b2b.Cell(2, 3).GetString(), b2b.Cell(2, 4).GetDouble(), b2b.Cell(2, 5).GetDouble(),
                    b2b.Cell(2, 7).GetDouble()));
            var supplies = workbook.Worksheet("6. Inward outward supplies");
            Assert.Equal((1d, 50_60_000d, 25_300d), (supplies.Cell(3, 3).GetDouble(), supplies.Cell(3, 4).GetDouble(), supplies.Cell(3, 6).GetDouble()));
            Assert.Equal("Saved " + Path.GetFileName(_savedTo) + ".", window.StatusMessage);
        }
        finally
        {
            File.Delete(_savedTo!);
        }
    }

    [Fact(DisplayName = "S21: Download PDF saves the tab shown")]
    public async Task Pdf_SavesTheReturn()
    {
        var data = Books.SaiKirana();
        var window = Window(data);
        window.Open(Entry(data, "cmp-08", 10));

        await window.DownloadPdfCommand.ExecuteAsync(null);

        try
        {
            Assert.StartsWith("%PDF", File.ReadAllText(_savedTo!)[..4]);
        }
        finally
        {
            File.Delete(_savedTo!);
        }
    }
}
