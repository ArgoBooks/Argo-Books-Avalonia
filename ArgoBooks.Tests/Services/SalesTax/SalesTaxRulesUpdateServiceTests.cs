using System.Net;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax;

public class SalesTaxRulesUpdateServiceTests : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-sales-tax-update-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_cache))
        {
            Directory.Delete(_cache, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    private SalesTaxRulesService Rules(params SalesTaxRules[] extra) => new(new UsCachePlatformService(_cache), extra);

    private static SalesTaxRules Zz(int revision)
    {
        SalesTaxRules rules = SalesTaxTestRules.Fixture("ZZ");
        rules.Revision = revision;
        return rules;
    }

    [Fact]
    public async Task TheUrlIsTheSalesTaxFolderOnTheServer()
    {
        var handler = new StubHandler(HttpStatusCode.NotFound, []);

        await new SalesTaxRulesUpdateService(Rules(), handler).TryUpdateAsync("ZZ");

        Assert.Equal($"{ApiConfig.BaseUrl}/resources/downloads/sales-tax/ZZ.json.gz", handler.LastUrl);
    }

    [Fact]
    public async Task AValidHigherRevision_Replaces()
    {
        SalesTaxRulesService rules = Rules(Zz(1));

        bool updated = await new SalesTaxRulesUpdateService(rules, new StubHandler(HttpStatusCode.OK, SalesTaxTestRules.Bytes(Zz(2)))).TryUpdateAsync("ZZ");

        Assert.True(updated);
        Assert.Equal(2, rules.For("ZZ")?.Revision);
        Assert.True(File.Exists(Path.Combine(rules.CacheDirectory, "ZZ.json.gz")));
    }

    public static TheoryData<string, HttpStatusCode, byte[]> BadReplies()
    {
        SalesTaxRules otherCountry = SalesTaxTestRules.Fixture("ZY");
        otherCountry.Revision = 9;
        SalesTaxRules invalid = Zz(7);
        invalid.Sources.Clear();
        SalesTaxRules newer = Zz(7);
        newer.FormatVersion = SalesTaxRules.CurrentFormatVersion + 1;

        return new TheoryData<string, HttpStatusCode, byte[]>
        {
            { "not gzip", HttpStatusCode.OK, "not gzip"u8.ToArray() },
            { "another country", HttpStatusCode.OK, SalesTaxTestRules.Bytes(otherCountry) },
            { "same revision", HttpStatusCode.OK, SalesTaxTestRules.Bytes(Zz(1)) },
            { "lower revision", HttpStatusCode.OK, SalesTaxTestRules.Bytes(Zz(0)) },
            { "fails validation", HttpStatusCode.OK, SalesTaxTestRules.Bytes(invalid) },
            { "newer layout", HttpStatusCode.OK, SalesTaxTestRules.Bytes(newer) },
            { "server error", HttpStatusCode.InternalServerError, SalesTaxTestRules.Bytes(Zz(7)) },
        };
    }

    [Theory]
    [MemberData(nameof(BadReplies))]
    public async Task ABadReply_LeavesTheHeldCopy(string why, HttpStatusCode status, byte[] body)
    {
        SalesTaxRulesService rules = Rules(Zz(1));

        bool updated = await new SalesTaxRulesUpdateService(rules, new StubHandler(status, body)).TryUpdateAsync("ZZ");

        Assert.False(updated, why);
        Assert.Equal(1, rules.For("ZZ")?.Revision);
        Assert.False(File.Exists(Path.Combine(rules.CacheDirectory, "ZZ.json.gz")), why);
    }

    [Fact]
    public async Task AMadeUpCountryTheServiceDoesNotHold_IsRefused()
    {
        SalesTaxRulesService rules = Rules();

        Assert.False(await new SalesTaxRulesUpdateService(rules, new StubHandler(HttpStatusCode.OK, SalesTaxTestRules.Bytes(Zz(2)))).TryUpdateAsync("ZZ"));
        Assert.Null(rules.For("ZZ"));
    }

    [Fact]
    public async Task NotFoundForAnUncheckedCountry_StaysUnchecked()
    {
        SalesTaxRulesService rules = Rules(Zz(1));

        bool updated = await new SalesTaxRulesUpdateService(rules, new StubHandler(HttpStatusCode.NotFound, [])).TryUpdateAsync("EG");

        Assert.False(updated);
        Assert.False(rules.IsChecked("Egypt"));
    }

    // A country gone from the server and from the app has been dropped, so a copy downloaded earlier is deleted; one the app still holds keeps its download.
    [Fact]
    public async Task NotFound_DeletesTheCachedCopyOnlyOfACountryTheAppNoLongerHolds()
    {
        SalesTaxRulesService rules = Rules(Zz(1));
        Directory.CreateDirectory(rules.CacheDirectory);
        string dropped = Path.Combine(rules.CacheDirectory, "ZY.json.gz");
        string held = Path.Combine(rules.CacheDirectory, "ZZ.json.gz");
        File.WriteAllBytes(dropped, SalesTaxTestRules.Bytes(SalesTaxTestRules.Fixture("ZY")));
        File.WriteAllBytes(held, SalesTaxTestRules.Bytes(Zz(2)));

        Assert.False(await new SalesTaxRulesUpdateService(rules, new StubHandler(HttpStatusCode.NotFound, [])).TryUpdateAsync("ZY"));
        Assert.False(await new SalesTaxRulesUpdateService(rules, new StubHandler(HttpStatusCode.NotFound, [])).TryUpdateAsync("ZZ"));

        Assert.False(File.Exists(dropped));
        Assert.True(File.Exists(held));
    }

    [Fact]
    public async Task ABlocFileUpdatesLikeACountry()
    {
        SalesTaxRulesService rules = Rules(SalesTaxTestRules.Fixture("ZB"));
        SalesTaxRules newer = SalesTaxTestRules.Fixture("ZB");
        newer.Revision = 2;

        Assert.True(await new SalesTaxRulesUpdateService(rules, new StubHandler(HttpStatusCode.OK, SalesTaxTestRules.Bytes(newer))).TryUpdateAsync("ZB"));
        Assert.Equal(2, rules.Bloc("ZB")?.Revision);
    }

    [Fact]
    public async Task NoNetwork_LeavesTheHeldCopy()
    {
        SalesTaxRulesService rules = Rules(Zz(1));

        Assert.False(await new SalesTaxRulesUpdateService(rules, new ThrowingHandler()).TryUpdateAsync("ZZ"));
        Assert.Equal(1, rules.For("ZZ")?.Revision);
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

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new HttpRequestException("No such host is known.");
    }
}
