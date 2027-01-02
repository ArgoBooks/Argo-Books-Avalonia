using System.Text.Json;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.Rates;

public class UsPayrollRateServiceTests : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-us-rates-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_cache))
        {
            Directory.Delete(_cache, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    private UsPayrollRateService Service(params UsPayrollRateTable[] embedded) =>
        new(new UsCachePlatformService(_cache), UsRateTestData.Embedded(embedded));

    private void Cache(string fileName, byte[] bytes)
    {
        Directory.CreateDirectory(Path.Combine(_cache, "PayrollUs"));
        File.WriteAllBytes(Path.Combine(_cache, "PayrollUs", fileName), bytes);
    }

    [Fact]
    public void TheCacheFolderIsPayrollUs()
    {
        Assert.Equal(Path.Combine(_cache, "PayrollUs"), Service().CacheDirectory);
    }

    [Fact]
    public void AnEmbeddedEditionIsFoundByPayDate()
    {
        var service = Service(UsRateTestData.Table());

        Assert.Equal("US-2099-01", service.GetForDate(new DateTime(2099, 6, 30))?.EditionId);
        Assert.Null(service.GetForDate(new DateTime(2099, 7, 1)));
    }

    [Fact]
    public void ACachedEditionWithAHigherRevisionBeatsTheEmbeddedOne()
    {
        Cache("2099-01.json.gz", UsRateTestData.Bytes(UsRateTestData.Table(revision: 5)));

        Assert.Equal(5, Service(UsRateTestData.Table(revision: 1)).GetEdition("US-2099-01")?.Revision);
    }

    [Fact]
    public void ACachedEditionWithALowerRevisionLosesToTheEmbeddedOne()
    {
        Cache("2099-01.json.gz", UsRateTestData.Bytes(UsRateTestData.Table(revision: 1)));

        Assert.Equal(3, Service(UsRateTestData.Table(revision: 3)).GetEdition("US-2099-01")?.Revision);
    }

    [Fact]
    public void ACorruptCacheFileIsSkipped()
    {
        Cache("2099-01.json.gz", [1, 2, 3, 4]);
        Cache("2099-07.json.gz", UsRateTestData.Bytes(UsRateTestData.Table("US-2099-07", 1, "2099-07-01", "2099-12-31")));

        var service = Service(UsRateTestData.Table());

        Assert.Equal("US-2099-01", service.GetForDate(new DateTime(2099, 2, 1))?.EditionId);
        Assert.Equal("US-2099-07", service.GetForDate(new DateTime(2099, 8, 1))?.EditionId);
    }

    [Fact]
    public void ACachedEditionThatFailsValidationLosesToTheEmbeddedOne()
    {
        UsPayrollRateTable cached = UsRateTestData.Table(revision: 5);
        cached.Federal.SocialSecurity.WageBase = 0;
        Cache("2099-01.json.gz", UsRateTestData.Bytes(cached));

        Assert.Equal(1, Service(UsRateTestData.Table(revision: 1)).GetEdition("US-2099-01")?.Revision);
    }

    [Fact]
    public void ACachedEditionInALayoutTheAppDoesNotKnowLosesToTheEmbeddedOne()
    {
        UsPayrollRateTable cached = UsRateTestData.Table(revision: 5);
        cached.FormatVersion = UsPayrollRateTable.CurrentFormatVersion + 1;
        Cache("2099-01.json.gz", UsRateTestData.Bytes(cached));

        Assert.Equal(1, Service(UsRateTestData.Table(revision: 1)).GetEdition("US-2099-01")?.Revision);
    }

    [Fact]
    public void ACachedEditionMissingAStateTheEmbeddedOneHasLosesToIt()
    {
        UsPayrollRateTable embedded = UsRateTestData.Table(revision: 1);
        embedded.States["TX"] = [new UsStateRates { State = "TX", Name = "Texas" }];
        Cache("2099-01.json.gz", UsRateTestData.Bytes(UsRateTestData.Table(revision: 5)));

        Assert.Equal(1, Service(embedded).GetEdition("US-2099-01")?.Revision);
    }

    [Fact]
    public void ACachedEditionMissingALocalAreaTheEmbeddedOneHasLosesToIt()
    {
        UsPayrollRateTable embedded = UsRateTestData.Table(revision: 1);
        embedded.LocalAreas.Add(new UsLocalAreaRates { Id = "PA-020101", State = "PA", Name = "Pittsburgh", CollectorId = "PA-PHILA" });
        Cache("2099-01.json.gz", UsRateTestData.Bytes(UsRateTestData.Table(revision: 5)));

        Assert.Equal(1, Service(embedded).GetEdition("US-2099-01")?.Revision);
    }

    [Fact]
    public void ACachedEditionThatRetiresALocalAreaStillWins()
    {
        UsPayrollRateTable cached = UsRateTestData.Table(revision: 5);
        cached.LocalAreas[0].Retired = true;
        Cache("2099-01.json.gz", UsRateTestData.Bytes(cached));

        Assert.Equal(5, Service(UsRateTestData.Table(revision: 1)).GetEdition("US-2099-01")?.Revision);
    }

    [Fact]
    public void FallingBackSwapsACachedEditionForTheEmbeddedOneForGood()
    {
        Cache("2099-01.json.gz", UsRateTestData.Bytes(UsRateTestData.Table(revision: 5)));
        var service = Service(UsRateTestData.Table(revision: 1));
        UsPayrollRateTable cached = service.GetEdition("US-2099-01")!;

        UsPayrollRateTable? embedded = service.FallBackToEmbedded(cached);
        service.Invalidate();

        Assert.Equal(1, embedded?.Revision);
        Assert.Equal(1, service.GetEdition("US-2099-01")?.Revision);
    }

    [Fact]
    public void FallingBackFromTheEmbeddedEditionGivesNothing()
    {
        var service = Service(UsRateTestData.Table(revision: 1));

        Assert.Null(service.FallBackToEmbedded(service.GetEdition("US-2099-01")!));
    }

    [Theory]
    [InlineData("laterField")]
    [InlineData("unemployment.laterField")]
    [InlineData("deposits.0.due.laterField")]
    [InlineData("withholding.laterField")]
    public void AStateFieldThisAppDoesNotKnowIsIgnoredWhenTheAppReadsAFile(string path)
    {
        byte[] bytes = UsRateTestData.BytesEdited(UsRateTestData.Table(), root =>
        {
            JsonNode node = root["states"]!["PA"]![0]!;
            string[] parts = path.Split('.');
            foreach (string part in parts[..^1])
            {
                node = int.TryParse(part, out int index) ? node[index]! : node[part]!;
            }

            node[parts[^1]] = 1;
        });

        UsPayrollRateTable? table = UsRateFile.Read(new MemoryStream(bytes));

        Assert.NotNull(table);
        Assert.Empty(UsPayrollRateValidator.Validate(table));
    }

    [Fact]
    public void AMalformedCachedFileLosesToTheEmbeddedOne()
    {
        Cache("2099-01.json.gz", UsRateTestData.BytesEdited(UsRateTestData.Table(revision: 5), root => root["zipMajority"] = new JsonObject { ["19103"] = null }));

        Assert.Equal(1, Service(UsRateTestData.Table(revision: 1)).GetEdition("US-2099-01")?.Revision);
    }

    [Fact]
    public void ACachedFileThatPassedIsNotCheckedAgainAfterInvalidate()
    {
        int checks = 0;
        Cache("2099-01.json.gz", UsRateTestData.Bytes(UsRateTestData.Table(revision: 5)));
        var service = new UsPayrollRateService(new UsCachePlatformService(_cache), UsRateTestData.Embedded(UsRateTestData.Table(revision: 1)),
            table => { checks++; return UsPayrollRateValidator.Validate(table); });

        Assert.Equal(5, service.GetEdition("US-2099-01")?.Revision);
        service.Invalidate();
        Assert.Equal(5, service.GetEdition("US-2099-01")?.Revision);

        Assert.Equal(1, checks);
    }

    [Fact]
    public void ACachedFileThatChangesIsCheckedAgain()
    {
        int checks = 0;
        Cache("2099-01.json.gz", UsRateTestData.Bytes(UsRateTestData.Table(revision: 5)));
        var service = new UsPayrollRateService(new UsCachePlatformService(_cache), UsRateTestData.Embedded(UsRateTestData.Table(revision: 1)),
            table => { checks++; return UsPayrollRateValidator.Validate(table); });
        service.GetEdition("US-2099-01");

        Cache("2099-01.json.gz", UsRateTestData.Bytes(UsRateTestData.Table(revision: 16)));
        service.Invalidate();

        Assert.Equal(16, service.GetEdition("US-2099-01")?.Revision);
        Assert.Equal(2, checks);
    }

    [Fact]
    public void ACachedCopyOfTheBuiltInEditionIsNotChecked()
    {
        int checks = 0;
        UsPayrollRateTable builtIn = UsRateTestData.Table(revision: 3);
        Cache("2099-01.json.gz", UsRateTestData.Bytes(builtIn));
        var service = new UsPayrollRateService(new UsCachePlatformService(_cache), UsRateTestData.Embedded(builtIn),
            table => { checks++; return UsPayrollRateValidator.Validate(table); });

        Assert.Same(service.GetEmbedded("US-2099-01"), service.GetEdition("US-2099-01"));
        Assert.Equal(0, checks);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void ACachedEditionNoNewerThanTheBuiltInOneIsNeitherCheckedNorUsed(int cachedRevision)
    {
        int checks = 0;
        UsPayrollRateTable cached = UsRateTestData.Table(revision: cachedRevision);
        cached.Federal.SocialSecurity.WageBase += 1000m;
        Cache("2099-01.json.gz", UsRateTestData.Bytes(cached));
        var service = new UsPayrollRateService(new UsCachePlatformService(_cache), UsRateTestData.Embedded(UsRateTestData.Table(revision: 3)),
            table => { checks++; return UsPayrollRateValidator.Validate(table); });

        Assert.Same(service.GetEmbedded("US-2099-01"), service.GetEdition("US-2099-01"));
        Assert.Equal(0, checks);
    }

    [Fact]
    public void ManyThreadsLoadingAtOnceEachSeeEveryEdition()
    {
        for (int round = 0; round < 20; round++)
        {
            Cache("2099-07.json.gz", UsRateTestData.Bytes(UsRateTestData.Table("US-2099-07", 1, "2099-07-01", "2099-12-31")));
            var service = Service(UsRateTestData.Table(revision: 1), UsRateTestData.Table("US-2098-01", 1, "2098-01-01", "2098-06-30"));
            var counts = new System.Collections.Concurrent.ConcurrentBag<int>();

            Parallel.For(0, 16, _ => counts.Add(service.GetAll().Count));

            Assert.All(counts, count => Assert.Equal(3, count));
        }
    }

    [Fact]
    public void InvalidateLetsANewCacheFileBeSeen()
    {
        var service = Service();
        Assert.Null(service.GetForDate(new DateTime(2099, 3, 1)));

        Cache("2099-01.json.gz", UsRateTestData.Bytes(UsRateTestData.Table()));
        service.Invalidate();

        Assert.NotNull(service.GetForDate(new DateTime(2099, 3, 1)));
    }

    [Fact]
    public void WriteThenReadKeepsADatedStateEntryAndItsFormula()
    {
        UsPayrollRateTable table = UsRateTestData.Table();
        table.States["PA"].Add(new UsStateRates
        {
            State = "PA",
            EffectiveFrom = new DateTime(2099, 4, 1),
            Name = "Pennsylvania",
            Withholding = JsonDocument.Parse("""{"rate":0.0307}""").RootElement.Clone(),
        });
        table.LocalAreas[0].Parameters = JsonDocument.Parse("""{"x":1}""").RootElement.Clone();
        table.Deductions.Limits[UsDeductionKind.Traditional401k] = new UsDeductionLimit { Annual = 23000m };

        using var stream = new MemoryStream(UsRateFile.Write(table));
        UsPayrollRateTable? read = UsRateFile.Read(stream);

        Assert.NotNull(read);
        Assert.Null(read.StateFor("PA", new DateTime(2099, 3, 31))?.EffectiveFrom);
        Assert.Equal(new DateTime(2099, 4, 1), read.StateFor("PA", new DateTime(2099, 4, 1))?.EffectiveFrom);
        Assert.Equal(new DateTime(2099, 4, 1), read.StateFor("pa", new DateTime(2099, 6, 1))?.EffectiveFrom);
        Assert.Equal(0.0307m, read.StateFor("PA", new DateTime(2099, 5, 1))!.Formula<RateOnly>().Rate);
        Assert.Equal(1, read.Area("PA-510101")!.Parameters.GetProperty("x").GetInt32());
        Assert.Equal(23000m, read.Deductions.Limits[UsDeductionKind.Traditional401k].Annual);
        Assert.Equal(UsDepositFrequency.Monthly, read.States["PA"][0].Deposits[0].Frequency);
        Assert.Null(read.StateFor("TX", new DateTime(2099, 5, 1)));
    }

    [Fact]
    public void ReadReturnsNullForSomethingThatIsNotGzip()
    {
        using var stream = new MemoryStream("not gzip"u8.ToArray());

        Assert.Null(UsRateFile.Read(stream));
    }

    [Fact]
    public void RateTextShowsAPercentOrAFlatAmount()
    {
        Assert.Equal("3.75% resident, 3.44% non-resident", new UsLocalAreaRates { ResidentRate = 0.0375m, NonresidentRate = 0.0344m }.RateText);
        Assert.Equal("1%", new UsLocalAreaRates { ResidentRate = 0.01m, NonresidentRate = 0.01m }.RateText);
        Assert.Equal("$52 per year", new UsLocalAreaRates { FlatAmount = 52m, FlatPer = "year" }.RateText);
    }

    private sealed class RateOnly
    {
        [System.Text.Json.Serialization.JsonPropertyName("rate")]
        public decimal Rate { get; set; }
    }
}
