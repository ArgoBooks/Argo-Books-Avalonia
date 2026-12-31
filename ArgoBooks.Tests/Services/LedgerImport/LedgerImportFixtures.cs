using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;

namespace ArgoBooks.Tests.Services.LedgerImport;

/// <summary>The sample exports in Fixtures/LedgerImport and the companies they are imported into.</summary>
internal static class LedgerImportFixtures
{
    public static string Text(string name) => File.ReadAllText(PathOf(name));

    public static byte[] Bytes(string name) => File.ReadAllBytes(PathOf(name));

    /// <summary>A Texas landscaping business charging the Austin rate of 8.25%.</summary>
    public static CompanyData Texas()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "United States";
        data.Settings.Company.ProvinceState = "Texas";
        data.Settings.Localization.Currency = "USD";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-1", Country = "US", AgencyId = "us-tx", IsHome = true });
        data.TaxCodes.Add(new TaxCode
        {
            Id = "custom:us-tx-8.25", Name = "TX 8.25%", Treatment = TaxTreatment.Standard, Country = "US", Region = "TX",
            Parts = [new TaxCodePart { Id = TaxCodePart.NewId(), AgencyId = "us-tx", Name = "Sales tax", Percent = 8.25m }]
        });
        return data;
    }

    /// <summary>A Sydney coffee roaster registered for GST.</summary>
    public static CompanyData Sydney()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Australia";
        data.Settings.Company.ProvinceState = "NSW";
        data.Settings.Localization.Currency = "AUD";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-1", Country = "AU", AgencyId = "au-ato", IsHome = true });
        return data;
    }

    private static string PathOf(string name)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ArgoBooks.sln")))
                return Path.Combine(dir.FullName, "ArgoBooks.Tests", "Fixtures", "LedgerImport", name);
        }

        throw new DirectoryNotFoundException("The repository root was not found above the test assembly.");
    }
}
