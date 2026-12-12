using System.Net;
using System.Reflection;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// Money the owner puts in or takes out is cash and owner's equity on the reports, never income or an expense.
/// </summary>
[Collection("ExchangeRateSingleton")]
public class OwnerMoneyReportTests
{
    private static readonly ReportFilters Year2026 = new()
    {
        StartDate = new DateTime(2026, 1, 1),
        EndDate = new DateTime(2026, 12, 31)
    };

    private static OwnerMoneyEntry Entry(string id, OwnerMoneyDirection direction, decimal amount, DateTime date,
        string currency = "USD", string description = "") => new()
    {
        Id = id, Direction = direction, Amount = amount, Date = date, Currency = currency, Description = description
    };

    private static AccountingTableData Report(CompanyData data, AccountingReportType type) =>
        new AccountingReportDataService(data, Year2026).GetReportData(type);

    private static decimal Amount(AccountingTableData table, string label, int column = 0) =>
        ParseAmount(table.Rows.Single(r => r.Label == label).Values[column]);

    // Formatted amounts show a negative in parentheses.
    private static decimal ParseAmount(string formatted)
    {
        var value = decimal.Parse(new string(formatted.Where(c => char.IsDigit(c) || c == '.').ToArray()),
            System.Globalization.CultureInfo.InvariantCulture);
        return formatted.StartsWith('(') ? -value : value;
    }

    [Fact]
    public void BalanceSheet_CashAndEquityIncludeOwnerMoney()
    {
        var data = new CompanyData();
        data.OwnerMoney.Add(Entry("OWN-00001", OwnerMoneyDirection.In, 1000m, new DateTime(2026, 2, 1)));
        data.OwnerMoney.Add(Entry("OWN-00002", OwnerMoneyDirection.Out, 300m, new DateTime(2026, 3, 1)));

        var sheet = Report(data, AccountingReportType.BalanceSheet);

        Assert.Equal(700m, Amount(sheet, "Cash (Estimated)"));
        Assert.Equal(1000m, Amount(sheet, "Owner Contributions"));
        Assert.Equal(-300m, Amount(sheet, "Owner Draws"));
        Assert.Equal(0m, Amount(sheet, "Owner's Equity"));
        Assert.Equal(Amount(sheet, "TOTAL ASSETS"), Amount(sheet, "TOTAL LIABILITIES & EQUITY"));
    }

    [Fact]
    public void BalanceSheet_SkipsEntriesBeforeTheOpeningBalance()
    {
        var data = new CompanyData();
        data.Settings.OpeningBalance = new OpeningBalance { Amount = 5000m, Currency = "USD", Date = new DateTime(2026, 6, 1) };
        data.OwnerMoney.Add(Entry("OWN-00001", OwnerMoneyDirection.In, 1000m, new DateTime(2026, 5, 1)));
        data.OwnerMoney.Add(Entry("OWN-00002", OwnerMoneyDirection.In, 200m, new DateTime(2026, 7, 1)));

        var sheet = Report(data, AccountingReportType.BalanceSheet);

        Assert.Equal(5200m, Amount(sheet, "Cash (Estimated)"));
        Assert.Equal(200m, Amount(sheet, "Owner Contributions"));
    }

    [Fact]
    public void BalanceSheet_CountsAnEntryOnTheOpeningBalanceDate()
    {
        var data = new CompanyData();
        data.Settings.OpeningBalance = new OpeningBalance { Amount = 5000m, Currency = "USD", Date = new DateTime(2026, 6, 1) };
        data.OwnerMoney.Add(Entry("OWN-00001", OwnerMoneyDirection.In, 300m, new DateTime(2026, 6, 1)));

        var sheet = Report(data, AccountingReportType.BalanceSheet);

        Assert.Equal(5300m, Amount(sheet, "Cash (Estimated)"));
        Assert.Equal(300m, Amount(sheet, "Owner Contributions"));
    }

    [Fact]
    public void BalanceSheet_OwnerRows_AreNotPendingJustBecauseOtherCashIs()
    {
        var data = new CompanyData();
        data.Settings.OpeningBalance = new OpeningBalance { Amount = 5000m, Currency = "EUR", Date = new DateTime(2026, 1, 1) };
        data.OwnerMoney.Add(Entry("OWN-00001", OwnerMoneyDirection.In, 1000m, new DateTime(2026, 2, 1)));
        data.OwnerMoney.Add(Entry("OWN-00002", OwnerMoneyDirection.Out, 300m, new DateTime(2026, 3, 1)));

        var prior = SetInstance(new ExchangeRateService(new NoDiskPlatform(), new HttpClient(new FailingHandler())));
        try
        {
            var sheet = Report(data, AccountingReportType.BalanceSheet);

            Assert.Equal("Pending", sheet.Rows.Single(r => r.Label == "Cash (Estimated)").Values[0]);
            Assert.Equal(1000m, Amount(sheet, "Owner Contributions"));
            Assert.Equal(-300m, Amount(sheet, "Owner Draws"));
        }
        finally
        {
            SetInstance(prior);
        }
    }

    [Fact]
    public void BalanceSheet_EntryWithoutARate_IsPending()
    {
        var data = new CompanyData();
        data.OwnerMoney.Add(Entry("OWN-00001", OwnerMoneyDirection.In, 100m, new DateTime(2026, 3, 1), currency: "EUR"));

        var prior = SetInstance(new ExchangeRateService(new NoDiskPlatform(), new HttpClient(new FailingHandler())));
        try
        {
            var sheet = Report(data, AccountingReportType.BalanceSheet);

            Assert.Equal("Pending", sheet.Rows.Single(r => r.Label == "Cash (Estimated)").Values[0]);
            Assert.Equal("Pending", sheet.Rows.Single(r => r.Label == "Owner Contributions").Values[0]);
        }
        finally
        {
            SetInstance(prior);
        }
    }

    [Fact]
    public void BalanceSheet_NoOwnerMoney_HasNoOwnerRows()
    {
        var sheet = Report(new CompanyData(), AccountingReportType.BalanceSheet);

        Assert.DoesNotContain(sheet.Rows, r => r.Label == "Owner Contributions");
        Assert.DoesNotContain(sheet.Rows, r => r.Label == "Owner Draws");
    }

    [Fact]
    public void CashFlow_SignsFollowDirection()
    {
        var data = new CompanyData();
        data.OwnerMoney.Add(Entry("OWN-00001", OwnerMoneyDirection.In, 800m, new DateTime(2026, 4, 1)));
        data.OwnerMoney.Add(Entry("OWN-00002", OwnerMoneyDirection.Out, 250m, new DateTime(2026, 9, 1)));

        var table = Report(data, AccountingReportType.CashFlowStatement);

        Assert.Contains(table.Rows, r => r.Label == "FINANCING ACTIVITIES");
        Assert.Equal(800m, Amount(table, "Owner Contributions"));
        Assert.Equal(-250m, Amount(table, "Owner Draws"));
        Assert.Equal(550m, Amount(table, "Net Cash from Financing Activities"));
        Assert.Equal(550m, Amount(table, "NET CHANGE IN CASH"));
    }

    [Fact]
    public void CashFlow_OutsideTheRange_HasNoFinancingSection()
    {
        var data = new CompanyData();
        data.OwnerMoney.Add(Entry("OWN-00001", OwnerMoneyDirection.In, 800m, new DateTime(2025, 12, 31)));
        data.OwnerMoney.Add(Entry("OWN-00002", OwnerMoneyDirection.Out, 250m, new DateTime(2027, 1, 1)));

        var table = Report(data, AccountingReportType.CashFlowStatement);

        Assert.DoesNotContain(table.Rows, r => r.Label == "FINANCING ACTIVITIES");
        Assert.Equal(0m, Amount(table, "NET CHANGE IN CASH"));
    }

    [Fact]
    public void TrialBalance_StillBalances()
    {
        var data = new CompanyData();
        data.OwnerMoney.Add(Entry("OWN-00001", OwnerMoneyDirection.In, 1000m, new DateTime(2026, 2, 1)));
        data.OwnerMoney.Add(Entry("OWN-00002", OwnerMoneyDirection.Out, 300m, new DateTime(2026, 3, 1)));
        data.Revenues.Add(new Revenue
        {
            Id = "REV-1", Date = new DateTime(2026, 4, 1), OriginalCurrency = "USD",
            Subtotal = 400m, Total = 400m, Amount = 400m, PaymentStatus = RevenuePaymentStatus.Paid
        });

        var table = Report(data, AccountingReportType.TrialBalance);

        Assert.Equal(1000m, Amount(table, "Owner Contributions", 1));
        Assert.Equal(300m, Amount(table, "Owner Draws", 0));
        Assert.Equal(Amount(table, "TOTAL", 0), Amount(table, "TOTAL", 1));
        Assert.Equal(1400m, Amount(table, "TOTAL", 0));
    }

    [Fact]
    public void IncomeStatement_IgnoresOwnerMoney()
    {
        var data = new CompanyData();
        data.OwnerMoney.Add(Entry("OWN-00001", OwnerMoneyDirection.In, 1000m, new DateTime(2026, 2, 1)));

        var statement = Report(data, AccountingReportType.IncomeStatement);

        Assert.Equal(0m, ParseAmount(statement.Rows.Single(r => r.RowType == AccountingRowType.GrandTotalRow).Values[0]));
        Assert.DoesNotContain(statement.Rows, r => r.Label.StartsWith("Owner", StringComparison.Ordinal));
    }

    [Fact]
    public void GeneralLedger_ListsOwnerGroups()
    {
        var data = new CompanyData();
        data.OwnerMoney.Add(Entry("OWN-00001", OwnerMoneyDirection.In, 1000m, new DateTime(2026, 2, 1), description: "Transfer from savings"));
        data.OwnerMoney.Add(Entry("OWN-00002", OwnerMoneyDirection.Out, 300m, new DateTime(2026, 3, 1), description: "Cash for myself"));
        data.OwnerMoney.Add(Entry("OWN-00003", OwnerMoneyDirection.In, 50m, new DateTime(2025, 12, 1)));

        var ledger = Report(data, AccountingReportType.GeneralLedger);

        var headers = ledger.Rows.Where(r => r.RowType == AccountingRowType.SectionHeader).Select(r => r.Label).ToList();
        Assert.Equal(["OWNER CONTRIBUTIONS", "OWNER DRAWS"], headers);

        var contribution = ledger.Rows.Single(r => r.Values.Count >= 5 && r.Values[1] == "OWN-00001");
        Assert.Equal("Transfer from savings", contribution.Values[0]);
        Assert.Equal("", contribution.Values[2]);
        Assert.Equal(1000m, ParseAmount(contribution.Values[3]));

        var draw = ledger.Rows.Single(r => r.Values.Count >= 5 && r.Values[1] == "OWN-00002");
        Assert.Equal(300m, ParseAmount(draw.Values[2]));
        Assert.Equal("", draw.Values[3]);

        Assert.DoesNotContain(ledger.Rows, r => r.Values.Count >= 5 && r.Values[1] == "OWN-00003");
    }

    [Fact]
    public void GeneralLedger_CategoryNamedLikeAnOwnerGroup_StaysApart()
    {
        var data = new CompanyData();
        data.Categories.Add(new Category { Id = "CAT-1", Name = "Owner Draws", Type = CategoryType.Expense });
        data.Products.Add(new Product { Id = "PRD-1", Name = "Draw", CategoryId = "CAT-1" });
        data.Expenses.Add(new Expense
        {
            Id = "EXP-1", Date = new DateTime(2026, 2, 1), OriginalCurrency = "USD", Total = 120m, Amount = 120m,
            LineItems = [new LineItem { ProductId = "PRD-1", Description = "Logged as an expense", Quantity = 1, UnitPrice = 120m }]
        });
        data.OwnerMoney.Add(Entry("OWN-00001", OwnerMoneyDirection.Out, 300m, new DateTime(2026, 3, 1)));

        var rows = Report(data, AccountingReportType.GeneralLedger).Rows;

        var headers = rows.Select((r, i) => (r, i)).Where(x => x.r.Label == "OWNER DRAWS").Select(x => x.i).ToList();
        Assert.Equal(2, headers.Count);
        var expenseGroup = rows.Skip(headers[0] + 1).TakeWhile(r => r.RowType == AccountingRowType.DataRow).ToList();
        var ownerGroup = rows.Skip(headers[1] + 1).TakeWhile(r => r.RowType == AccountingRowType.DataRow).ToList();

        var expense = Assert.Single(expenseGroup);
        Assert.Equal("EXP-1", expense.Values[1]);
        Assert.Equal(120m, ParseAmount(expense.Values[4]));
        var draw = Assert.Single(ownerGroup);
        Assert.Equal("OWN-00001", draw.Values[1]);
        Assert.Equal(300m, ParseAmount(draw.Values[4]));
    }

    [Fact]
    public void GeneralLedger_EntryWithoutARate_IsPending()
    {
        var data = new CompanyData();
        data.OwnerMoney.Add(Entry("OWN-00001", OwnerMoneyDirection.Out, 100m, new DateTime(2026, 3, 1), currency: "EUR"));

        var prior = SetInstance(new ExchangeRateService(new NoDiskPlatform(), new HttpClient(new FailingHandler())));
        try
        {
            var row = Report(data, AccountingReportType.GeneralLedger).Rows.Single(r => r.Values.Count >= 5 && r.Values[1] == "OWN-00001");

            Assert.Equal("Pending", row.Values[2]);
            Assert.Equal("", row.Values[3]);
            Assert.Equal("Pending", row.Values[4]);
        }
        finally
        {
            SetInstance(prior);
        }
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
