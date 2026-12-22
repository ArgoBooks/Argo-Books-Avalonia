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
}
