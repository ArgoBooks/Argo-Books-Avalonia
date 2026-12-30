using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Za.Rates;

public class ZaPayrollRateServiceTests : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-za-rates-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_cache))
        {
            Directory.Delete(_cache, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    private ZaPayrollRateService Service() => new(new UsCachePlatformService(_cache));

    private void Cache(string fileName, ZaPayrollRateTable table)
    {
        Directory.CreateDirectory(Path.Combine(_cache, ZaPayrollRateService.CacheFolderName));
        File.WriteAllBytes(Path.Combine(_cache, ZaPayrollRateService.CacheFolderName, fileName), ZaRateFile.Write(table));
    }

    private ZaPayrollRateTable Revision(string editionId, int revision)
    {
        ZaPayrollRateTable copy = ZaRateFile.Copy(Service().GetEmbedded(editionId)!);
        copy.Revision = revision;
        return copy;
    }

    [Fact]
    public void TheThreeBuiltInEditionsLoad()
    {
        ZaPayrollRateService service = Service();

        Assert.Equal(["ZA-2026", "ZA-2027", "ZA-2028"], service.GetAll().Select(t => t.EditionId).Order(StringComparer.Ordinal));
        Assert.Equal(1, service.GetEmbedded("ZA-2026")?.Revision);
        Assert.Equal(1, service.GetEmbedded("ZA-2027")?.Revision);
        Assert.Equal(0, service.GetEmbedded("ZA-2028")?.Revision);
    }

    [Fact]
    public void TheCacheFolderAndPrefixAreSouthAfricas()
    {
        ZaPayrollRateService service = Service();

        Assert.Equal(Path.Combine(_cache, "PayrollZa"), service.CacheDirectory);
        Assert.Equal("ArgoBooks.Core.Resources.Payroll.Za.", service.ResourcePrefix);
    }

    [Fact]
    public void EachEditionCoversItsWholeTaxYear()
    {
        ZaPayrollRateService service = Service();

        Assert.Equal("ZA-2026", service.GetForDate(new DateTime(2025, 3, 1))?.EditionId);
        Assert.Equal("ZA-2026", service.GetForDate(new DateTime(2026, 2, 28))?.EditionId);
        Assert.Equal("ZA-2027", service.GetForDate(new DateTime(2026, 3, 1))?.EditionId);
        Assert.Equal("ZA-2027", service.GetForDate(new DateTime(2027, 2, 28))?.EditionId);
        Assert.Equal("ZA-2028", service.GetForDate(new DateTime(2028, 2, 29))?.EditionId);
        Assert.Null(service.GetForDate(new DateTime(2028, 3, 1)));
    }

    [Fact]
    public void ACachedRevisionTwoWinsOverTheBuiltInRevisionOne()
    {
        Cache("2027.json.gz", Revision("ZA-2027", 2));

        Assert.Equal(2, Service().GetForDate(new DateTime(2026, 12, 24))?.Revision);
    }

    [Fact]
    public void ACachedRevisionOneDoesNot()
    {
        Cache("2027.json.gz", Revision("ZA-2027", 1));
        ZaPayrollRateService service = Service();

        Assert.Same(service.GetEmbedded("ZA-2027"), service.GetForDate(new DateTime(2026, 12, 24)));
    }

    [Fact]
    public void ACachedCopyThatLosesAHolidayIsSkipped()
    {
        ZaPayrollRateTable copy = Revision("ZA-2027", 2);
        copy.Holidays.RemoveAll(h => h.Date == new DateTime(2026, 12, 16));
        Cache("2027.json.gz", copy);

        Assert.Equal(1, Service().GetEdition("ZA-2027")?.Revision);
    }
}
