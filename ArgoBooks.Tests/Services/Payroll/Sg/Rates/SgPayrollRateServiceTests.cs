using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;
using ArgoBooks.Core.Services.Payroll.Sg.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Sg.Rates;

public class SgPayrollRateServiceTests : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-sg-rates-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_cache))
        {
            Directory.Delete(_cache, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    private SgPayrollRateService Service(params SgPayrollRateTable[] embedded) => SgRateTestData.Service(_cache, null, embedded);

    private void Cache(string fileName, byte[] bytes)
    {
        Directory.CreateDirectory(Path.Combine(_cache, "PayrollSg"));
        File.WriteAllBytes(Path.Combine(_cache, "PayrollSg", fileName), bytes);
    }

    [Fact]
    public void TheCacheFolderAndPrefixAreSingapores()
    {
        SgPayrollRateService service = Service();

        Assert.Equal(Path.Combine(_cache, "PayrollSg"), service.CacheDirectory);
        Assert.Equal("ArgoBooks.Core.Resources.Payroll.Sg.", service.ResourcePrefix);
    }

    [Fact]
    public void TheWageMonthPicksTheCalendarYearsEdition()
    {
        SgPayrollRateService service = Service(SgRateTestData.Table("SG-2026"), SgRateTestData.Table("SG-2027"));

        Assert.Equal("SG-2026", service.GetForDate(new DateTime(2026, 12, 15))?.EditionId);
        Assert.Equal("SG-2027", service.GetForDate(new DateTime(2027, 1, 1))?.EditionId);
        Assert.Equal("SG-2026", service.GetForDate(new DateTime(2026, 1, 1))?.EditionId);
        Assert.Equal("SG-2027", service.GetForDate(new DateTime(2027, 12, 31))?.EditionId);
        Assert.Same(service.GetEmbedded("SG-2026"), service.GetForDate(new DateTime(2026, 10, 1)));
    }

    [Fact]
    public void NoEditionCoversAYearWithoutOne()
    {
        SgPayrollRateService service = Service(SgRateTestData.Table("SG-2026"), SgRateTestData.Table("SG-2027"));

        Assert.Null(service.GetForDate(new DateTime(2025, 12, 31)));
        Assert.Null(service.GetForDate(new DateTime(2028, 1, 1)));
    }

    [Fact]
    public void ACachedRevisionTwoWinsOverTheBuiltInRevisionOne()
    {
        Cache("2027.json.gz", SgRateTestData.Bytes(SgRateTestData.Table("SG-2027", revision: 2)));

        Assert.Equal(2, Service(SgRateTestData.Table("SG-2027")).GetForDate(new DateTime(2027, 1, 1))?.Revision);
    }

    [Fact]
    public void ACachedCopyWithTheSameRevisionDoesNot()
    {
        Cache("2027.json.gz", SgRateTestData.Bytes(SgRateTestData.Table("SG-2027", revision: 3)));
        SgPayrollRateService service = Service(SgRateTestData.Table("SG-2027", revision: 3));

        Assert.Same(service.GetEmbedded("SG-2027"), service.GetEdition("SG-2027"));
    }

    [Fact]
    public void ACachedEditionWithNoBuiltInCopyIsUsed()
    {
        Cache("2028.json.gz", SgRateTestData.Bytes(SgRateTestData.Table("SG-2028")));

        Assert.Equal("SG-2028", Service(SgRateTestData.Table("SG-2027")).GetForDate(new DateTime(2028, 1, 1))?.EditionId);
    }

    [Fact]
    public void ACorruptCacheFileIsSkipped()
    {
        Cache("2027.json.gz", [1, 2, 3, 4]);
        Cache("2028.json.gz", SgRateTestData.Bytes(SgRateTestData.Table("SG-2028")));

        SgPayrollRateService service = Service(SgRateTestData.Table("SG-2027"));

        Assert.Equal("SG-2027", service.GetForDate(new DateTime(2027, 6, 1))?.EditionId);
        Assert.Equal("SG-2028", service.GetForDate(new DateTime(2028, 6, 1))?.EditionId);
    }

    [Fact]
    public void ACachedCopyFailingTheChecksIsSkipped()
    {
        SgPayrollRateTable bad = SgRateTestData.Table("SG-2027", revision: 5);
        bad.Cpf.Tables[0].Bands.Clear();
        Cache("2027.json.gz", SgRateTestData.Bytes(bad));

        Assert.Equal(1, Service(SgRateTestData.Table("SG-2027")).GetEdition("SG-2027")?.Revision);
    }

    [Fact]
    public void ACachedEditionInANewerFormatLosesToTheBuiltInOne()
    {
        SgPayrollRateTable newer = SgRateTestData.Table("SG-2027", revision: 5);
        newer.FormatVersion = SgPayrollRateTable.CurrentFormatVersion + 1;
        Cache("2027.json.gz", SgRateTestData.Bytes(newer));

        Assert.Empty(SgRateTestData.Validate(newer));
        Assert.Equal(1, Service(SgRateTestData.Table("SG-2027")).GetEdition("SG-2027")?.Revision);
    }

    [Fact]
    public void ACachedCopyThatDropsAFundLosesToTheBuiltInOne()
    {
        Cache("2027.json.gz", SgRateTestData.Bytes(SgRateTestData.Table("SG-2027", 5, SgFund.Cdac)));
        SgPayrollRateService service = Service(SgRateTestData.Table("SG-2027", 1, SgFund.Cdac, SgFund.Mbmf));

        Assert.Equal(["fund:Mbmf"], service.DroppedFrom(service.GetEmbedded("SG-2027")!, SgRateTestData.Table("SG-2027", 5, SgFund.Cdac)));
        Assert.Equal(1, service.GetEdition("SG-2027")?.Revision);
    }

    [Fact]
    public void FallingBackSwapsInTheBuiltInCopy()
    {
        Cache("2027.json.gz", SgRateTestData.Bytes(SgRateTestData.Table("SG-2027", revision: 5)));
        SgPayrollRateService service = Service(SgRateTestData.Table("SG-2027"));
        SgPayrollRateTable downloaded = service.GetEdition("SG-2027")!;

        SgPayrollRateTable? builtIn = service.FallBackToEmbedded(downloaded);

        Assert.Equal(1, builtIn?.Revision);
        Assert.Same(builtIn, service.GetForDate(new DateTime(2027, 6, 1)));
        Assert.Null(service.FallBackToEmbedded(builtIn!));
    }

    [Fact]
    public void AnEditionReadsBackAsWritten()
    {
        SgPayrollRateTable table = SgRateTestData.Table("SG-2027", 2, SgFund.Mbmf);

        SgPayrollRateTable? read = SgRateFile.Read(new MemoryStream(SgRateFile.Write(table)));

        Assert.Equal("SG-2027", read?.EditionId);
        Assert.Equal(2, read?.Revision);
        Assert.Equal(new DateTime(2027, 12, 31), read?.EffectiveTo);
        Assert.Equal(13m, read?.Cpf.Tables[0].Bands[2].Employer);
        Assert.Equal(SgFund.Mbmf, read?.Funds.Tables[0].Fund);
        Assert.Equal(2.25m, read?.Funds.Tables[0].Bands[1].Mendaki);
        Assert.Null(read?.Funds.Tables[0].Bands[1].UpTo);
    }

    [Fact]
    public void AFileThatIsNotAnEditionReadsAsNull()
    {
        Assert.Null(SgRateFile.Read(new MemoryStream([1, 2, 3])));
    }
}
