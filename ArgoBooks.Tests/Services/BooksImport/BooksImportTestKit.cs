using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.BooksImport;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.BooksImport;

/// <summary>The sample exports under TestData/BooksImport and the companies they are imported into.</summary>
internal static class BooksImportTestKit
{
    public static string Fixture(params string[] parts) =>
        Path.Combine([RepoRoot(), "TestData", "BooksImport", .. parts]);

    public static string[] Fixtures(string folder, params string[] names) =>
        names.Select(n => Fixture(folder, n)).ToArray();

    public static CompanyData Company(string country, string code, string agency, string currency)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = country;
        data.Settings.Company.Name = "Test Books";
        data.Settings.Localization.Currency = currency;
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "reg-1", Country = code, AgencyId = agency, Frequency = SalesTaxFrequency.Quarterly, YearStartMonth = 7, IsHome = true
        });
        return data;
    }

    public static CompanyData Australia() => Company("Australia", "AU", "au-ato", "AUD");

    public static SpreadsheetImportService Service() => new() { SalesTaxRules = SalesTaxTestRules.Service("AU", "NZ", "GB") };

    /// <summary>Imports the books as the window does once the user confirms, and returns what came in.</summary>
    public static BooksImportOutcome Import(CompanyData data, BooksExport export, SpreadsheetImportService? service = null)
    {
        var plan = BooksImporter.Plan(data, export);
        return BooksImporter.Run(data, plan, service ?? Service(), BooksImporter.Options(export.Source), type => type.ToString());
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "ArgoBooks.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir.FullName;
    }
}
