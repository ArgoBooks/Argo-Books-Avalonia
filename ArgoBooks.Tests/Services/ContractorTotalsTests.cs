using System.Net;
using System.Reflection;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Contractors;
using Xunit;

namespace ArgoBooks.Tests.Services;

[Collection("ExchangeRateSingleton")]
public class ContractorTotalsTests
{
    private static CompanyData Company(string country = "Canada")
    {
        var data = new CompanyData();
        data.Settings.Company.Country = country;
        data.Suppliers.Add(new Supplier { Id = "SUP-001", Name = "Pat Painter", IsContractor = true });
        data.Suppliers.Add(new Supplier { Id = "SUP-002", Name = "Office Mart" });
        return data;
    }

    private static Expense Paid(string id, DateTime date, decimal total, decimal tax = 0m, string supplier = "SUP-001",
        string currency = "CAD", PaymentMethod method = PaymentMethod.Check) => new()
    {
        Id = id, Date = date, SupplierId = supplier, Total = total, TaxAmount = tax, OriginalCurrency = currency,
        TotalUSD = total, PaymentMethod = method
    };

    private static ContractorTotal Row(CompanyData data, int year = 2026) =>
        Assert.Single(ContractorTotals.ForYear(data, year));

    [Fact]
    public void PaidPreTaxAmounts_InTheYear()
    {
        var data = Company();
        data.Expenses.Add(Paid("E1", new DateTime(2026, 3, 1), 1130m, 130m));
        data.Expenses.Add(Paid("E2", new DateTime(2026, 5, 1), 565m, 65m));
        data.Expenses.Add(Paid("E3", new DateTime(2025, 5, 1), 900m));
        data.Expenses.Add(Paid("E4", new DateTime(2026, 5, 1), 700m, supplier: "SUP-002"));

        Assert.Equal(1500m, Row(data).Amount);
    }

    [Fact]
    public void Bill_CountsInTheYearItWasPaid()
    {
        var data = Company();
        var bill = Paid("E1", new DateTime(2025, 12, 20), 400m);
        bill.DueDate = new DateTime(2026, 1, 19);
        bill.PaidDate = new DateTime(2026, 1, 10);
        var unpaid = Paid("E2", new DateTime(2026, 2, 1), 250m);
        unpaid.DueDate = new DateTime(2026, 3, 1);
        data.Expenses.Add(bill);
        data.Expenses.Add(unpaid);

        Assert.Equal(400m, Row(data, 2026).Amount);
        Assert.Empty(ContractorTotals.ForYear(data, 2025));
    }

    [Fact]
    public void SupplierCredit_LowersTheTotal()
    {
        var data = Company();
        data.Expenses.Add(Paid("E1", new DateTime(2026, 3, 1), 800m));
        data.Expenses.Add(Paid("E2", new DateTime(2026, 4, 1), -300m));

        Assert.Equal(500m, Row(data).Amount);
    }

    [Fact]
    public void PayrollExpenses_AreLeftOut()
    {
        var data = Company();
        data.Expenses.Add(Paid("E1", new DateTime(2026, 3, 1), 800m));
        data.Expenses.Add(Paid("E2", new DateTime(2026, 4, 1), 300m));
        data.PayRuns.Add(new PayRun { Lines = [new PayRunLine { ExpenseId = "E2" }] });

        Assert.Equal(800m, Row(data).Amount);
    }

    [Fact]
    public void Us_LeavesOutCardAndPaymentAppPayments()
    {
        var data = Company("United States");
        data.Expenses.Add(Paid("E1", new DateTime(2026, 3, 1), 1000m, currency: "USD", method: PaymentMethod.Check));
        data.Expenses.Add(Paid("E2", new DateTime(2026, 3, 2), 500m, currency: "USD", method: PaymentMethod.CreditCard));
        data.Expenses.Add(Paid("E3", new DateTime(2026, 3, 3), 300m, currency: "USD", method: PaymentMethod.PayPal));

        Assert.Equal(1000m, Row(data).Amount);
    }

    [Fact]
    public void ForeignPaymentWithoutARate_IsPendingNotCounted()
    {
        var data = Company();
        data.Expenses.Add(Paid("E1", new DateTime(2026, 3, 1), 400m, currency: "USD"));

        var priorRates = RatesInstance.GetValue(null);
        RatesInstance.SetValue(null, new ExchangeRateService(new NoDiskPlatform(), new HttpClient(new NoRatesHandler())));
        try
        {
            var row = Row(data);

            Assert.Equal(1, row.PendingPayments);
            Assert.Equal(0m, row.Amount);
        }
        finally
        {
            RatesInstance.SetValue(null, priorRates);
        }
    }

    [Fact]
    public void SavedAmount_RoundTrips()
    {
        var data = Company();

        ContractorTotals.SaveAmount(data, "SUP-001", 2026, 750m);
        Assert.Equal(750m, ContractorTotals.SavedAmount(data, "SUP-001", 2026));
        Assert.Equal(0m, Row(data).Amount);

        ContractorTotals.SaveAmount(data, "SUP-001", 2026, null);
        Assert.Null(ContractorTotals.SavedAmount(data, "SUP-001", 2026));
        Assert.Empty(data.ContractorSlipAmounts);
    }

    [Fact]
    public void Years_NewestFirst()
    {
        var data = Company();
        data.Expenses.Add(Paid("E1", new DateTime(2024, 3, 1), 100m));
        data.Expenses.Add(Paid("E2", new DateTime(2026, 3, 1), 100m));

        Assert.Equal([2026, 2024], ContractorTotals.Years(data));
    }

    private static readonly PropertyInfo RatesInstance =
        typeof(ExchangeRateService).GetProperty(nameof(ExchangeRateService.Instance), BindingFlags.Public | BindingFlags.Static)!;

    private sealed class NoRatesHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{ "success": true, "base": "USD", "rates": {} }""", Encoding.UTF8, "application/json")
            });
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
