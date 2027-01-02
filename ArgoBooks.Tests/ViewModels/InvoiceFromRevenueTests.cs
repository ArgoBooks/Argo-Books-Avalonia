using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>An invoice made from a revenue bills the revenue's own total, with its shipping, fee and discount.</summary>
public class InvoiceFromRevenueTests : ModalViewModelTestBase
{
    private InvoiceModalsViewModel OntarioEditor()
    {
        Company.Settings.Company.Country = "Canada";
        Company.Settings.Company.ProvinceState = "ON";
        Company.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "REG-1", Country = "CA", AgencyId = "ca-cra", IsHome = true, Frequency = SalesTaxFrequency.Quarterly
        });
        Company.Customers.Add(new Customer { Id = "CUS-1", Name = "Acme", Address = new Address { Country = "Canada", State = "ON" } });
        return new InvoiceModalsViewModel(ArgoBooks.Tests.Services.SalesTax.SalesTaxTestRules.Service("CA"));
    }

    private InvoiceModalsViewModel UncodedEditor()
    {
        Company.Customers.Add(new Customer { Id = "CUS-1", Name = "Acme" });
        return new InvoiceModalsViewModel();
    }

    private Revenue Sale(string? code, decimal price, decimal shipping, decimal fee, decimal discount, decimal tax, bool included)
    {
        decimal goods = price + shipping + fee - discount;
        var revenue = new Revenue
        {
            Id = "REV-1", Date = DateTime.Today, CustomerId = "CUS-1",
            LineItems = [new LineItem { Description = "Work", Quantity = 1, UnitPrice = price, TaxCodeId = code }],
            Subtotal = price, ShippingCost = shipping, Fee = fee, Discount = discount,
            TaxAmount = tax, PricesIncludeTax = included,
            Total = included ? goods : goods + tax,
            TaxCodeId = code
        };
        revenue.TaxRate = code == null ? 0m : 13m;
        if (code != null)
            revenue.TaxParts =
            [
                new RecordedTaxPart
                {
                    AgencyId = "ca-cra", PartId = "ca-hst-on", Name = "HST", Percent = 13m,
                    Taxable = included ? goods - tax : goods, Amount = tax
                }
            ];
        Company.Revenues.Add(revenue);
        return revenue;
    }

    [Theory]
    [InlineData(100.00, 0.00, 0.00, 10.00, 11.70, false)]
    [InlineData(100.00, 20.00, 5.00, 0.00, 16.25, false)]
    [InlineData(100.00, 20.00, 5.00, 10.00, 14.95, false)]
    [InlineData(113.00, 11.30, 0.00, 5.65, 13.65, true)]
    public void CodedRevenue_InvoiceBillsTheRevenueTotal(double price, double shipping, double fee, double discount, double tax, bool included)
    {
        var vm = OntarioEditor();
        var revenue = Sale("CA:hst-on", (decimal)price, (decimal)shipping, (decimal)fee, (decimal)discount, (decimal)tax, included);

        vm.OpenCreateFromRevenue(revenue.Id);

        Assert.Equal(revenue.TaxAmount, vm.TaxAmount);
        Assert.Equal(revenue.Total, vm.Total);
    }

    [Theory]
    [InlineData(120.00, 0.00, 0.00, 0.00, 20.00, true)]
    [InlineData(96.00, 12.00, 6.00, 6.00, 18.00, true)]
    [InlineData(100.00, 10.00, 5.00, 15.00, 10.00, false)]
    public void UncodedRevenue_InvoiceBillsTheRevenueTotal(double price, double shipping, double fee, double discount, double tax, bool included)
    {
        var vm = UncodedEditor();
        var revenue = Sale(null, (decimal)price, (decimal)shipping, (decimal)fee, (decimal)discount, (decimal)tax, included);

        vm.OpenCreateFromRevenue(revenue.Id);

        Assert.False(vm.PricesIncludeTax);
        Assert.Equal(revenue.TaxAmount, vm.TaxAmount);
        Assert.Equal(revenue.Total, vm.Total);
    }

    [Fact]
    public void UncodedTaxIncludedRevenue_LinesThatRoundUp_InvoiceStillBillsTheRevenueTotal()
    {
        var vm = UncodedEditor();
        var revenue = new Revenue
        {
            Id = "REV-1", Date = DateTime.Today, CustomerId = "CUS-1",
            LineItems =
            [
                new LineItem { Description = "A", Quantity = 1, UnitPrice = 37.67m },
                new LineItem { Description = "B", Quantity = 1, UnitPrice = 37.67m },
                new LineItem { Description = "C", Quantity = 1, UnitPrice = 37.66m }
            ],
            Subtotal = 113m, TaxAmount = 13m, PricesIncludeTax = true, Total = 113m
        };
        Company.Revenues.Add(revenue);

        vm.OpenCreateFromRevenue(revenue.Id);

        Assert.Equal(100.01m, vm.Subtotal);
        Assert.Equal(12.99m, vm.TaxAmount);
        Assert.Equal(113m, vm.Total);
    }
}
