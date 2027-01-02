using System.Net;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Sg.Rates;
using ArgoBooks.Tests.Services.Payroll.Editions;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Sg.Rates;

public class SgPayrollRateUpdateServiceTests : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-sg-update-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_cache))
        {
            Directory.Delete(_cache, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    private string CacheFolder => Path.Combine(_cache, "PayrollSg");

    private SgPayrollRateService Rates(params SgPayrollRateTable[] embedded) => SgRateTestData.Service(_cache, null, embedded);

    private static SgPayrollRateUpdateService Updater(SgPayrollRateService rates, HttpStatusCode status, byte[] body) =>
        new(rates, new StubHandler(status, body));

    private void AssertUntouched(SgPayrollRateService rates, int revision)
    {
        Assert.False(Directory.Exists(CacheFolder));
        Assert.Equal(revision, rates.GetEdition("SG-2027")?.Revision);
    }

    [Theory]
    [InlineData(2026, 1, 1, "2026")]
    [InlineData(2026, 12, 1, "2026")]
    [InlineData(2026, 12, 31, "2026")]
    [InlineData(2027, 1, 1, "2027")]
    public void TheFileIdIsTheWageMonthsYear(int y, int m, int d, string expected) =>
        Assert.Equal(expected, new SgPayrollRateUpdateService(Rates()).FileIdFor(new DateTime(y, m, d)));

    [Fact]
    public void TheEditionIdIsSgAndTheYear()
    {
        var updater = new SgPayrollRateUpdateService(Rates());

        Assert.Equal("SG-2026", updater.EditionIdFor(new DateTime(2026, 12, 1)));
        Assert.Equal("SG-2027", updater.EditionIdFor(new DateTime(2027, 1, 1)));
    }

    [Fact]
    public async Task TheDownloadComesFromTheSingaporeFolder()
    {
        var handler = new StubHandler(HttpStatusCode.NotFound, []);

        Assert.False(await new SgPayrollRateUpdateService(Rates(), handler).TryUpdateForDateAsync(new DateTime(2027, 1, 1)));
        Assert.Equal($"{ApiConfig.BaseUrl}/resources/downloads/payroll/sg/2027.json.gz", handler.LastUrl);
    }

    [Fact]
    public async Task AGoodHigherRevisionIsWrittenAndReadBack()
    {
        SgPayrollRateService rates = Rates(SgRateTestData.Table("SG-2027", 1, SgFund.Cdac));

        bool updated = await Updater(rates, HttpStatusCode.OK, SgRateTestData.Bytes(SgRateTestData.Table("SG-2027", 2, SgFund.Cdac, SgFund.Sinda))).TryUpdateAsync("2027");

        Assert.True(updated);
        Assert.Equal(2, rates.GetForDate(new DateTime(2027, 1, 1))?.Revision);
        Assert.True(File.Exists(Path.Combine(CacheFolder, "2027.json.gz")));
        Assert.False(File.Exists(Path.Combine(CacheFolder, "2027.json.gz.tmp")));
        Assert.Equal(
            [SgFund.Cdac, SgFund.Sinda],
            Rates(SgRateTestData.Table("SG-2027", 1, SgFund.Cdac)).GetForDate(new DateTime(2027, 6, 1))?.Funds.Tables.Select(t => t.Fund));
    }

    [Fact]
    public async Task ANotFoundLeavesTheCacheAlone()
    {
        SgPayrollRateService rates = Rates(SgRateTestData.Table("SG-2027"));

        Assert.False(await Updater(rates, HttpStatusCode.NotFound, []).TryUpdateAsync("2027"));
        AssertUntouched(rates, 1);
    }

    [Fact]
    public async Task AServerErrorOrNoConnectionLeavesTheCacheAlone()
    {
        SgPayrollRateService rates = Rates(SgRateTestData.Table("SG-2027"));

        Assert.False(await Updater(rates, HttpStatusCode.InternalServerError, SgRateTestData.Bytes(SgRateTestData.Table("SG-2027", revision: 2))).TryUpdateAsync("2027"));
        Assert.False(await new SgPayrollRateUpdateService(rates, new FailingHandler()).TryUpdateAsync("2027"));
        AssertUntouched(rates, 1);
    }

    [Fact]
    public async Task ADownloadThatIsNotAnEditionIsRefused()
    {
        SgPayrollRateService rates = Rates(SgRateTestData.Table("SG-2027"));

        Assert.False(await Updater(rates, HttpStatusCode.OK, [1, 2, 3]).TryUpdateAsync("2027"));
        Assert.False(await Updater(rates, HttpStatusCode.OK, TestEditions.Gzipped("not json")).TryUpdateAsync("2027"));
        Assert.False(await Updater(rates, HttpStatusCode.OK, TestEditions.Gzipped("{\"revision\": 2}")).TryUpdateAsync("2027"));
        AssertUntouched(rates, 1);
    }

    [Fact]
    public async Task AnEditionServedUnderAnotherYearsNameIsRefused()
    {
        SgPayrollRateService rates = Rates(SgRateTestData.Table("SG-2026"), SgRateTestData.Table("SG-2027"));

        Assert.False(await Updater(rates, HttpStatusCode.OK, SgRateTestData.Bytes(SgRateTestData.Table("SG-2026", revision: 9))).TryUpdateAsync("2027"));
        Assert.Equal(1, rates.GetEdition("SG-2026")?.Revision);
        AssertUntouched(rates, 1);
    }

    [Fact]
    public async Task AnEditionThatFailsTheChecksIsRefused()
    {
        SgPayrollRateService rates = Rates(SgRateTestData.Table("SG-2027"));
        SgPayrollRateTable bad = SgRateTestData.Table("SG-2027", revision: 2);
        bad.EffectiveTo = new DateTime(2026, 12, 31);

        Assert.False(await Updater(rates, HttpStatusCode.OK, SgRateTestData.Bytes(bad)).TryUpdateAsync("2027"));
        AssertUntouched(rates, 1);
    }

    [Fact]
    public async Task AnEditionInANewerFormatIsRefused()
    {
        SgPayrollRateService rates = Rates(SgRateTestData.Table("SG-2027"));
        SgPayrollRateTable newer = SgRateTestData.Table("SG-2027", revision: 2);
        newer.FormatVersion = SgPayrollRateTable.CurrentFormatVersion + 1;

        Assert.Empty(SgRateTestData.Validate(newer));
        Assert.False(await Updater(rates, HttpStatusCode.OK, SgRateTestData.Bytes(newer)).TryUpdateAsync("2027"));
        AssertUntouched(rates, 1);
    }

    [Fact]
    public async Task ADownloadTheChecksThrowOnIsRefused()
    {
        SgPayrollRateService rates = SgRateTestData.Service(
            _cache,
            table => table.Funds.Tables[0].Bands.Count > 0 ? new List<string>() : ["The first fund has no bands."],
            SgRateTestData.Table("SG-2027"));

        Assert.False(await Updater(rates, HttpStatusCode.OK, SgRateTestData.Bytes(SgRateTestData.Table("SG-2027", revision: 2))).TryUpdateAsync("2027"));
        AssertUntouched(rates, 1);
    }

    [Fact]
    public async Task TheSameRevisionIsNotWrittenAgain()
    {
        SgPayrollRateService rates = Rates(SgRateTestData.Table("SG-2027", revision: 2));

        Assert.False(await Updater(rates, HttpStatusCode.OK, SgRateTestData.Bytes(SgRateTestData.Table("SG-2027", revision: 2))).TryUpdateAsync("2027"));
        AssertUntouched(rates, 2);
    }

    [Fact]
    public async Task AnEditionThatDropsAFundIsRefused()
    {
        SgPayrollRateService rates = Rates(SgRateTestData.Table("SG-2027", 1, SgFund.Cdac, SgFund.Mbmf));

        Assert.False(await Updater(rates, HttpStatusCode.OK, SgRateTestData.Bytes(SgRateTestData.Table("SG-2027", 2, SgFund.Cdac))).TryUpdateAsync("2027"));
        AssertUntouched(rates, 1);
    }

    private sealed class StubHandler(HttpStatusCode status, byte[] body) : HttpMessageHandler
    {
        public string? LastUrl { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastUrl = request.RequestUri?.ToString();
            return Task.FromResult(new HttpResponseMessage(status) { Content = new ByteArrayContent(body) });
        }
    }

    private sealed class FailingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new HttpRequestException("No connection.");
    }
}
