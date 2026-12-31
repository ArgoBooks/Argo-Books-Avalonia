using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services.Payroll.Ie.Rates;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie.Rates;

public class IePayrollRateServiceTests : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-ie-rates-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_cache))
        {
            Directory.Delete(_cache, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    private IePayrollRateService Service(params IePayrollRateTable[] embedded) => IeRateTestData.Service(_cache, null, embedded);

    private void Cache(string fileName, byte[] bytes)
    {
        Directory.CreateDirectory(Path.Combine(_cache, "PayrollIe"));
        File.WriteAllBytes(Path.Combine(_cache, "PayrollIe", fileName), bytes);
    }

    [Fact]
    public void TheCacheFolderAndPrefixAreIrelands()
    {
        IePayrollRateService service = Service();

        Assert.Equal(Path.Combine(_cache, "PayrollIe"), service.CacheDirectory);
        Assert.Equal("ArgoBooks.Core.Resources.Payroll.Ie.", service.ResourcePrefix);
    }

    [Fact]
    public void ThePayDatePicksTheCalendarYearsEdition()
    {
        IePayrollRateService service = Service(IeRateTestData.Table("IE-2027"), IeRateTestData.Table("IE-2028"));

        Assert.Equal("IE-2027", service.GetForDate(new DateTime(2027, 1, 1))?.EditionId);
        Assert.Equal("IE-2027", service.GetForDate(new DateTime(2027, 12, 31, 18, 30, 0))?.EditionId);
        Assert.Equal("IE-2028", service.GetForDate(new DateTime(2028, 1, 1))?.EditionId);
        Assert.Same(service.GetEmbedded("IE-2027"), service.GetForDate(new DateTime(2027, 10, 1)));
    }

    [Fact]
    public void NoEditionCoversAYearWithoutOne()
    {
        IePayrollRateService service = Service(IeRateTestData.Table("IE-2027"));

        Assert.Null(service.GetForDate(new DateTime(2026, 12, 31)));
        Assert.Null(service.GetForDate(new DateTime(2028, 1, 1)));
    }

    [Fact]
    public void ACachedRevisionTwoWinsOverTheBuiltInRevisionOne()
    {
        Cache("2027.json.gz", IeRateTestData.Bytes(IeRateTestData.Table("IE-2027", revision: 2)));

        Assert.Equal(2, Service(IeRateTestData.Table("IE-2027")).GetForDate(new DateTime(2027, 1, 1))?.Revision);
    }

    [Fact]
    public void ACachedCopyWithTheSameRevisionDoesNot()
    {
        Cache("2027.json.gz", IeRateTestData.Bytes(IeRateTestData.Table("IE-2027", revision: 3)));
        IePayrollRateService service = Service(IeRateTestData.Table("IE-2027", revision: 3));

        Assert.Same(service.GetEmbedded("IE-2027"), service.GetEdition("IE-2027"));
    }

    [Fact]
    public void ACachedEditionWithNoBuiltInCopyIsUsed()
    {
        Cache("2028.json.gz", IeRateTestData.Bytes(IeRateTestData.Table("IE-2028")));

        Assert.Equal("IE-2028", Service(IeRateTestData.Table("IE-2027")).GetForDate(new DateTime(2028, 1, 1))?.EditionId);
    }

    [Fact]
    public void ACorruptCacheFileIsSkipped()
    {
        Cache("2027.json.gz", [1, 2, 3, 4]);
        Cache("2028.json.gz", IeRateTestData.Bytes(IeRateTestData.Table("IE-2028")));

        IePayrollRateService service = Service(IeRateTestData.Table("IE-2027"));

        Assert.Equal("IE-2027", service.GetForDate(new DateTime(2027, 6, 1))?.EditionId);
        Assert.Equal("IE-2028", service.GetForDate(new DateTime(2028, 6, 1))?.EditionId);
    }

    [Fact]
    public void ACachedCopyFailingTheChecksIsSkipped()
    {
        IePayrollRateTable bad = IeRateTestData.Table("IE-2027", revision: 5);
        bad.Prsi.Frequencies[0].ClassA.Clear();
        Cache("2027.json.gz", IeRateTestData.Bytes(bad));

        Assert.Equal(1, Service(IeRateTestData.Table("IE-2027")).GetEdition("IE-2027")?.Revision);
    }

    [Fact]
    public void ACachedEditionInANewerFormatLosesToTheBuiltInOne()
    {
        IePayrollRateTable newer = IeRateTestData.Table("IE-2027", revision: 5);
        newer.FormatVersion = IePayrollRateTable.CurrentFormatVersion + 1;
        Cache("2027.json.gz", IeRateTestData.Bytes(newer));

        Assert.Empty(IeRateTestData.Validate(newer));
        Assert.Equal(1, Service(IeRateTestData.Table("IE-2027")).GetEdition("IE-2027")?.Revision);
    }

    [Fact]
    public void ACachedCopyThatDropsAFrequencyLosesToTheBuiltInOne()
    {
        IePayrollRateTable weeklyOnly = IeRateTestData.Table("IE-2027", 5, IeRateFrequency.Weekly);
        Cache("2027.json.gz", IeRateTestData.Bytes(weeklyOnly));
        IePayrollRateService service = Service(IeRateTestData.Table("IE-2027", 1, IeRateFrequency.Weekly, IeRateFrequency.Monthly));

        Assert.Equal(["prsi:Monthly"], service.DroppedFrom(service.GetEmbedded("IE-2027")!, weeklyOnly));
        Assert.Equal(1, service.GetEdition("IE-2027")?.Revision);
    }

    [Fact]
    public void TheAppsServiceUsesTheValidatorsDroppedRule()
    {
        IePayrollRateService service = new(new UsCachePlatformService(_cache), IeRateTestData.Embedded(IeRateTestData.Table()));
        IePayrollRateTable revision = IeRateTestData.Table(revision: 2);
        revision.Prsi.RatePeriods.RemoveAt(1);

        Assert.Equal(["prsi rate period 2027-10"], service.DroppedFrom(service.GetEmbedded("IE-2027")!, revision));
    }

    [Fact]
    public void FallingBackSwapsInTheBuiltInCopy()
    {
        Cache("2027.json.gz", IeRateTestData.Bytes(IeRateTestData.Table("IE-2027", revision: 5)));
        IePayrollRateService service = Service(IeRateTestData.Table("IE-2027"));
        IePayrollRateTable downloaded = service.GetEdition("IE-2027")!;

        IePayrollRateTable? builtIn = service.FallBackToEmbedded(downloaded);

        Assert.Equal(1, builtIn?.Revision);
        Assert.Same(builtIn, service.GetForDate(new DateTime(2027, 6, 1)));
        Assert.Null(service.FallBackToEmbedded(builtIn!));
    }

    [Fact]
    public void AnEditionReadsBackAsWritten()
    {
        IePayrollRateTable table = IeRateTestData.Table("IE-2027", 2);

        IePayrollRateTable? read = IeRateFile.Read(new MemoryStream(IeRateFile.Write(table)));

        Assert.Equal("IE-2027", read?.EditionId);
        Assert.Equal(2, read?.Revision);
        Assert.Equal(new DateTime(2027, 12, 31), read?.EffectiveTo);
        Assert.Equal(11.55m, read?.Prsi.RatePeriods[1].ClassAEmployerHighPercent);
        Assert.Null(read?.Prsi.For(IeRateFrequency.Monthly)?.InsurableWeeks);
        Assert.Null(read?.Usc.Bands[^1].UpTo);
        Assert.Equal(new TimeSpan(18, 30, 0), read?.MyFutureFund.PayDateDeadline);
        Assert.Equal(table.Holidays.Count, read?.Holidays.Count);
    }

    [Fact]
    public void AFileThatIsNotAnEditionReadsAsNull()
    {
        Assert.Null(IeRateFile.Read(new MemoryStream([1, 2, 3])));
    }
}
