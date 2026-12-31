using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Data;
using ArgoBooks.Tests.ViewModels;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Mexico;

/// <summary>The product window's SAT product key and unit key pickers for a Mexican company, over the full catalogues.</summary>
public class CatalogProductWindowTests : ModalViewModelTestBase
{
    private ProductModalsViewModel Editing(Product product)
    {
        Company.Settings.Company.Country = "Mexico";
        Company.Categories.Add(new Category { Id = "CAT-REV-001", Name = "Consulting", Type = CategoryType.Revenue });
        Company.Products.Add(product);
        var vm = new ProductModalsViewModel();
        vm.OpenEditModal(new ProductDisplayItem { Id = product.Id });
        return vm;
    }

    private static Product Service(string? key, string? unitCode = "E48") =>
        new()
        {
            Id = "PRD-MX-01", Name = "Desarrollo de software", Type = CategoryType.Revenue, CategoryId = "CAT-REV-001", UnitPrice = 950m,
            SatProductKey = key, UnitCode = unitCode
        };

    [Fact]
    public void ASavedKeyShowsWithItsOfficialName()
    {
        var vm = Editing(Service("81111500"));

        Assert.True(vm.IsMexico);
        Assert.Equal("81111500 · Ingeniería de software o hardware", vm.ModalSatProductKey?.Label);
    }

    [Fact]
    public void AKeyOutsideTheCatalogueStaysAsItWas()
    {
        var vm = Editing(Service("12345678"));

        Assert.Equal(new SatProductKeyOption("12345678", "12345678"), vm.ModalSatProductKey);
        vm.SaveEditedProduct();
        Assert.Equal("12345678", Company.Products.Single().SatProductKey);
    }

    [Fact]
    public void TypingSearchesTheWholeCatalogueAndThePickIsSaved()
    {
        var vm = Editing(Service(null));

        var found = vm.SatProductKeySearch("licencias de software").Cast<SatProductKeyOption>().ToList();
        Assert.Contains(found, o => o.Code == "81112501");
        Assert.All(found, o => Assert.StartsWith(o.Code + " · ", o.Label));

        vm.ModalSatProductKey = found.Single(o => o.Code == "81112501");
        vm.SaveEditedProduct();

        Assert.Equal("81112501", Company.Products.Single().SatProductKey);
    }

    [Fact]
    public void WithNothingTypedTheListOpensOnThePickedKeyThenTheCompanysThenTheCommonOnes()
    {
        Company.Products.Add(new Product { Id = "PRD-MX-02", Name = "Hosting", Type = CategoryType.Revenue, SatProductKey = "81112100" });
        Company.Products.Add(new Product { Id = "PRD-MX-03", Name = "Pan dulce", Type = CategoryType.Revenue, SatProductKey = "50181901" });
        Company.Products.Add(new Product { Id = "PRD-MX-04", Name = "Concha", Type = CategoryType.Revenue, SatProductKey = "50181901" });
        var vm = Editing(Service("81111500"));

        var listed = vm.SatProductKeySearch("").Cast<SatProductKeyOption>().Select(o => o.Code).ToList();

        Assert.Equal(["81111500", "50181901", "81112100"], listed.Take(3));
        Assert.Equal(listed.Count, listed.Distinct().Count());
        Assert.All(SatCatalogs.CommonProductKeys, code => Assert.Contains(code, listed));
    }

    [Fact]
    public void TheUnitPickerOffersEverySatUnitKey()
    {
        var vm = Editing(Service("81111500", "ACT"));

        Assert.True(vm.ShowUnitCode);
        Assert.Equal(SatCatalogs.UnitKeys.Count, vm.UnitCodeChoices.Count);
        Assert.Equal("ACT · Actividad", vm.ModalUnitCode?.Label);

        vm.ModalUnitCode = vm.UnitCodeChoices.Single(o => o.Code == "E51");
        vm.SaveEditedProduct();

        Assert.Equal("E51", Company.Products.Single().UnitCode);
    }

    [Fact]
    public void OutsideMexicoTheUnitPickerKeepsItsShortList()
    {
        Company.Settings.Company.Country = "Croatia";
        var vm = new ProductModalsViewModel();
        vm.OpenAddModal();

        Assert.False(vm.IsMexico);
        Assert.Equal(UnitCodeOptions.All().Select(o => o.Code), vm.UnitCodeChoices.Select(o => o.Code));
    }
}
