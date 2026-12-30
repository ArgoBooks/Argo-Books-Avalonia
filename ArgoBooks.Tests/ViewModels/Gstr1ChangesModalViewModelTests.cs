using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Services;
using ArgoBooks.Tests.Services.India;
using ArgoBooks.ViewModels;
using Xunit;
using static ArgoBooks.Tests.Services.India.Gstr1AmendmentsTests;
using static ArgoBooks.Tests.Services.India.IndiaSampleBooks;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The changes after filing window (S17) on the sample shop's December, filed on 10 January 2027 and opened on 15 January.</summary>
public class Gstr1ChangesModalViewModelTests : ModalViewModelTestBase
{
    private readonly CompanyData _books = Filed();
    private readonly List<GstAmendmentFiling> _filings = [];
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"argo-gstr1a-{Guid.NewGuid():N}");

    private Gstr1ChangesModalViewModel Window()
    {
        var window = new Gstr1ChangesModalViewModel(() => _books, GstReturnListTests.Rules, () => GstReturnListTests.Today,
            request => Task.FromResult<string?>(Path.Combine(_folder, request.SuggestedName)), _filings.Add);
        window.Open(Entry(_books));
        return window;
    }

    [Fact(DisplayName = "S17: the GSTIN added to INV/26-27/0430 is listed from 7 to 4A, with steps for the next GSTR-1, since GSTR-1A can't take it")]
    public void GstinAdded_StepsForTheNextGstr1()
    {
        Invoice(_books, 430).CustomerId = Sharma;

        var window = Window();

        Assert.True(window.IsOpen);
        Assert.Equal("Changes after filing · December 2026", window.Title);
        Assert.Equal("GSTR-1 was filed on 10 January 2027. These records have changed in your books since.", window.Intro);
        var row = Assert.Single(window.Rows);
        Assert.Equal(("Customer GSTIN added", "INV/26-27/0430", DateFormatService.Format(new DateTime(2026, 12, 14)), "Sharma Interiors Pvt Ltd", "7 → 4A"),
            (row.Change, row.Document, row.Date, row.Customer, row.Table));
        Assert.Equal("Consumer sale\nMaharashtra 18%\nTaxable 16,000.00\nCGST 1,440.00\nSGST 1,440.00", row.AsFiled);
        Assert.Equal("27AAQCS5512K1ZW\nTaxable 16,000.00\nCGST 1,440.00\nSGST 1,440.00", row.Now);
        Assert.Equal("GSTR-1A can't change a customer's GSTIN, so this goes in your next GSTR-1.", row.Note);
        Assert.Equal("Effect on tax: none. ₹2,16,050.00 before and after.", window.Effect);

        Assert.False(window.HasSteps);
        Assert.True(window.HasNextSteps);
        Assert.Equal("Enter these as amendments in your next GSTR-1:", window.NextStepsTitle);
        Assert.Equal(
        [
            "When you prepare your next GSTR-1 on gst.gov.in, upload Argo Books' file for it first, then enter these on the portal. Argo Books doesn't add them to the file.",
            $"In 4A, add INV/26-27/0430 of {DateFormatService.Format(new DateTime(2026, 12, 14))} for 27AAQCS5512K1ZW as shown.",
            "In 10 - Amended B2C (Others), choose December 2026 and 27-Maharashtra, and take ₹16,000.00 taxable, CGST ₹1,440.00, SGST ₹1,440.00 off its 18% line, leaving ₹5,24,000.00 taxable.",
            "In 12, enter what changed for each HSN code: B2B 9401 at 18%: +₹14,400.00 taxable, CGST +₹1,296.00, SGST +₹1,296.00; "
                + "B2B 9987 at 18%: +₹1,600.00 taxable, CGST +₹144.00, SGST +₹144.00; "
                + "B2C 9401 at 18%: −₹14,400.00 taxable, CGST −₹1,296.00, SGST −₹1,296.00; "
                + "B2C 9987 at 18%: −₹1,600.00 taxable, CGST −₹144.00, SGST −₹144.00.",
            "Once that GSTR-1 is filed, click Mark as amended.",
        ], window.NextSteps.Select(s => s.Text));
        Assert.Equal(["1", "2", "3", "4", "5"], window.NextSteps.Select(s => s.Number));
        Assert.False(window.HasWarning);
        Assert.False(window.ShowsGstr1AButton);
        Assert.True(window.ShowsAmendedButton);
    }

    [Fact(DisplayName = "An amount GSTR-1A can take gets its steps and the once-only warning; the GSTIN still waits for the next GSTR-1")]
    public void AmountAndGstin_SplitBetweenGstr1AAndTheNextGstr1()
    {
        Invoice(_books, 430).CustomerId = Sharma;
        Invoice(_books, 438).LineItems.Add(Line(_books, Lamp, 1));

        var window = Window();

        Assert.Equal(["Customer GSTIN added", "Amount changed"], window.Rows.Select(r => r.Change));
        Assert.Equal("Effect on tax: ₹576.00 more, from ₹2,16,050.00 to ₹2,16,626.00.", window.Effect);
        Assert.Equal("GSTR-1A has no upload file, so enter these on the portal:", window.StepsTitle);
        Assert.Equal(
        [
            "For GSTR-1A, on gst.gov.in open Services › Returns › Returns Dashboard, choose 2026-27 and December, and under GSTR-1A choose Prepare Online.",
            "In 9A - Amended B2B Invoice, amend INV/26-27/0438 as shown.",
            "In 12, enter what changed for each HSN code: B2B 9405 at 18%: +₹3,200.00 taxable, CGST +₹288.00, SGST +₹288.00.",
            "Choose Generate Summary, then Proceed to File/Summary, and file GSTR-1A with EVC or DSC. File GSTR-3B after it.",
            "Click Mark GSTR-1A as filed and paste the ARN.",
        ], window.Steps.Select(s => s.Text));
        Assert.Equal("These go in your next GSTR-1 instead:", window.NextStepsTitle);
        Assert.Equal("GSTR-1A can be filed only once for December, and only before GSTR-3B.", window.Warning);
        Assert.True(window.ShowsGstr1AButton);
        Assert.True(window.CanMarkGstr1AFiled);
        Assert.False(window.ShowsAmendedButton);
    }

    [Fact(DisplayName = "A renumbered invoice shows its number and date as filed and now, with a 9A step that enters the revised number and date")]
    public void Renumbered_StepEntersTheRevisedNumberAndDate()
    {
        Invoice(_books, 438).InvoiceNumber = "INV/26-27/0438A";
        string day = DateFormatService.Format(new DateTime(2026, 12, 21));

        var window = Window();

        var row = Assert.Single(window.Rows);
        Assert.Equal(("Number or date changed", "INV/26-27/0438A", "4A"), (row.Change, row.Document, row.Table));
        Assert.StartsWith($"INV/26-27/0438 · {day}\n27AAJFC8821P1ZT\n", row.AsFiled);
        Assert.StartsWith($"INV/26-27/0438A · {day}\n27AAJFC8821P1ZT\n", row.Now);
        Assert.Equal(
        [
            "For GSTR-1A, on gst.gov.in open Services › Returns › Returns Dashboard, choose 2026-27 and December, and under GSTR-1A choose Prepare Online.",
            $"In 9A - Amended B2B Invoice, amend INV/26-27/0438 of {day}: enter INV/26-27/0438A of {day} as its revised number and date, and the rest as shown.",
            "Choose Generate Summary, then Proceed to File/Summary, and file GSTR-1A with EVC or DSC. File GSTR-3B after it.",
            "Click Mark GSTR-1A as filed and paste the ARN.",
        ], window.Steps.Select(s => s.Text));
        Assert.Equal("Effect on tax: none. ₹2,16,050.00 before and after.", window.Effect);
    }

    [Fact(DisplayName = "The IFF's changes go in the next IFF or the quarter's GSTR-1, with no GSTR-1A or HSN step; Mark as amended clears them, with undo")]
    public void Iff_StepsForTheNextIffOrTheQuartersGstr1()
    {
        var books = IffBooks();
        Invoice(books, 501).LineItems.Add(Line(books, Chair, 1, 3_200m));
        var window = new Gstr1ChangesModalViewModel(() => books, GstReturnListTests.Rules, () => IffLookedAt, openFiling: _filings.Add);

        window.Open(IffEntry(books, IffLookedAt));

        Assert.True(window.IsOpen);
        Assert.Equal("Changes after filing · IFF October 2026", window.Title);
        Assert.Equal("The IFF was filed on 10 November 2026. These records have changed in your books since.", window.Intro);
        Assert.Equal(("Amount changed", "INV/26-27/0501", "4A"), (Assert.Single(window.Rows).Change, window.Rows[0].Document, window.Rows[0].Table));
        Assert.Equal("Effect on tax: ₹576.00 more, from ₹6,912.00 to ₹7,488.00.", window.Effect);
        Assert.False(window.HasSteps);
        Assert.Equal("Enter these as amendments in your next IFF or in the quarter's GSTR-1:", window.NextStepsTitle);
        Assert.Equal(
        [
            "When you prepare your next IFF or the quarter's GSTR-1 on gst.gov.in, upload Argo Books' file for it first, then enter these on the portal. Argo Books doesn't add them to the file.",
            "In 9A - Amended B2B Invoice, amend INV/26-27/0501 as shown.",
            "Once that IFF or GSTR-1 is filed, click Mark as amended.",
        ], window.NextSteps.Select(s => s.Text));
        Assert.False(window.HasWarning);
        Assert.False(window.ShowsGstr1AButton);
        Assert.True(window.ShowsAmendedButton);

        window.MarkAmendedCommand.Execute(null);
        var filing = Assert.Single(_filings);
        Assert.Equal(("Amendments to IFF Oct 2026", "When the IFF or GSTR-1 with these amendments was filed, and its ARN", IffFiledOn),
            (filing.Title, filing.Subtitle, filing.Earliest));
        filing.Record(new GstFilingDetails(new DateTime(2026, 12, 11)));

        Assert.Equal(0, IffEntry(books, IffLookedAt).ChangeCount);
        Undo();
        Assert.Equal(1, IffEntry(books, IffLookedAt).ChangeCount);
        Redo();
        Assert.Equal(0, IffEntry(books, IffLookedAt).ChangeCount);
    }

    [Fact(DisplayName = "Mark GSTR-1A as filed records a copy with undo; the window then lists only the GSTIN, for the next GSTR-1")]
    public void MarkGstr1AFiled_KeepsTheCopy_WithUndo()
    {
        Invoice(_books, 430).CustomerId = Sharma;
        Invoice(_books, 438).LineItems.Add(Line(_books, Lamp, 1));
        var window = Window();

        window.MarkGstr1AFiledCommand.Execute(null);

        Assert.False(window.IsOpen);
        var filing = Assert.Single(_filings);
        Assert.Equal(("File GSTR-1A Dec 2026", "Mark as filed", new DateTime(2027, 1, 11)), (filing.Title, filing.ConfirmText, filing.Earliest));
        filing.Record(new GstFilingDetails(new DateTime(2027, 1, 16), "AA2701270054321"));

        Assert.Equal(1, Entry(_books).ChangeCount);
        var again = Window();
        Assert.Equal("GSTR-1A was filed on 16 January 2027. These records have changed in your books since.", again.Intro);
        Assert.Equal("Customer GSTIN added", Assert.Single(again.Rows).Change);
        Assert.Equal("", again.Rows[0].Note);
        Assert.Equal("GSTR-1A for December was filed on 16 January 2027, and it can be filed only once. Enter these as amendments in your next GSTR-1 on the portal (tables 9A, 9C and 10).",
            again.Warning);
        Assert.True(again.ShowsAmendedButton);

        Undo();
        Assert.Equal(2, Entry(_books).ChangeCount);
        Redo();
        Assert.Equal(1, Entry(_books).ChangeCount);
    }

    [Fact(DisplayName = "Once GSTR-3B is filed, GSTR-1A is closed and every change goes in the next GSTR-1; Mark as amended clears them")]
    public void Gstr3bFiled_ClosesGstr1A()
    {
        Invoice(_books, 438).LineItems.Add(Line(_books, Lamp, 1));
        Gstr1AmendmentsTests.File(_books, "gstr-3b", new DateTime(2027, 1, 14));

        var window = Window();

        Assert.Equal("GSTR-3B for December is filed, so GSTR-1A is closed. Enter these as amendments in your next GSTR-1 on the portal (tables 9A, 9C and 10).", window.Warning);
        Assert.False(window.HasSteps);
        Assert.Equal("In 9A - Amended B2B Invoice, amend INV/26-27/0438 as shown.", window.NextSteps[1].Text);
        Assert.True(window.ShowsAmendedButton);

        window.MarkAmendedCommand.Execute(null);
        var filing = Assert.Single(_filings);
        Assert.Equal(("Amendments to GSTR-1 Dec 2026", "Mark as amended"), (filing.Title, filing.ConfirmText));
        filing.Record(new GstFilingDetails(new DateTime(2027, 2, 10)));

        Assert.Equal(0, Entry(_books).ChangeCount);
    }

    [Fact(DisplayName = "GSTR-1 filed early: GSTR-1A's button waits for the due date, and the warning says when it opens")]
    public void FiledEarly_WaitsForTheDueDate()
    {
        var books = S17Books();
        Gstr1AmendmentsTests.File(books, Gstr1.ReturnId, new DateTime(2027, 1, 9), new DateTime(2027, 1, 10));
        Invoice(books, 438).LineItems.Add(Line(books, Lamp, 1));
        var window = new Gstr1ChangesModalViewModel(() => books, GstReturnListTests.Rules, () => new DateTime(2027, 1, 10), openFiling: _filings.Add);

        window.Open(Entry(books, today: new DateTime(2027, 1, 10)));

        Assert.Equal("GSTR-1A for December opens on 11 January 2027, the day GSTR-1 is due. It can be filed only once, and only before GSTR-3B.", window.Warning);
        Assert.True(window.ShowsGstr1AButton);
        Assert.False(window.CanMarkGstr1AFiled);
        window.MarkGstr1AFiledCommand.Execute(null);
        Assert.Empty(_filings);
    }

    [Fact(DisplayName = "The filing window takes a GSTR-1A date no earlier than the day it opened, and hands back the ARN")]
    public void FilingWindow_ChecksTheDate()
    {
        var recorded = new List<GstFilingDetails>();
        var file = new GstFileModalViewModel(() => _books, GstReturnListTests.Rules);
        file.OpenFor(new GstAmendmentFiling("File GSTR-1A Dec 2026", "", "Mark as filed", "", new DateTime(2027, 1, 11), recorded.Add));

        Assert.True(file.IsOpen);
        Assert.True(file.HasArn);
        Assert.False(file.PaysTax);
        file.FiledOn = new DateTimeOffset(2027, 1, 10, 0, 0, 0, TimeSpan.Zero);
        file.ConfirmCommand.Execute(null);
        Assert.Equal($"The date can't be before {DateFormatService.Format(new DateTime(2027, 1, 11))}.", file.DateError);
        Assert.Empty(recorded);

        file.FiledOn = new DateTimeOffset(2027, 1, 16, 0, 0, 0, TimeSpan.Zero);
        file.Arn = "AA2701270054321";
        file.ConfirmCommand.Execute(null);

        Assert.False(file.IsOpen);
        Assert.Equal((new DateTime(2027, 1, 16), "AA2701270054321"), (recorded[0].FiledOn, recorded[0].Arn));
    }

    [Fact(DisplayName = "Download PDF saves the changes and the steps")]
    public async Task DownloadPdf_SavesTheFile()
    {
        Invoice(_books, 430).CustomerId = Sharma;
        var window = Window();
        Directory.CreateDirectory(_folder);
        try
        {
            await window.DownloadPdfCommand.ExecuteAsync(null);

            Assert.Equal("Saved GSTR1_changes_27AKXPD4821M1ZM_122026.pdf.", window.Message);
            Assert.True(new FileInfo(Path.Combine(_folder, "GSTR1_changes_27AKXPD4821M1ZM_122026.pdf")).Length > 0);
        }
        finally
        {
            Directory.Delete(_folder, recursive: true);
        }
    }
}
