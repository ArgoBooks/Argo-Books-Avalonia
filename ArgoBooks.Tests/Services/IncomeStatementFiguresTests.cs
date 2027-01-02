using System.Net;
using System.Reflection;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>The Income Statement's figures, which the tax return summary reads in a named currency.</summary>
[Collection("ExchangeRateSingleton")]
public class IncomeStatementFiguresTests
{
    private static readonly DateTime Date1 = new(2024, 3, 10);
    private static readonly DateTime Date2 = new(2024, 9, 20);
    private static readonly DateTime EndDate = new(2024, 12, 31);

    private static ReportFilters Year(int year) => new() { StartDate = new DateTime(year, 1, 1), EndDate = new DateTime(year, 12, 31) };

    private static Revenue UsdRevenue(string id, DateTime date, decimal total) => new()
    {
        Id = id, Date = date, OriginalCurrency = "USD", Subtotal = total, Total = total, TotalUSD = total
    };

    private static Expense UsdExpense(string id, DateTime date, decimal total, string? productId) => new()
    {
        Id = id, Date = date, OriginalCurrency = "USD", Amount = total, Total = total, TotalUSD = total,
        LineItems = [new LineItem { ProductId = productId, Description = id, Quantity = 1, UnitPrice = total }]
    };

    private static ExchangeRateService? SetInstance(ExchangeRateService? service)
    {
        var prop = typeof(ExchangeRateService).GetProperty(nameof(ExchangeRateService.Instance), BindingFlags.Public | BindingFlags.Static)!;
        var prior = (ExchangeRateService?)prop.GetValue(null);
        prop.SetValue(null, service);
        return prior;
    }

    private static async Task<ExchangeRateService> SeededServiceAsync(params DateTime[] seedDates)
    {
        var service = new ExchangeRateService(new MockPlatformService(), new HttpClient(new DateRateHandler()));
        foreach (var d in seedDates)
            await service.GetExchangeRateAsync("USD", "CAD", d);
        return service;
    }

    private static decimal ParseAmount(string formatted)
    {
        var value = decimal.Parse(new string(formatted.Where(c => char.IsDigit(c) || c == '.').ToArray()),
            System.Globalization.CultureInfo.InvariantCulture);
        return formatted.StartsWith('(') ? -value : value;
    }

    [Fact]
    public void Figures_MatchTheIncomeStatement()
    {
        var prior = SetInstance(null);
        try
        {
            var data = new CompanyData();
            data.Settings.Localization.Currency = "USD";
            data.Categories.Add(new Category { Id = "CAT-A", Name = "Supplies" });
            data.Categories.Add(new Category { Id = "CAT-B", Name = "Rent" });
            data.Products.Add(new Product { Id = "P-A", Name = "Paper", CategoryId = "CAT-A" });
            data.Products.Add(new Product { Id = "P-B", Name = "Lease", CategoryId = "CAT-B" });
            data.Revenues.Add(UsdRevenue("R1", new DateTime(2026, 3, 1), 100m));
            data.Revenues.Add(UsdRevenue("R2", new DateTime(2026, 4, 1), 200m));
            data.Invoices.Add(new Invoice
            {
                Id = "INV-R", InvoiceNumber = "INV-R", CustomerId = "C1", OriginalCurrency = "USD",
                IssueDate = new DateTime(2026, 3, 1), Subtotal = 100m, Total = 100m, TotalUSD = 100m, Status = InvoiceStatus.Refunded
            });
            data.Payments.Add(new Payment { Id = "PAY-1", InvoiceId = "INV-R", OriginalCurrency = "USD", Date = new DateTime(2026, 3, 1), Amount = 100m, AmountUSD = 100m });
            data.Payments.Add(new Payment { Id = "PAY-2", InvoiceId = "INV-R", OriginalCurrency = "USD", Date = new DateTime(2026, 3, 5), Amount = -40m, AmountUSD = -40m, IsRefund = true });
            data.Expenses.Add(UsdExpense("E1", new DateTime(2026, 5, 1), 30m, "P-A"));
            data.Expenses.Add(UsdExpense("E2", new DateTime(2026, 5, 2), 20m, "P-B"));
            data.Expenses.Add(UsdExpense("E3", new DateTime(2026, 5, 3), 10m, null));
            data.PayRuns.Add(new PayRun
            {
                Id = "PR1", PayDate = new DateTime(2026, 6, 15), Status = PayRunStatus.Approved,
                Lines = [new PayRunLine { GrossPay = 1000m, CppEmployer = 50m }]
            });

            var service = new AccountingReportDataService(data, Year(2026));
            var report = service.GetReportData(AccountingReportType.IncomeStatement);
            var figures = service.IncomeStatementFiguresIn("USD");

            Assert.False(figures.NeedsRates);
            Assert.Equal(300m, figures.Sales);
            Assert.Equal(ParseAmount(report.Rows.Single(r => r.Label == "Total Revenue").Values[0]), figures.Sales - figures.Refunds);
            Assert.True(figures.Refunds > 0);
            Assert.Equal(ParseAmount(report.Rows.Single(r => r.Label == "NET INCOME").Values[0]), figures.NetIncome);
            Assert.Equal(30m, figures.ExpenseByCategoryId["CAT-A"]);
            Assert.Equal(20m, figures.ExpenseByCategoryId["CAT-B"]);
            Assert.Equal(10m, figures.ExpenseByCategoryId[""]);
            Assert.Equal(1000m, figures.Wages);
            Assert.Equal(50m, figures.EmployerContributions);
        }
        finally
        {
            SetInstance(prior);
        }
    }

    [Fact]
    public void RefundGivingBackTheProcessingFee_TakesTheSaleBeforeTaxAndTheFeeOffProfit()
    {
        var prior = SetInstance(null);
        try
        {
            var data = new CompanyData();
            data.Settings.Localization.Currency = "USD";
            data.Invoices.Add(new Invoice
            {
                Id = "INV-1", InvoiceNumber = "INV-1", CustomerId = "C1", OriginalCurrency = "USD", IssueDate = new DateTime(2026, 1, 20),
                Subtotal = 1000m, TaxAmount = 200m, Total = 1200m, TotalUSD = 1200m, Status = InvoiceStatus.Refunded
            });
            data.Revenues.Add(new Revenue
            {
                Id = "R1", InvoiceId = "INV-1", Date = new DateTime(2026, 1, 20), OriginalCurrency = "USD",
                Subtotal = 1000m, TaxAmount = 200m, Total = 1200m, TotalUSD = 1200m
            });
            data.Payments.Add(new Payment
            {
                Id = "PAY-1", InvoiceId = "INV-1", OriginalCurrency = "USD", Date = new DateTime(2026, 2, 10), Amount = 1236m, AmountUSD = 1236m, ProcessingFee = 36m
            });
            data.Payments.Add(new Payment
            {
                Id = "PAY-2", InvoiceId = "INV-1", OriginalCurrency = "USD", Date = new DateTime(2026, 5, 1), Amount = -1236m, AmountUSD = -1236m,
                IsRefund = true, RefundedFromPaymentId = "PAY-1"
            });

            var service = new AccountingReportDataService(data, Year(2026));
            var report = service.GetReportData(AccountingReportType.IncomeStatement);
            var figures = service.IncomeStatementFiguresIn("USD");

            Assert.Equal(1036m, figures.Refunds);
            Assert.Equal(1036m, Math.Abs(ParseAmount(report.Rows.Single(r => r.Label == "Refunds").Values[0])));
        }
        finally
        {
            SetInstance(prior);
        }
    }

    [Fact]
    public async Task MissingCadRate_NeedsRatesInsteadOfUsdFigures()
    {
        var prior = SetInstance(await SeededServiceAsync());
        try
        {
            var data = new CompanyData();
            data.Settings.Localization.Currency = "USD";
            data.Revenues.Add(UsdRevenue("R1", Date1, 100m));

            var figures = new AccountingReportDataService(data, Year(2024)).IncomeStatementFiguresIn("CAD");

            Assert.True(figures.NeedsRates);
            Assert.Equal("CAD", figures.Currency);
        }
        finally
        {
            SetInstance(prior);
        }
    }

    [Fact]
    public async Task CadFigures_ConvertAtEachDate()
    {
        var prior = SetInstance(await SeededServiceAsync(Date1, Date2, EndDate));
        try
        {
            var data = new CompanyData();
            data.Settings.Localization.Currency = "USD";
            data.Revenues.Add(UsdRevenue("R1", Date1, 100m));
            data.Revenues.Add(UsdRevenue("R2", Date2, 200m));

            var figures = new AccountingReportDataService(data, Year(2024)).IncomeStatementFiguresIn("CAD");

            Assert.False(figures.NeedsRates);
            Assert.Equal(100m * 1.40m + 200m * 1.30m, figures.Sales);
        }
        finally
        {
            SetInstance(prior);
        }
    }

    private sealed class DateRateHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var query = request.RequestUri?.Query ?? "";
            var rate = query.Contains(Date1.ToString("yyyy-MM-dd")) ? 1.40m
                : query.Contains(Date2.ToString("yyyy-MM-dd")) ? 1.30m
                : 1.0m;
            var payload = $$"""{ "success": true, "base": "USD", "rates": { "CAD": {{rate}} } }""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(payload, Encoding.UTF8, "application/json") });
        }
    }

    private sealed class MockPlatformService : IPlatformService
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
