using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Tests.Services.India;
using ArgoBooks.ViewModels;
using Xunit;
using static ArgoBooks.Tests.Services.India.Gstr1SampleBooks;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The GSTR-1 window on the sample shop's December (S15 and S16), opened from the GST Returns page on 15 January 2027.</summary>
public class Gstr1ModalViewModelTests : ModalViewModelTestBase
{
    private readonly CompanyData _books = DecemberBooks();
    private readonly List<string> _upgrades = [];
    private readonly List<GstReturnEntry> _filed = [];
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"argo-gstr1-{Guid.NewGuid():N}");

    public Gstr1ModalViewModelTests() => Company.Settings.Localization.DateFormat = "DD/MM/YYYY";

    private GstReturnEntry Entry(string returnId = Gstr1.ReturnId) =>
        GstReturnList.For(_books, Registration(_books), new DateTime(2026, 4, 1), GstReturnListTests.Today, GstReturnListTests.Rules, new GstReturnBooks())
            .Single(e => e.Return.Rule.Id == returnId && e.Return.PeriodStart == December);

    private Gstr1ModalViewModel Window(bool premium = true, Func<string, Task<bool>>? confirmReplace = null)
    {
        var window = new Gstr1ModalViewModel(() => _books, GstReturnListTests.Rules, () => premium,
            request => Task.FromResult<string?>(Path.Combine(_folder, request.SuggestedName)), _upgrades.Add, _filed.Add, confirmReplace);
        window.Open(Entry());
        return window;
    }

    [Fact(DisplayName = "S15: the window lists 4A, 5, 7 and 9B with section 3's totals and the tax on December's sales")]
    public void Tables()
    {
        var window = Window();

        Assert.True(window.IsOpen);
        Assert.Equal("GSTR-1 · December 2026", window.Title);
        Assert.Equal(["4A", "5", "7", "9B"], window.Tables.Select(t => t.Number));
        var b2b = window.Tables[0];
        Assert.Equal(("9", "4,86,000.00", "19,800.00", "33,840.00"), (b2b.A1, b2b.A2, b2b.A3, b2b.A4));
        Assert.Equal(9, b2b.Sources.Count);
        Assert.Equal("INV/26-27/0399 · 01/12/2026 · Kothari Developers LLP", b2b.Sources[0].Title);
        Assert.Equal(("64", "13,05,000.00", "47,160.00", "84,445.00"), (window.Total.A1, window.Total.A2, window.Total.A3, window.Total.A4));
        Assert.Equal("Nothing to report in 4B, 6A, 6B, 6C, 8 and 9B (consumers).", window.NothingToReport);
        Assert.Equal(("Tax on your December sales", "₹2,16,050.00"), (window.ResultLabel, window.ResultAmount));
        Assert.Equal(2, window.Notes.Count);
        Assert.False(window.HasProblems);
        Assert.True(window.CanDownloadFile);
        Assert.Equal(5, window.Steps.Count);
    }

    [Fact(DisplayName = "S16: the HSN tab switches between businesses and consumers, each with a total; Documents issued lists four series")]
    public void HsnAndDocuments()
    {
        var window = Window();

        Assert.Equal(["9401", "9403", "9405", "9987", ""], window.HsnRows.Select(r => r.Hsn));
        Assert.Equal(("Total", "4,68,000.00", "32,220.00"), (window.HsnRows[^1].Description, window.HsnRows[^1].Taxable, window.HsnRows[^1].Cgst));
        window.HsnShowsConsumers = true;
        Assert.Equal(("Total", "8,37,000.00", "27,360.00"), (window.HsnRows[^1].Description, window.HsnRows[^1].Taxable, window.HsnRows[^1].Igst));
        Assert.Equal(["Invoices for outward supply", "Invoices for inward supply from unregistered persons (self-invoices)", "Credit notes", "Payment vouchers"],
            window.DocumentsIssued.Select(d => d.Document));
        Assert.Equal(("64", "1", "63"), (window.DocumentsIssued[0].Total, window.DocumentsIssued[0].Cancelled, window.DocumentsIssued[0].Issued));
    }

    [Fact(DisplayName = "Without Premium, the file and Excel buttons carry a lock and open the upgrade window")]
    public async Task Downloads_ArePremium()
    {
        var window = Window(premium: false);

        Assert.True(window.ShowsPremiumLock);
        await window.DownloadFileCommand.ExecuteAsync(null);
        await window.DownloadExcelCommand.ExecuteAsync(null);

        Assert.Equal([Gstr1ModalViewModel.UpgradeSource, Gstr1ModalViewModel.UpgradeSource], _upgrades);
        Assert.False(Directory.Exists(_folder));
    }

    [Fact(DisplayName = "With Premium, the upload file and the workbook are saved under the portal's file name")]
    public async Task Downloads_SaveTheFiles()
    {
        var window = Window();
        Directory.CreateDirectory(_folder);
        try
        {
            await window.DownloadFileCommand.ExecuteAsync(null);
            string json = Path.Combine(_folder, "GSTR1_27AKXPD4821M1ZM_122026.json");
            Assert.Equal("Saved GSTR1_27AKXPD4821M1ZM_122026.json. Upload it on the GST portal.", window.Message);
            using (var file = JsonDocument.Parse(await File.ReadAllTextAsync(json)))
                Assert.Equal("122026", file.RootElement.GetProperty("fp").GetString());

            await window.DownloadExcelCommand.ExecuteAsync(null);
            Assert.True(File.Exists(Path.Combine(_folder, "GSTR1_27AKXPD4821M1ZM_122026.xlsx")));
            Assert.False(window.MessageIsError);
        }
        finally
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Theory(DisplayName = "Saving where an earlier split download left its parts asks first; yes removes them, no saves nothing")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Download_OverAnEarlierSplitDownload_AsksFirst(bool replace)
    {
        Directory.CreateDirectory(_folder);
        try
        {
            string[] earlier = ["GSTR1_27AKXPD4821M1ZM_122026_1.json", "GSTR1_27AKXPD4821M1ZM_122026_2.json"];
            foreach (var name in earlier)
                await File.WriteAllTextAsync(Path.Combine(_folder, name), "{}");
            var asked = new List<string>();
            var window = Window(confirmReplace: message =>
            {
                asked.Add(message);
                return Task.FromResult(replace);
            });

            await window.DownloadFileCommand.ExecuteAsync(null);

            Assert.Contains(string.Join(", ", earlier), Assert.Single(asked), StringComparison.Ordinal);
            var left = Directory.GetFiles(_folder).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray();
            Assert.Equal(replace ? ["GSTR1_27AKXPD4821M1ZM_122026.json"] : earlier, left);
            Assert.Equal(replace, window.Message.StartsWith("Saved", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact(DisplayName = "Fix these before filing: a problem shows at the top and keeps the upload file back")]
    public void Problems_HoldBackTheFile()
    {
        _books.Invoices.Single(i => i.InvoiceNumber == "INV/26-27/0399").InvoiceNumber = "INVOICE/2026-27/0399";

        var window = Window();

        Assert.True(window.HasProblems);
        var problem = Assert.Single(window.Problems);
        Assert.Equal("INVOICE/2026-27/0399 is 20 characters long. GST allows 16.", problem.Text);
        Assert.True(problem.CanOpen);
        Assert.False(window.CanDownloadFile);
        Assert.True(window.CanDownloadExcel);
    }

    [Fact(DisplayName = "The IFF shows its tables alone; once its day has passed it says the sales go in the quarter and holds the file back")]
    public void Iff_ShowsTablesOnly()
    {
        var registration = Registration(_books);
        registration.Frequency = Core.Enums.SalesTaxFrequency.Quarterly;
        _books.Invoices.Single(i => i.InvoiceNumber == "INV/26-27/0405").IssueDate = new DateTime(2026, 11, 28);
        _books.Expenses.Single(e => e.Id == "EXP-SI-1").Date = new DateTime(2026, 11, 1);
        var window = new Gstr1ModalViewModel(() => _books, GstReturnListTests.Rules);
        var iff = GstReturnList.For(_books, registration, new DateTime(2026, 4, 1), GstReturnListTests.Today, GstReturnListTests.Rules, new GstReturnBooks())
            .Single(e => e.Return.Rule.Id == Gstr1.IffId && e.Return.PeriodStart == new DateTime(2026, 11, 1));

        window.Open(iff);

        Assert.False(window.ShowsTabs);
        Assert.StartsWith("IFF · November 2026", window.Title, StringComparison.Ordinal);
        Assert.Equal(["4A"], window.Tables.Select(t => t.Number));
        Assert.Equal("Nothing to report in 4B, 6B, 6C and 9B.", window.NothingToReport);
        Assert.Contains("Invoice Furnishing Facility", window.Steps[1].Text, StringComparison.Ordinal);
        Assert.Equal("The IFF closed on 13 December 2026, so these sales go in the quarter's GSTR-1.", window.Notes[0]);
        Assert.False(window.CanDownloadFile);
    }

    [Fact(DisplayName = "Mark as filed closes the window and hands the return to the filing window")]
    public void MarkAsFiled_ClosesAndOpensTheFilingWindow()
    {
        var window = Window();

        window.MarkAsFiledCommand.Execute(null);

        Assert.False(window.IsOpen);
        Assert.Equal(Gstr1.ReturnId, Assert.Single(_filed).Return.Rule.Id);
    }
}
