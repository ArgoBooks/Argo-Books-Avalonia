using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.German;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.German;

[Collection(EInvoicingStaticsCollection.Name)]
public class GermanIssuingTests
{
    [Fact]
    public void Zugferd_IsMadeSavedToTheFolderAndLocked()
    {
        using var scope = new EInvoicingScope();
        using var test = new GermanTestData();
        var shown = new List<EInvoiceRecord>();
        void Show(CompanyData _, Invoice __, EInvoiceRecord record) => shown.Add(record);
        GermanyModule.FileMade += Show;
        try
        {
            var record = EInvoicingKit.Issue(test.Data, test.Invoice).Record!;

            Assert.Equal(EInvoiceStatus.Accepted, record.Status);
            Assert.True(record.IsLocked);
            Assert.Equal(EInvoiceFormat.Zugferd, record.Format);
            Assert.Equal(EInvoiceRouteKind.FileExport, record.Route);
            Assert.EndsWith(".pdf", record.FileName);
            Assert.StartsWith("Nordwind - ", record.FileName);
            var saved = Path.Combine(test.Folder, record.FileName!);
            Assert.Equal(record.File, File.ReadAllBytes(saved));
            Assert.Equal(saved, GermanFiles.PathOf(test.Data, record));
            Assert.Equal([EInvoiceResults.FileMade, GermanFiles.SavedText], record.History.Select(h => h.Text));
            Assert.Same(record, Assert.Single(shown));
            Assert.Equal("factur-x.xml", Assert.Single(PdfEmbeddedFiles.Read(record.File!)).Name);
        }
        finally
        {
            GermanyModule.FileMade -= Show;
        }
    }

    [Fact]
    public void XRechnung_SavesTheXml()
    {
        using var scope = new EInvoicingScope();
        using var test = new GermanTestData(GermanEInvoiceFormat.XRechnungCii);

        var record = EInvoicingKit.Issue(test.Data, test.Invoice).Record!;

        Assert.Equal(EInvoiceStatus.Accepted, record.Status);
        Assert.Equal(EInvoiceFormat.XRechnungCii, record.Format);
        Assert.EndsWith(".xml", record.FileName);
        Assert.True(File.Exists(Path.Combine(test.Folder, record.FileName!)));
    }

    [Fact]
    public void PdfOnlyForAConsumer_IsNotNeeded_AndLeavesTheInvoiceOpen()
    {
        using var scope = new EInvoicingScope();
        using var test = new GermanTestData(customerFormat: null);
        test.Data.Customers[0].EInvoicing!.IsConsumer = true;
        test.Data.Customers[0].TaxNumber = null;

        var record = EInvoicingKit.Issue(test.Data, test.Invoice).Record!;

        Assert.Equal(EInvoiceStatus.NotNeeded, record.Status);
        Assert.Equal(EInvoiceFormat.PdfOnly, record.Format);
        Assert.False(record.IsLocked);
        Assert.Null(record.File);
        Assert.False(Directory.Exists(test.Folder) && Directory.EnumerateFiles(test.Folder).Any());
    }

    [Fact]
    public void MissingSellerTaxNumber_StopsAZugferdInvoice()
    {
        using var scope = new EInvoicingScope();
        using var test = new GermanTestData();
        test.Data.Settings.Company.SalesTaxRegistrations.Clear();

        var issue = EInvoiceIssuer.Begin(test.Data, test.Invoice)!;

        Assert.True(issue.Stopped);
        Assert.Contains(issue.Problems, p => p.Code == "ARGO-DE-TAX-ID");
    }

    [Fact]
    public void ChangingTheFormat_RemakesTheFileUnderTheSameNumber_UntilItIsEmailed()
    {
        using var scope = new EInvoiceScopeWithFolder();
        var test = scope.Test;
        var record = EInvoicingKit.Issue(test.Data, test.Invoice).Record!;
        var number = test.Invoice.InvoiceNumber;
        var pdfName = record.FileName!;

        var change = GermanEInvoices.ChangeFormat(test.Data, test.Invoice, GermanEInvoiceFormat.XRechnungUbl);

        Assert.True(change.Done);
        Assert.Equal(EInvoiceFormat.XRechnungUbl, record.Format);
        Assert.Equal(EInvoiceStatus.Accepted, record.Status);
        Assert.Equal(number, test.Invoice.InvoiceNumber);
        Assert.Equal(Path.ChangeExtension(pdfName, ".xml"), record.FileName);
        Assert.True(File.Exists(Path.Combine(test.Folder, record.FileName!)));
        Assert.False(File.Exists(Path.Combine(test.Folder, pdfName)));
        Assert.Equal(GermanEInvoiceFormat.XRechnungUbl, test.Data.Customers[0].EInvoicing!.GermanFormat);
        Assert.Equal(2, record.FileCount);

        GermanEInvoices.MarkEmailed(test.Data, test.Invoice);
        var refused = GermanEInvoices.ChangeFormat(test.Data, test.Invoice, GermanEInvoiceFormat.Zugferd);

        Assert.False(refused.Done);
        Assert.Equal(GermanEInvoices.AlreadyEmailedText, refused.Refused);
        Assert.Equal(EInvoiceFormat.XRechnungUbl, record.Format);
        Assert.NotNull(record.SentAt);
    }

    [Fact]
    public void ChangingToPdfOnly_RemovesTheFile_AndBackToZugferdMakesItAgain()
    {
        using var scope = new EInvoiceScopeWithFolder();
        var test = scope.Test;
        var record = EInvoicingKit.Issue(test.Data, test.Invoice).Record!;
        var name = record.FileName!;

        Assert.True(GermanEInvoices.ChangeFormat(test.Data, test.Invoice, GermanEInvoiceFormat.PdfOnly).Done);

        Assert.Equal(EInvoiceStatus.NotNeeded, record.Status);
        Assert.False(record.IsLocked);
        Assert.Null(record.File);
        Assert.False(File.Exists(Path.Combine(test.Folder, name)));

        Assert.True(GermanEInvoices.ChangeFormat(test.Data, test.Invoice, GermanEInvoiceFormat.Zugferd).Done);

        Assert.Equal(EInvoiceStatus.Accepted, record.Status);
        Assert.True(File.Exists(Path.Combine(test.Folder, name)));
    }

    [Fact]
    public void ChangingTheFormat_IsStoppedByTheRulesOfTheNewFormat()
    {
        using var scope = new EInvoiceScopeWithFolder();
        var test = scope.Test;
        var record = EInvoicingKit.Issue(test.Data, test.Invoice).Record!;
        test.Data.Customers[0].Email = string.Empty;

        var change = GermanEInvoices.ChangeFormat(test.Data, test.Invoice, GermanEInvoiceFormat.XRechnungCii);

        Assert.False(change.Done);
        Assert.Contains(change.Problems, p => p.Code == "PEPPOL-EN16931-R010");
        Assert.Equal(EInvoiceFormat.Zugferd, record.Format);
    }

    [Fact]
    public void CheckLines_ListWhatWasChecked()
    {
        using var test = new GermanTestData();
        var document = test.Document();

        var lines = GermanEInvoices.CheckLines(document, GermanEInvoiceFormat.Zugferd);

        Assert.Equal(GermanEInvoices.RulesEn16931, lines[0].Text);
        Assert.Contains(lines, l => l.Text == GermanEInvoices.SellerVat && l.Values[0] == "DE123456789");
        Assert.Contains(lines, l => l.Text == GermanEInvoices.BuyerVat);
        Assert.Contains(lines, l => l.Text == GermanEInvoices.DeliveryAndDue && l.Values[0] == "10 Mar 2027" && l.Values[1] == "9 Apr 2027");
        Assert.Equal(2, lines.Count(l => l.Text == GermanEInvoices.VatToTheCent));
        Assert.Contains(lines, l => l.Text == GermanEInvoices.BankDetails && l.Values[0] == "DE89 3704 0044 0532 0130 00");
        Assert.Equal(GermanEInvoices.RulesXRechnung, GermanEInvoices.CheckLines(document, GermanEInvoiceFormat.XRechnungCii)[0].Text);
    }

    [Fact]
    public void EmailFiles_ZugferdGoesAsThePdf_XRechnungAsXmlWithAReadablePdf()
    {
        using var scope = new EInvoiceScopeWithFolder();
        var test = scope.Test;
        var record = EInvoicingKit.Issue(test.Data, test.Invoice).Record!;

        var zugferd = GermanEInvoices.EmailFiles(test.Data, test.Invoice)!;
        Assert.Equal((record.File, record.FileName), (zugferd.Pdf, zugferd.PdfName));
        Assert.Null(zugferd.Xml);

        GermanEInvoices.ChangeFormat(test.Data, test.Invoice, GermanEInvoiceFormat.XRechnungUbl);
        var xrechnung = GermanEInvoices.EmailFiles(test.Data, test.Invoice)!;
        Assert.Equal((record.File, record.FileName), (xrechnung.Xml, xrechnung.XmlName));
        Assert.Equal(Path.ChangeExtension(record.FileName, ".pdf"), xrechnung.PdfName);
        Assert.True(PdfEmbeddedFiles.IsPdf(xrechnung.Pdf));
        Assert.Empty(PdfEmbeddedFiles.Read(xrechnung.Pdf!));
    }

    [Fact]
    public void Correction_KeepsTheFormatTheInvoiceWasMadeIn()
    {
        using var test = new GermanTestData(GermanEInvoiceFormat.Zugferd);
        var document = test.Document();
        document.TypeCode = EInvoiceTypeCodes.CreditNote;
        document.Country.Germany!.IssuedFormat = EInvoiceFormat.XRechnungUbl;

        Assert.Equal(GermanEInvoiceFormat.XRechnungUbl, GermanFormats.For(test.Data, document));
    }

    /// <summary>An issuing scope with the German test company, disposed together.</summary>
    private sealed class EInvoiceScopeWithFolder : IDisposable
    {
        private readonly EInvoicingScope _scope = new();

        public GermanTestData Test { get; } = new();

        public void Dispose()
        {
            Test.Dispose();
            _scope.Dispose();
        }
    }
}
