using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax;

public class SalesTaxRulesServiceTests : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-sales-tax-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_cache))
        {
            Directory.Delete(_cache, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    private SalesTaxRulesService Service(params SalesTaxRules[] extra) => new(new UsCachePlatformService(_cache), extra);

    private void Cache(string fileName, byte[] bytes)
    {
        Directory.CreateDirectory(Path.Combine(_cache, "SalesTax"));
        File.WriteAllBytes(Path.Combine(_cache, "SalesTax", fileName), bytes);
    }

    private static SalesTaxRules Zz(int revision)
    {
        SalesTaxRules rules = SalesTaxTestRules.Fixture("ZZ");
        rules.Revision = revision;
        return rules;
    }

    [Fact]
    public void TheCacheFolderIsSalesTax() =>
        Assert.Equal(Path.Combine(_cache, "SalesTax"), Service().CacheDirectory);

    [Fact]
    public void CacheWithHigherRevision_BeatsEmbedded()
    {
        Cache("ZZ.json.gz", SalesTaxTestRules.Bytes(Zz(5)));

        Assert.Equal(5, Service(Zz(1)).For("ZZ")?.Revision);
    }

    [Fact]
    public void CacheWithLowerRevision_LosesToEmbedded()
    {
        Cache("ZZ.json.gz", SalesTaxTestRules.Bytes(Zz(1)));

        Assert.Equal(3, Service(Zz(3)).For("ZZ")?.Revision);
    }

    [Fact]
    public void WithoutDownloads_ANewerCachedCopyIsIgnored()
    {
        Cache("ZZ.json.gz", SalesTaxTestRules.Bytes(Zz(5)));

        Assert.Equal(1, new SalesTaxRulesService(new UsCachePlatformService(_cache), [Zz(1)], downloads: false).For("ZZ")?.Revision);
    }

    [Fact]
    public void CorruptCacheFile_IsSkipped()
    {
        Cache("ZZ.json.gz", [1, 2, 3, 4]);
        SalesTaxRules zy = SalesTaxTestRules.Fixture("ZY");
        zy.Revision = 2;
        Cache("ZY.json.gz", SalesTaxTestRules.Bytes(zy));

        SalesTaxRulesService service = Service(Zz(1), SalesTaxTestRules.Fixture("ZY"));

        Assert.Equal(1, service.For("ZZ")?.Revision);
        Assert.Equal(2, service.For("ZY")?.Revision);
    }

    [Fact]
    public void CacheFailingValidation_LosesToEmbedded()
    {
        SalesTaxRules bad = Zz(5);
        bad.Sources.Clear();
        Cache("ZZ.json.gz", SalesTaxTestRules.Bytes(bad));

        Assert.Equal(1, Service(Zz(1)).For("ZZ")?.Revision);
    }

    [Fact]
    public void HigherFormatVersion_IsRefused()
    {
        SalesTaxRules newer = Zz(5);
        newer.FormatVersion = SalesTaxRules.CurrentFormatVersion + 1;
        Cache("ZZ.json.gz", SalesTaxTestRules.Bytes(newer));

        Assert.Equal(1, Service(Zz(1)).For("ZZ")?.Revision);
    }

    [Fact]
    public void ACachedMadeUpCountryWithoutAnExtraFile_IsSkipped()
    {
        Cache("ZZ.json.gz", SalesTaxTestRules.Bytes(Zz(2)));

        Assert.Null(Service().For("ZZ"));
        Assert.Equal(2, Service(Zz(1)).For("ZZ")?.Revision);
    }

    [Fact]
    public void For_AcceptsNameAliasAndCode()
    {
        SalesTaxRules cz = SalesTaxTestRules.Fixture("ZZ");
        cz.Country = "CZ";
        cz.Name = "Czechia";
        SalesTaxRulesService service = Service(cz);

        SalesTaxRules? byCode = service.For("CZ");

        Assert.NotNull(byCode);
        Assert.Same(byCode, service.For("Czech Republic"));
        Assert.Same(byCode, service.For("Czechia"));
        Assert.Same(byCode, service.For("cz"));
    }

    [Fact]
    public void For_AcceptsTheNameOfACountryOutsideTheCountryList() =>
        Assert.Equal("ZZ", Service(Zz(1)).For("Zedland")?.Country);

    [Fact]
    public void IsChecked_FalseForCountryWithoutFile()
    {
        SalesTaxRulesService service = Service(Zz(1));

        Assert.False(service.IsChecked("Egypt"));
        Assert.False(service.IsChecked(null));
        Assert.True(service.IsChecked("ZZ"));
    }

    [Fact]
    public void ABlocIsFoundByBlocAndNotByFor()
    {
        SalesTaxRulesService service = Service(Zz(1), SalesTaxTestRules.Fixture("ZB"));

        Assert.Equal(10000m, service.Bloc("ZB")?.Bloc?.DistanceSalesThreshold);
        Assert.Null(service.For("ZB"));
        Assert.Null(service.Bloc("ZZ"));
        Assert.Contains(service.All(), r => r.Country == "ZZ");
        Assert.Contains(service.All(), r => r.Country == "ZB");
    }

    [Fact]
    public void Invalidate_PicksUpANewCacheFile()
    {
        SalesTaxRulesService service = Service(Zz(1));
        Assert.Equal(1, service.For("ZZ")?.Revision);

        Cache("ZZ.json.gz", SalesTaxTestRules.Bytes(Zz(4)));
        service.Invalidate();

        Assert.Equal(4, service.For("ZZ")?.Revision);
    }
}
