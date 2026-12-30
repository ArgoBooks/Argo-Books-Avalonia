using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Services.Payroll.India.Rates;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.India.Rates;

public class IndiaPayrollRateServiceTests : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-india-rates-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_cache))
        {
            Directory.Delete(_cache, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    private IndiaPayrollRateService Service(params IndiaPayrollRateTable[] embedded) =>
        new(new UsCachePlatformService(_cache), IndiaRateTestData.Embedded(embedded));

    private void Cache(string fileName, byte[] bytes)
    {
        Directory.CreateDirectory(Path.Combine(_cache, "PayrollIndia"));
        File.WriteAllBytes(Path.Combine(_cache, "PayrollIndia", fileName), bytes);
    }

    [Fact]
    public void TheBuiltInEditionCoversTheSampleCompanysTaxYear()
    {
        var service = new IndiaPayrollRateService(new UsCachePlatformService(_cache));

        IndiaPayrollRateTable? december = service.GetForDate(new DateTime(2026, 12, 31));

        Assert.Equal("IN-2026-27", december?.EditionId);
        Assert.Same(december, service.GetForDate(new DateTime(2026, 4, 1)));
        Assert.Same(december, service.GetForDate(new DateTime(2027, 3, 31)));
        Assert.Same(december, service.GetEmbedded("IN-2026-27"));
    }

    [Fact]
    public void NoEditionCoversTheYearsBeforeIndianPayroll()
    {
        var service = new IndiaPayrollRateService(new UsCachePlatformService(_cache));

        Assert.Null(service.GetForDate(new DateTime(2026, 3, 31)));
    }

    [Fact]
    public void TheCacheFolderIsPayrollIndia()
    {
        Assert.Equal(Path.Combine(_cache, "PayrollIndia"), Service().CacheDirectory);
    }

    [Fact]
    public void AnEditionIsFoundByPayDateAcrossTheTaxYear()
    {
        var service = Service(IndiaRateTestData.Table());

        Assert.Equal("IN-2098-99", service.GetForDate(new DateTime(2099, 3, 31))?.EditionId);
        Assert.Null(service.GetForDate(new DateTime(2099, 4, 1)));
        Assert.Null(service.GetForDate(new DateTime(2098, 3, 31)));
    }

    [Fact]
    public void ACachedEditionWithAHigherRevisionBeatsTheBuiltInOne()
    {
        Cache("2098-99.json.gz", IndiaRateTestData.Bytes(IndiaRateTestData.Table(revision: 5)));

        Assert.Equal(5, Service(IndiaRateTestData.Table(revision: 1)).GetEdition("IN-2098-99")?.Revision);
    }

    [Fact]
    public void ACachedEditionWithALowerRevisionLosesToTheBuiltInOne()
    {
        Cache("2098-99.json.gz", IndiaRateTestData.Bytes(IndiaRateTestData.Table(revision: 1)));

        Assert.Equal(3, Service(IndiaRateTestData.Table(revision: 3)).GetEdition("IN-2098-99")?.Revision);
    }

    [Fact]
    public void ACorruptCacheFileIsSkipped()
    {
        Cache("2098-99.json.gz", [1, 2, 3, 4]);
        Cache("2099-00.json.gz", IndiaRateTestData.Bytes(IndiaRateTestData.Table("IN-2099-00")));

        var service = Service(IndiaRateTestData.Table());

        Assert.Equal("IN-2098-99", service.GetForDate(new DateTime(2098, 6, 1))?.EditionId);
        Assert.Equal("IN-2099-00", service.GetForDate(new DateTime(2099, 6, 1))?.EditionId);
    }

    [Fact]
    public void ACachedEditionThatDropsAStateLosesToTheBuiltInOne()
    {
        Cache("2098-99.json.gz", IndiaRateTestData.Bytes(IndiaRateTestData.Table(revision: 5)));

        var service = Service(IndiaRateTestData.Table(revision: 1, states: "MH"));

        Assert.Equal(1, service.GetEdition("IN-2098-99")?.Revision);
    }

    [Fact]
    public void ACachedEditionThatFailsValidationLosesToTheBuiltInOne()
    {
        IndiaPayrollRateTable cached = IndiaRateTestData.Table(revision: 5);
        cached.FormatVersion = IndiaPayrollRateTable.CurrentFormatVersion + 1;
        Cache("2098-99.json.gz", IndiaRateTestData.Bytes(cached));

        Assert.Equal(1, Service(IndiaRateTestData.Table(revision: 1)).GetEdition("IN-2098-99")?.Revision);
    }

    [Fact]
    public void FallingBackSwapsInTheBuiltInCopy()
    {
        Cache("2098-99.json.gz", IndiaRateTestData.Bytes(IndiaRateTestData.Table(revision: 5)));
        var service = Service(IndiaRateTestData.Table(revision: 1));
        IndiaPayrollRateTable downloaded = service.GetEdition("IN-2098-99")!;

        IndiaPayrollRateTable? builtIn = service.FallBackToEmbedded(downloaded);

        Assert.Equal(1, builtIn?.Revision);
        Assert.Same(builtIn, service.GetForDate(new DateTime(2098, 6, 1)));
    }

    [Fact]
    public void AStateFindsTheVersionInForceForTheWagePeriod()
    {
        IndiaPayrollRateTable table = IndiaRateTestData.Table();
        table.ProfessionalTax["MH"] = [IndiaRateTestData.Pt("MH"), IndiaRateTestData.Pt("MH", new DateTime(2098, 10, 1))];
        table.LabourWelfareFund["MH"] = [IndiaRateTestData.Lwf("MH")];

        Assert.Null(table.ProfessionalTaxFor("MH", new DateTime(2098, 9, 30))!.EffectiveFrom);
        Assert.Equal(new DateTime(2098, 10, 1), table.ProfessionalTaxFor("mh", new DateTime(2098, 10, 31))!.EffectiveFrom);
        Assert.NotNull(table.LabourWelfareFundFor("MH", new DateTime(2098, 12, 31)));
        Assert.Null(table.ProfessionalTaxFor("KA", new DateTime(2098, 10, 1)));
        Assert.Null(table.LabourWelfareFundFor("KA", new DateTime(2098, 10, 1)));
    }
}
