using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services.Payroll.Editions;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Editions;

public class PayrollEditionServiceTests : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-editions-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_cache))
        {
            Directory.Delete(_cache, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    private TestEditionService Service(params TestEdition[] embedded) =>
        new(new UsCachePlatformService(_cache), TestEditions.Embedded(embedded));

    private void Cache(string fileName, byte[] bytes)
    {
        Directory.CreateDirectory(Path.Combine(_cache, TestEditions.CacheFolder));
        File.WriteAllBytes(Path.Combine(_cache, TestEditions.CacheFolder, fileName), bytes);
    }

    [Fact]
    public void TheCacheFolderAndPrefixAreTheCountrys()
    {
        TestEditionService service = Service();

        Assert.Equal(Path.Combine(_cache, TestEditions.CacheFolder), service.CacheDirectory);
        Assert.Equal(TestEditions.Prefix, service.ResourcePrefix);
    }

    [Fact]
    public void AnEmbeddedEditionIsFoundByDate()
    {
        TestEditionService service = Service(TestEditions.Table());

        Assert.Equal("TEST-2098", service.GetForDate(new DateTime(2098, 1, 1))?.EditionId);
        Assert.Equal("TEST-2098", service.GetForDate(new DateTime(2098, 12, 31))?.EditionId);
        Assert.Same(service.GetEmbedded("TEST-2098"), service.GetForDate(new DateTime(2098, 6, 1)));
    }

    [Fact]
    public void NoEditionIsFoundForADateOutsideEveryEdition()
    {
        TestEditionService service = Service(TestEditions.Table());

        Assert.Null(service.GetForDate(new DateTime(2097, 12, 31)));
        Assert.Null(service.GetForDate(new DateTime(2099, 1, 1)));
    }

    [Fact]
    public void ACachedCopyWithAHigherRevisionWins()
    {
        Cache("2098.json.gz", TestEditions.Bytes(TestEditions.Table(revision: 5)));

        Assert.Equal(5, Service(TestEditions.Table(revision: 1)).GetEdition("TEST-2098")?.Revision);
    }

    [Fact]
    public void ACachedCopyWithTheSameRevisionDoesNot()
    {
        Cache("2098.json.gz", TestEditions.Bytes(TestEditions.Table(revision: 3)));
        TestEditionService service = Service(TestEditions.Table(revision: 3));

        Assert.Same(service.GetEmbedded("TEST-2098"), service.GetEdition("TEST-2098"));
    }

    [Fact]
    public void ACachedEditionWithNoBuiltInCopyIsUsed()
    {
        Cache("2099.json.gz", TestEditions.Bytes(TestEditions.Table("TEST-2099")));

        Assert.Equal("TEST-2099", Service(TestEditions.Table()).GetForDate(new DateTime(2099, 6, 1))?.EditionId);
    }

    [Fact]
    public void ACorruptCachedFileIsSkipped()
    {
        Cache("2098.json.gz", [1, 2, 3, 4]);
        Cache("2099.json.gz", TestEditions.Bytes(TestEditions.Table("TEST-2099")));

        TestEditionService service = Service(TestEditions.Table());

        Assert.Equal("TEST-2098", service.GetForDate(new DateTime(2098, 6, 1))?.EditionId);
        Assert.Equal("TEST-2099", service.GetForDate(new DateTime(2099, 6, 1))?.EditionId);
    }

    [Fact]
    public void ACachedCopyFailingValidationIsSkipped()
    {
        TestEdition bad = TestEditions.Table(revision: 5);
        bad.EffectiveTo = new DateTime(2097, 1, 1);
        Cache("2098.json.gz", TestEditions.Bytes(bad));

        Assert.Equal(1, Service(TestEditions.Table(revision: 1)).GetEdition("TEST-2098")?.Revision);
    }

    [Fact]
    public void ACachedEditionInANewerFormatLosesToTheBuiltInOne()
    {
        TestEdition newer = TestEditions.Table(revision: 5);
        newer.FormatVersion = TestEdition.CurrentFormatVersion + 1;
        Cache("2098.json.gz", TestEditions.Bytes(newer));

        Assert.Empty(TestEditions.Validate(newer));
        Assert.Equal(1, Service(TestEditions.Table(revision: 1)).GetEdition("TEST-2098")?.Revision);
    }

    [Fact]
    public void TheFormatVersionsReadRunFromOneToTheCurrentOne()
    {
        TestEdition table = TestEditions.Table();

        table.FormatVersion = 0;
        Assert.False(PayrollEditionService<TestEdition>.FormatVersionSupported(table, TestEdition.CurrentFormatVersion));
        table.FormatVersion = TestEdition.CurrentFormatVersion;
        Assert.True(PayrollEditionService<TestEdition>.FormatVersionSupported(table, TestEdition.CurrentFormatVersion));
        table.FormatVersion = TestEdition.CurrentFormatVersion + 1;
        Assert.False(PayrollEditionService<TestEdition>.FormatVersionSupported(table, TestEdition.CurrentFormatVersion));
    }

    [Fact]
    public void ACachedCopyThatDropsAnItemLosesToTheBuiltInOne()
    {
        Cache("2098.json.gz", TestEditions.Bytes(TestEditions.Table(revision: 5)));
        TestEditionService service = Service(TestEditions.Table(revision: 1, items: "cpf"));

        Assert.Equal(["cpf"], service.DroppedFrom(TestEditions.Table(items: "cpf"), TestEditions.Table()));
        Assert.Equal(1, service.GetEdition("TEST-2098")?.Revision);
    }

    [Fact]
    public void FallingBackSwapsInTheBuiltInCopy()
    {
        Cache("2098.json.gz", TestEditions.Bytes(TestEditions.Table(revision: 5)));
        TestEditionService service = Service(TestEditions.Table(revision: 1));
        TestEdition downloaded = service.GetEdition("TEST-2098")!;

        TestEdition? builtIn = service.FallBackToEmbedded(downloaded);

        Assert.Equal(1, builtIn?.Revision);
        Assert.Same(builtIn, service.GetForDate(new DateTime(2098, 6, 1)));
        Assert.Null(service.FallBackToEmbedded(builtIn!));
    }

    [Fact]
    public void ResourcesNotEndingJsonGzAreIgnored()
    {
        byte[] plain = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(TestEditions.Table("TEST-2097"), TestEditions.Options));
        var service = new TestEditionService(new UsCachePlatformService(_cache), () =>
        [
            (TestEditions.Prefix + "2097.json", () => new MemoryStream(plain)),
            (TestEditions.Prefix + "2099.json", () => new MemoryStream(TestEditions.Bytes(TestEditions.Table("TEST-2099")))),
            ("ArgoBooks.Core.Resources.Payroll.Other.2096.json.gz", () => new MemoryStream(TestEditions.Bytes(TestEditions.Table("TEST-2096")))),
            (TestEditions.Prefix + "2098.json.gz", () => new MemoryStream(TestEditions.Bytes(TestEditions.Table()))),
        ]);

        Assert.Equal(["TEST-2098"], service.GetAll().Select(t => t.EditionId));
    }

    [Fact]
    public async Task LoadingInTheBackgroundMarksTheEditionsRead()
    {
        TestEditionService service = Service(TestEditions.Table());

        Assert.False(service.IsLoaded);
        await service.LoadAsync();

        Assert.True(service.IsLoaded);
        Assert.Single(service.GetAll());
    }
}

/// <summary>A made-up country's edition, so the shared loader is tested without either country's figures.</summary>
internal sealed class TestEdition : IPayrollEdition
{
    public const int CurrentFormatVersion = 1;

    [JsonPropertyName("editionId")]
    public string EditionId { get; set; } = string.Empty;

    [JsonPropertyName("revision")]
    public int Revision { get; set; }

    [JsonPropertyName("formatVersion")]
    public int FormatVersion { get; set; } = CurrentFormatVersion;

    [JsonPropertyName("effectiveFrom")]
    public DateTime EffectiveFrom { get; set; }

    [JsonPropertyName("effectiveTo")]
    public DateTime EffectiveTo { get; set; }

    /// <summary>Stands in for a country's bands or funds, which a revision may not remove.</summary>
    [JsonPropertyName("items")]
    public List<string> Items { get; set; } = [];

    public bool Covers(DateTime date) => date.Date >= EffectiveFrom.Date && date.Date <= EffectiveTo.Date;
}

internal sealed class TestEditionService(
    IPlatformService platformService,
    Func<IEnumerable<(string Name, Func<Stream?> Open)>> embeddedSource,
    Func<TestEdition, List<string>>? validate = null)
    : PayrollEditionService<TestEdition>(TestEditions.Prefix, TestEditions.CacheFolder, TestEditions.File, validate ?? TestEditions.Validate, TestEdition.CurrentFormatVersion, platformService, embeddedSource)
{
    protected override List<string> Dropped(TestEdition held, TestEdition table) =>
        held.Items.Where(i => !table.Items.Contains(i)).ToList();
}

internal static class TestEditions
{
    public const string Prefix = "ArgoBooks.Core.Resources.Payroll.Test.";
    public const string CacheFolder = "PayrollTest";

    public static JsonSerializerOptions Options { get; } = new();

    public static PayrollEditionFile<TestEdition> File { get; } = new(Options);

    /// <summary>A calendar-year edition, far enough ahead that no real date reaches it.</summary>
    public static TestEdition Table(string id = "TEST-2098", int revision = 0, params string[] items)
    {
        int year = int.Parse(id["TEST-".Length..]);
        return new TestEdition
        {
            EditionId = id,
            Revision = revision,
            EffectiveFrom = new DateTime(year, 1, 1),
            EffectiveTo = new DateTime(year, 12, 31),
            Items = [.. items],
        };
    }

    /// <summary>The made-up country's own checks, which leave the format version to the loader.</summary>
    public static List<string> Validate(TestEdition table)
    {
        var problems = new List<string>();
        if (table.EffectiveTo < table.EffectiveFrom)
        {
            problems.Add("effectiveTo is before effectiveFrom.");
        }

        return problems;
    }

    public static byte[] Bytes(TestEdition table) => File.Write(table);

    public static Func<IEnumerable<(string Name, Func<Stream?> Open)>> Embedded(params TestEdition[] tables) =>
        () => tables.Select(t => (Prefix + t.EditionId["TEST-".Length..] + ".json.gz", (Func<Stream?>)(() => new MemoryStream(Bytes(t)))));

    /// <summary>Gzips bytes that are not an edition, for a download that unzips but does not parse.</summary>
    public static byte[] Gzipped(string text)
    {
        using var buffer = new MemoryStream();
        using (var zip = new GZipStream(buffer, CompressionLevel.Fastest, leaveOpen: true))
        {
            zip.Write(Encoding.UTF8.GetBytes(text));
        }

        return buffer.ToArray();
    }
}
