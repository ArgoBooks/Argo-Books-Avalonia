using System.Net;
using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services.Mileage;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// Tests for the mileage rates: the file built into the app, the check every copy passes, and the download that replaces it.
/// </summary>
public class MileageRateTests : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-mileage-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_cache))
            Directory.Delete(_cache, recursive: true);
        GC.SuppressFinalize(this);
    }

    private MileageRateService Rates() => new(new CacheOnlyPlatformService(_cache));

    private static string FileJson(int revision, decimal usRate = 0.8m, string secondFrom = "2026-01-01", decimal canadaRate = 0.73m) => $$"""
        {
          "revision": {{revision}},
          "reviewedOn": "2027-06-15",
          "canada": [
            { "from": "2025-01-01", "to": "2025-12-31", "firstTier": 0.72, "afterTier": 0.66, "tierLimit": 5000, "territoryExtra": 0.04 },
            { "from": "{{secondFrom}}", "to": "2026-12-31", "firstTier": {{canadaRate}}, "afterTier": 0.67, "tierLimit": 5000, "territoryExtra": 0.04 }
          ],
          "unitedStates": [
            { "from": "2024-01-01", "to": "2024-12-31", "rate": 0.67 },
            { "from": "2025-01-01", "to": "2025-12-31", "rate": 0.70 },
            { "from": "2026-01-01", "to": "2026-06-30", "rate": 0.725 },
            { "from": "2026-07-01", "to": "2026-12-31", "rate": {{usRate}} }
          ],
          "sources": []
        }
        """;

    #region The built-in file

    [Fact]
    public void BuiltIn_PassesItsOwnValidator()
    {
        Assert.Empty(MileageRateValidator.Validate(MileageRateService.BuiltIn()!));
    }

    [Fact]
    public void BuiltIn_HasThe2026CanadianRates()
    {
        var file = MileageRateService.BuiltIn()!;

        var rate2026 = file.CanadaRateOn(new DateTime(2026, 5, 1))!;
        Assert.Equal(0.73m, rate2026.FirstTier);
        Assert.Equal(0.67m, rate2026.AfterTier);
        Assert.Equal(5000m, rate2026.TierLimit);
        Assert.Equal(0.04m, rate2026.TerritoryExtra);

        var rate2025 = file.CanadaRateOn(new DateTime(2025, 5, 1))!;
        Assert.Equal(0.72m, rate2025.FirstTier);
        Assert.Equal(0.66m, rate2025.AfterTier);

        Assert.Null(file.CanadaRateOn(new DateTime(2027, 1, 1)));
    }

    [Fact]
    public void BuiltIn_HasTheIrsRates()
    {
        var file = MileageRateService.BuiltIn()!;

        Assert.Equal(0.725m, file.UsRateOn(new DateTime(2026, 3, 1)));
        Assert.Equal(0.76m, file.UsRateOn(new DateTime(2026, 7, 1)));
        Assert.Equal(0.67m, file.UsRateOn(new DateTime(2024, 6, 1)));
    }

    [Fact]
    public void MileageRates_ReadTheRatesInUse()
    {
        Assert.Equal(0.725m, MileageRates.RateOn(new DateTime(2026, 3, 1)));
        Assert.Equal(0.73m, MileageRates.CanadaRateOn(new DateTime(2026, 3, 1))!.FirstTier);
    }

    #endregion

    #region The check

    [Fact]
    public void Validator_RejectsOverlappingPeriods()
    {
        Assert.Null(MileageRateService.ParseValid(FileJson(2, secondFrom: "2025-12-31")));
    }

    [Fact]
    public void Validator_RejectsAZeroRate()
    {
        Assert.Null(MileageRateService.ParseValid(FileJson(2, usRate: 0m)));
        Assert.Null(MileageRateService.ParseValid(FileJson(2, canadaRate: 0m)));
    }

    [Fact]
    public void Validator_RejectsAFileWithNoRates()
    {
        var problems = MileageRateValidator.Validate(new Core.Models.Mileage.MileageRateFile { Revision = 99 });

        Assert.Contains("There are no Canadian rates.", problems);
        Assert.Contains("There are no US rates.", problems);
        Assert.Null(MileageRateService.ParseValid("""{ "revision": 99, "canada": [], "unitedStates": [] }"""));
    }

    [Theory]
    [InlineData("""{ "revision": 99, "canada": null, "unitedStates": [] }""")]
    [InlineData("""{ "revision": 99, "canada": [], "unitedStates": null }""")]
    public void Validator_TreatsANullListAsEmpty(string json)
    {
        Assert.Null(MileageRateService.ParseValid(json));
    }

    [Fact]
    public void Validator_RejectsARevisionBelowOne()
    {
        Assert.Null(MileageRateService.ParseValid(FileJson(0)));
    }

    private static MileageRateFile RatesOf(decimal firstTier = 0.73m, decimal afterTier = 0.67m, decimal tierLimit = 5000m,
        decimal territoryExtra = 0.04m, decimal usRate = 0.725m) => new()
    {
        Revision = 2,
        Canada =
        [
            new CanadaMileageRate
            {
                From = new DateTime(2026, 1, 1), To = new DateTime(2026, 12, 31), FirstTier = firstTier, AfterTier = afterTier,
                TierLimit = tierLimit, TerritoryExtra = territoryExtra
            }
        ],
        UnitedStates = [new UsMileageRate { From = new DateTime(2026, 1, 1), To = new DateTime(2026, 12, 31), Rate = usRate }],
    };

    /// <summary>A mistyped figure on the website reaches every user, and pay runs show its mileage ticked.</summary>
    [Fact]
    public void Validator_RejectsFiguresTooHighToBeReal()
    {
        Assert.Empty(MileageRateValidator.Validate(RatesOf(firstTier: 5m, afterTier: 5m, tierLimit: 100000m, territoryExtra: 5m, usRate: 5m)));

        Assert.Equal(["The Canadian rate starting 2026-01-01 has a rate above 5."], MileageRateValidator.Validate(RatesOf(firstTier: 73m)));
        Assert.Equal(["The Canadian rate starting 2026-01-01 has a rate above 5."], MileageRateValidator.Validate(RatesOf(afterTier: 5.01m)));
        Assert.Equal(["The Canadian rate starting 2026-01-01 has a territory amount above 5."], MileageRateValidator.Validate(RatesOf(territoryExtra: 5.01m)));
        Assert.Equal(["The Canadian rate starting 2026-01-01 has a tier limit above 100,000."], MileageRateValidator.Validate(RatesOf(tierLimit: 100001m)));
        Assert.Equal(["The US rate starting 2026-01-01 is above 5."], MileageRateValidator.Validate(RatesOf(usRate: 5.01m)));
    }

    #endregion

    #region Download

    private static MileageRateUpdateService Updater(MileageRateService rates, HttpStatusCode status, string body) =>
        new(rates, new StubHandler(status, body));

    [Fact]
    public async Task Download_NewerRevision_ReplacesAndPersists()
    {
        var rates = Rates();

        var updated = await Updater(rates, HttpStatusCode.OK, FileJson(rates.Current!.Revision + 1)).TryUpdateAsync();

        Assert.True(updated);
        Assert.Equal(0.8m, rates.Current!.UsRateOn(new DateTime(2026, 8, 1)));
        Assert.Equal(0.8m, Rates().Current!.UsRateOn(new DateTime(2026, 8, 1)));
    }

    [Fact]
    public async Task Download_SameRevision_IsIgnored()
    {
        var rates = Rates();

        var updated = await Updater(rates, HttpStatusCode.OK, FileJson(rates.Current!.Revision)).TryUpdateAsync();

        Assert.False(updated);
        Assert.Equal(0.76m, rates.Current!.UsRateOn(new DateTime(2026, 8, 1)));
    }

    [Fact]
    public async Task Download_InvalidFile_IsIgnoredAndNothingWritten()
    {
        var rates = Rates();

        var updated = await Updater(rates, HttpStatusCode.OK, FileJson(999, usRate: 0m)).TryUpdateAsync();

        Assert.False(updated);
        Assert.False(File.Exists(Path.Combine(_cache, "Mileage", MileageRateService.FileName)));
    }

    [Theory]
    [InlineData("canada")]
    [InlineData("us")]
    public async Task Download_ThatDropsAPeriod_IsIgnored(string list)
    {
        var rates = Rates();
        var json = FileJson(rates.Current!.Revision + 1);
        json = list == "canada"
            ? json.Replace("""{ "from": "2025-01-01", "to": "2025-12-31", "firstTier": 0.72, "afterTier": 0.66, "tierLimit": 5000, "territoryExtra": 0.04 },""", "")
            : json.Replace("""{ "from": "2024-01-01", "to": "2024-12-31", "rate": 0.67 },""", "");
        Assert.NotNull(MileageRateService.ParseValid(json));

        Assert.False(await Updater(rates, HttpStatusCode.OK, json).TryUpdateAsync());
        Assert.Equal(0.76m, rates.Current!.UsRateOn(new DateTime(2026, 8, 1)));
        Assert.False(File.Exists(Path.Combine(_cache, "Mileage", MileageRateService.FileName)));
    }

    [Fact]
    public async Task Download_ThatSplitsAPeriod_IsAccepted()
    {
        var rates = Rates();
        var json = FileJson(rates.Current!.Revision + 1).Replace(
            """{ "from": "2025-01-01", "to": "2025-12-31", "rate": 0.70 },""",
            """{ "from": "2025-01-01", "to": "2025-06-30", "rate": 0.70 }, { "from": "2025-07-01", "to": "2025-12-31", "rate": 0.71 },""");

        Assert.True(await Updater(rates, HttpStatusCode.OK, json).TryUpdateAsync());
        Assert.Equal(0.71m, rates.Current!.UsRateOn(new DateTime(2025, 8, 1)));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "")]
    [InlineData(HttpStatusCode.OK, "<html>Sign in to the network</html>")]
    public async Task Download_404OrHtml_ChangesNothing(HttpStatusCode status, string body)
    {
        var rates = Rates();

        Assert.False(await Updater(rates, status, body).TryUpdateAsync());
        Assert.Equal(0.76m, rates.Current!.UsRateOn(new DateTime(2026, 8, 1)));
    }

    #endregion

    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
    }

    private sealed class CacheOnlyPlatformService(string cachePath) : IPlatformService
    {
        public PlatformType Platform => PlatformType.Linux;
        public string GetAppDataPath() => cachePath;
        public string GetCachePath() => cachePath;
        public void EnsureDirectoryExists(string path) => Directory.CreateDirectory(path);
        public bool SupportsFileSystem => true;
        public bool SupportsNativeDialogs => false;
        public bool SupportsBiometrics => false;
        public Task<bool> IsBiometricAvailableAsync() => Task.FromResult(false);
        public Task<string> GetBiometricAvailabilityDetailsAsync() => Task.FromResult("Not supported");
        public Task<bool> AuthenticateWithBiometricAsync(string reason) => Task.FromResult(false);
        public void StorePasswordForBiometric(string fileId, string password) { }
        public string? GetPasswordForBiometric(string fileId) => null;
        public void ClearPasswordForBiometric(string fileId) { }
        public bool SupportsAutoUpdate => false;
        public int MaxRecentCompanies => 10;
        public string NormalizePath(string path) => path;
        public string CombinePaths(params string[] paths) => Path.Combine(paths);
        public string GetMachineId() => "test-machine-id";
        public StringComparer PathComparer => StringComparer.Ordinal;
    }
}
