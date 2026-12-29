using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// The product window's GST rows for the sample company, Deshmukh Home Furnishings: ₹2,40,00,000 of turnover
/// last year, so 4-digit HSN codes are enough. Office chair 9401 at 18% in NOS, cotton curtain 6303 at 5%,
/// and the fitting and installation service under SAC 9987.
/// </summary>
public class IndiaProductFieldsViewModelTests
{
    private static CompanyData Deshmukh(decimal turnover = 2_40_00_000m, bool sellsTcsGoods = false)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "India";
        data.Settings.Company.ProvinceState = "MH";
        data.Settings.Company.India = new CompanyIndia { Pan = "AKXPD4821M", TurnoverLastYear = turnover, SellsTcsGoods = sellsTcsGoods };
        return data;
    }

    private static IndiaProductFieldsViewModel NewProduct(CompanyData data)
    {
        var vm = new IndiaProductFieldsViewModel();
        vm.Load(null, data);
        return vm;
    }

    [Fact]
    public void OfficeChair_SavesRateCodeAndUnitFromTheStockUnit()
    {
        var vm = NewProduct(Deshmukh());

        vm.FollowStockUnit("Each");
        vm.HsnCode = "9401";

        var saved = vm.ToSave();
        Assert.Equal(18m, saved.GstRate);
        Assert.False(saved.IsExempt);
        Assert.Equal("9401", saved.HsnCode);
        Assert.Equal("NOS", saved.GstUnit);
        Assert.Equal("HSN code", vm.HsnLabel);
        Assert.True(vm.ShowGstUnit);
        Assert.Null(vm.HsnWarning);
    }

    [Fact]
    public void FittingService_UsesSacAndNoUnit()
    {
        var vm = NewProduct(Deshmukh());

        vm.IsService = true;
        vm.HsnCode = "9987";

        var saved = vm.ToSave();
        Assert.Equal("SAC code", vm.HsnLabel);
        Assert.False(vm.ShowGstUnit);
        Assert.Null(saved.GstUnit);
        Assert.Equal("9987", saved.HsnCode);
        Assert.Null(vm.HsnWarning);
    }

    [Fact]
    public void CottonCurtain_AtFivePercent()
    {
        var vm = NewProduct(Deshmukh());

        vm.SelectedGstRate = vm.GstRates.Single(r => r.Value == 5m);
        vm.HsnCode = " 6303 ";

        var saved = vm.ToSave();
        Assert.Equal(5m, saved.GstRate);
        Assert.Equal("6303", saved.HsnCode);
        Assert.Equal("5%", vm.SelectedGstRate!.Label);
    }

    [Fact]
    public void Exempt_SavesNoRate()
    {
        var vm = NewProduct(Deshmukh());

        vm.SelectedGstRate = vm.GstRates.Last();

        var saved = vm.ToSave();
        Assert.True(saved.IsExempt);
        Assert.Null(saved.GstRate);
    }

    [Fact]
    public void RatesOffered_AreTodaysThenExempt()
    {
        var vm = new IndiaProductFieldsViewModel();

        Assert.Equal(["0%", "0.25%", "1.5%", "3%", "5%", "18%", "40%", "Exempt"], vm.GstRates.Select(r => r.Label));
        Assert.Equal(18m, vm.SelectedGstRate!.Value);
        Assert.Equal(["None"], vm.CessKinds);
    }

    [Fact]
    public void TurnoverUnderFiveCrore_NeedsFourDigits()
    {
        var vm = NewProduct(Deshmukh());

        Assert.Equal(4, vm.MinimumDigits);
        Assert.Equal("Your turnover last year was under ₹5 crore, so 4 digits are enough.", vm.HsnHelp);
    }

    [Fact]
    public void TurnoverOverFiveCrore_NeedsSixDigits()
    {
        var vm = NewProduct(Deshmukh(turnover: 6_00_00_000m));

        vm.HsnCode = "9401";

        Assert.Equal(6, vm.MinimumDigits);
        Assert.Equal("Your turnover last year was over ₹5 crore, so 6 digits are needed.", vm.HsnHelp);
        Assert.Equal("Use at least 6 digits.", vm.HsnWarning);
    }

    [Fact]
    public void EmptyCode_WarnsButStillSaves()
    {
        var vm = NewProduct(Deshmukh());

        Assert.Equal("GST invoices to businesses must show an HSN code.", vm.HsnWarning);
        Assert.Null(vm.ToSave().HsnCode);

        vm.IsService = true;
        Assert.Equal("GST invoices to businesses must show a SAC code.", vm.HsnWarning);
    }

    [Fact]
    public void ServiceCodeOnGoods_Warns()
    {
        var vm = NewProduct(Deshmukh());

        vm.HsnCode = "9987";

        Assert.Equal("This is a SAC code, which is for services.", vm.HsnWarning);
    }

    [Fact]
    public void SavedProduct_RoundTripsWithoutChanges()
    {
        var data = Deshmukh();
        var curtain = new Product
        {
            Id = "PRD-005", Name = "Cotton curtain", UnitOfMeasure = "m",
            India = new ProductIndia { HsnCode = "6303", GstRate = 5m, GstUnit = "NOS" }
        };
        data.Products.Add(curtain);
        var vm = new IndiaProductFieldsViewModel();

        vm.Load(curtain, data);

        Assert.False(vm.HasChanges);
        Assert.Equal(curtain.India, vm.ToSave());

        vm.SelectedGstRate = vm.GstRates.Single(r => r.Value == 18m);
        Assert.True(vm.HasChanges);
    }

    [Fact]
    public void UnitFollowsStockUnit_UntilPicked()
    {
        var vm = NewProduct(Deshmukh());

        vm.FollowStockUnit("kg");
        Assert.Equal("KGS", vm.SelectedGstUnit!.Code);
        Assert.False(vm.HasChanges);

        vm.SelectedGstUnit = vm.GstUnits.Single(u => u.Code == "SET");
        vm.FollowStockUnit("Each");

        Assert.Equal("SET", vm.SelectedGstUnit!.Code);
        Assert.True(vm.HasChanges);
    }

    [Fact]
    public void RateNoLongerListed_IsKept()
    {
        var product = new Product { Id = "PRD-009", Name = "Old stock", India = new ProductIndia { HsnCode = "9403", GstRate = 12m } };
        var vm = new IndiaProductFieldsViewModel();

        vm.Load(product, Deshmukh());

        Assert.Equal("12%", vm.SelectedGstRate!.Label);
        Assert.Equal(12m, vm.ToSave().GstRate);
    }

    [Fact]
    public void Tcs_SavedOnlyWhenTheCompanySellsTcsGoods()
    {
        var vm = NewProduct(Deshmukh(sellsTcsGoods: true));
        Assert.True(vm.ShowTcs);

        vm.SelectedTcs = vm.TcsKinds.Single(t => t.Value == TcsGoods.Scrap);
        Assert.Equal(TcsGoods.Scrap, vm.ToSave().Tcs);

        vm.Load(null, Deshmukh());
        Assert.False(vm.ShowTcs);
        Assert.Null(vm.ToSave().Tcs);
    }

    [Fact]
    public void SuggestedCodes_AreTheOtherProductsCodes()
    {
        var data = Deshmukh();
        var chair = new Product { Id = "PRD-002", Name = "Office chair", India = new ProductIndia { HsnCode = "9401" } };
        data.Products.Add(chair);
        data.Products.Add(new Product { Id = "PRD-003", Name = "Bar stool", India = new ProductIndia { HsnCode = "9401" } });
        data.Products.Add(new Product { Id = "PRD-001", Name = "Teak dining table", India = new ProductIndia { HsnCode = "9403" } });
        var vm = new IndiaProductFieldsViewModel();

        vm.Load(chair, data);

        Assert.Equal(["9401", "9403"], vm.SuggestedCodes);
    }
}

/// <summary>The product window saving its GST rows for an Indian company, and undoing the change.</summary>
public class ProductModalsIndiaTests : ModalViewModelTestBase
{
    private void MakeIndian()
    {
        Company.Settings.Company.Country = "India";
        Company.Settings.Company.ProvinceState = "MH";
        Company.Settings.Company.India = new CompanyIndia { TurnoverLastYear = 2_40_00_000m };
        Company.Categories.Add(new Category { Id = "CAT-PUR-001", Name = "Furniture", Type = CategoryType.Expense });
    }

    [Fact]
    public void SaveNew_StoresTheGstRows()
    {
        MakeIndian();
        var vm = new ProductModalsViewModel();
        vm.OpenAddModal();
        vm.ModalProductName = "Office chair, high back";
        vm.ModalCategoryText = "Furniture";
        vm.India.HsnCode = "9401";

        Assert.True(vm.IsIndia);
        vm.SaveNewProduct();

        var india = Assert.Single(Company.Products).India!;
        Assert.Equal(18m, india.GstRate);
        Assert.Equal("9401", india.HsnCode);
        Assert.Equal("NOS", india.GstUnit);
    }

    [Fact]
    public void SaveNew_OutsideIndia_StoresNoGstRows()
    {
        Company.Settings.Company.Country = "Canada";
        var vm = new ProductModalsViewModel();
        vm.OpenAddModal();
        vm.ModalProductName = "Chair";
        vm.ModalCategoryText = "Furniture";

        Assert.False(vm.IsIndia);
        vm.SaveNewProduct();

        Assert.Null(Assert.Single(Company.Products).India);
    }

    [Fact]
    public void ServiceItemType_ShowsSac()
    {
        MakeIndian();
        var vm = new ProductModalsViewModel();
        vm.OpenAddModal();

        vm.ModalItemType = "Service";

        Assert.Equal("SAC code", vm.India.HsnLabel);
        Assert.False(vm.India.ShowGstUnit);
    }

    [Fact]
    public void Edit_ChangesTheRateWithUndo()
    {
        MakeIndian();
        var curtain = new Product
        {
            Id = "PRD-005", Name = "Cotton curtain", ItemType = "Product", Sku = "PRD-005", CategoryId = "CAT-PUR-001",
            India = new ProductIndia { HsnCode = "6303", GstRate = 5m, GstUnit = "NOS" }
        };
        Company.Products.Add(curtain);
        var vm = new ProductModalsViewModel();
        vm.OpenEditModal(new ProductDisplayItem { Id = "PRD-005", Name = "Cotton curtain" });

        Assert.False(vm.HasEditModalChanges);
        vm.India.SelectedGstRate = vm.India.GstRates.Single(r => r.Value == 18m);
        Assert.True(vm.HasEditModalChanges);
        vm.SaveEditedProduct();

        Assert.Equal(18m, curtain.India!.GstRate);
        Undo();
        Assert.Equal(5m, curtain.India!.GstRate);
        Redo();
        Assert.Equal(18m, curtain.India!.GstRate);
    }

    [Fact]
    public void Edit_UntouchedOlderProduct_GainsNoGstRows()
    {
        MakeIndian();
        var table = new Product { Id = "PRD-001", Name = "Teak dining table", ItemType = "Product", Sku = "PRD-001", CategoryId = "CAT-PUR-001" };
        Company.Products.Add(table);
        var vm = new ProductModalsViewModel();
        vm.OpenEditModal(new ProductDisplayItem { Id = "PRD-001", Name = "Teak dining table" });

        vm.ModalDescription = "Six-seater";
        vm.SaveEditedProduct();

        Assert.Equal("Six-seater", table.Description);
        Assert.Null(table.India);
    }
}
