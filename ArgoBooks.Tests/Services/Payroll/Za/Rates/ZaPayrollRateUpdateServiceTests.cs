using System.Net;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Za.Rates;

public class ZaPayrollRateUpdateServiceTests : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-za-update-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_cache))
        {
            Directory.Delete(_cache, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    private ZaPayrollRateService Rates() => new(new UsCachePlatformService(_cache));

    private static ZaPayrollRateUpdateService Updater(ZaPayrollRateService rates, ZaPayrollRateTable served) =>
        new(rates, new StubHandler(HttpStatusCode.OK, ZaRateFile.Write(served)));

    [Fact]
    public void TheFileIdIsTheYearTheTaxYearEnds()
    {
        var updater = new ZaPayrollRateUpdateService(Rates());

        Assert.Equal("2027", updater.FileIdFor(new DateTime(2026, 12, 24)));
        Assert.Equal("2027", updater.FileIdFor(new DateTime(2027, 2, 28)));
        Assert.Equal("2028", updater.FileIdFor(new DateTime(2027, 3, 1)));
        Assert.Equal("ZA-2028", updater.EditionIdFor(new DateTime(2027, 3, 1)));
    }

    [Fact]
    public async Task TheDownloadComesFromTheSouthAfricanFolder()
    {
        var handler = new StubHandler(HttpStatusCode.NotFound, []);

        Assert.False(await new ZaPayrollRateUpdateService(Rates(), handler).TryUpdateForDateAsync(new DateTime(2027, 3, 1)));
        Assert.Equal($"{ApiConfig.BaseUrl}/resources/downloads/payroll/za/2028.json.gz", handler.LastUrl);
    }

    [Fact]
    public async Task TheBudgetsRevisionOf2028ReplacesTheCarriedForwardEdition()
    {
        ZaPayrollRateService rates = Rates();
        ZaPayrollRateTable budget = ZaRateFile.Copy(rates.GetEmbedded("ZA-2028")!);
        budget.Revision = 1;
        budget.CarriedForward = false;

        Assert.True(rates.GetForDate(new DateTime(2027, 3, 1))!.CarriedForward);
        Assert.True(await Updater(rates, budget).TryUpdateForDateAsync(new DateTime(2027, 3, 1)));

        ZaPayrollRateTable? march = rates.GetForDate(new DateTime(2027, 3, 1));
        Assert.False(march!.CarriedForward);
        Assert.Equal(1, march.Revision);
        Assert.False(Rates().GetForDate(new DateTime(2027, 3, 1))!.CarriedForward);
    }

    [Fact]
    public async Task ADownloadFor2028HoldingZa2027IsRefused()
    {
        ZaPayrollRateService rates = Rates();
        ZaPayrollRateTable wrong = ZaRateFile.Copy(rates.GetEmbedded("ZA-2027")!);
        wrong.Revision = 5;

        Assert.False(await Updater(rates, wrong).TryUpdateAsync("2028"));
        Assert.False(Directory.Exists(rates.CacheDirectory));
        Assert.True(rates.GetForDate(new DateTime(2027, 3, 1))!.CarriedForward);
        Assert.Equal(1, rates.GetEdition("ZA-2027")?.Revision);
    }

    [Fact]
    public async Task ARevisionThatFailsTheChecksIsRefused()
    {
        ZaPayrollRateService rates = Rates();
        ZaPayrollRateTable bad = ZaRateFile.Copy(rates.GetEmbedded("ZA-2028")!);
        bad.Revision = 1;
        bad.IncomeTax.Thresholds.Under65 = 99100;

        Assert.False(await Updater(rates, bad).TryUpdateAsync("2028"));
        Assert.Equal(0, rates.GetEdition("ZA-2028")?.Revision);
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
