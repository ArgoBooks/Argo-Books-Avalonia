using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Czech;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Services.Czech;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The invoice window for a Czech company: sending by email without the payment portal, and the invoice files each customer last chose.</summary>
public class InvoiceModalsCzechTests : ModalViewModelTestBase, IDisposable
{
    private readonly bool _wasReady = CzechPack.Ready;

    public InvoiceModalsCzechTests()
    {
        CzechPack.Ready = true;
        var company = Company.Settings.Company;
        company.Country = "Czechia";
        company.Czech = new CompanyCzech { Ico = "27082440", BankAccount = "19-2000145399/0800" };
        Company.Customers.Add(new Customer { Id = "CUS-1", Name = "Odběratel a.s.", Email = "ucetni@odberatel.example" });
        Company.Customers.Add(new Customer
        {
            Id = "CUS-2", Name = "Jiný s.r.o.", Email = "jiny@example.cz",
            EInvoicing = new CustomerEInvoiceDetails { CzechFile = CzechInvoiceFile.PdfOnly }
        });
        Company.Products.Add(new Product { Id = "PRD-1", Name = "Konzultace", Type = CategoryType.Revenue, UnitPrice = 1000m });
    }

    public new void Dispose()
    {
        CzechPack.Ready = _wasReady;
        base.Dispose();
    }

    private InvoiceModalsViewModel Open(bool premium)
    {
        var vm = new InvoiceModalsViewModel();
        vm.OpenCreateModal();
        vm.HasPremium = premium;
        return vm;
    }

    [Fact]
    public void ACzechCompanyWithABankAccount_SendsByEmailWithoutThePortal_OnPremium()
    {
        var vm = Open(premium: false);
        Assert.True(vm.IsCzech);
        Assert.False(vm.IsPortalReady);
        Assert.False(vm.CanSend);

        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        vm.HasPremium = true;

        Assert.Contains(nameof(InvoiceModalsViewModel.CanSend), changed);
        Assert.True(vm.CzechSendsByEmail);
        Assert.True(vm.CanSend);
    }

    [Fact]
    public void WithoutABankAccount_SendingStillNeedsThePortal()
    {
        Company.Settings.Company.Czech!.BankAccount = null;
        var vm = Open(premium: true);

        Assert.False(vm.CzechSendsByEmail);
        Assert.False(vm.CanSend);
    }

    [Fact]
    public void ChoosingACustomer_BringsBackTheFilesTheyLastGot_AndAChangedChoiceIsKept()
    {
        var vm = Open(premium: true);

        vm.SelectedCustomer = vm.CustomerOptions.First(c => c.Id == "CUS-2");
        Assert.Equal(CzechInvoiceFile.PdfOnly, vm.CzechFile);

        vm.SelectedCustomer = vm.CustomerOptions.First(c => c.Id == "CUS-1");
        Assert.Equal(CzechInvoiceFile.PdfWithIsdoc, vm.CzechFile);

        vm.CzechFileIsdocSeparate = true;
        vm.RememberCzechFile();
        Assert.Equal(CzechInvoiceFile.PdfAndIsdoc, Company.GetCustomer("CUS-1")!.EInvoicing!.CzechFile);
    }

    [Fact]
    public void DownloadingFromTheEditor_UsesTheInvoiceAsTheFormStands()
    {
        var vm = Open(premium: true);
        vm.SelectedCustomer = vm.CustomerOptions.First(c => c.Id == "CUS-1");
        vm.LineItems[0].SelectedProduct = vm.ProductOptions.First(p => p.Id == "PRD-1");
        vm.LineItems[0].Quantity = 2;
        vm.CzechFilePdfOnly = true;

        var download = vm.CzechDownload();

        Assert.NotNull(download);
        Assert.Equal(CzechInvoiceFile.PdfOnly, download.Value.Choice);
        Assert.Equal("CUS-1", download.Value.Invoice.CustomerId);
        Assert.Equal(2000m, download.Value.Invoice.Subtotal);
    }
}
