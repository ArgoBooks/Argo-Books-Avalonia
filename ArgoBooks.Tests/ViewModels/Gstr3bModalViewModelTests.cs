using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Tests.Services.India;
using ArgoBooks.ViewModels;
using Xunit;
using Sample = ArgoBooks.Tests.Services.India.GstReturnListTests;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The GSTR-3B window on the sample shop's December (S20), opened from the GST Returns page on 15 January 2027.</summary>
public class Gstr3bModalViewModelTests : ModalViewModelTestBase
{
    private readonly List<string> _upgrades = [];
    private readonly List<GstReturnEntry> _filed = [];
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"argo-gstr3b-{Guid.NewGuid():N}");

    private Gstr3bModalViewModel Window(CompanyData? data = null, bool premium = true, int month = 12)
    {
        data ??= Gstr3bSample.December();
        var window = new Gstr3bModalViewModel(() => data, Sample.Rules, () => premium,
            request => Task.FromResult<string?>(Path.Combine(_folder, request.SuggestedName)), _upgrades.Add, _filed.Add);
        window.Open(Gstr3bSample.Entry(data, month));
        return window;
    }

    private static GstFormCard Card(Gstr3bModalViewModel window, string number) =>
        window.Cards.OfType<GstFormCard>().Single(c => c.Number == number);

    private static GstFormLine Line(GstFormCard card, string number) => card.Lines.Single(l => l.Number == number);

    [Fact(DisplayName = "S20: 3.1 carries GSTR-1's sales locked, and 3.1(d) the rent and legal fees with their self-invoices")]
    public void Sales()
    {
        var window = Window();

        Assert.True(window.IsOpen);
        Assert.Equal("GSTR-3B · December 2026", window.Title);
        Assert.StartsWith("Monthly summary and payment.", window.Subtitle, StringComparison.Ordinal);
        Assert.Equal(["3.1", "3.2", "4", "5", "5.1"], window.Cards.OfType<GstFormCard>().Select(c => c.Number));
        var sales = Card(window, "3.1");
        var outward = Line(sales, "(a)");
        Assert.True(outward.IsLocked);
        Assert.Equal(("13,05,000.00", "47,160.00", "84,445.00", "84,445.00"), (outward.A1, outward.A2, outward.A3, outward.A4));
        var reverse = Line(sales, "(d)");
        Assert.False(reverse.IsLocked);
        Assert.Equal(("60,000.00", "5,400.00", "5,400.00"), (reverse.A1, reverse.A3, reverse.A4));
        Assert.Equal(["SI/26-27/0010 · Suresh Bhosale", "SI/26-27/0011 · Adv. Kiran Pawar"], reverse.Sources.Select(s => s.Title));
        Assert.Equal(("Shop rent, December", "4,050.00"), (reverse.Sources[0].Detail, reverse.Sources[0].A3));
    }

    [Fact(DisplayName = "S20: 3.2 lists Karnataka, Goa and Gujarat; 5 gives ₹8,400 within Maharashtra")]
    public void OtherStatesAndExemptPurchases()
    {
        var window = Window();

        Assert.Equal([("29-Karnataka", "1,20,000.00", "21,600.00"), ("30-Goa", "20,000.00", "3,600.00"), ("24-Gujarat", "12,000.00", "2,160.00")],
            Card(window, "3.2").Lines.Select(l => (l.Label, l.A1, l.A2)));
        Assert.Equal([("From other states", "0.00"), ("Within Maharashtra", "8,400.00")], Card(window, "5").Lines.Select(l => (l.Label, l.A1)));
    }

    [Fact(DisplayName = "S20: 4 claims GSTR-2B's matched credit and says what of it is left out")]
    public void Credit()
    {
        var window = Window();
        var credit = Card(window, "4");

        Assert.Equal(["A(3)", "A(5)", "B", "C", "D"], credit.Lines.Select(l => l.Number));
        var other = Line(credit, "A(5)");
        Assert.Equal(("All other credit (from GSTR-2B, matched)", "41,400.00", "23,454.00", "23,454.00"), (other.Label, other.A2, other.A3, other.A4));
        Assert.Equal(12, other.Sources.Count);
        Assert.Contains(other.Sources, s => s.Title == "MTM/26-27/0702 · Mahalaxmi Timber Mart" && s.Detail.EndsWith("at your books' lower figure", StringComparison.Ordinal));
        Assert.Equal(("5,400.00", "5,400.00"), (Line(credit, "A(3)").A3, Line(credit, "A(3)").A4));
        var net = Line(credit, "C");
        Assert.True(net.IsTotal);
        Assert.Equal(("41,400.00", "28,854.00", "28,854.00"), (net.A2, net.A3, net.A4));
        Assert.Equal("GSTR-2B offers ₹90,900.00. ₹88,308.00 is claimed: 2 documents not in your books, and ₹72.00 of difference on MTM/26-27/0702, are left out.",
            credit.Note);
    }

    [Fact(DisplayName = "Without December's GSTR-2B, 4A(5) comes from the books and the window says so")]
    public void Credit_FromTheBooks()
    {
        var window = Window(Gstr3bSample.December(imported: false));
        var credit = Card(window, "4");

        Assert.Equal(("All other credit (from your books)", "25,704.00"), (Line(credit, "A(5)").Label, Line(credit, "A(5)").A3));
        Assert.StartsWith("GSTR-2B for December 2026 isn't imported, so this credit comes from your books.", credit.Note, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "S20: 6.1 pays ₹99,108 with credit and ₹1,27,742 in cash, reverse charge in cash only")]
    public void Payment()
    {
        var window = Window();
        var payment = window.Cards.OfType<GstPaymentCard>().Single();

        Assert.Equal("6.1", payment.Number);
        Assert.Equal([("IGST", "47,160.00", "41,400.00", "5,760.00"), ("CGST", "84,445.00", "28,854.00", "55,591.00"), ("SGST", "84,445.00", "28,854.00", "55,591.00"),
            ("CGST, reverse charge", "5,400.00", "must be cash", "5,400.00"), ("SGST, reverse charge", "5,400.00", "must be cash", "5,400.00"),
            ("Total", "2,26,850.00", "99,108.00", "1,27,742.00")], payment.Lines.Select(l => (l.Label, l.A1, l.A2, l.A3)));
        Assert.Equal(("Pay in cash", "₹1,27,742.00", "IGST 5,760.00 · CGST 60,991.00 · SGST 60,991.00"), (window.ResultLabel, window.ResultAmount, window.ResultDetail));
        Assert.Equal(4, window.Steps.Count);
        Assert.True(window.CanDownloadFile);
        Assert.True(window.CanMarkFiled);
    }

    [Fact(DisplayName = "A quarter's GSTR-3B takes off what PMT-06 paid and leaves the rest to pay in cash")]
    public void Payment_LessPmt06()
    {
        var data = Sample.Shop(SalesTaxFrequency.Quarterly);
        Sample.Sale(data, new DateTime(2026, 10, 5), 1_00_000m);
        Sample.Sale(data, new DateTime(2026, 12, 5), 50_000m);
        Gstr3bSample.File(data, Gstr3bSample.Entry(data, 10, "pmt-06"), new DateTime(2026, 11, 20));

        var window = Window(data, month: 10);

        Assert.StartsWith("GSTR-3B · October to December 2026", window.Title, StringComparison.Ordinal);
        Assert.StartsWith("Quarterly summary and payment.", window.Subtitle, StringComparison.Ordinal);
        var lines = window.Cards.OfType<GstPaymentCard>().Single().Lines;
        Assert.Equal(("Total", "27,000.00"), (lines[^3].Label, lines[^3].A3));
        Assert.Equal("Paid by PMT-06", lines[^2].Label);
        Assert.Equal(("Left to pay in cash", "9,000.00"), (lines[^1].Label, lines[^1].A3));
        Assert.Equal("₹9,000.00", window.ResultAmount);
        Assert.EndsWith("₹18,000.00 already paid by PMT-06", window.ResultDetail, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "Without Premium, the upload file carries a lock and opens the upgrade window")]
    public async Task UploadFile_IsPremium()
    {
        var window = Window(premium: false);

        Assert.True(window.ShowsPremiumLock);
        await window.DownloadFileCommand.ExecuteAsync(null);

        Assert.Equal([Gstr1ModalViewModel.UpgradeSource], _upgrades);
        Assert.False(Directory.Exists(_folder));
    }

    [Fact(DisplayName = "With Premium, the upload file is saved under the portal's file name, and the PDF beside it")]
    public async Task Downloads_SaveTheFiles()
    {
        var window = Window();
        Directory.CreateDirectory(_folder);
        try
        {
            await window.DownloadFileCommand.ExecuteAsync(null);
            Assert.Equal("Saved GSTR3B_27AKXPD4821M1ZM_122026.json. Upload it on the GST portal.", window.Message);
            using (var file = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(_folder, "GSTR3B_27AKXPD4821M1ZM_122026.json"))))
                Assert.Equal("122026", file.RootElement.GetProperty("ret_period").GetString());

            await window.DownloadPdfCommand.ExecuteAsync(null);
            Assert.StartsWith("%PDF", File.ReadAllText(Path.Combine(_folder, "GSTR3B_27AKXPD4821M1ZM_122026.pdf"))[..4], StringComparison.Ordinal);
            Assert.False(window.MessageIsError);
        }
        finally
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact(DisplayName = "The PDF prints each table with its column headings and the cash to pay")]
    public void Print_HasTheColumns()
    {
        var print = Window().Print("Deshmukh Home Furnishings");

        Assert.Equal(6, print.Sections.Count);
        Assert.Equal(["Taxable value", "IGST", "CGST", "SGST", "Cess"], print.Sections[0].Headings);
        Assert.Equal(["13,05,000.00", "47,160.00", "84,445.00", "84,445.00", "0.00"], print.Sections[0].Lines[0].Columns);
        Assert.Equal(["Owed", "Paid with credit", "Paid in cash"], print.Sections[^1].Headings);
        Assert.Equal("₹1,27,742.00", print.ResultAmount);
    }

    [Fact(DisplayName = "Mark as filed closes the window and hands the return to the filing window")]
    public void MarkAsFiled_ClosesAndOpensTheFilingWindow()
    {
        var window = Window();

        window.MarkAsFiledCommand.Execute(null);

        Assert.False(window.IsOpen);
        Assert.Equal(Gstr3b.ReturnId, Assert.Single(_filed).Return.Rule.Id);
    }

    [Fact(DisplayName = "A filed month shows the return as filed, with what the books give now under each line that changed since")]
    public void Filed_ShowsTheCopyWithTheBooksUnderChangedLines()
    {
        var data = Gstr3bSample.December();
        Gstr3bSample.File(data, Gstr3bSample.Entry(data, 12), new DateTime(2027, 1, 18));
        Gstr3bSample.ReverseCharge(data.Expenses.Single(e => e.Id == "EXP-SI-1"), data, "SUP-LANDLORD", "Shop rent, December", 50_000m);

        var window = Window(data);

        Assert.Equal("Filed on 18 January 2027. Amounts in ₹ as filed.", window.Subtitle);
        Assert.Equal(["", "3.1", "3.2", "4", "5", "5.1"], window.Cards.OfType<GstFormCard>().Select(c => c.Number));
        Assert.Equal("Changed in your books since you filed", window.Cards.OfType<GstFormCard>().First().Title);
        var reverse = Line(Card(window, "3.1"), "(d)");
        Assert.Equal(("60,000.00", "5,400.00", "5,400.00"), (reverse.A1, reverse.A3, reverse.A4));
        Assert.True(reverse.IsExpanded);
        Assert.Equal(("Now in your books", "65,000.00", "5,850.00", "5,850.00"), (reverse.Sources[0].Title, reverse.Sources[0].A1, reverse.Sources[0].A3, reverse.Sources[0].A4));
        Assert.Equal(["SI/26-27/0010 · Suresh Bhosale", "SI/26-27/0011 · Adv. Kiran Pawar"], reverse.Sources.Skip(1).Select(s => s.Title));
        Assert.False(Line(Card(window, "3.1"), "(a)").IsExpanded);
        Assert.Equal("5,400.00", Line(Card(window, "4"), "A(3)").A3);
        Assert.Equal("5,850.00", Assert.Single(Line(Card(window, "4"), "A(3)").Sources).A3);
        Assert.False(window.HasSteps);
        Assert.False(window.CanMarkFiled);
    }

    [Fact(DisplayName = "A filed month with no changes shows the copy alone; a copy kept before its tables were recorded shows the books")]
    public void Filed_Unchanged_AndOlderCopies()
    {
        var data = Gstr3bSample.December();
        Gstr3bSample.File(data, Gstr3bSample.Entry(data, 12), new DateTime(2027, 1, 18));

        var window = Window(data);

        Assert.Equal(["3.1", "3.2", "4", "5", "5.1"], window.Cards.OfType<GstFormCard>().Select(c => c.Number));
        Assert.DoesNotContain(window.Cards.OfType<GstFormCard>().SelectMany(c => c.Lines), l => l.IsExpanded);
        Assert.Equal(("Paid in cash", "₹1,27,742.00"), (window.ResultLabel, window.ResultAmount));

        data.GstFiledReturns!.Single(f => f.ReturnId == Gstr3b.ReturnId).Lines.RemoveAll(l => l.Key.StartsWith(Gstr3b.FormPrefix, StringComparison.Ordinal));
        window = Window(data);

        Assert.StartsWith("Monthly summary and payment.", window.Subtitle, StringComparison.Ordinal);
        Assert.True(window.HasSteps);
    }
}
