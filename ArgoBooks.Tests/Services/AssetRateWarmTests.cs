using System.Net;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Assets;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// The rates fetched for a company's assets when it opens and when an asset is saved or sold.
/// </summary>
public class AssetRateWarmTests
{
    [Fact]
    public async Task UsdCompany_FetchesTheMissingDatesOfAnAssetBoughtInEuros()
    {
        var bought = new DateTime(2025, 2, 3);
        var sold = new DateTime(2025, 9, 10);
        var rates = new ExchangeRateService(new NoDiskPlatform(), new HttpClient(new EurHandler()));
        await rates.GetExchangeRateAsync("USD", "EUR", bought);
        var data = new CompanyData();
        data.Assets.Add(new FixedAsset { Id = "AST-001", Currency = "EUR", PurchaseDate = bought, DisposedDate = sold, Cost = 5000m });
        data.Assets.Add(new FixedAsset { Id = "AST-002", Currency = "USD", PurchaseDate = new DateTime(2025, 4, 1), Cost = 800m });

        var missing = CurrencyService.DatesMissingRates(data, "USD", rates);

        Assert.Equal([sold], missing);
    }

    [Fact]
    public void UsdCompany_WithOnlyUsdAssets_FetchesNothing()
    {
        var rates = new ExchangeRateService(new NoDiskPlatform(), new HttpClient(new EurHandler()));
        var data = new CompanyData();
        data.Assets.Add(new FixedAsset { Id = "AST-001", Currency = "USD", PurchaseDate = new DateTime(2025, 4, 1), Cost = 800m });

        Assert.Empty(CurrencyService.DatesMissingRates(data, "USD", rates));
    }

    private sealed class EurHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            const string payload = """{ "success": true, "base": "USD", "rates": { "EUR": 0.92 } }""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            });
        }
    }

    private sealed class NoDiskPlatform : IPlatformService
    {
        public PlatformType Platform => PlatformType.Linux;
        public string GetAppDataPath() => Path.GetTempPath();
        public string GetCachePath() => Path.GetTempPath();
        public void EnsureDirectoryExists(string path) { }
        public bool SupportsFileSystem => false;
        public bool SupportsNativeDialogs => false;
        public bool SupportsBiometrics => false;
        public Task<bool> IsBiometricAvailableAsync() => Task.FromResult(false);
        public Task<string> GetBiometricAvailabilityDetailsAsync() => Task.FromResult("");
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
