using System.Net;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Ie.Rates;
using ArgoBooks.Tests.Services.Payroll.Editions;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie.Rates;

public class IePayrollRateUpdateServiceTests : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-ie-update-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_cache))
        {
            Directory.Delete(_cache, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    private string CacheFolder => Path.Combine(_cache, "PayrollIe");

    private IePayrollRateService Rates(params IePayrollRateTable[] embedded) => IeRateTestData.Service(_cache, null, embedded);

    private static IePayrollRateUpdateService Updater(IePayrollRateService rates, HttpStatusCode status, byte[] body) =>
        new(rates, new StubHandler(status, body));

    private void AssertUntouched(IePayrollRateService rates, int revision)
    {
        Assert.False(Directory.Exists(CacheFolder));
        Assert.Equal(revision, rates.GetEdition("IE-2027")?.Revision);
    }

    [Theory]
    [InlineData(2027, 1, 1, "2027")]
    [InlineData(2027, 12, 31, "2027")]
    [InlineData(2028, 1, 1, "2028")]
    public void TheFileIdIsThePayDatesYear(int y, int m, int d, string expected) =>
        Assert.Equal(expected, new IePayrollRateUpdateService(Rates()).FileIdFor(new DateTime(y, m, d)));

    [Fact]
    public void TheEditionIdIsIeAndTheYear()
    {
        var updater = new IePayrollRateUpdateService(Rates());

        Assert.Equal("IE-2027", updater.EditionIdFor(new DateTime(2027, 12, 31)));
        Assert.Equal("IE-2028", updater.EditionIdFor(new DateTime(2028, 1, 1)));
    }

    [Fact]
    public async Task TheDownloadComesFromTheIrishFolder()
    {
        var handler = new StubHandler(HttpStatusCode.NotFound, []);

        Assert.False(await new IePayrollRateUpdateService(Rates(), handler).TryUpdateForDateAsync(new DateTime(2027, 3, 26)));
        Assert.Equal($"{ApiConfig.BaseUrl}/resources/downloads/payroll/ie/2027.json.gz", handler.LastUrl);
    }

    [Fact]
    public async Task AGoodHigherRevisionIsWrittenAndReadBack()
    {
        IePayrollRateService rates = Rates(IeRateTestData.Table("IE-2027", 1, IeRateFrequency.Weekly));

        bool updated = await Updater(rates, HttpStatusCode.OK, IeRateTestData.Bytes(IeRateTestData.Table("IE-2027", 2, IeRateFrequency.Weekly, IeRateFrequency.Monthly))).TryUpdateAsync("2027");

        Assert.True(updated);
        Assert.Equal(2, rates.GetForDate(new DateTime(2027, 1, 1))?.Revision);
        Assert.True(File.Exists(Path.Combine(CacheFolder, "2027.json.gz")));
        Assert.False(File.Exists(Path.Combine(CacheFolder, "2027.json.gz.tmp")));
        Assert.Equal(
            [IeRateFrequency.Weekly, IeRateFrequency.Monthly],
            Rates(IeRateTestData.Table("IE-2027", 1, IeRateFrequency.Weekly)).GetForDate(new DateTime(2027, 6, 1))?.Prsi.Frequencies.Select(f => f.Frequency));
    }

    [Fact]
    public async Task ANotFoundLeavesTheCacheAlone()
    {
        IePayrollRateService rates = Rates(IeRateTestData.Table("IE-2027"));

        Assert.False(await Updater(rates, HttpStatusCode.NotFound, []).TryUpdateAsync("2027"));
        AssertUntouched(rates, 1);
    }

    [Fact]
    public async Task AServerErrorOrNoConnectionLeavesTheCacheAlone()
    {
        IePayrollRateService rates = Rates(IeRateTestData.Table("IE-2027"));

        Assert.False(await Updater(rates, HttpStatusCode.InternalServerError, IeRateTestData.Bytes(IeRateTestData.Table("IE-2027", revision: 2))).TryUpdateAsync("2027"));
        Assert.False(await new IePayrollRateUpdateService(rates, new FailingHandler()).TryUpdateAsync("2027"));
        AssertUntouched(rates, 1);
    }

    [Fact]
    public async Task ADownloadThatIsNotAnEditionIsRefused()
    {
        IePayrollRateService rates = Rates(IeRateTestData.Table("IE-2027"));

        Assert.False(await Updater(rates, HttpStatusCode.OK, [1, 2, 3]).TryUpdateAsync("2027"));
        Assert.False(await Updater(rates, HttpStatusCode.OK, TestEditions.Gzipped("not json")).TryUpdateAsync("2027"));
        Assert.False(await Updater(rates, HttpStatusCode.OK, TestEditions.Gzipped("{\"revision\": 2}")).TryUpdateAsync("2027"));
        AssertUntouched(rates, 1);
    }

    [Fact]
    public async Task AnEditionServedUnderAnotherYearsNameIsRefused()
    {
        IePayrollRateService rates = Rates(IeRateTestData.Table("IE-2027"), IeRateTestData.Table("IE-2028"));

        Assert.False(await Updater(rates, HttpStatusCode.OK, IeRateTestData.Bytes(IeRateTestData.Table("IE-2028", revision: 9))).TryUpdateAsync("2027"));
        Assert.Equal(1, rates.GetEdition("IE-2028")?.Revision);
        AssertUntouched(rates, 1);
    }

    [Fact]
    public async Task AnEditionThatFailsTheChecksIsRefused()
    {
        IePayrollRateService rates = Rates(IeRateTestData.Table("IE-2027"));
        IePayrollRateTable bad = IeRateTestData.Table("IE-2027", revision: 2);
        bad.EffectiveTo = new DateTime(2026, 12, 31);

        Assert.False(await Updater(rates, HttpStatusCode.OK, IeRateTestData.Bytes(bad)).TryUpdateAsync("2027"));
        AssertUntouched(rates, 1);
    }

    [Fact]
    public async Task AnEditionTheRealValidatorFaultsIsRefused()
    {
        IePayrollRateService rates = IeRateTestData.Service(_cache, IePayrollRateValidator.Problems, IeRateTestData.Table("IE-2027"));
        IePayrollRateTable gap = IeRateTestData.Table("IE-2027", revision: 2);
        gap.Prsi.RatePeriods[1].From = new DateTime(2027, 10, 2);

        Assert.False(await Updater(rates, HttpStatusCode.OK, IeRateTestData.Bytes(gap)).TryUpdateAsync("2027"));
        Assert.True(await Updater(rates, HttpStatusCode.OK, IeRateTestData.Bytes(IeRateTestData.Table("IE-2027", revision: 2))).TryUpdateAsync("2027"));
    }

    [Fact]
    public async Task AnEditionInANewerFormatIsRefused()
    {
        IePayrollRateService rates = Rates(IeRateTestData.Table("IE-2027"));
        IePayrollRateTable newer = IeRateTestData.Table("IE-2027", revision: 2);
        newer.FormatVersion = IePayrollRateTable.CurrentFormatVersion + 1;

        Assert.Empty(IeRateTestData.Validate(newer));
        Assert.False(await Updater(rates, HttpStatusCode.OK, IeRateTestData.Bytes(newer)).TryUpdateAsync("2027"));
        AssertUntouched(rates, 1);
    }

    [Fact]
    public async Task ADownloadTheChecksThrowOnIsRefused()
    {
        IePayrollRateService rates = IeRateTestData.Service(
            _cache,
            table => table.Prsi.RatePeriods[2].Id.Length > 0 ? new List<string>() : ["The third rate period has no id."],
            IeRateTestData.Table("IE-2027"));

        Assert.False(await Updater(rates, HttpStatusCode.OK, IeRateTestData.Bytes(IeRateTestData.Table("IE-2027", revision: 2))).TryUpdateAsync("2027"));
        AssertUntouched(rates, 1);
    }

    [Fact]
    public async Task TheSameRevisionIsNotWrittenAgain()
    {
        IePayrollRateService rates = Rates(IeRateTestData.Table("IE-2027", revision: 2));

        Assert.False(await Updater(rates, HttpStatusCode.OK, IeRateTestData.Bytes(IeRateTestData.Table("IE-2027", revision: 2))).TryUpdateAsync("2027"));
        AssertUntouched(rates, 2);
    }

    [Fact]
    public async Task AnEditionThatDropsAFrequencyIsRefused()
    {
        IePayrollRateService rates = Rates(IeRateTestData.Table("IE-2027", 1, IeRateFrequency.Weekly, IeRateFrequency.Monthly));

        Assert.False(await Updater(rates, HttpStatusCode.OK, IeRateTestData.Bytes(IeRateTestData.Table("IE-2027", 2, IeRateFrequency.Weekly))).TryUpdateAsync("2027"));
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
