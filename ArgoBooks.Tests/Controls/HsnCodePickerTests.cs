using ArgoBooks.Controls;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Data;
using Xunit;

namespace ArgoBooks.Tests.Controls;

public class HsnCodePickerTests
{
    private static HsnCatalog Catalog => HsnCatalog.BuiltIn;

    [Fact]
    public void TypingListsMatchesWithTheirDescriptions()
    {
        var first = HsnCodePicker.ItemsFor(Catalog, "chair", HsnKind.Goods, 4, null, null)[0];

        Assert.Equal("9401", first.Code);
        Assert.StartsWith("9401 · Seats (other than those of heading 9402)", first.Label);
    }

    [Fact]
    public void LongDescriptionsAreShortenedInTheList()
    {
        var item = HsnCodePicker.ItemsFor(Catalog, "9404", HsnKind.Goods, 4, null, null)[0];

        Assert.EndsWith("…", item.Label);
        Assert.True(item.Label.Length <= "9404 · ".Length + HsnCodePicker.ListDescriptionLength + 1, item.Label);
    }

    [Fact]
    public void OpeningWithoutTypingListsTheChosenCodeThenTheCompanysOthers()
    {
        var items = HsnCodePicker.ItemsFor(Catalog, "", HsnKind.Goods, 4, "9401", ["9403", "9401", "9987", "1234", "6303"]);

        Assert.Equal(["9401", "9403", "6303"], items.Select(i => i.Code));
    }

    [Fact]
    public void ServicesListSacCodes()
    {
        Assert.All(HsnCodePicker.ItemsFor(Catalog, "installation", HsnKind.Services, 4, null, null),
            i => Assert.StartsWith("99", i.Code));
    }

    [Fact]
    public void ASavedCodeNotOnTheListIsKept()
    {
        Assert.Equal(new HsnPickerItem("1234", "1234"), HsnCodePicker.ItemFor(Catalog, "1234"));
        Assert.Equal("9401", HsnCodePicker.ItemFor(Catalog, "9401")!.Code);
        Assert.Null(HsnCodePicker.ItemFor(Catalog, " "));
    }

    [Fact]
    public void UnitOptionsShowTheCodeAndItsName()
    {
        var options = GstUnitOptions.All();

        Assert.Equal(45, options.Count);
        Assert.Equal("NOS · Numbers", GstUnitOptions.For(options, "NOS")!.Label);
        Assert.Equal("SQF · Square feet", GstUnitOptions.For(options, "sqf")!.Label);
        Assert.Null(GstUnitOptions.For(options, null));
    }
}
