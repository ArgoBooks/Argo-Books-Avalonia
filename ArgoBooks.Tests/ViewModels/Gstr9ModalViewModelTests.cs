using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Services;
using ArgoBooks.ViewModels;
using ClosedXML.Excel;
using Xunit;
using static ArgoBooks.Tests.Services.India.IndiaSampleBooks;
using Rules = ArgoBooks.Tests.Services.India.GstReturnListTests;
using Sample = ArgoBooks.Tests.Services.India.Gstr9Sample;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The GSTR-9 window (S22) for the shop's 2025-26 on 29 December 2026.</summary>
public class Gstr9ModalViewModelTests : ModalViewModelTestBase
{
    private readonly List<GstReturnEntry> _marked = [];
    private bool _premium = true;
    private int _blocked;
    private string? _savedTo;

    private Gstr9ModalViewModel Window(CompanyData data)
    {
        data.Settings.Localization.DateFormat = "DD/MM/YYYY";
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(data));
        return new Gstr9ModalViewModel(() => data, () => Sample.Today, Rules.Rules, new GstReturnBooks(), () => _premium,
            () => _blocked++, (_, extension) => Task.FromResult<string?>(_savedTo = Path.Combine(Path.GetTempPath(), $"r7-{Guid.NewGuid():N}.{extension}")),
            _marked.Add);
    }

    private static GstReturnEntry Entry(CompanyData data) =>
        GstReturnList.For(data, Sample.Reg(data), Sample.Year, Sample.Today, Rules.Rules, new GstReturnBooks()).Single(e => e.Return.Rule.Id == Gstr9.ReturnId);

    private static Gstr9Card Part(Gstr9ModalViewModel window, string number) => window.Cards.OfType<Gstr9Card>().Single(c => c.Number == number);

    private static List<(string, string, string, string, string, string)> Rows(Gstr9Card card) =>
        card.Lines.Select(l => (l.Number, l.Label, l.A1, l.A2, l.A3, l.A4)).ToList();

    [Fact(DisplayName = "S22: 2025-26 shows the design's turnover, Part II sales, Part III credit and Part IV tax paid")]
    public void Open_ShowsTheYear()
    {
        var data = Sample.Books();
        var window = Window(data);

        window.Open(Entry(data));

        Assert.True(window.IsOpen);
        Assert.Equal("GSTR-9 · 2025-26", window.Title);
        Assert.Equal("Annual return. Needed because your 2025-26 turnover, ₹2,40,00,000, is over ₹2\u00A0crore.", window.Subtitle);
        Assert.Equal("GSTR-9C isn't needed: that's only over ₹5\u00A0crore.", window.AuditNote);
        Assert.Equal((false, "Due 31/12/2026"), (window.IsFiled, window.FiledText));
        Assert.Equal(
        [
            ("4A", "Sales to consumers", "1,33,20,000.00", "3,24,000.00", "9,84,800.00", "9,84,800.00"),
            ("4B", "Sales to registered businesses", "1,09,20,000.00", "4,32,000.00", "7,66,800.00", "7,66,800.00"),
            ("4G", "Reverse-charge purchases", "7,20,000.00", "0.00", "64,800.00", "64,800.00"),
            ("4I", "Credit notes (−)", "2,40,000.00", "0.00", "21,600.00", "21,600.00"),
            ("4N", "Total", "2,47,20,000.00", "7,56,000.00", "17,94,800.00", "17,94,800.00"),
        ], Rows(Part(window, "Part II")));
        Assert.Equal(
        [
            ("6A", "Credit claimed in GSTR-3Bs", "", "4,80,000.00", "3,10,000.00", "3,10,000.00"),
            ("6B", "Inputs", "", "4,80,000.00", "2,20,000.00", "2,20,000.00"),
            ("6B", "Input services", "", "0.00", "25,200.00", "25,200.00"),
            ("6C", "Reverse charge, unregistered suppliers", "", "0.00", "64,800.00", "64,800.00"),
            ("6O", "Total of 6B to 6N", "", "4,80,000.00", "3,10,000.00", "3,10,000.00"),
            ("6J", "Difference from the credit claimed", "", "0.00", "0.00", "0.00"),
            ("8A", "Credit in GSTR-2B", "", "", "", ""),
        ], Rows(Part(window, "Part III")));
        var paid = Assert.Single(window.Cards.OfType<Gstr9PaymentCard>());
        Assert.Equal(
        [
            ("IGST", "7,56,000.00", "4,80,000.00", "2,76,000.00"),
            ("CGST", "17,94,800.00", "3,10,000.00", "14,84,800.00"),
            ("SGST", "17,94,800.00", "3,10,000.00", "14,84,800.00"),
        ], paid.Lines.Select(l => (l.Label, l.A1, l.A2, l.A3)).ToList());
        Assert.DoesNotContain(window.Cards.OfType<Gstr9Card>().SelectMany(c => c.Lines), l => l.HasBooks);
        Assert.False(window.HasNextYear);
        Assert.False(window.HasNote);
        Assert.Equal(4, window.Steps.Count);
        Assert.True(window.CanMarkFiled);
    }

    [Fact(DisplayName = "S22: filed on 29 December, with a sale added to March since, the line shows Filed and Books")]
    public void Filed_ShowsTheBooksBeside()
    {
        var data = Sample.Books();
        var entry = Entry(data);
        var (filed, _) = GstFilings.Record(data, entry.Registration, entry.Return, entry.Figures, new GstFilingDetails(new DateTime(2026, 12, 29)), rules: Rules.Rules);
        GstFilings.Add(data, filed, null);
        Sample.Sell(data, 900, new DateTime(2026, 3, 25), Sample.WalkIn, Line(data, Lamp, 10));
        var window = Window(data);

        window.Open(Entry(data));

        Assert.Equal((true, "Filed 29/12/2026"), (window.IsFiled, window.FiledText));
        var sales = Part(window, "Part II").Lines.Single(l => l.Number == "4A");
        Assert.True(sales.HasBooks);
        Assert.Equal(("1,33,20,000.00", "1,33,52,000.00", "9,84,800.00", "9,87,680.00"), (sales.A1, sales.B1, sales.A3, sales.B3));
        Assert.StartsWith("Where your books changed after a return was filed", window.Note);
        Assert.Equal(3, window.Steps.Count);
        Assert.False(window.CanMarkFiled);
    }

    [Fact(DisplayName = "S22: GSTR-9C is needed over ₹5 crore, and the window says a chartered accountant usually prepares it")]
    public void OverFiveCrore_NeedsGstr9c()
    {
        var data = Sample.Books(file: false);
        Sample.Sell(data, 900, new DateTime(2025, 6, 2), Sample.WalkIn, Line(data, Table, 800));
        Sample.File(data);
        var window = Window(data);

        window.Open(Entry(data));

        Assert.Equal("GSTR-9C is needed too, as your turnover is over ₹5\u00A0crore. A chartered accountant usually prepares it; Argo Books doesn't.", window.AuditNote);
    }

    [Fact(DisplayName = "S22: Part V lists an amendment filed in May 2026, with its tax in 14")]
    public void NextYearAmendment_ShowsPartV()
    {
        var data = Sample.Books();
        Sample.Sale(data, Goa, 2, 2026).LineItems[2].UnitPrice = 23_200m;
        Sample.Amend(data, new DateTime(2026, 2, 1), new DateTime(2026, 5, 11));
        var window = Window(data);

        window.Open(Entry(data));

        Assert.True(window.HasNextYear);
        Assert.Equal(
        [
            ("10", "Sales added in the next year's returns", "20,000.00", "3,600.00", "0.00", "0.00"),
            ("14", "Extra tax on 10 and 11", "", "3,600.00", "0.00", "0.00"),
        ], Rows(Part(window, "Part V")));
    }

    [Fact(DisplayName = "Rows the form marks (−) show above zero in the window and the PDF, as the offline tool and the portal take them, and the totals stay")]
    public void SubtractedRows_ShowAboveZero()
    {
        var data = Sample.Books();
        Sample.Sale(data, Sample.Kothari, 1, 2026).LineItems[2].UnitPrice = 4_000m;
        Sample.Amend(data, new DateTime(2026, 1, 1), new DateTime(2026, 3, 11));
        Sample.Sale(data, Goa, 2, 2026).LineItems[2].UnitPrice = 1_200m;
        Sample.Amend(data, new DateTime(2026, 2, 1), new DateTime(2026, 5, 11));
        CreditNoteOn(data, Sample.Sale(data, Sample.Kothari, 3, 2026), new DateTime(2026, 3, 25));
        var window = Window(data);

        window.Open(Entry(data));

        var sales = Part(window, "Part II").Lines.ToDictionary(l => l.Number);
        Assert.Equal(("Credit notes (−)", "2,40,000.00", "21,600.00"), (sales["4I"].Label, sales["4I"].A1, sales["4I"].A3));
        Assert.Equal(("2,41,000.00", "21,690.00"), (sales["4I"].B1, sales["4I"].B3));
        Assert.Equal(("Amendments that reduce (−)", "6,000.00", "540.00"), (sales["4L"].Label, sales["4L"].A1, sales["4L"].A3));
        Assert.Equal(("2,47,14,000.00", "17,94,260.00"), (sales["4N"].A1, sales["4N"].A3));
        var reduced = Part(window, "Part V").Lines.Single(l => l.Number == "11");
        Assert.Equal(("Sales reduced in the next year's returns (−)", "2,000.00", "360.00"), (reduced.Label, reduced.A1, reduced.A2));

        var pdf = window.Print(data).Sections.SelectMany(s => s.Lines).ToDictionary(l => l.Number + l.Label);
        Assert.Equal(["6,000.00", "0.00", "540.00", "540.00"], pdf["4LAmendments that reduce (−)"].Columns);
        Assert.Equal(["2,41,000.00", "0.00", "21,690.00", "21,690.00"], Assert.Single(pdf["4ICredit notes (−)"].Sources).Columns);
    }

    /// <summary>A credit note of ₹1,000 of fitting, with ₹90 each of CGST and SGST.</summary>
    private static void CreditNoteOn(CompanyData data, Invoice invoice, DateTime date) =>
        (data.CorrectionNotes ??= []).Add(new CorrectionNote
        {
            Id = "CN/25-26/0900", Number = "CN/25-26/0900", Kind = DocumentKind.CreditNote, Date = date, InvoiceId = invoice.Id,
            CustomerId = Sample.Kothari, Status = CorrectionNoteStatus.Issued, Series = new SeriesNumber { Kind = DocumentKind.CreditNote, Year = 2025, Number = 900 },
            Lines = [new CorrectionNoteLine { LineIndex = 2, Hsn = "9987", GstRate = 18m, TaxCodeId = "IN:cgst-sgst-18", Taxable = 1_000m }],
            Taxable = 1_000m, Tax = 180m, Total = 1_180m
        });

    [Fact(DisplayName = "S22: Part VI's Show opens the HSN summary of the year's sales")]
    public void Hsn_ShowsAndHides()
    {
        var data = Sample.Books();
        var window = Window(data);
        window.Open(Entry(data));

        Assert.Equal((false, "Show"), (window.ShowsHsn, window.HsnButtonText));
        window.ToggleHsnCommand.Execute(null);

        Assert.Equal((true, "Hide"), (window.ShowsHsn, window.HsnButtonText));
        Assert.Equal(window.Return!.Hsn.Count + 1, window.HsnRows.Count);
        Assert.Equal(("", "Total", "2,40,00,000.00"), (window.HsnRows[^1].Hsn, window.HsnRows[^1].Description, window.HsnRows[^1].Taxable));
    }

    [Fact(DisplayName = "S22: Mark as filed opens the filing window for the GSTR-9 row")]
    public void MarkAsFiled_OpensTheFilingWindow()
    {
        var data = Sample.Books();
        var window = Window(data);
        window.Open(Entry(data));

        window.MarkAsFiledCommand.Execute(null);

        Assert.Equal(Gstr9.ReturnId, Assert.Single(_marked).Return.Rule.Id);
    }

    [Fact(DisplayName = "S22: the Excel download is Premium and opens the upgrade window without it")]
    public async Task Excel_IsPremium()
    {
        _premium = false;
        var data = Sample.Books();
        var window = Window(data);
        window.Open(Entry(data));

        await window.DownloadExcelCommand.ExecuteAsync(null);

        Assert.True(window.ShowsPremiumLock);
        Assert.Equal(1, _blocked);
        Assert.Null(_savedTo);
    }

    [Fact(DisplayName = "S22: the Excel download has the offline tool's sheets, and the PDF saves")]
    public async Task Downloads_Save()
    {
        var data = Sample.Books();
        var window = Window(data);
        window.Open(Entry(data));

        await window.DownloadExcelCommand.ExecuteAsync(null);
        try
        {
            using (var workbook = new XLWorkbook(_savedTo!))
                Assert.Equal("4A", workbook.Worksheet("4 Outward").Cell(2, 1).GetString());
            Assert.Equal("Saved " + Path.GetFileName(_savedTo) + ".", window.Message);
        }
        finally
        {
            File.Delete(_savedTo!);
        }

        await window.DownloadPdfCommand.ExecuteAsync(null);
        try
        {
            Assert.StartsWith("%PDF", File.ReadAllText(_savedTo!)[..4]);
            Assert.False(window.MessageIsError);
        }
        finally
        {
            File.Delete(_savedTo!);
        }
    }

    [Fact(DisplayName = "The Excel's guide line has a translation key of its own, apart from the GSTR-4 window's")]
    public async Task ExcelGuide_HasItsOwnKey()
    {
        var data = Sample.Books();
        var window = Window(data);
        window.Open(Entry(data));

        await window.DownloadExcelCommand.ExecuteAsync(null);
        string guide;
        try
        {
            using var workbook = new XLWorkbook(_savedTo!);
            guide = workbook.Worksheet("Home").Cell(4, 1).GetString();
        }
        finally
        {
            File.Delete(_savedTo!);
        }

        Assert.Contains("GSTR-9", guide, StringComparison.Ordinal);
        Assert.NotEqual(LanguageService.GetStringKey("Copy each sheet's rows into the sheet of the same name in GSTN's GSTR-4 (Annual) offline tool."),
            LanguageService.GetStringKey(guide));
    }
}
