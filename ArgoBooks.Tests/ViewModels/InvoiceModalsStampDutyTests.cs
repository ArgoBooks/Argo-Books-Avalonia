using ArgoBooks.Core.EInvoicing.Italian;
using ArgoBooks.Core.Services;
using ArgoBooks.Tests.EInvoicing.Italian;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The invoice window adds Italy's stamp duty line when the lines without VAT pass EUR 77.47, and takes it off when they no longer do.</summary>
public sealed class InvoiceModalsStampDutyTests : ModalViewModelTestBase
{
    [Fact]
    public void AnItalianInvoiceWithoutVat_GetsTheStampLine_AndLosesItWhenItDropsBelowTheThreshold()
    {
        var (data, _) = ItalyTestData.Company("IT:forfettario", forfettario: true);
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(data));
        var vm = new InvoiceModalsViewModel(ItalyTestData.Rules);
        vm.LineItems.Add(new LineItemDisplayModel { Description = "Logo", Quantity = 1, UnitPrice = 100m, TaxCodeId = "IT:forfettario" });

        vm.SyncItalyStampDuty();

        var stamp = Assert.Single(vm.LineItems, l => ItalyStampDuty.IsStampLine(l.Description));
        Assert.Equal((1m, ItalyStampDuty.Amount, ItalyStampDuty.TaxCodeId), (stamp.Quantity, stamp.UnitPrice, stamp.TaxCodeId));

        vm.LineItems[0].UnitPrice = 50m;
        vm.SyncItalyStampDuty();

        Assert.DoesNotContain(vm.LineItems, l => ItalyStampDuty.IsStampLine(l.Description));
    }

    [Fact]
    public void ACanadianInvoice_NeverGetsTheStampLine()
    {
        Company.Settings.Company.Country = "Canada";
        var vm = new InvoiceModalsViewModel();
        vm.LineItems.Add(new LineItemDisplayModel { Description = "Consulting", Quantity = 1, UnitPrice = 500m });

        vm.SyncItalyStampDuty();

        Assert.Single(vm.LineItems);
    }
}
