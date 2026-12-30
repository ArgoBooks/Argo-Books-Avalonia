using System.Globalization;
using System.Net;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Editions;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Editions;

public class PayrollEditionUpdateServiceTests : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-edition-update-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_cache))
        {
            Directory.Delete(_cache, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    private string CacheFolder => Path.Combine(_cache, TestEditions.CacheFolder);

    private TestEditionService Rates(params TestEdition[] embedded) =>
        new(new UsCachePlatformService(_cache), TestEditions.Embedded(embedded));

    private static TestEditionUpdateService Updater(TestEditionService rates, HttpStatusCode status, byte[] body) =>
        new(rates, new StubHandler(status, body));

    private void AssertUntouched(TestEditionService rates, int revision)
    {
        Assert.False(Directory.Exists(CacheFolder));
        Assert.Equal(revision, rates.GetEdition("TEST-2098")?.Revision);
    }

    [Fact]
    public void EditionIdForIsThePrefixAndTheFileId()
    {
        var updater = new TestEditionUpdateService(Rates());

        Assert.Equal("2098", updater.FileIdFor(new DateTime(2098, 6, 1)));
        Assert.Equal("TEST-2098", updater.EditionIdFor(new DateTime(2098, 6, 1)));
    }

    [Fact]
    public async Task TheUrlIsTheCountrysFolderOnTheServer()
    {
        var handler = new StubHandler(HttpStatusCode.NotFound, []);

        await new TestEditionUpdateService(Rates(), handler).TryUpdateForDateAsync(new DateTime(2098, 6, 1));

        Assert.Equal($"{ApiConfig.BaseUrl}/resources/downloads/payroll/test/2098.json.gz", handler.LastUrl);
    }

    [Fact]
    public async Task ANotFoundLeavesTheCacheAlone()
    {
        TestEditionService rates = Rates(TestEditions.Table(revision: 1));

        Assert.False(await Updater(rates, HttpStatusCode.NotFound, []).TryUpdateAsync("2098"));
        AssertUntouched(rates, 1);
    }

    [Fact]
    public async Task AServerErrorOrNoConnectionLeavesTheCacheAlone()
    {
        TestEditionService rates = Rates(TestEditions.Table(revision: 1));

        Assert.False(await Updater(rates, HttpStatusCode.InternalServerError, TestEditions.Bytes(TestEditions.Table(revision: 2))).TryUpdateAsync("2098"));
        Assert.False(await new TestEditionUpdateService(rates, new FailingHandler()).TryUpdateAsync("2098"));
        AssertUntouched(rates, 1);
    }

    [Fact]
    public async Task ADownloadThatIsNotAnEditionIsRefused()
    {
        TestEditionService rates = Rates(TestEditions.Table(revision: 1));

        Assert.False(await Updater(rates, HttpStatusCode.OK, [1, 2, 3]).TryUpdateAsync("2098"));
        Assert.False(await Updater(rates, HttpStatusCode.OK, TestEditions.Gzipped("not json")).TryUpdateAsync("2098"));
        Assert.False(await Updater(rates, HttpStatusCode.OK, TestEditions.Gzipped("{\"revision\": 2}")).TryUpdateAsync("2098"));
        AssertUntouched(rates, 1);
    }

    [Fact]
    public async Task AnEditionServedUnderAnotherNameIsRefused()
    {
        TestEditionService rates = Rates(TestEditions.Table(revision: 1));

        Assert.False(await Updater(rates, HttpStatusCode.OK, TestEditions.Bytes(TestEditions.Table(revision: 9))).TryUpdateAsync("2099"));
        Assert.Null(rates.GetEdition("TEST-2099"));
        AssertUntouched(rates, 1);
    }

    [Fact]
    public async Task AnEditionThatFailsValidationIsRefused()
    {
        TestEditionService rates = Rates(TestEditions.Table(revision: 1));
        TestEdition bad = TestEditions.Table(revision: 2);
        bad.EffectiveTo = new DateTime(2097, 1, 1);

        Assert.False(await Updater(rates, HttpStatusCode.OK, TestEditions.Bytes(bad)).TryUpdateAsync("2098"));
        AssertUntouched(rates, 1);
    }

    [Fact]
    public async Task AnEditionInANewerFormatIsRefused()
    {
        TestEditionService rates = Rates(TestEditions.Table(revision: 1));
        TestEdition newer = TestEditions.Table(revision: 2);
        newer.FormatVersion = TestEdition.CurrentFormatVersion + 1;

        Assert.Empty(TestEditions.Validate(newer));
        Assert.False(await Updater(rates, HttpStatusCode.OK, TestEditions.Bytes(newer)).TryUpdateAsync("2098"));
        AssertUntouched(rates, 1);
    }

    [Fact]
    public async Task ADownloadTheCountrysChecksThrowOnIsRefused()
    {
        var rates = new TestEditionService(
            new UsCachePlatformService(_cache),
            TestEditions.Embedded(TestEditions.Table(revision: 1)),
            table => table.Items[0].Length > 0 ? new List<string>() : ["The first item has no name."]);

        Assert.False(await Updater(rates, HttpStatusCode.OK, TestEditions.Bytes(TestEditions.Table(revision: 2))).TryUpdateAsync("2098"));
        AssertUntouched(rates, 1);
    }

    [Fact]
    public async Task TheSameRevisionIsNotWrittenAgain()
    {
        TestEditionService rates = Rates(TestEditions.Table(revision: 2));

        Assert.False(await Updater(rates, HttpStatusCode.OK, TestEditions.Bytes(TestEditions.Table(revision: 2))).TryUpdateAsync("2098"));
        AssertUntouched(rates, 2);
    }

    [Fact]
    public async Task AnEditionThatDropsAnItemIsRefused()
    {
        TestEditionService rates = Rates(TestEditions.Table(revision: 1, items: "cpf"));

        Assert.False(await Updater(rates, HttpStatusCode.OK, TestEditions.Bytes(TestEditions.Table(revision: 2))).TryUpdateAsync("2098"));
        AssertUntouched(rates, 1);
    }

    [Fact]
    public async Task AGoodHigherRevisionIsWrittenAndReadBack()
    {
        TestEditionService rates = Rates(TestEditions.Table(revision: 1, items: "cpf"));

        bool updated = await Updater(rates, HttpStatusCode.OK, TestEditions.Bytes(TestEditions.Table("TEST-2098", 2, "cpf", "sdl"))).TryUpdateAsync("2098");

        Assert.True(updated);
        Assert.Equal(2, rates.GetEdition("TEST-2098")?.Revision);
        Assert.True(File.Exists(Path.Combine(CacheFolder, "2098.json.gz")));
        Assert.False(File.Exists(Path.Combine(CacheFolder, "2098.json.gz.tmp")));
        Assert.Equal(["cpf", "sdl"], Rates(TestEditions.Table(revision: 1, items: "cpf")).GetForDate(new DateTime(2098, 6, 1))?.Items);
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

internal sealed class TestEditionUpdateService(TestEditionService rates, HttpMessageHandler? handler = null)
    : PayrollEditionUpdateService<TestEdition>(rates, "test", "TEST-", handler)
{
    public override string FileIdFor(DateTime payDate) => payDate.Year.ToString(CultureInfo.InvariantCulture);
}
