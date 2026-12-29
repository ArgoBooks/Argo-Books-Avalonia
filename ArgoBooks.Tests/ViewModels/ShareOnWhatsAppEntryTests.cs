using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>S11 opens from the "Invoice Sent!" card and from an Invoices row, for an Indian company's sent invoices only.</summary>
public class ShareOnWhatsAppEntryTests : ModalViewModelTestBase
{
    private void AddInvoices(bool india)
    {
        if (india)
            Company.Settings.Company.Country = "India";
        Company.Customers.Add(new Customer { Id = "CUS-CAFE", Name = "Café Mocha Hospitality LLP" });
        foreach (var (id, status) in new[] { ("INV-SENT", InvoiceStatus.Sent), ("INV-DRAFT", InvoiceStatus.Draft) })
            Company.Invoices.Add(new Invoice
            {
                Id = id, InvoiceNumber = id, CustomerId = "CUS-CAFE", Status = status, Total = 100m, Balance = 100m,
                IssueDate = new DateTime(2026, 12, 21), DueDate = new DateTime(2027, 1, 5)
            });
    }

    [Fact]
    public void TheSentCardOffersWhatsAppToAnIndianCompany()
    {
        AddInvoices(india: true);
        var vm = new InvoiceModalsViewModel();

        vm.ShowSentSuccess("Café Mocha Hospitality LLP", "accounts@cafemocha.in", "INV-SENT");
        Assert.Equal("Share on WhatsApp", vm.WhatsAppButtonText);

        vm.CloseSuccessAndFinishCommand.Execute(null);
        Assert.Null(vm.WhatsAppButtonText);
    }

    [Fact]
    public void OtherCompaniesSentCardsKeepJustDone()
    {
        AddInvoices(india: false);
        var vm = new InvoiceModalsViewModel();

        vm.ShowSentSuccess("Café Mocha Hospitality LLP", "accounts@cafemocha.in", "INV-SENT");

        Assert.Null(vm.WhatsAppButtonText);
    }

    [Fact]
    public void AnIndianCompanysSentInvoicesHaveTheRowAction()
    {
        AddInvoices(india: true);
        var page = new InvoicesPageViewModel();

        Assert.True(page.Invoices.Single(i => i.Id == "INV-SENT").CanShareOnWhatsApp);
        Assert.False(page.Invoices.Single(i => i.Id == "INV-DRAFT").CanShareOnWhatsApp);
        page.Cleanup();
    }

    [Fact]
    public void OtherCompaniesInvoicesDoNot()
    {
        AddInvoices(india: false);
        var page = new InvoicesPageViewModel();

        Assert.False(page.Invoices.Single(i => i.Id == "INV-SENT").CanShareOnWhatsApp);
        page.Cleanup();
    }
}
