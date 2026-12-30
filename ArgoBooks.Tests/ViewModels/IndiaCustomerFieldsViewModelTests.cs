using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Validation;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The customer window's GST rows, on the sample company's customers: Café Mocha in Pune, Goa Coastal Resorts and Ravi Menon in Bengaluru.</summary>
public class IndiaCustomerFieldsViewModelTests
{
    private static IndiaCustomerFieldsViewModel Registered(string gstin)
    {
        var vm = new IndiaCustomerFieldsViewModel();
        vm.SelectedStatus = vm.Statuses.First(s => s.Value == GstStatus.Registered);
        vm.Gstin = gstin;
        return vm;
    }

    [Fact(DisplayName = "A valid GSTIN shows its state and that the check digit is right")]
    public void ValidGstin_ShowsCheckLine()
    {
        var vm = Registered("27AAJFC8821P1ZT");

        Assert.Equal("Maharashtra (27) · check digit OK", vm.GstinCheck);
        Assert.Null(vm.GstinError);
        Assert.True(vm.Validate());
        Assert.Equal((new CustomerIndia { GstStatus = GstStatus.Registered }, "27AAJFC8821P1ZT"), vm.ToSave());
    }

    [Fact(DisplayName = "A GSTIN from another state than the address notes that the place of supply follows the delivery")]
    public void OtherState_ShowsNote()
    {
        var vm = Registered("30AACCG4410H1ZB");
        vm.AddressState = "MH";

        Assert.Equal("Their GSTIN is registered in Goa (30). Place of supply follows where the goods are delivered, which you can change on each invoice.",
            vm.StateNote);

        vm.AddressState = "GA";
        Assert.Null(vm.StateNote);
    }

    [Fact(DisplayName = "A typing mistake in the last character fails the check digit")]
    public void WrongCheckCharacter_Fails()
    {
        var vm = Registered("27AAJFC8821P1ZA");

        Assert.Null(vm.GstinCheck);
        Assert.Equal(IndianIds.GstinCheckCharacterMessage, vm.GstinError);
        Assert.False(vm.Validate());
    }

    [Fact(DisplayName = "A registered business with no GSTIN can't be saved")]
    public void Registered_NeedsGstin()
    {
        var vm = Registered("");

        Assert.False(vm.Validate());
        Assert.Equal(IndiaFieldText.MissingGstinMessage, vm.GstinError);
    }

    [Fact(DisplayName = "A consumer has no GSTIN, so nothing is saved as their tax number")]
    public void Consumer_SavesNoTaxNumber()
    {
        var vm = new IndiaCustomerFieldsViewModel();
        vm.Load(new Customer { Name = "Ravi Menon", Address = new Address { State = "KA", Country = "India" } });

        Assert.Equal(GstStatus.Unregistered, vm.Status);
        Assert.False(vm.ShowGstin);
        Assert.True(vm.Validate());
        Assert.Equal((new CustomerIndia { GstStatus = GstStatus.Unregistered }, (string?)null), vm.ToSave());
        Assert.False(vm.HasChanges);
    }

    [Fact(DisplayName = "A customer saved before the GST rows existed counts as registered when their tax number is a valid GSTIN")]
    public void OlderCustomer_StatusFromTaxNumber()
    {
        var vm = new IndiaCustomerFieldsViewModel();

        vm.Load(new Customer { TaxNumber = "27AAJFC8821P1ZT", Address = new Address { Country = "India" } });
        Assert.Equal(GstStatus.Registered, vm.Status);
        Assert.Equal("27AAJFC8821P1ZT", vm.Gstin);

        vm.Load(new Customer { TaxNumber = "DE123456789", Address = new Address { Country = "Germany" } });
        Assert.Equal(GstStatus.Overseas, vm.Status);
        Assert.Equal("DE123456789", vm.ToSave().TaxNumber);
    }

    [Fact(DisplayName = "Typing a valid GSTIN names its state for the window to fill in")]
    public void ValidGstin_RaisesState()
    {
        var vm = new IndiaCustomerFieldsViewModel();
        string? found = null;
        vm.GstinStateFound += (_, state) => found = state.IsoCode;

        vm.SelectedStatus = vm.Statuses.First(s => s.Value == GstStatus.Registered);
        vm.Gstin = "30AACCG4410H1ZB";

        Assert.Equal("GA", found);
        Assert.True(vm.HasChanges);
    }

    [Fact(DisplayName = "For a company that collects TCS, a customer without a GSTIN gets a checked PAN box")]
    public void CollectsTcs_AsksForThePanOfACustomerWithoutGstin()
    {
        var vm = new IndiaCustomerFieldsViewModel();
        Assert.False(vm.ShowPan);

        vm.CollectsTcs = true;
        Assert.True(vm.ShowPan);
        vm.Pan = "AAKFS2210X1";
        Assert.Equal(IndianIds.PanMessage, vm.PanError);
        Assert.False(vm.Validate());

        vm.Pan = "aakfs2210g";
        Assert.True(vm.Validate());
        Assert.True(vm.HasChanges);
        Assert.Equal("AAKFS2210G", vm.ToSave().India.Pan);

        vm.SelectedStatus = vm.Statuses.First(s => s.Value == GstStatus.Registered);
        Assert.False(vm.ShowPan);
        Assert.Null(vm.ToSave().India.Pan);
    }
}

/// <summary>The customer window saving the GST rows for an Indian company.</summary>
public class IndiaCustomerModalTests : ModalViewModelTestBase
{
    private CustomerModalsViewModel IndianForm()
    {
        Company.Settings.Company.Country = "India";
        Company.Settings.Company.ProvinceState = "MH";
        var vm = new CustomerModalsViewModel();
        vm.OpenAddModal();
        return vm;
    }

    [Fact(DisplayName = "A registered customer saves their GSTIN as the tax number, with the state filled from it")]
    public async Task SaveNew_Registered()
    {
        var vm = IndianForm();
        vm.ModalFirstName = "Café Mocha";
        vm.India.SelectedStatus = vm.India.Statuses.First(s => s.Value == GstStatus.Registered);
        vm.India.Gstin = "27aajfc8821p1zt";

        Assert.True(vm.IsIndia);
        Assert.Equal("India", vm.ModalCountry);
        Assert.Equal("Maharashtra", vm.ModalStateProvince);

        await vm.SaveNewCustomerAsync();

        var customer = Assert.Single(Company.Customers);
        Assert.Equal("27AAJFC8821P1ZT", customer.TaxNumber);
        Assert.Equal(GstStatus.Registered, customer.India?.GstStatus);
    }

    [Fact(DisplayName = "A registered customer with a GSTIN that fails its check isn't saved")]
    public async Task SaveNew_BadGstin_Blocked()
    {
        var vm = IndianForm();
        vm.ModalFirstName = "Café Mocha";
        vm.India.SelectedStatus = vm.India.Statuses.First(s => s.Value == GstStatus.Registered);
        vm.India.Gstin = "27AAJFC8821P1ZA";

        await vm.SaveNewCustomerAsync();

        Assert.Empty(Company.Customers);
        Assert.Equal(IndianIds.GstinCheckCharacterMessage, vm.India.GstinError);
    }

    [Fact(DisplayName = "Making a customer a consumer clears their GSTIN, and undo brings it back")]
    public async Task SaveEdited_ToConsumer_Undo()
    {
        Company.Customers.Add(new Customer
        {
            Id = "CUS-002", Name = "Café Mocha", TaxNumber = "27AAJFC8821P1ZT",
            India = new CustomerIndia { GstStatus = GstStatus.Registered }, Address = new Address { State = "MH", Country = "India" }
        });
        var vm = IndianForm();
        vm.CloseAddModal();

        vm.OpenEditModal(new CustomerDisplayItem { Id = "CUS-002", Name = "Café Mocha" });
        vm.India.SelectedStatus = vm.India.Statuses.First(s => s.Value == GstStatus.Unregistered);
        Assert.True(vm.HasEditModalChanges);
        await vm.SaveEditedCustomerAsync();

        var customer = Assert.Single(Company.Customers);
        Assert.Null(customer.TaxNumber);
        Assert.Equal(GstStatus.Unregistered, customer.India?.GstStatus);

        Undo();
        Assert.Equal("27AAJFC8821P1ZT", customer.TaxNumber);
        Assert.Equal(GstStatus.Registered, customer.India?.GstStatus);
    }

    [Fact(DisplayName = "Outside India the customer keeps the plain tax number and no GST rows")]
    public async Task SaveNew_NotIndia()
    {
        Company.Settings.Company.Country = "Canada";
        var vm = new CustomerModalsViewModel();
        vm.OpenAddModal();
        vm.ModalFirstName = "Jane";
        vm.ModalTaxNumber = "123456789RT0001";

        await vm.SaveNewCustomerAsync();

        var customer = Assert.Single(Company.Customers);
        Assert.False(vm.IsIndia);
        Assert.Equal("123456789RT0001", customer.TaxNumber);
        Assert.Null(customer.India);
    }
}
