using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Helpers;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class CustomerTagWarningTests : ModalViewModelTestBase
{
    private const string Flagged = "This customer is tagged Red Flag.";

    public CustomerTagWarningTests()
    {
        Company.Customers.Add(new Customer { Id = "CUS-1", Name = "Flagged", Tags = ["Red Flag", "2026"] });
        Company.Customers.Add(new Customer { Id = "CUS-2", Name = "Favourite", Tags = ["Green Flag"] });
        Company.Customers.Add(new Customer { Id = "CUS-3", Name = "Plain" });
        Company.Customers.Add(new Customer { Id = "CUS-4", Name = "Twice", Tags = ["Red Flag", "Do Not Serve"] });
        Company.Settings.CustomerTagColors["Red Flag"] = CustomerTagColor.Red;
        Company.Settings.CustomerTagColors["Do Not Serve"] = CustomerTagColor.Red;
        Company.Settings.CustomerTagColors["Green Flag"] = CustomerTagColor.Green;
    }

    [Theory]
    [InlineData("CUS-2")]
    [InlineData("CUS-3")]
    [InlineData(null)]
    public void For_NoRedTags_IsNull(string? customerId)
    {
        Assert.Null(RedTagWarning.For(Company, customerId));
    }

    [Fact]
    public void For_OneRedTag()
    {
        Assert.Equal(Flagged, RedTagWarning.For(Company, "CUS-1"));
    }

    [Fact]
    public void For_TwoRedTags()
    {
        Assert.Equal("This customer is tagged Red Flag, Do Not Serve.", RedTagWarning.For(Company, "CUS-4"));
    }

    [Fact]
    public void Invoice_ShowsTheWarningForTheChosenCustomer()
    {
        var vm = new InvoiceModalsViewModel();

        vm.SelectedCustomer = new CustomerOption { Id = "CUS-1", Name = "Flagged" };
        Assert.Equal(Flagged, vm.CustomerTagWarning);

        vm.SelectedCustomer = new CustomerOption { Id = "CUS-3", Name = "Plain" };
        Assert.Null(vm.CustomerTagWarning);
    }

    [Fact]
    public void Quote_ShowsTheWarningForTheChosenCustomer()
    {
        var vm = new QuotesModalsViewModel();

        vm.SelectedCustomer = new CustomerOption { Id = "CUS-1", Name = "Flagged" };
        Assert.Equal(Flagged, vm.CustomerTagWarning);

        vm.SelectedCustomer = null;
        Assert.Null(vm.CustomerTagWarning);
    }

    [Fact]
    public void Sale_ShowsTheWarningForTheChosenCustomer()
    {
        var vm = new RevenueModalsViewModel();

        vm.SelectedCustomer = new CounterpartyOption { Id = "CUS-1", Name = "Flagged" };
        Assert.Equal(Flagged, vm.CustomerTagWarning);

        vm.SelectedCustomer = new CounterpartyOption { Id = "CUS-3", Name = "Plain" };
        Assert.Null(vm.CustomerTagWarning);
    }

    [Fact]
    public void RentOut_ShowsTheWarningForTheChosenCustomer()
    {
        var vm = new RentalInventoryModalsViewModel();

        vm.RentOutCustomer = new CustomerOption { Id = "CUS-1", Name = "Flagged" };
        Assert.Equal(Flagged, vm.RentOutCustomerTagWarning);

        vm.RentOutCustomer = new CustomerOption { Id = "CUS-3", Name = "Plain" };
        Assert.Null(vm.RentOutCustomerTagWarning);
    }

    [Fact]
    public void RentalRecord_ShowsTheWarningForTheChosenCustomer()
    {
        var vm = new RentalRecordsModalsViewModel();

        vm.ModalCustomer = new CustomerOption { Id = "CUS-1", Name = "Flagged" };
        Assert.Equal(Flagged, vm.ModalCustomerTagWarning);

        vm.ModalCustomer = new CustomerOption { Id = "CUS-3", Name = "Plain" };
        Assert.Null(vm.ModalCustomerTagWarning);
    }
}
