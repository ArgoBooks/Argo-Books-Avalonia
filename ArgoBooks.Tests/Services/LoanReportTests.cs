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
/// A loan is a liability on the reports. Only its interest is an expense, and cash moves by the money borrowed and the principal repaid.
/// </summary>
[Collection("ExchangeRateSingleton")]
public class LoanReportTests
{
    private static readonly ReportFilters Year2026 = new()
    {
        StartDate = new DateTime(2026, 1, 1),
        EndDate = new DateTime(2026, 12, 31)
    };

    private static CompanyData Company()
    {
        var data = new CompanyData();
        data.Settings.Localization.Currency = "USD";
        return data;
    }

    private static Loan AddLoan(CompanyData data, LoanEntryKind kind, decimal amount, DateTime date, string currency = "USD")
    {
        var loan = new Loan { Name = "Truck loan", Currency = currency };
        LoanBook.CreateLoan(data, loan, new LoanEntry { Kind = kind, Amount = amount, Date = date, Description = "Loan" });
        return loan;
    }

    private static void AddPayment(CompanyData data, Loan loan, decimal amount, decimal interest, DateTime date) =>
        LoanBook.AddEntry(data, new LoanEntry { LoanId = loan.Id, Kind = LoanEntryKind.Payment, Amount = amount, Interest = interest, Date = date });

    private static CompanyData BorrowedAndRepaid()
    {
        var data = Company();
        var loan = AddLoan(data, LoanEntryKind.Borrowed, 10000m, new DateTime(2026, 2, 1));
        AddPayment(data, loan, 600m, 100m, new DateTime(2026, 3, 1));
        return data;
    }

    private static AccountingTableData Report(CompanyData data, AccountingReportType type) =>
        new AccountingReportDataService(data, Year2026).GetReportData(type);

    private static decimal Amount(AccountingTableData table, string label, int column = 0) =>
        ParseAmount(table.Rows.Single(r => r.Label == label).Values[column]);

    private static decimal ParseAmount(string formatted)
    {
        var value = decimal.Parse(new string(formatted.Where(c => char.IsDigit(c) || c == '.').ToArray()),
            System.Globalization.CultureInfo.InvariantCulture);
        return formatted.StartsWith('(') ? -value : value;
    }

    [Fact]
    public void BalanceSheet_LoanIsALiability_AndCashFollows()
    {
        var sheet = Report(BorrowedAndRepaid(), AccountingReportType.BalanceSheet);

        Assert.Equal(9400m, Amount(sheet, "Cash (Estimated)"));
        Assert.Equal(9500m, Amount(sheet, "Loans"));
        Assert.Equal(-100m, Amount(sheet, "Retained Earnings"));
        Assert.Equal(0m, Amount(sheet, "Owner's Equity"));
        Assert.Equal(Amount(sheet, "TOTAL ASSETS"), Amount(sheet, "TOTAL LIABILITIES & EQUITY"));
    }

    [Fact]
    public void BalanceSheet_OpeningLoanAddsNoCash()
    {
        var data = Company();
        AddLoan(data, LoanEntryKind.Opening, 20000m, new DateTime(2026, 1, 1));

        var sheet = Report(data, AccountingReportType.BalanceSheet);

        Assert.Equal(0m, Amount(sheet, "Cash (Estimated)"));
        Assert.Equal(20000m, Amount(sheet, "Loans"));
        Assert.Equal(-20000m, Amount(sheet, "Owner's Equity"));
    }

    [Fact]
    public void BalanceSheet_BorrowingBeforeTheOpeningBalance_IsNotCash()
    {
        var data = Company();
        data.Settings.OpeningBalance = new OpeningBalance { Amount = 5000m, Currency = "USD", Date = new DateTime(2026, 6, 1) };
        AddLoan(data, LoanEntryKind.Borrowed, 3000m, new DateTime(2026, 5, 1));

        var sheet = Report(data, AccountingReportType.BalanceSheet);

        Assert.Equal(5000m, Amount(sheet, "Cash (Estimated)"));
        Assert.Equal(3000m, Amount(sheet, "Loans"));
    }

    [Fact]
    public void BalanceSheet_LoanWithoutARate_IsPending()
    {
        var data = Company();
        AddLoan(data, LoanEntryKind.Borrowed, 1000m, new DateTime(2026, 2, 1), "EUR");

        var prior = SetInstance(new ExchangeRateService(new NoDiskPlatform(), new HttpClient(new FailingHandler())));
        try
        {
            var sheet = Report(data, AccountingReportType.BalanceSheet);

            Assert.Equal("Pending", sheet.Rows.Single(r => r.Label == "Loans").Values[0]);
        }
        finally
        {
            SetInstance(prior);
        }
    }

    [Fact]
    public void BalanceSheet_NoLoans_HasNoLoansRow()
    {
        var sheet = Report(Company(), AccountingReportType.BalanceSheet);

        Assert.DoesNotContain(sheet.Rows, r => r.Label == "Loans");
    }

    [Fact]
    public void CashFlow_FinancingShowsLoans()
    {
        var table = Report(BorrowedAndRepaid(), AccountingReportType.CashFlowStatement);

        Assert.Equal(10000m, Amount(table, "Loans Received"));
        Assert.Equal(-500m, Amount(table, "Loan Principal Repaid"));
        Assert.Equal(9500m, Amount(table, "Net Cash from Financing Activities"));
        Assert.Equal(9400m, Amount(table, "NET CHANGE IN CASH"));
    }

    [Fact]
    public void IncomeStatement_CountsOnlyTheInterest()
    {
        var statement = Report(BorrowedAndRepaid(), AccountingReportType.IncomeStatement);

        Assert.Equal(100m, Amount(statement, "Loan Interest"));
        Assert.Equal(-100m, ParseAmount(statement.Rows.Single(r => r.RowType == AccountingRowType.GrandTotalRow).Values[0]));
    }

    [Fact]
    public void TrialBalance_StillBalances_WithLoans()
    {
        var table = Report(BorrowedAndRepaid(), AccountingReportType.TrialBalance);

        Assert.Equal(9500m, Amount(table, "Loans", 1));
        Assert.Equal(Amount(table, "TOTAL", 0), Amount(table, "TOTAL", 1));
    }

    [Fact]
    public void GeneralLedger_ListsTheLoansGroup()
    {
        var data = BorrowedAndRepaid();
        AddLoan(data, LoanEntryKind.Opening, 2000m, new DateTime(2026, 1, 1));
        data.Categories.Add(new Category { Id = "CAT-X", Name = "Loans", Type = CategoryType.Expense });
        data.Products.Add(new Product { Id = "PRD-X", Name = "Fee", CategoryId = "CAT-X" });
        data.Expenses.Add(new Expense
        {
            Id = "EXP-X", Date = new DateTime(2026, 4, 1), OriginalCurrency = "USD", Total = 40m, Amount = 40m,
            LineItems = [new LineItem { ProductId = "PRD-X", Description = "Bank fee", Quantity = 1, UnitPrice = 40m }]
        });

        var rows = Report(data, AccountingReportType.GeneralLedger).Rows;

        var headers = rows.Select((r, i) => (r, i)).Where(x => x.r.Label == "LOANS").Select(x => x.i).ToList();
        Assert.Equal(2, headers.Count);
        var categoryGroup = rows.Skip(headers[0] + 1).TakeWhile(r => r.RowType == AccountingRowType.DataRow).ToList();
        var loanGroup = rows.Skip(headers[1] + 1).TakeWhile(r => r.RowType == AccountingRowType.DataRow).ToList();

        Assert.Equal("EXP-X", Assert.Single(categoryGroup).Values[1]);
        Assert.Equal(2, loanGroup.Count);
        var borrowed = loanGroup.Single(r => r.Values[3] != "");
        Assert.Equal(10000m, ParseAmount(borrowed.Values[3]));
        var payment = loanGroup.Single(r => r.Values[2] != "");
        Assert.Equal(500m, ParseAmount(payment.Values[2]));
        Assert.DoesNotContain(loanGroup, r => r.Values[0].Contains("Opening", StringComparison.Ordinal));
    }

    private static OwnerMoneyEntry OwnerIn(decimal amount) => new()
    {
        Id = "OWN-00001", Direction = OwnerMoneyDirection.In, Amount = amount, Date = new DateTime(2026, 2, 1), Currency = "USD"
    };

    [Fact]
    public void CashFlow_OwnerMoneyOnly_HasNoLoanRows()
    {
        var data = Company();
        data.OwnerMoney.Add(OwnerIn(1000m));

        var table = Report(data, AccountingReportType.CashFlowStatement);

        Assert.Equal(1000m, Amount(table, "Owner Contributions"));
        Assert.DoesNotContain(table.Rows, r => r.Label is "Loans Received" or "Loan Principal Repaid");
    }

    [Fact]
    public void CashFlow_LoansOnly_HasNoOwnerRows()
    {
        var table = Report(BorrowedAndRepaid(), AccountingReportType.CashFlowStatement);

        Assert.DoesNotContain(table.Rows, r => r.Label is "Owner Contributions" or "Owner Draws");
    }

    [Fact]
    public void CashFlow_OwnerRowsAreNotPendingBecauseOfALoan()
    {
        var data = Company();
        data.OwnerMoney.Add(OwnerIn(1000m));
        AddLoan(data, LoanEntryKind.Borrowed, 1000m, new DateTime(2026, 2, 1), "EUR");

        var prior = SetInstance(new ExchangeRateService(new NoDiskPlatform(), new HttpClient(new FailingHandler())));
        try
        {
            var table = Report(data, AccountingReportType.CashFlowStatement);

            Assert.Equal(1000m, Amount(table, "Owner Contributions"));
            Assert.Equal("Pending", table.Rows.Single(r => r.Label == "Loans Received").Values[0]);
            Assert.Equal("Pending", table.Rows.Single(r => r.Label == "Loan Principal Repaid").Values[0]);
            Assert.Equal("Pending", table.Rows.Single(r => r.Label == "Net Cash from Financing Activities").Values[0]);
        }
        finally
        {
            SetInstance(prior);
        }
    }

    [Fact]
    public void GeneralLedger_InterestOnlyPayment_HasNoLoansRow()
    {
        var data = Company();
        var loan = AddLoan(data, LoanEntryKind.Borrowed, 10000m, new DateTime(2026, 2, 1));
        AddPayment(data, loan, 100m, 100m, new DateTime(2026, 3, 1));

        var rows = Report(data, AccountingReportType.GeneralLedger).Rows;

        var start = rows.FindIndex(r => r.Label == "LOANS");
        var group = rows.Skip(start + 1).TakeWhile(r => r.RowType == AccountingRowType.DataRow).ToList();
        Assert.Single(group);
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
