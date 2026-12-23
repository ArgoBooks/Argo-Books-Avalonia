using System.Net;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.Rates;

public class UsPayrollRateUpdateServiceTests : IDisposable
{
    private static readonly DateTime Spring = new(2099, 3, 1);

    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-us-update-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_cache))
        {
            Directory.Delete(_cache, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    private UsPayrollRateService Rates(params UsPayrollRateTable[] embedded) =>
        new(new UsCachePlatformService(_cache), UsRateTestData.Embedded(embedded));

    private static UsPayrollRateUpdateService Updater(UsPayrollRateService rates, HttpStatusCode status, byte[] body) =>
        new(rates, new StubHandler(status, body));

    [Theory]
    [InlineData(2026, 6, 30, "2026-01")]
    [InlineData(2026, 7, 1, "2026-07")]
    [InlineData(2026, 12, 31, "2026-07")]
    public void FileIdFollowsTheHalfYear(int y, int m, int d, string expected) =>
        Assert.Equal(expected, UsPayrollRateUpdateService.FileIdFor(new DateTime(y, m, d)));

    [Fact]
    public void EditionIdKeepsTheUsPrefix() =>
        Assert.Equal("US-2027-01", UsPayrollRateUpdateService.EditionIdFor(new DateTime(2027, 1, 1)));

    [Fact]
    public async Task TheUrlIsTheUsFolderOnTheServer()
    {
        var handler = new StubHandler(HttpStatusCode.NotFound, []);

        await new UsPayrollRateUpdateService(Rates(), handler).TryUpdateForDateAsync(new DateTime(2026, 7, 1));

        Assert.Equal($"{ApiConfig.BaseUrl}/resources/downloads/payroll/us/2026-07.json.gz", handler.LastUrl);
    }

    [Fact]
    public async Task AValidHigherRevisionReplacesTheEmbeddedEdition()
    {
        UsPayrollRateService rates = Rates(UsRateTestData.Table(revision: 1));
        byte[] body = UsRateTestData.Bytes(UsRateTestData.Table(revision: 2));

        bool updated = await Updater(rates, HttpStatusCode.OK, body).TryUpdateAsync("2099-01");

        Assert.True(updated);
        Assert.Equal(2, rates.GetForDate(Spring)?.Revision);
        Assert.True(File.Exists(Path.Combine(rates.CacheDirectory, "2099-01.json.gz")));
    }

    [Fact]
    public async Task ADownloadWorksWhenNothingIsEmbedded()
    {
        UsPayrollRateService rates = Rates();

        Assert.True(await Updater(rates, HttpStatusCode.OK, UsRateTestData.Bytes(UsRateTestData.Table())).TryUpdateAsync("2099-01"));
        Assert.NotNull(rates.GetForDate(Spring));
    }

    public static IEnumerable<object[]> BadReplies()
    {
        yield return ["not gzip", HttpStatusCode.OK, "not gzip"u8.ToArray()];
        yield return ["wrong edition", HttpStatusCode.OK, UsRateTestData.Bytes(UsRateTestData.Table("US-2027-01", 9, "2027-01-01", "2027-06-30"))];
        yield return ["same revision", HttpStatusCode.OK, UsRateTestData.Bytes(UsRateTestData.Table(revision: 1))];
        yield return ["lower revision", HttpStatusCode.OK, UsRateTestData.Bytes(UsRateTestData.Table(revision: 0))];
        yield return ["fails validation", HttpStatusCode.OK, UsRateTestData.Bytes(InvalidTable())];
        yield return ["server error", HttpStatusCode.InternalServerError, UsRateTestData.Bytes(UsRateTestData.Table(revision: 7))];
        yield return ["newer layout", HttpStatusCode.OK, UsRateTestData.Bytes(NewerLayout())];
        yield return ["malformed map", HttpStatusCode.OK, UsRateTestData.BytesEdited(UsRateTestData.Table(revision: 7), root => root["zipMajority"] = new JsonObject { ["19103"] = null })];
    }

    [Fact]
    public async Task AReplyAtTheRevisionAlreadyHeldIsNotCheckedAgain()
    {
        int checks = 0;
        var rates = new UsPayrollRateService(new UsCachePlatformService(_cache), UsRateTestData.Embedded(UsRateTestData.Table(revision: 1)),
            table => { checks++; return UsPayrollRateValidator.Validate(table); });

        bool updated = await Updater(rates, HttpStatusCode.OK, UsRateTestData.Bytes(UsRateTestData.Table(revision: 1))).TryUpdateAsync("2099-01");

        Assert.False(updated);
        Assert.Equal(0, checks);
    }

    [Fact]
    public async Task ADownloadIsNotCheckedAgainWhenTheNextScreenReadsIt()
    {
        int checks = 0;
        var rates = new UsPayrollRateService(new UsCachePlatformService(_cache), UsRateTestData.Embedded(UsRateTestData.Table(revision: 1)),
            table => { Interlocked.Increment(ref checks); return UsPayrollRateValidator.Validate(table); });

        Assert.True(await Updater(rates, HttpStatusCode.OK, UsRateTestData.Bytes(UsRateTestData.Table(revision: 2))).TryUpdateAsync("2099-01"));

        Assert.Equal(2, rates.GetForDate(Spring)?.Revision);
        Assert.Equal(1, checks);
    }

    [Fact]
    public async Task AMalformedReplyAtTheRevisionAlreadyHeldIsRefusedQuietly()
    {
        UsPayrollRateService rates = Rates(UsRateTestData.Table(revision: 1));
        byte[] body = UsRateTestData.BytesEdited(UsRateTestData.Table(revision: 1), root => root["zipMajority"] = new JsonObject { ["19103"] = null });

        Assert.False(await Updater(rates, HttpStatusCode.OK, body).TryUpdateAsync("2099-01"));
    }

    [Fact]
    public async Task AReplyWithAFieldThisAppDoesNotKnowIsAccepted()
    {
        UsPayrollRateService rates = Rates(UsRateTestData.Table(revision: 1));
        byte[] body = UsRateTestData.BytesEdited(UsRateTestData.Table(revision: 2), root => root["states"]!["PA"]![0]!["laterField"] = true);

        Assert.True(await Updater(rates, HttpStatusCode.OK, body).TryUpdateAsync("2099-01"));
        Assert.Equal(2, rates.GetForDate(Spring)?.Revision);
    }

    private static UsPayrollRateTable NewerLayout()
    {
        UsPayrollRateTable table = UsRateTestData.Table(revision: 7);
        table.FormatVersion = UsPayrollRateTable.CurrentFormatVersion + 1;
        return table;
    }

    private static UsPayrollRateTable InvalidTable()
    {
        UsPayrollRateTable table = UsRateTestData.Table(revision: 7);
        table.Federal.SocialSecurity.WageBase = 0;
        return table;
    }

    [Theory]
    [MemberData(nameof(BadReplies))]
    public async Task ABadReplyLeavesTheEmbeddedEditionInUse(string why, HttpStatusCode status, byte[] body)
    {
        UsPayrollRateService rates = Rates(UsRateTestData.Table(revision: 1));

        bool updated = await Updater(rates, status, body).TryUpdateAsync("2099-01");

        Assert.False(updated, why);
        Assert.Equal(1, rates.GetForDate(Spring)?.Revision);
        Assert.False(File.Exists(Path.Combine(rates.CacheDirectory, "2099-01.json.gz")), why);
    }

    [Fact]
    public async Task AFileWithANullSectionIsRefusedAndWritesNothing()
    {
        UsPayrollRateService rates = Rates(UsRateTestData.Table(revision: 1));
        UsPayrollRateTable bad = UsRateTestData.Table(revision: 9);
        bad.Federal = null!;

        bool updated = await Updater(rates, HttpStatusCode.OK, UsRateTestData.Bytes(bad)).TryUpdateAsync("2099-01");

        Assert.False(updated);
        Assert.Equal(1, rates.GetForDate(Spring)?.Revision);
        Assert.False(File.Exists(Path.Combine(rates.CacheDirectory, "2099-01.json.gz")));
    }

    [Fact]
    public async Task ARevisionThatDropsAStateTheEmbeddedEditionHasIsRefused()
    {
        UsPayrollRateTable embedded = UsRateTestData.Table(revision: 1);
        embedded.States["TX"] = [new UsStateRates { State = "TX", Name = "Texas" }];
        UsPayrollRateService rates = Rates(embedded);

        bool updated = await Updater(rates, HttpStatusCode.OK, UsRateTestData.Bytes(UsRateTestData.Table(revision: 2))).TryUpdateAsync("2099-01");

        Assert.False(updated);
        Assert.False(File.Exists(Path.Combine(rates.CacheDirectory, "2099-01.json.gz")));
    }

    [Fact]
    public async Task ARevisionThatDropsALocalAreaTheEmbeddedEditionHasIsRefused()
    {
        UsPayrollRateTable embedded = UsRateTestData.Table(revision: 1);
        embedded.LocalAreas.Add(new UsLocalAreaRates { Id = "PA-020101", State = "PA", Name = "Pittsburgh", CollectorId = "PA-PHILA" });
        UsPayrollRateService rates = Rates(embedded);

        bool updated = await Updater(rates, HttpStatusCode.OK, UsRateTestData.Bytes(UsRateTestData.Table(revision: 2))).TryUpdateAsync("2099-01");

        Assert.False(updated);
        Assert.False(File.Exists(Path.Combine(rates.CacheDirectory, "2099-01.json.gz")));
    }

    [Fact]
    public async Task ARevisionThatDropsALocalAreaOfAnEditionOnlyDownloadedIsRefused()
    {
        UsPayrollRateService rates = Rates();
        UsPayrollRateTable first = UsRateTestData.Table(revision: 1);
        first.LocalAreas.Add(new UsLocalAreaRates { Id = "PA-020101", State = "PA", Name = "Pittsburgh", CollectorId = "PA-PHILA" });
        Assert.True(await Updater(rates, HttpStatusCode.OK, UsRateTestData.Bytes(first)).TryUpdateAsync("2099-01"));

        bool updated = await Updater(rates, HttpStatusCode.OK, UsRateTestData.Bytes(UsRateTestData.Table(revision: 2))).TryUpdateAsync("2099-01");

        Assert.False(updated);
        Assert.Equal(1, rates.GetForDate(Spring)?.Revision);
    }

    [Fact]
    public async Task NoNetworkLeavesTheEmbeddedEditionInUse()
    {
        UsPayrollRateService rates = Rates(UsRateTestData.Table());

        bool updated = await new UsPayrollRateUpdateService(rates, new ThrowingHandler()).TryUpdateAsync("2099-01");

        Assert.False(updated);
        Assert.NotNull(rates.GetForDate(Spring));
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
