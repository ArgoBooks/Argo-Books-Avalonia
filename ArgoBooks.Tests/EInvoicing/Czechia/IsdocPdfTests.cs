using System.Text.Json;
using ArgoBooks.Core.EInvoicing.Czech;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.German;
using ArgoBooks.Core.Models.Czech;
using ArgoBooks.Core.Services;
using QuestPDF.Fluent;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Czechia.CzechTestKit;

namespace ArgoBooks.Tests.EInvoicing.Czechia;

/// <summary>ISDOC.PDF, the invoice PDF that carries its ISDOC file, and the files a Czech invoice goes out as for each choice.</summary>
public class IsdocPdfTests
{
    private static readonly DateTime Made = new(2027, 3, 10, 9, 30, 0);

    private static byte[] Pdf()
    {
        QuestPdfSetup.Apply();
        return Document.Create(c => c.Page(p => p.Content().Text("Faktura 2027-0042"))).GeneratePdf();
    }

    private static IsdocResult Isdoc()
    {
        var data = Company();
        return IsdocWriter.Write(data, Invoice(data), Options());
    }

    [Fact]
    public void TheIsdocFile_IsAttachedToTheWholePdf_AsInvoiceIsdocInXml()
    {
        var isdoc = Isdoc();
        var pdf = IsdocPdf.Attach(Pdf(), isdoc.Content!, "2027-0042", Made);

        Assert.True(PdfEmbeddedFiles.IsPdf(pdf));
        var file = Assert.Single(PdfEmbeddedFiles.Read(pdf));
        Assert.Equal("invoice.isdoc", file.Name);
        Assert.Equal("Alternative", file.Relationship);
        Assert.Equal("text/xml", file.MediaType);
        Assert.True(file.IsDocumentLevel);
        Assert.Equal(isdoc.Content, file.Content);
    }

    [Theory]
    [InlineData("Firma - INV-2027-0042 - Odběratel.pdf", "Firma - INV-2027-0042 - Odběratel-isdoc.pdf", "Firma - INV-2027-0042 - Odběratel.isdoc")]
    [InlineData("faktura-isdoc.pdf", "faktura-isdoc.pdf", "faktura-isdoc.isdoc")]
    public void TheFiles_AreNamedAsTheStandardAsks(string pdfName, string isdocPdfName, string isdocName)
    {
        Assert.Equal(isdocPdfName, IsdocPdf.IsdocPdfName(pdfName));
        Assert.Equal(isdocName, IsdocPdf.IsdocName(pdfName));
    }

    [Fact]
    public void EachChoice_GivesItsOwnFiles()
    {
        var pdf = Pdf();
        var isdoc = Isdoc();

        var inside = IsdocPdf.Files(CzechInvoiceFile.PdfWithIsdoc, pdf, "faktura.pdf", isdoc, "2027-0042", Made);
        Assert.Equal("faktura-isdoc.pdf", inside.PdfName);
        Assert.Equal("invoice.isdoc", Assert.Single(PdfEmbeddedFiles.Read(inside.Pdf!)).Name);
        Assert.Null(inside.Xml);

        var beside = IsdocPdf.Files(CzechInvoiceFile.PdfAndIsdoc, pdf, "faktura.pdf", isdoc, "2027-0042", Made);
        Assert.Equal(pdf, beside.Pdf);
        Assert.Equal("faktura.pdf", beside.PdfName);
        Assert.Equal(isdoc.Content, beside.Xml);
        Assert.Equal("faktura.isdoc", beside.XmlName);

        var alone = IsdocPdf.Files(CzechInvoiceFile.PdfOnly, pdf, "faktura.pdf", isdoc, "2027-0042", Made);
        Assert.Equal(pdf, alone.Pdf);
        Assert.Null(alone.Xml);
    }

    [Fact]
    public void TheChoice_IsRememberedPerCustomer_AndStartsWithIsdocInsideThePdf()
    {
        var data = Company();
        var customer = data.Customers.Single();
        Assert.Equal(CzechInvoiceFile.PdfWithIsdoc, IsdocPdf.ChoiceFor(customer));

        Assert.False(IsdocPdf.Remember(data, customer.Id, CzechInvoiceFile.PdfWithIsdoc));
        Assert.Null(customer.EInvoicing?.CzechFile);

        Assert.True(IsdocPdf.Remember(data, customer.Id, CzechInvoiceFile.PdfAndIsdoc));
        Assert.Equal(CzechInvoiceFile.PdfAndIsdoc, IsdocPdf.ChoiceFor(customer));
        Assert.False(IsdocPdf.Remember(data, "CUS-missing", CzechInvoiceFile.PdfOnly));
    }

    [Fact]
    public void TheRememberedChoice_IsSavedWithTheCustomer()
    {
        var details = new CustomerEInvoiceDetails { CzechFile = CzechInvoiceFile.PdfOnly };

        var json = JsonSerializer.Serialize(details);
        Assert.Contains("\"czechFile\"", json);
        Assert.Equal(CzechInvoiceFile.PdfOnly, JsonSerializer.Deserialize<CustomerEInvoiceDetails>(json)!.CzechFile);
        Assert.DoesNotContain("czechFile", JsonSerializer.Serialize(new CustomerEInvoiceDetails()));
    }
}
