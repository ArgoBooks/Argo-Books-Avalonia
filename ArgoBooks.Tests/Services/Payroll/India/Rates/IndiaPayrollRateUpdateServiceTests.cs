using System.Net;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.India.Rates;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.India.Rates;

public class IndiaPayrollRateUpdateServiceTests : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-india-update-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_cache))
        {
            Directory.Delete(_cache, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    private IndiaPayrollRateService Rates(params IndiaPayrollRateTable[] embedded) =>
        new(new UsCachePlatformService(_cache), IndiaRateTestData.Embedded(embedded));

    private static IndiaPayrollRateUpdateService Updater(IndiaPayrollRateService rates, HttpStatusCode status, byte[] body) =>
        new(rates, new StubHandler(status, body));

    [Theory]
    [InlineData(2026, 4, 1, "2026-27")]
    [InlineData(2027, 3, 31, "2026-27")]
    [InlineData(2027, 4, 1, "2027-28")]
    [InlineData(2099, 6, 1, "2099-00")]
    public void FileIdFollowsTheIndianTaxYear(int y, int m, int d, string expected) =>
        Assert.Equal(expected, IndiaPayrollRateUpdateService.FileIdFor(new DateTime(y, m, d)));

    [Fact]
    public void EditionIdKeepsTheIndiaPrefix() =>
        Assert.Equal("IN-2026-27", IndiaPayrollRateUpdateService.EditionIdFor(new DateTime(2026, 12, 31)));

    [Fact]
    public async Task TheUrlIsTheIndiaFolderOnTheServer()
    {
        var handler = new StubHandler(HttpStatusCode.NotFound, []);

        await new IndiaPayrollRateUpdateService(Rates(), handler).TryUpdateForDateAsync(new DateTime(2026, 12, 31));

        Assert.Equal($"{ApiConfig.BaseUrl}/resources/downloads/payroll/india/2026-27.json.gz", handler.LastUrl);
    }

    [Fact]
    public async Task AValidHigherRevisionReplacesTheEmbeddedEdition()
    {
        IndiaPayrollRateService rates = Rates(IndiaRateTestData.Table(revision: 1));

        bool updated = await Updater(rates, HttpStatusCode.OK, IndiaRateTestData.Bytes(IndiaRateTestData.Table(revision: 2))).TryUpdateAsync("2098-99");

        Assert.True(updated);
        Assert.Equal(2, rates.GetEdition("IN-2098-99")?.Revision);
        Assert.True(File.Exists(Path.Combine(_cache, "PayrollIndia", "2098-99.json.gz")));
    }

    [Fact]
    public async Task TheSameRevisionIsNotWrittenAgain()
    {
        IndiaPayrollRateService rates = Rates(IndiaRateTestData.Table(revision: 2));

        Assert.False(await Updater(rates, HttpStatusCode.OK, IndiaRateTestData.Bytes(IndiaRateTestData.Table(revision: 2))).TryUpdateAsync("2098-99"));
        Assert.False(Directory.Exists(Path.Combine(_cache, "PayrollIndia")));
    }

    [Fact]
    public async Task AnEditionServedUnderAnotherTaxYearsNameIsRefused()
    {
        IndiaPayrollRateService rates = Rates(IndiaRateTestData.Table(revision: 1));

        Assert.False(await Updater(rates, HttpStatusCode.OK, IndiaRateTestData.Bytes(IndiaRateTestData.Table(revision: 9))).TryUpdateAsync("2099-00"));
        Assert.Null(rates.GetEdition("IN-2099-00"));
    }

    [Fact]
    public async Task AnEditionThatFailsValidationIsRefused()
    {
        IndiaPayrollRateService rates = Rates(IndiaRateTestData.Table(revision: 1));
        IndiaPayrollRateTable bad = IndiaRateTestData.Table(revision: 2);
        bad.EffectiveTo = new DateTime(2099, 6, 30);

        Assert.False(await Updater(rates, HttpStatusCode.OK, IndiaRateTestData.Bytes(bad)).TryUpdateAsync("2098-99"));
        Assert.Equal(1, rates.GetEdition("IN-2098-99")?.Revision);
    }

    [Fact]
    public async Task AnEditionThatDropsAStateIsRefused()
    {
        IndiaPayrollRateService rates = Rates(IndiaRateTestData.Table(revision: 1, states: "MH"));

        Assert.False(await Updater(rates, HttpStatusCode.OK, IndiaRateTestData.Bytes(IndiaRateTestData.Table(revision: 2))).TryUpdateAsync("2098-99"));
        Assert.Equal(1, rates.GetEdition("IN-2098-99")?.Revision);
    }

    [Fact]
    public async Task AServerErrorLeavesTheCacheAlone()
    {
        IndiaPayrollRateService rates = Rates(IndiaRateTestData.Table(revision: 1));

        Assert.False(await Updater(rates, HttpStatusCode.InternalServerError, []).TryUpdateAsync("2098-99"));
        Assert.False(await Updater(rates, HttpStatusCode.OK, [1, 2, 3]).TryUpdateAsync("2098-99"));
        Assert.False(Directory.Exists(Path.Combine(_cache, "PayrollIndia")));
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
}
