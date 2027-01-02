using System.Net;
using System.Reflection;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Services.Sync;
using ArgoBooks.Shared.Sync.V2;
using Xunit;

namespace ArgoBooks.Tests.Mobile.V2;

/// <summary>What the phone sync v2 tests share: a sync key, the shipped sample company as the app opens it, and exchange rates served from memory.</summary>
internal static class SnapshotV2TestSupport
{
    public static readonly string SyncKey = Convert.ToBase64String(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());

    public const string CompanyUid = "c0ffee00c0ffee00c0ffee00c0ffee00";

    public static SnapshotV2Context Context(SalesTaxRulesService? rules = null, long revision = 1, DateTime? generatedAt = null) => new()
    {
        CompanyUid = CompanyUid,
        LineageId = "1ineage01ineage01ineage01ineage0",
        Revision = revision,
        FileSavedAt = new DateTime(2026, 12, 1, 9, 30, 0, DateTimeKind.Utc),
        InstallId = "install-test",
        DesktopVersion = AppInfo.VersionNumber,
        Plan = SnapPlans.Premium,
        InvoiceSend = true,
        GeneratedAt = generatedAt,
        SalesTaxRules = rules
    };

    /// <summary>The sample company the build ships, moved to today with its past returns filed as the app does on open, at one US dollar to one of its own.</summary>
    public static async Task<CompanyData> OpenShippedSampleAsync(SalesTaxRulesService rules)
    {
        await using var resource = typeof(App).Assembly.GetManifestResourceStream("ArgoBooks.Resources.SampleCompany.argo");
        Assert.NotNull(resource);

        var dir = Path.Combine(Path.GetTempPath(), "ArgoBooksTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        CompanyData data;
        try
        {
            var path = Path.Combine(dir, "Sample Company.argo");
            await using (var file = File.Create(path))
            {
                await resource.CopyToAsync(file);
            }

            var files = new FileService(new CompressionService(), new FooterService());
            var extracted = await files.OpenCompanyAsync(path);
            try
            {
                data = await files.LoadCompanyDataAsync(Directory.GetDirectories(extracted).Single());
            }
            finally
            {
                Directory.Delete(extracted, recursive: true);
            }
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }

        SampleCompanyService.TimeShiftSampleData(data);
        SampleCompanyService.ConvertAtShiftedDates(data, (_, _) => 1m);
        SampleCompanyService.FileSampleReturns(data, DateTime.Today, data.Settings.Localization.Currency, (usd, _) => usd, rules);
        return data;
    }

    /// <summary>Every day the snapshot converts at: each record's, and the last day of each period it reports on.</summary>
    public static IEnumerable<DateTime> DaysToPrice(CompanyData data)
    {
        var today = DateTime.Today;
        var thisMonth = new DateTime(today.Year, today.Month, 1);
        return DisplayCurrency.ReportDates(data, today)
            .Concat([thisMonth.AddDays(-1), new DateTime(today.Year - 1, 12, 31)])
            .Select(d => d.Date)
            .Distinct();
    }

    private static readonly PropertyInfo RatesInstance =
        typeof(ExchangeRateService).GetProperty(nameof(ExchangeRateService.Instance), BindingFlags.Public | BindingFlags.Static)!;

    private static readonly FieldInfo RatesCache =
        typeof(ExchangeRateService).GetField("_cache", BindingFlags.NonPublic | BindingFlags.Instance)!;

    /// <summary>Puts in place a rate service holding one rate from US dollars to <paramref name="currency"/> for each listed day up to today, the first listed for a day winning, and none for any other day.</summary>
    public static void UseRates(string currency, IEnumerable<(DateTime Date, decimal Rate)> rates)
    {
        var service = new ExchangeRateService(new TestPlatform(), new HttpClient(new NotFoundHandler()));
        var cache = (ExchangeRateCache)RatesCache.GetValue(service)!;
        foreach (var (date, rate) in rates.Where(r => r.Date.Date <= DateTime.Today).DistinctBy(r => r.Date.Date))
            cache.SetRate("USD", currency, date.Date, rate);
        RatesInstance.SetValue(null, service);
    }

    /// <summary>Answers every request with nothing found, so a rate the test did not give stays missing and nothing reaches the network.</summary>
    public sealed class NotFoundHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    /// <summary>Keeps each rate service's cache in its own folder, so tests never share one.</summary>
    private sealed class TestPlatform : IPlatformService
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "ArgoBooksTests", "rates-" + Guid.NewGuid().ToString("N"));

        public PlatformType Platform => PlatformType.Linux;
        public string GetAppDataPath() => _folder;
        public string GetCachePath() => _folder;
        public void EnsureDirectoryExists(string path) => Directory.CreateDirectory(path);
        public bool SupportsFileSystem => false;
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
