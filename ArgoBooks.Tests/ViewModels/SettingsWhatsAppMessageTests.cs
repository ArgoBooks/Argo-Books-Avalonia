using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>Settings › Invoices › "WhatsApp message", the wording Share on WhatsApp fills in.</summary>
[Collection("ModalViewModels")]
public class SettingsWhatsAppMessageTests : IDisposable
{
    private readonly CompanyData _company = new();

    public SettingsWhatsAppMessageTests()
    {
        _company.Settings.Company.Country = "India";
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(_company));
    }

    [Fact]
    public void OnlyAnIndianCompanyIsOfferedTheUpiPlaceholder()
    {
        var vm = new SettingsModalViewModel();

        vm.LoadInvoiceSettings(_company);
        Assert.Contains("{UpiId}", vm.WhatsAppPlaceholders);

        _company.Settings.Company.Country = "Canada";
        vm.LoadInvoiceSettings(_company);
        Assert.DoesNotContain("{UpiId}", vm.WhatsAppPlaceholders);
        Assert.Contains("{PaymentLink}", vm.WhatsAppPlaceholders);
    }

    [Fact]
    public void TheTabStartsWithTheStandardWordingAndAnEditIsAnUnsavedChange()
    {
        var vm = new SettingsModalViewModel();
        vm.LoadInvoiceSettings(_company);

        Assert.Equal(WhatsAppShare.DefaultMessage, vm.WhatsAppMessage);
        Assert.False(vm.HasUnsavedChanges);

        vm.WhatsAppMessage = "Namaste {CustomerName}";
        Assert.True(vm.HasUnsavedChanges);
    }

    [Fact]
    public void TheOwnersWordingIsSaved()
    {
        var vm = new SettingsModalViewModel();
        vm.LoadInvoiceSettings(_company);
        vm.WhatsAppMessage = "Namaste {CustomerName},\r\n{HowToPay}";

        vm.SaveInvoiceSettings(_company.Settings);

        Assert.Equal("Namaste {CustomerName},\n{HowToPay}", _company.Settings.WhatsAppMessage);
        Assert.False(vm.HasUnsavedChanges);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(WhatsAppShare.DefaultMessage)]
    public void TheStandardWordingOrAnEmptyBoxSavesNoWordingOfItsOwn(string typed)
    {
        _company.Settings.WhatsAppMessage = "Namaste {CustomerName}";
        var vm = new SettingsModalViewModel();
        vm.LoadInvoiceSettings(_company);
        vm.WhatsAppMessage = typed;

        vm.SaveInvoiceSettings(_company.Settings);

        Assert.Null(_company.Settings.WhatsAppMessage);
        Assert.Equal(WhatsAppShare.DefaultMessage, vm.WhatsAppMessage);
    }

    public void Dispose()
    {
        App.SetCompanyManagerForTesting(null);
        GC.SuppressFinalize(this);
    }
}
