using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.Services;
using ArgoBooks.Tests.EInvoicing.Hungary;
using ArgoBooks.Tests.Services.EInvoicing;
using ArgoBooks.ViewModels;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Hungary.NavTestKit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The customer window's Look up fills a business's details from its tax system once the owner agrees.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class CustomerLookUpTests : IDisposable
{
    private readonly EInvoicingScope _scope = new();
    private readonly FakeNav _nav = new();

    public CustomerLookUpTests() => EInvoicingRelease.Set(EInvoiceCountry.Hungary, true);

    public void Dispose()
    {
        App.SetCompanyManagerForTesting(null);
        _scope.Dispose();
    }

    private static CustomerModalsViewModel Window(CompanyData data)
    {
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(data));
        var vm = new CustomerModalsViewModel();
        vm.OpenAddModal();
        return vm;
    }

    private static string TaxpayerResponse() => Response("QueryTaxpayerResponse",
        "<infoDate>2027-03-10T00:00:00.000Z</infoDate><taxpayerValidity>true</taxpayerValidity><taxpayerData>" +
        "<taxpayerName>Tisza Szolgáltató Zrt.</taxpayerName><taxNumberDetail><base:taxpayerId>87654321</base:taxpayerId><base:vatCode>2</base:vatCode>" +
        "<base:countyCode>13</base:countyCode></taxNumberDetail><incorporation>ORGANIZATION</incorporation><taxpayerAddressList><taxpayerAddressItem>" +
        "<taxpayerAddressType>HQ</taxpayerAddressType><taxpayerAddress><base:countryCode>HU</base:countryCode><base:postalCode>6720</base:postalCode>" +
        "<base:city>Szeged</base:city><base:streetName>Petőfi Sándor</base:streetName><base:publicPlaceCategory>utca</base:publicPlaceCategory>" +
        "<base:number>12</base:number></taxpayerAddress></taxpayerAddressItem></taxpayerAddressList></taxpayerData>");

    [Fact]
    public async Task LookUp_FillsTheFormFromNavOnceConfirmed()
    {
        _nav.Answer("queryTaxpayer", TaxpayerResponse());
        var vm = Window(Company());
        EInvoiceCustomerFound? shown = null;
        vm.LookUpHttp = _nav.Client();
        vm.ConfirmLookUp = found => { shown = found; return Task.FromResult(true); };
        vm.ModalTaxNumber = "87654321-2-13";

        Assert.True(vm.EInvoicingFields.CanLookUp);
        await vm.EInvoicingFields.LookUpCommand.ExecuteAsync(null);

        Assert.Equal("Tisza Szolgáltató Zrt.", shown!.Name);
        Assert.Equal(("Tisza Szolgáltató Zrt.", "87654321-2-13"), (vm.ModalCompanyName, vm.ModalTaxNumber));
        Assert.Equal(("Petőfi Sándor utca 12", "Szeged", "6720", "Hungary"), (vm.ModalStreetAddress, vm.ModalCity, vm.ModalPostalCode, vm.ModalCountry));
        Assert.True(vm.EInvoicingFields.LookUpSucceeded);
        Assert.Equal("Filled in from NAV.", vm.EInvoicingFields.LookUpMessage);
    }

    [Fact]
    public async Task LookUp_LeavesTheFormAloneWhenTheOwnerSaysNo()
    {
        _nav.Answer("queryTaxpayer", TaxpayerResponse());
        var vm = Window(Company());
        vm.LookUpHttp = _nav.Client();
        vm.ConfirmLookUp = _ => Task.FromResult(false);
        vm.ModalTaxNumber = "87654321-2-13";
        vm.ModalCompanyName = "Typed by hand";

        await vm.EInvoicingFields.LookUpCommand.ExecuteAsync(null);

        Assert.Equal("Typed by hand", vm.ModalCompanyName);
        Assert.Equal(string.Empty, vm.ModalCity);
    }

    [Fact]
    public async Task LookUp_ShowsWhyNothingWasFound()
    {
        var vm = Window(Company());
        vm.LookUpHttp = _nav.Client();

        await vm.EInvoicingFields.LookUpCommand.ExecuteAsync(null);

        Assert.True(vm.EInvoicingFields.LookUpFailed);
        Assert.Equal("Enter the customer's tax number first.", vm.EInvoicingFields.LookUpMessage);
        Assert.Empty(_nav.Requests);
    }

    [Theory]
    [InlineData("Canada")]
    [InlineData("United States")]
    [InlineData("Germany")]
    public void LookUp_IsOfferedOnlyWhereTheTaxSystemHasOne(string country)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = country;

        Assert.False(Window(data).EInvoicingFields.CanLookUp);
    }

    [Fact]
    public void Fill_KeepsTheVatNumberAndCountyARomanianLookupGives()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Romania";
        var vm = Window(data);

        vm.FillFromLookUp(new EInvoiceCustomerFound
        {
            Name = "Carpați Distribuție SRL", VatNumber = "RO18547290", TaxNumber = "18547290", Street = "Str. Lipscani 12", City = "București",
            PostalCode = "030031", Subdivision = "RO-B", CountryCode = "RO"
        });

        Assert.Equal(("Carpați Distribuție SRL", "RO18547290", "Romania"), (vm.ModalCompanyName, vm.ModalTaxNumber, vm.ModalCountry));
        Assert.Equal(string.Empty, vm.EInvoicingFields.NationalTaxId);
        Assert.Equal("RO-B", vm.EInvoicingFields.SelectedCounty!.Value);
        Assert.True(vm.EInvoicingFields.IsBusiness);
    }
}
