using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>Where Share on WhatsApp saves an invoice's PDF and what the file is called, so an accountant sharing two clients' invoices drags the right one.</summary>
public class InvoicePdfServiceTests
{
    private static (Invoice Invoice, CompanyData Data) Books(string company, string customer)
    {
        var data = new CompanyData();
        data.Settings.Company.Name = company;
        data.Customers.Add(new Customer { Id = "CUS-001", Name = customer });
        var invoice = new Invoice { Id = "INV/26-27/0001", CustomerId = "CUS-001" };
        data.Invoices.Add(invoice);
        return (invoice, data);
    }

    [Fact]
    public void TheFileName_HasTheCompanyTheInvoiceAndTheCustomer()
    {
        var (invoice, data) = Books("Deshmukh Home Furnishings", "Café Mocha Hospitality LLP");

        Assert.Equal("Deshmukh Home Furnishings - INV-26-27-0001 - Café Mocha Hospitality LLP.pdf", InvoicePdfService.FileName(invoice, data));
    }

    [Fact]
    public void TwoCompaniesInvoicesWithTheSameNumber_GetDifferentFileNames()
    {
        var (first, firstBooks) = Books("Client A Traders", "Sharma Stores");
        var (second, secondBooks) = Books("Client B Exports", "Sharma Stores");

        Assert.NotEqual(InvoicePdfService.FileName(first, firstBooks), InvoicePdfService.FileName(second, secondBooks));
    }

    [Fact]
    public void AnInvoiceWithoutACustomer_IsNamedByTheCompanyAndInvoice()
    {
        var (invoice, data) = Books("Acme: Pune", "x");
        invoice.CustomerId = "CUS-404";

        Assert.Equal("Acme- Pune - INV-26-27-0001.pdf", InvoicePdfService.FileName(invoice, data));
    }

    [Fact]
    public void TheDownloadsFolderTheSystemKnows_IsUsed()
    {
        var known = TestTempFolder.New("argo-downloads-");
        Directory.CreateDirectory(known);

        Assert.Equal(known, InvoicePdfService.DownloadsFolder(known, Path.Combine(known, "missing")));
    }

    [Fact]
    public void WithNoDownloadsFolder_NoFolderIsMade()
    {
        var guessed = Path.Combine(TestTempFolder.New("argo-home-"), "Downloads");

        Assert.Null(InvoicePdfService.DownloadsFolder(null, guessed));
        Assert.False(Directory.Exists(guessed));
    }
}
