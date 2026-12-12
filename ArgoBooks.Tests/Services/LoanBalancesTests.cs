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
public class LoanBalancesTests
{
    private static CompanyData DataWith(Loan loan, params LoanEntry[] entries)
    {
        var data = new CompanyData();
        data.Loans.Add(loan);
        data.LoanEntries.AddRange(entries);
        return data;
    }

    private static Loan NewLoan(string currency = "USD", decimal? rate = null) =>
        new() { Id = "LOAN-00001", Name = "Bank loan", Currency = currency, AnnualRatePercent = rate };

    private static LoanEntry Entry(LoanEntryKind kind, decimal amount, DateTime date, decimal interest = 0m, string id = "LNE-00001") => new()
    {
        Id = id, LoanId = "LOAN-00001", Kind = kind, Amount = amount, Interest = interest, Date = date
    };

    [Fact]
    public void OwedOn_AddsBorrowingAndTakesOffPrincipal()
    {
        var data = DataWith(NewLoan(),
            Entry(LoanEntryKind.Borrowed, 10000m, new DateTime(2026, 1, 1), id: "LNE-00001"),
            Entry(LoanEntryKind.Payment, 600m, new DateTime(2026, 2, 1), 100m, "LNE-00002"));

        Assert.Equal(10000m, LoanBalances.OwedOn(data, "LOAN-00001", new DateTime(2026, 1, 15)));
        Assert.Equal(9500m, LoanBalances.OwedOn(data, "LOAN-00001", new DateTime(2026, 2, 1)));
    }

    [Fact]
    public void OwedAt_CountsOpeningBalances()
    {
        var data = DataWith(NewLoan(), Entry(LoanEntryKind.Opening, 20000m, new DateTime(2026, 1, 1)));

        Assert.Equal((20000m, false), LoanBalances.OwedAt(data, new DateTime(2026, 6, 30), "USD"));
    }

    [Fact]
    public void CashBetween_LeavesOutOpeningAndInterest()
    {
        var data = DataWith(NewLoan(),
            Entry(LoanEntryKind.Opening, 5000m, new DateTime(2026, 3, 1), id: "LNE-00001"),
            Entry(LoanEntryKind.Borrowed, 2000m, new DateTime(2026, 3, 5), id: "LNE-00002"),
            Entry(LoanEntryKind.Payment, 300m, new DateTime(2026, 3, 20), 50m, "LNE-00003"));

        Assert.Equal((2000m, 250m, false), LoanBalances.CashBetween(data, new DateTime(2026, 3, 1), new DateTime(2026, 3, 31), "USD"));
    }

    [Fact]
    public void PaymentsBetween_SumsAmountAndInterest()
    {
        var data = DataWith(NewLoan(),
            Entry(LoanEntryKind.Borrowed, 2000m, new DateTime(2026, 3, 5), id: "LNE-00001"),
            Entry(LoanEntryKind.Payment, 300m, new DateTime(2026, 3, 20), 50m, "LNE-00002"),
            Entry(LoanEntryKind.Payment, 300m, new DateTime(2026, 4, 20), 40m, "LNE-00003"));

        Assert.Equal((300m, 50m, false), LoanBalances.PaymentsBetween(data, new DateTime(2026, 3, 1), new DateTime(2026, 3, 31), "USD"));
    }

    [Fact]
    public void OwedAt_OtherCurrencyWithoutRate_IsPending()
    {
        var data = DataWith(NewLoan("EUR"), Entry(LoanEntryKind.Borrowed, 100m, new DateTime(2026, 3, 1)));

        var prior = SetInstance(new ExchangeRateService(new NoDiskPlatform(), new HttpClient(new FailingHandler())));
        try
        {
            var (owed, pending) = LoanBalances.OwedAt(data, new DateTime(2026, 3, 31), "USD");

            Assert.True(pending);
            Assert.Equal(0m, owed);
        }
        finally
        {
            SetInstance(prior);
        }
    }

    [Fact]
    public void SuggestInterest_UsesDaysSinceTheLastEntry()
    {
        var loan = NewLoan(rate: 6.5m);
        var data = DataWith(loan, Entry(LoanEntryKind.Borrowed, 12000m, new DateTime(2026, 1, 1)));

        Assert.Equal(64.11m, LoanBalances.SuggestInterest(data, loan, new DateTime(2026, 1, 31)));
    }

    [Fact]
    public void SuggestInterest_NoRate_IsNull()
    {
        var loan = NewLoan();
        var data = DataWith(loan, Entry(LoanEntryKind.Borrowed, 12000m, new DateTime(2026, 1, 1)));

        Assert.Null(LoanBalances.SuggestInterest(data, loan, new DateTime(2026, 1, 31)));
    }

    [Fact]
    public void IsPaidOff_AfterTheLastPrincipal()
    {
        var loan = NewLoan();
        var paid = DataWith(loan,
            Entry(LoanEntryKind.Borrowed, 1000m, new DateTime(2026, 1, 1), id: "LNE-00001"),
            Entry(LoanEntryKind.Payment, 1000m, new DateTime(2026, 2, 1), 0m, "LNE-00002"));
        var unpaid = DataWith(loan, Entry(LoanEntryKind.Borrowed, 1000m, new DateTime(2026, 1, 1)));

        Assert.True(LoanBalances.IsPaidOff(paid, loan));
        Assert.False(LoanBalances.IsPaidOff(unpaid, loan));
    }

    [Fact]
    public void NextLoanIds_CountUp()
    {
        var generator = new IdGenerator(new CompanyData());

        Assert.Equal("LOAN-00001", generator.NextLoanId());
        Assert.Equal("LOAN-00002", generator.NextLoanId());
        Assert.Equal("LNE-00001", generator.NextLoanEntryId());
    }

    [Fact]
    public void Json_OldFileWithoutLoans_LoadsEmpty()
    {
        var data = JsonSerializer.Deserialize<CompanyData>("{}", FileService.JsonOptions);

        Assert.NotNull(data);
        Assert.Empty(data.Loans);
        Assert.Empty(data.LoanEntries);
    }

    [Fact]
    public void Json_RoundTripsKindAsText()
    {
        var entry = Entry(LoanEntryKind.Payment, 75m, new DateTime(2026, 5, 5), 5m);

        var json = JsonSerializer.Serialize(entry, FileService.JsonOptions);
        var back = JsonSerializer.Deserialize<LoanEntry>(json, FileService.JsonOptions);

        Assert.Contains("\"kind\": \"Payment\"", json);
        Assert.Equal(LoanEntryKind.Payment, back!.Kind);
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
