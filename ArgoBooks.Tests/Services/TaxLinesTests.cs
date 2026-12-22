using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.TaxReturn;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class TaxLinesTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"argo-taxlines-{Guid.NewGuid():N}.argo");
    private readonly List<string> _temps = [];

    [Theory]
    [InlineData("Advertising", "8521", "C8")]
    [InlineData("Bank & Card Fees", "8710", "C27b")]
    [InlineData("Insurance", "8690", "C15")]
    [InlineData("Office Supplies", "8810", "C18")]
    [InlineData("Phone & Internet", "9220", "C25")]
    [InlineData("Rent", "8910", "C20b")]
    [InlineData("Software & Subscriptions", "8810", "C27b")]
    [InlineData("Travel & Meals", null, null)]
    [InlineData("Inventory Purchases", "8320", "C36")]
    [InlineData("Shipping", "9275", "C27b")]
    [InlineData("Vehicle & Fuel", "9281", "C9")]
    [InlineData("Contractors", "8860", "C11")]
    [InlineData("Raw Materials", "8320", "C38")]
    [InlineData("Equipment", null, null)]
    [InlineData("Hosting & Cloud", "8810", "C27b")]
    [InlineData("Medical Supplies", "8811", "C22")]
    [InlineData("Licenses & Dues", "8760", "C23")]
    [InlineData("Ingredients", "8320", "C38")]
    [InlineData("Kitchen Supplies", "8811", "C22")]
    [InlineData("Materials", "8320", "C38")]
    [InlineData("Equipment Rental", "8910", "C20a")]
    [InlineData("Subcontractors", "8360", "C11")]
    [InlineData("Fuel", "9281", "C9")]
    [InlineData("Vehicle Maintenance", "9281", "C9")]
    [InlineData("Tolls & Parking", "9281P", "C9P")]
    [InlineData("Parking", "9281P", "C9P")]
    [InlineData("Highway Tolls", "9281", "C9P")]
    [InlineData("Vehicle Loan Interest", "9281I", "C16b")]
    [InlineData("Car Loan", "9281I", "C16b")]
    [InlineData("Truck Lease", "9281L", "C20aL")]
    [InlineData("Vehicle Rental", "9281L", "C20aL")]
    [InlineData("Credit Card Interest", "8710", "C16c")]
    [InlineData("Property Maintenance", "8960", "C21")]
    [InlineData("Property Tax", "9180", "C23")]
    [InlineData("Utilities", "9220", "C25")]
    [InlineData("Software Subscriptions", "8810", "C27b")]
    [InlineData("Professional Services", "8860", "C17")]
    [InlineData("Marketing", "8521", "C8")]
    [InlineData("Equipment and Vehicles", null, null)]
    [InlineData("Contract Services", "8860", "C11")]
    [InlineData("Loan Interest", "8710", "C16c")]
    [InlineData("Uncategorized", null, null)]
    [InlineData("Entertainment", "8523", null)]
    [InlineData("Income Tax", null, null)]
    [InlineData("Estimated Taxes", null, null)]
    [InlineData("Sales Tax Remittance", null, null)]
    [InlineData("GST/HST Instalments", null, null)]
    [InlineData("Property Taxes", "9180", "C23")]
    [InlineData("Taxes & Licenses", "8760", "C23")]
    [InlineData("Vehicle Fuel", "9281", "C9")]
    public void EveryStarterCategory_GetsTheExpectedGuess(string name, string? t2125, string? scheduleC)
    {
        Assert.Equal(t2125, TaxLineGuess.For(TaxForm.T2125, name));
        Assert.Equal(scheduleC, TaxLineGuess.For(TaxForm.ScheduleC, name));
    }

    [Theory]
    [InlineData("Taxi", "8760", "C23")]
    [InlineData("Autodesk", "9281", "C9")]
    [InlineData("Shutterstock", "8320", "C36")]
    public void KeywordInsideAWord_IsNotAMatch(string name, string t2125, string scheduleC)
    {
        Assert.NotEqual(t2125, TaxLineGuess.For(TaxForm.T2125, name));
        Assert.NotEqual(scheduleC, TaxLineGuess.For(TaxForm.ScheduleC, name));
    }

    [Fact]
    public void Catalogue_HasEveryLineInFormOrder()
    {
        Assert.Equal(
            ["3A", "3B", "8000", "8230", "8299", "8300", "8320", "8340", "8360", "8450", "8500", "8518", "8519",
             "8521", "8523", "8590", "8690", "8710", "8760", "8810", "8811", "8860", "8871", "8910", "8960", "9060",
             "9180", "9200", "9220", "9224", "9275", "9281", "9281P", "9281I", "9281L", "9936", "9270", "9368", "9369", "9945", "9946"],
            TaxLines.For(TaxForm.T2125).Select(l => l.Code));

        Assert.Equal(
            ["C1", "C2", "C3", "C4", "C5", "C6", "C7",
             "C8", "C9", "C9P", "C10", "C11", "C12", "C13", "C14", "C15", "C16a", "C16b", "C16c", "C17", "C18", "C19", "C20a", "C20aL", "C20b",
             "C21", "C22", "C23", "C24a", "C24b", "C25", "C26", "C27b", "C28", "C29", "C30", "C31",
             "C35", "C36", "C37", "C38", "C39", "C41", "C42"],
            TaxLines.For(TaxForm.ScheduleC).Select(l => l.Code));

        Assert.False(TaxLines.Find(TaxForm.T2125, "8300")!.Pickable);
        Assert.False(TaxLines.Find(TaxForm.ScheduleC, "C35")!.Pickable);

        foreach (var form in new[] { TaxForm.T2125, TaxForm.ScheduleC })
        {
            var pickable = TaxLines.For(form).Where(l => l.Pickable).Select(l => l.Code).ToHashSet();
            var guesses = ProbeGuesses(form);
            Assert.All(guesses, code => Assert.Contains(code, pickable));
        }
    }

    // Every name below is a probe for one rule, so each guess the table can give is exercised.
    private static IEnumerable<string> ProbeGuesses(TaxForm form) =>
        new[]
        {
            "meal", "interest", "subcontract", "contractor", "equipment rental", "vehicle", "advertis", "insurance",
            "bank", "property tax", "licen", "legal", "rent", "repair", "travel", "phone", "shipping", "software",
            "office", "inventory", "materials", "supplies", "wage", "commission", "training", "parking", "vehicle loan", "vehicle lease"
        }.Select(n => TaxLineGuess.For(form, n)).OfType<string>();

    [Fact]
    public async Task ChoicesAndYears_SurviveSaveAndLoad()
    {
        var service = new FileService(new CompressionService(), new FooterService(), new EncryptionService());
        await service.CreateCompanyAsync(_file, "Tax Co");

        var temp = await Open(service);

        // A company file written before these lists existed has neither JSON file.
        File.Delete(Path.Combine(temp, "taxCategoryLines.json"));
        File.Delete(Path.Combine(temp, "taxSummaryYears.json"));

        var data = await service.LoadCompanyDataAsync(temp);
        Assert.Empty(data.TaxCategoryLines);
        Assert.Empty(data.TaxSummaryYears);

        data.TaxCategoryLines.Add(new TaxCategoryLine { CategoryId = "CAT-1", Form = TaxForm.ScheduleC, Line = "C27b" });
        data.TaxSummaryYears.Add(new TaxSummaryYear
        {
            Year = 2026, VehiclePercent = 40, HomePercent = 12.5m, HomeSquareFeet = 900, BusinessSquareFeet = 120
        });
        await service.SaveCompanyDataAsync(temp, data);
        await service.SaveCompanyAsync(_file, temp);

        var loaded = await service.LoadCompanyDataAsync(await Open(service));
        var line = Assert.Single(loaded.TaxCategoryLines);
        Assert.Equal(("CAT-1", TaxForm.ScheduleC, "C27b"), (line.CategoryId, line.Form, line.Line));
        var year = Assert.Single(loaded.TaxSummaryYears);
        Assert.Equal((2026, 40m, 12.5m, 900m, 120m),
            (year.Year, year.VehiclePercent, year.HomePercent, year.HomeSquareFeet, year.BusinessSquareFeet));
    }

    private async Task<string> Open(FileService service)
    {
        var temp = await service.OpenCompanyAsync(_file);
        _temps.Add(temp);
        return temp;
    }

    public void Dispose()
    {
        foreach (var temp in _temps)
        {
            try { if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true); }
            catch { /* A leftover temp directory is not worth failing a run over. */ }
        }

        try { if (File.Exists(_file)) File.Delete(_file); }
        catch { /* As above. */ }

        GC.SuppressFinalize(this);
    }
}
