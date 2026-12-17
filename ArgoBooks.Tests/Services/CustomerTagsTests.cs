using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Entities;
using System.Text.Json;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class CustomerTagsTests
{
    private static CompanyData WithCustomers(params List<string>[] tagLists)
    {
        var data = new CompanyData();
        var n = 0;
        foreach (var tags in tagLists)
            data.Customers.Add(new Customer { Id = $"CUS-{++n}", Name = $"Customer {n}", Tags = tags });
        return data;
    }

    [Fact]
    public void Clean_TrimsCollapsesSpacesAndCutsAt30()
    {
        Assert.Equal("Red Flag", CustomerTags.Clean("  Red   Flag "));
        Assert.Equal(30, CustomerTags.Clean(new string('a', 40))!.Length);
        Assert.Null(CustomerTags.Clean("   "));
        Assert.Equal("Red Flag", CustomerTags.Clean("Red, Flag;"));
    }

    [Fact]
    public void Parse_SplitsOnCommasAndSemicolonsAndDropsRepeats()
    {
        Assert.Equal(["Red Flag", "2026", "MLC Jan"], CustomerTags.Parse("Red Flag, 2026; red flag,,MLC Jan"));
    }

    [Fact]
    public void Normalize_UsesTheCompanysExistingSpelling()
    {
        var data = WithCustomers(["Red Flag"]);

        Assert.Equal(["Red Flag", "New"], CustomerTags.Normalize(data, ["red  flag", "New"]));
    }

    [Fact]
    public void InUse_IsDistinctAndAlphabetical()
    {
        var data = WithCustomers(["Red Flag", "2026"], ["red flag", "Green Flag"]);

        Assert.Equal(["2026", "Green Flag", "Red Flag"], CustomerTags.InUse(data));
    }

    [Fact]
    public void ColorOf_IgnoresCaseAndDefaultsToGray()
    {
        var settings = new CompanySettings { CustomerTagColors = { ["Red Flag"] = CustomerTagColor.Red } };

        Assert.Equal(CustomerTagColor.Red, CustomerTags.ColorOf(settings, "RED FLAG"));
        Assert.Equal(CustomerTagColor.Gray, CustomerTags.ColorOf(settings, "Other"));
    }

    [Fact]
    public void SetColor_ReplacesAnEntrySpelledDifferently()
    {
        var settings = new CompanySettings { CustomerTagColors = { ["Red Flag"] = CustomerTagColor.Red } };

        CustomerTags.SetColor(settings, "red flag", CustomerTagColor.Green);

        Assert.Single(settings.CustomerTagColors);
        Assert.Equal(CustomerTagColor.Green, CustomerTags.ColorOf(settings, "Red Flag"));
    }

    [Fact]
    public void RedTags_KeepsTheCustomersOrder()
    {
        var settings = new CompanySettings
        {
            CustomerTagColors = { ["Red Flag"] = CustomerTagColor.Red, ["Do Not Serve"] = CustomerTagColor.Red }
        };
        var customer = new Customer { Tags = ["Do Not Serve", "2026", "Red Flag"] };

        Assert.Equal(["Do Not Serve", "Red Flag"], CustomerTags.RedTags(settings, customer));
    }

    [Theory]
    [InlineData("""{"tags":"Red Flag, 2026"}""")]
    [InlineData("""{"tags":["Red Flag","2026"]}""")]
    public void Json_ReadsAStringOrAnArray(string json)
    {
        var customer = JsonSerializer.Deserialize<Customer>(json, FileService.JsonOptions)!;

        Assert.Equal(["Red Flag", "2026"], customer.Tags);
        Assert.Contains("\"tags\": [", JsonSerializer.Serialize(customer, FileService.JsonOptions));
    }

    [Fact]
    public void Json_NullTags_LoadEmpty()
    {
        var customer = JsonSerializer.Deserialize<Customer>("""{"tags":null}""", FileService.JsonOptions)!;

        Assert.NotNull(customer.Tags);
        Assert.Empty(customer.Tags);
    }

    [Theory]
    [InlineData("""{"tags":2026}""", new[] { "2026" })]
    [InlineData("""{"tags":["Red Flag",2026]}""", new[] { "Red Flag", "2026" })]
    public void Json_ReadsANumberAsATag(string json, string[] expected)
    {
        var customer = JsonSerializer.Deserialize<Customer>(json, FileService.JsonOptions)!;

        Assert.Equal(expected, customer.Tags);
    }

    [Fact]
    public void Json_OldCustomerWithoutTags_LoadsEmpty()
    {
        var customer = JsonSerializer.Deserialize<Customer>("""{"id":"CUS-1","name":"A"}""", FileService.JsonOptions)!;
        var settings = JsonSerializer.Deserialize<CompanySettings>("{}", FileService.JsonOptions)!;

        Assert.Empty(customer.Tags);
        Assert.Empty(settings.CustomerTagColors);
    }
}
