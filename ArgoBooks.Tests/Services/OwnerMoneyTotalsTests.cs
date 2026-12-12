using System.Net;
using System.Reflection;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

[Collection("ExchangeRateSingleton")]
public class OwnerMoneyTotalsTests
{
    private static OwnerMoneyEntry Entry(OwnerMoneyDirection direction, decimal amount, DateTime date, string currency = "USD") => new()
    {
        Id = "OWN-00001", Direction = direction, Amount = amount, Date = date, Currency = currency
    };

    [Fact]
    public void Between_SplitsInAndOut()
    {
        var data = new CompanyData();
        data.OwnerMoney.Add(Entry(OwnerMoneyDirection.In, 500m, new DateTime(2026, 3, 1)));
        data.OwnerMoney.Add(Entry(OwnerMoneyDirection.Out, 200m, new DateTime(2026, 3, 10)));
        data.OwnerMoney.Add(Entry(OwnerMoneyDirection.In, 50m, new DateTime(2026, 4, 2)));

        var result = OwnerMoneyTotals.Between(data, new DateTime(2026, 3, 1), new DateTime(2026, 3, 31), "USD");

        Assert.Equal((500m, 200m, false), result);
    }

    [Fact]
    public void Between_OtherCurrencyWithoutRate_IsPending()
    {
        var data = new CompanyData();
        data.OwnerMoney.Add(Entry(OwnerMoneyDirection.In, 100m, new DateTime(2026, 3, 1), "EUR"));

        var prior = SetInstance(new ExchangeRateService(new NoDiskPlatform(), new HttpClient(new FailingHandler())));
        try
        {
            var (moneyIn, moneyOut, pending) = OwnerMoneyTotals.Between(data, new DateTime(2026, 3, 1), new DateTime(2026, 3, 31), "USD");

            Assert.True(pending);
            Assert.Equal(0m, moneyIn);
            Assert.Equal(0m, moneyOut);
        }
        finally
        {
            SetInstance(prior);
        }
    }

    [Fact]
    public void NextOwnerMoneyId_CountsUp()
    {
        var generator = new IdGenerator(new CompanyData());

        Assert.Equal("OWN-00001", generator.NextOwnerMoneyId());
        Assert.Equal("OWN-00002", generator.NextOwnerMoneyId());
    }

    [Fact]
    public void Json_OldFileWithoutOwnerMoney_LoadsEmpty()
    {
        var data = JsonSerializer.Deserialize<CompanyData>("{}", FileService.JsonOptions);

        Assert.NotNull(data);
        Assert.NotNull(data.OwnerMoney);
        Assert.Empty(data.OwnerMoney);
    }

    [Fact]
    public void Json_RoundTripsDirectionAsText()
    {
        var entry = Entry(OwnerMoneyDirection.Out, 75m, new DateTime(2026, 5, 5));

        var json = JsonSerializer.Serialize(entry, FileService.JsonOptions);
        var back = JsonSerializer.Deserialize<OwnerMoneyEntry>(json, FileService.JsonOptions);

        Assert.Contains("\"direction\": \"Out\"", json);
        Assert.Equal(OwnerMoneyDirection.Out, back!.Direction);
    }

    private static ExchangeRateService? SetInstance(ExchangeRateService? service)
    {
        var prop = typeof(ExchangeRateService)
            .GetProperty(nameof(ExchangeRateService.Instance), BindingFlags.Public | BindingFlags.Static)!;
        var prior = (ExchangeRateService?)prop.GetValue(null);
        prop.SetValue(null, service);
        return prior;
    }

    private sealed class FailingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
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
