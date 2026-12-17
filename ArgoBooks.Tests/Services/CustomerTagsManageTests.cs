using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class CustomerTagsManageTests
{
    private static CompanyData WithCustomers(params string[][] tagLists)
    {
        var data = new CompanyData();
        for (var i = 0; i < tagLists.Length; i++)
            data.Customers.Add(new Customer { Id = $"CUS-{i + 1}", Name = $"Customer {i + 1}", Tags = [.. tagLists[i]] });
        return data;
    }

    [Fact]
    public void Counts_ListsEachTagOnceAlphabeticallyWithItsCustomers()
    {
        var data = WithCustomers(["VIP", "2026"], ["vip"], ["Late Payer"]);

        Assert.Equal([("2026", 1), ("Late Payer", 1), ("VIP", 2)], CustomerTags.Counts(data));
    }

    [Fact]
    public void Rename_ReplacesTheTagInPlaceAndMovesItsColor()
    {
        var data = WithCustomers(["A", "Old", "B"]);
        data.Settings.CustomerTagColors["Old"] = CustomerTagColor.Red;

        var changed = CustomerTags.Rename(data, "Old", "New");

        Assert.Equal(1, changed);
        Assert.Equal(["A", "New", "B"], data.Customers[0].Tags);
        Assert.Equal(CustomerTagColor.Red, data.Settings.CustomerTagColors["New"]);
        Assert.False(data.Settings.CustomerTagColors.ContainsKey("Old"));
    }

    [Fact]
    public void Rename_OnlyCapitalsRespellsEverywhere()
    {
        var data = WithCustomers(["vip"], ["Vip", "x"]);
        data.Settings.CustomerTagColors["vip"] = CustomerTagColor.Blue;

        var changed = CustomerTags.Rename(data, "vip", "VIP");

        Assert.False(CustomerTags.IsOtherTag(data, "vip", "VIP"));
        Assert.Equal(2, changed);
        Assert.Equal(["VIP"], data.Customers[0].Tags);
        Assert.Equal(["VIP", "x"], data.Customers[1].Tags);
        Assert.Equal(["VIP"], data.Settings.CustomerTagColors.Keys);
        Assert.Equal(CustomerTagColor.Blue, data.Settings.CustomerTagColors["VIP"]);
    }

    [Fact]
    public void Rename_IntoATagSavedWithNoCustomersCombinesWithIt()
    {
        var data = WithCustomers(["Old"]);
        data.Settings.CustomerTagColors["vip"] = CustomerTagColor.Green;
        data.Settings.CustomerTagColors["Old"] = CustomerTagColor.Red;

        Assert.True(CustomerTags.IsOtherTag(data, "Old", "VIP"));
        CustomerTags.Rename(data, "Old", "VIP");

        Assert.Equal(["vip"], data.Customers[0].Tags);
        Assert.Equal(["vip"], data.Settings.CustomerTagColors.Keys);
        Assert.Equal(CustomerTagColor.Green, CustomerTags.ColorOf(data.Settings, "vip"));
    }

    [Fact]
    public void Rename_IntoAnotherTagCombinesThem()
    {
        var data = WithCustomers(["Old", "Keep"], ["Keep", "Old"], ["Old"]);
        data.Settings.CustomerTagColors["Keep"] = CustomerTagColor.Green;
        data.Settings.CustomerTagColors["Old"] = CustomerTagColor.Red;

        Assert.True(CustomerTags.IsOtherTag(data, "Old", "keep"));
        var changed = CustomerTags.Rename(data, "Old", "keep");

        Assert.Equal(3, changed);
        Assert.All(data.Customers, c => Assert.Equal(["Keep"], c.Tags));
        Assert.Equal(CustomerTagColor.Green, data.Settings.CustomerTagColors["Keep"]);
        Assert.False(data.Settings.CustomerTagColors.ContainsKey("Old"));
    }

    [Fact]
    public void Rename_CombineKeepsTheTargetWhereItIsAndOtherwiseTheOldPosition()
    {
        var data = WithCustomers(["Old", "A", "Keep"], ["X", "Old", "Y"], ["Keep"]);

        CustomerTags.Rename(data, "Old", "Keep");

        Assert.Equal(["A", "Keep"], data.Customers[0].Tags);
        Assert.Equal(["X", "Keep", "Y"], data.Customers[1].Tags);
    }

    [Fact]
    public void Rename_MovesAColorStoredInOtherCapitals()
    {
        var data = WithCustomers(["Old"]);
        data.Settings.CustomerTagColors["old"] = CustomerTagColor.Blue;

        CustomerTags.Rename(data, "Old", "New");

        Assert.Equal(CustomerTagColor.Blue, data.Settings.CustomerTagColors["New"]);
        Assert.False(data.Settings.CustomerTagColors.ContainsKey("old"));
    }

    [Fact]
    public void Remove_TakesTheTagOffEveryCustomerAndDropsItsColor()
    {
        var data = WithCustomers(["VIP", "A"], ["vip"], ["B"]);
        data.Settings.CustomerTagColors["VIP"] = CustomerTagColor.Red;
        data.Settings.CustomerTagColors["A"] = CustomerTagColor.Green;

        var changed = CustomerTags.Remove(data, "VIP");

        Assert.Equal(2, changed);
        Assert.Equal(["A"], data.Customers[0].Tags);
        Assert.Empty(data.Customers[1].Tags);
        Assert.Equal(["B"], data.Customers[2].Tags);
        Assert.Equal(["A"], data.Settings.CustomerTagColors.Keys);
    }

    [Fact]
    public void Counts_IncludesASavedTagNoCustomerHasYet()
    {
        var data = WithCustomers(["VIP"]);
        data.Settings.CustomerTagColors["Retail"] = CustomerTagColor.Gray;
        data.Settings.CustomerTagColors["vip"] = CustomerTagColor.Green;

        Assert.Equal([("Retail", 0), ("VIP", 1)], CustomerTags.Counts(data));
        Assert.Equal(["Retail", "VIP"], CustomerTags.InUse(data));
    }

    [Fact]
    public void Exists_AndIsOtherTag_SeeASavedTagNoCustomerHas()
    {
        var data = WithCustomers(["Old"]);
        data.Settings.CustomerTagColors["Retail"] = CustomerTagColor.Gray;

        Assert.True(CustomerTags.Exists(data, "RETAIL"));
        Assert.True(CustomerTags.Exists(data, "old"));
        Assert.False(CustomerTags.Exists(data, "Wholesale"));
        Assert.True(CustomerTags.IsOtherTag(data, "Old", "retail"));
    }
}
