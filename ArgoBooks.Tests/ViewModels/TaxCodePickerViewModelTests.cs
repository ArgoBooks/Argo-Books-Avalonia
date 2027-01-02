using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The tax code picker lists the codes for sales or, on purchase records, the codes for purchases.</summary>
public class TaxCodePickerViewModelTests : ModalViewModelTestBase
{
    private TaxCodePickerViewModel Picker()
    {
        Company.Settings.Company.Country = "Canada";
        Company.Settings.Company.ProvinceState = "ON";
        var rules = ArgoBooks.Tests.Services.SalesTax.SalesTaxTestRules.Service("CA");
        return new TaxCodePickerViewModel(() => rules, () => new DateTime(2026, 1, 1));
    }

    [Fact]
    public void ThePurchasesMode_ListsThePurchaseCodes()
    {
        var picker = Picker();
        picker.Refresh();
        Assert.DoesNotContain(picker.Options, o => o.Id == "CA:meals-gst");

        picker.ForPurchases = true;

        Assert.Contains(picker.Options, o => o.Id == "CA:meals-gst");
        Assert.DoesNotContain(picker.Options, o => o.Id == "CA:export");
    }

    private const string Dallas = "custom:tx-dallas";
    private const string Austin = "custom:tx-austin";
    private static readonly DateTime Date = new(2027, 3, 15);
    private readonly SalesTaxRulesService _rules = ArgoBooks.Tests.Services.SalesTax.SalesTaxTestRules.Service("CA");

    /// <summary>A Texas company with two city codes of its own and a past sale at Austin's.</summary>
    private TaxCodePickerViewModel TexasPicker()
    {
        Company.Settings.Company.Country = "United States";
        Company.Settings.Company.ProvinceState = "Texas";
        Company.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-1", Country = "US", AgencyId = "custom:US", IsHome = true });
        Company.TaxCodes.Add(CityCode(Dallas));
        Company.TaxCodes.Add(CityCode(Austin));
        Company.Customers.Add(new Customer { Id = "CUS-1", Name = "Regular", Address = new Address { Country = "United States", State = "Texas" } });
        Company.Customers.Add(new Customer { Id = "CUS-2", Name = "Newer", Address = new Address { Country = "United States", State = "Texas" } });
        Company.Revenues.Add(new Revenue
        {
            Id = "REV-1", Date = new DateTime(2027, 2, 5), CustomerId = "CUS-1", TaxCodeId = Austin,
            SupplyPlace = new SupplyPlace { Country = "US", Region = "TX" }
        });
        var picker = new TaxCodePickerViewModel(() => _rules, () => Date);
        picker.Refresh();
        return picker;
    }

    private static TaxCode CityCode(string id) => new()
    {
        Id = id, Name = id, Treatment = TaxTreatment.Standard, Country = "US", Region = "TX",
        Parts = [new TaxCodePart { Id = TaxCodePart.NewId(), AgencyId = "custom:US", Name = "Sales tax", Percent = 8.25m }]
    };

    private string? ChosenForNewCustomer() =>
        new TaxCodeChooser(Company, new TaxCodeCatalog(Company, _rules), _rules).ForSale(new SaleContext(Date, "CUS-2", null, false)).CodeId;

    [Fact]
    public void MakeDefault_TheChooserPicksTheMarkedCodeForANewCustomerInThatState()
    {
        var picker = TexasPicker();
        Assert.Equal(Austin, ChosenForNewCustomer());

        picker.SelectedOption = picker.Options.First(o => o.Id == Austin);
        picker.MakeDefaultCommand.Execute(null);
        picker.SelectedOption = picker.Options.First(o => o.Id == Dallas);
        Assert.True(picker.CanManageSelected);
        Assert.False(picker.SelectedIsDefault);
        Assert.True(picker.ShowMakeDefault);
        picker.MakeDefaultCommand.Execute(null);

        Assert.True(picker.SelectedIsDefault);
        Assert.Equal(Dallas, ChosenForNewCustomer());
        Assert.Equal([Dallas], Company.TaxCodes.Where(c => c.IsDefault).Select(c => c.Id));

        Undo();
        Assert.Equal([Austin], Company.TaxCodes.Where(c => c.IsDefault).Select(c => c.Id));
    }

    [Fact]
    public void RemoveCode_AnUnusedCode_LeavesThePicker_AndUndoBringsItBack()
    {
        var picker = TexasPicker();
        string? removed = null;
        picker.CodeRemoved += id => removed = id;
        picker.SelectedOption = picker.Options.First(o => o.Id == Dallas);
        Assert.True(picker.CanRemoveSelected);

        picker.RemoveCodeCommand.Execute(null);

        Assert.DoesNotContain(picker.Options, o => o.Id == Dallas);
        Assert.DoesNotContain(Company.TaxCodes, c => c.Id == Dallas);
        Assert.Equal(Dallas, removed);

        Undo();
        Assert.Contains(Company.TaxCodes, c => c.Id == Dallas);
    }

    [Fact]
    public void RemoveCode_ACodeASaleUses_IsNotOffered()
    {
        var picker = TexasPicker();
        picker.SelectedOption = picker.Options.First(o => o.Id == Austin);

        Assert.True(picker.CanManageSelected);
        Assert.False(picker.CanRemoveSelected);
        picker.RemoveCodeCommand.Execute(null);
        Assert.Contains(Company.TaxCodes, c => c.Id == Austin);
    }

    // A bank import starts a merchant's lines with its rule's code, and a missing code there falls back to the default and claims tax on exempt buys.
    [Fact]
    public void RemoveCode_ACodeOnlyABankRuleNames_IsNotOffered()
    {
        var picker = TexasPicker();
        Company.Settings.BankCategoryRules.Add(new ArgoBooks.Core.Models.BankMatching.BankCategoryRule
        {
            Id = "RULE-1", Pattern = "DALLAS SUPPLY", CategoryId = "CAT-1", TaxCodeId = Dallas
        });
        picker.SelectedOption = picker.Options.First(o => o.Id == Dallas);

        Assert.False(picker.CanRemoveSelected);
        picker.RemoveCodeCommand.Execute(null);
        Assert.Contains(Company.TaxCodes, c => c.Id == Dallas);
    }

    [Fact]
    public void ACodeFromTheRules_CannotBeManaged()
    {
        var picker = Picker();
        picker.Refresh();
        picker.SelectedOption = picker.Options.First(o => o.Id == "CA:hst-on");

        Assert.False(picker.CanManageSelected);
    }

    [Fact]
    public void MakeDefault_IsHiddenForACanadianCompanysOwnCode_AsTheRulesPickTheDefaultThere()
    {
        var picker = Picker();
        Company.TaxCodes.Add(new TaxCode
        {
            Id = "custom:on-levy", Name = "Levy", Treatment = TaxTreatment.Standard, Country = "CA", Region = "ON",
            Parts = [new TaxCodePart { Id = TaxCodePart.NewId(), AgencyId = "ca-cra", Name = "Levy", Percent = 2m }]
        });
        picker.Refresh();
        picker.SelectedOption = picker.Options.First(o => o.Id == "custom:on-levy");

        Assert.True(picker.CanManageSelected);
        Assert.False(picker.ShowMakeDefault);
        Assert.False(picker.ShowIsDefault);
    }

    [Theory]
    [InlineData("5,5", "5.5")]
    [InlineData("8.875", "8.875")]
    [InlineData("19,6", "19.6")]
    [InlineData("13%", "13")]
    [InlineData(" 7,25 % ", "7.25")]
    public void TypedRate_TakesALoneCommaOrPointAsTheDecimalPoint(string typed, string expected)
    {
        Assert.True(TaxCodePickerViewModel.TryPercent(typed, out decimal percent));
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), percent);
    }

    [Theory]
    [InlineData("1,2,3")]
    [InlineData("1.234,5")]
    [InlineData("101")]
    [InlineData("-5")]
    [InlineData("")]
    public void TypedRate_ThatIsNotOnePercent_IsRefused(string typed) =>
        Assert.False(TaxCodePickerViewModel.TryPercent(typed, out _));
}
