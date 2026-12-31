using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Services.BooksImport;
using ArgoBooks.Services;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;
using static ArgoBooks.Tests.Services.BooksImport.BooksImportTestKit;

namespace ArgoBooks.Tests.Services.BooksImport;

/// <summary>The words of the summary shown before a move from Xero or MYOB writes anything.</summary>
public class BooksImportRowsTests
{
    [Fact]
    public void EveryNote_HasASentence()
    {
        foreach (var kind in Enum.GetValues<BooksNoteKind>())
        {
            Assert.False(string.IsNullOrWhiteSpace(BooksImportRows.NoteText(new BooksNote(kind, 2), BooksSource.Xero)), kind.ToString());
            Assert.False(string.IsNullOrWhiteSpace(BooksImportRows.NoteText(new BooksNote(kind, 2), BooksSource.Myob)), kind.ToString());
        }
    }

    [Fact]
    public void EveryKindOfFile_HasAName()
    {
        foreach (var kind in Enum.GetValues<BooksFileKind>())
            Assert.False(string.IsNullOrWhiteSpace(BooksImportRows.KindText(kind, BooksSource.Myob)), kind.ToString());
        Assert.Contains("MYOB", BooksImportRows.KindText(BooksFileKind.Unknown, BooksSource.Myob));
    }

    [Fact]
    public void TheXeroSummary_SaysWhatComesIn_HowTaxMatches_AndWhatStaysBehind()
    {
        var data = Australia();
        data.Customers.Add(new Customer { Id = "CUS-001", Name = "Manly Surf Club" });
        var export = XeroExportReader.Read(Fixtures("Xero", "ChartOfAccounts.csv", "Contacts.csv", "Items.csv", "SalesInvoices.csv", "Bills.csv"));

        var rows = BooksImportRows.Build(BooksImporter.Summarize(data, export), data, SalesTaxTestRules.Service("AU"));

        Assert.Contains(new BooksSummaryRow("What comes in", "", BooksRowKind.Heading), rows);
        Assert.Contains(new BooksSummaryRow("New customers", "2", BooksRowKind.Line), rows);
        Assert.Contains(new BooksSummaryRow("Already in Argo Books, matched by name", "1", BooksRowKind.Sub), rows);
        Assert.Contains(rows, r => r.Label == "Invoices" && r.Value.StartsWith("5 · ", StringComparison.Ordinal));
        Assert.Contains(rows, r => r.Label.StartsWith("GST on Income → ", StringComparison.Ordinal) && !r.Label.Contains("no tax code"));
        Assert.Contains(new BooksSummaryRow("Not brought in", "", BooksRowKind.Heading), rows);
        Assert.Contains(new BooksSummaryRow("Payroll history isn't imported. Keep the payroll reports from Xero for your records.", "", BooksRowKind.Note), rows);
        Assert.Contains(new BooksSummaryRow("Credit notes (1) aren't imported. Add any you still need as a refund in Argo Books.", "", BooksRowKind.Note), rows);
    }

    [Fact]
    public void TheMyobSummary_ShowsTheOpeningBankBalance()
    {
        var data = Australia();
        var export = MyobExportReader.Read(Fixtures("Myob", "ACCOUNTS.TXT"));

        var rows = BooksImportRows.Build(BooksImporter.Summarize(data, export), data, SalesTaxTestRules.Service("AU"));

        Assert.Contains(rows, r => r.Label == "Opening bank balance" && r.Value.Contains("12,595.67"));
    }

    [Fact]
    public void FilesWithNothingToBringIn_SaySo()
    {
        var data = Australia();
        var export = new BooksExport { Source = BooksSource.Myob };

        var summary = BooksImporter.Summarize(data, export);
        var rows = BooksImportRows.Build(summary, data, SalesTaxTestRules.Service("AU"));

        Assert.False(summary.HasAnything);
        Assert.Contains(new BooksSummaryRow("Nothing in these files can be brought in.", "", BooksRowKind.Note), rows);
        Assert.DoesNotContain(rows, r => r.Label == "What comes in");
    }
}
