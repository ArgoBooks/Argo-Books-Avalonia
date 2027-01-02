using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Services.Sync;
using ArgoBooks.Services;
using ArgoBooks.Shared.Sync.V2;
using ArgoBooks.Tests.Services.SalesTax;
using ArgoBooks.Tests.ViewModels;
using ArgoBooks.ViewModels;
using ArgoBooks.ViewModels.Dashboard;
using Xunit;

namespace ArgoBooks.Tests.Mobile.V2;

/// <summary>Every figure the phone shows is the figure the desktop shows on its dashboard, Sales Tax page and reports.</summary>
public class SnapshotBuilderV2FigureTests : ModalViewModelTestBase, IDisposable
{
    private static readonly (string Key, string Preset)[] Periods =
    [
        (SnapPeriodKeys.ThisMonth, DatePresetNames.ThisMonth),
        (SnapPeriodKeys.LastMonth, DatePresetNames.LastMonth),
        (SnapPeriodKeys.ThisQuarter, DatePresetNames.ThisQuarter),
        (SnapPeriodKeys.ThisYear, DatePresetNames.YearToDate),
        (SnapPeriodKeys.LastYear, DatePresetNames.LastYear),
        (SnapPeriodKeys.Last12Months, DatePresetNames.Last365Days)
    ];

    private readonly Func<SalesTaxRulesUpdateService> _priorUpdater = SalesTaxRulesUpdateService.Updater;

    public SnapshotBuilderV2FigureTests() => UseNoExchangeRates();

    void IDisposable.Dispose()
    {
        SalesTaxRulesUpdateService.Updater = _priorUpdater;
        Dispose();
    }

    #region The hand-built company

    private static DateTime Today => DateTime.Today;
    private static DateTime MonthStart => new(Today.Year, Today.Month, 1);
    private static DateTime LastMonthDay => MonthStart.AddMonths(-1).AddDays(4);
    private static DateTime LastYearDay => new(Today.Year - 1, 6, 15);

    /// <summary>A Canadian dollar company priced at 1.25 this month, 1.50 last month, 1.20 last June and 1.40 otherwise, with a euro expense still waiting for its rate.</summary>
    private static CompanyData HandBuilt()
    {
        var data = new CompanyData();
        data.Settings.Localization.Currency = "CAD";
        data.Settings.Company.Name = "Hand Built Co";
        data.Settings.Company.Country = "Canada";
        data.Settings.Company.ProvinceState = "ON";

        data.Customers.Add(new Customer { Id = "CUS-1", Name = "Acme" });
        data.Suppliers.Add(new Supplier { Id = "SUP-1", Name = "Paper Co" });
        data.Categories.Add(new Category { Id = "CAT-1", Name = "Office supplies", Type = CategoryType.Expense });
        data.Products.Add(new Product { Id = "PRD-1", Name = "Copy paper", CategoryId = "CAT-1", Type = CategoryType.Expense });

        data.Revenues.Add(new Revenue
        {
            Id = "REV-1", Date = MonthStart, CustomerId = "CUS-1", OriginalCurrency = "USD", Amount = 100m, TaxAmount = 10m, Total = 110m,
            TotalUSD = 110m, Description = "Consulting"
        });
        data.Revenues.Add(new Revenue
        {
            Id = "REV-2", Date = MonthStart, CustomerId = "CUS-1", OriginalCurrency = "CAD", Amount = 50m, Total = 50m, TotalUSD = 40m,
            Description = "Workshop"
        });
        data.Revenues.Add(new Revenue
        {
            Id = "REV-3", Date = LastYearDay, OriginalCurrency = "USD", Amount = 200m, Total = 200m, TotalUSD = 200m, Description = "Old sale"
        });

        data.Expenses.Add(new Expense
        {
            Id = "EXP-1", Date = LastMonthDay, SupplierId = "SUP-1", OriginalCurrency = "USD", Amount = 50m, TaxAmount = 5m, Total = 55m,
            TotalUSD = 55m, Description = "Toner"
        });
        data.Expenses.Add(new Expense
        {
            Id = "EXP-2", Date = MonthStart, SupplierId = "SUP-1", OriginalCurrency = "CAD", Amount = 20m, Total = 20m, TotalUSD = 16m,
            PaymentMethod = PaymentMethod.CreditCard,
            LineItems = [new LineItem { ProductId = "PRD-1", Description = "Copy paper", Quantity = 2m, UnitPrice = 10m }]
        });
        data.Expenses.Add(new Expense
        {
            Id = "EXP-3", Date = LastYearDay, OriginalCurrency = "EUR", Amount = 30m, Total = 30m, IsPendingConversion = true,
            Description = "Conference"
        });
        data.Expenses.Add(new Expense
        {
            Id = "EXP-4", Date = LastYearDay, SupplierId = "SUP-1", OriginalCurrency = "CAD", Amount = 70m, Total = 70m, TotalUSD = 58.33m,
            DueDate = Today.AddDays(-5), Description = "Paper on account"
        });

        data.Invoices.Add(new Invoice
        {
            Id = "INV-1", InvoiceNumber = "INV-1", CustomerId = "CUS-1", IssueDate = LastYearDay.AddDays(10), DueDate = Today.AddDays(-10),
            Status = InvoiceStatus.Sent, OriginalCurrency = "CAD", Subtotal = 280m, Total = 280m, TotalUSD = 200m, Balance = 280m, BalanceUSD = 200m
        });
        data.Invoices.Add(new Invoice
        {
            Id = "INV-2", InvoiceNumber = "INV-2", CustomerId = "CUS-1", IssueDate = MonthStart, DueDate = Today.AddDays(20),
            Status = InvoiceStatus.Partial, OriginalCurrency = "USD", Subtotal = 100m, Total = 100m, TotalUSD = 100m, AmountPaid = 40m,
            Balance = 60m, BalanceUSD = 60m
        });
        data.Invoices.Add(new Invoice
        {
            Id = "INV-3", InvoiceNumber = "INV-3", CustomerId = "CUS-1", IssueDate = Today, DueDate = Today.AddDays(30),
            Status = InvoiceStatus.Draft, OriginalCurrency = "CAD", Subtotal = 80m, Total = 80m, TotalUSD = 57.14m, Balance = 80m, BalanceUSD = 57.14m
        });
        data.Payments.Add(new Payment
        {
            Id = "PAY-1", InvoiceId = "INV-2", CustomerId = "CUS-1", Date = MonthStart, OriginalCurrency = "USD", Amount = 40m, AmountUSD = 40m,
            PaymentMethod = PaymentMethod.BankTransfer
        });
        return data;
    }

    private static void UseHandBuiltRates(CompanyData data) =>
        SnapshotV2TestSupport.UseRates("CAD", new[] { (MonthStart, 1.25m), (LastMonthDay, 1.50m), (LastYearDay, 1.20m) }
            .Concat(SnapshotV2TestSupport.DaysToPrice(data).Select(d => (d, 1.40m))));

    private PhoneSnapshot BuildHandBuilt(out CompanyData data, out SalesTaxRulesService rules)
    {
        data = HandBuilt();
        rules = SalesTaxTestRules.Service("CA");
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(data));
        UseHandBuiltRates(data);
        return SnapshotBuilderV2.Build(data, SnapshotV2TestSupport.Context(rules));
    }

    [Fact]
    public void HandBuilt_PeriodsConvertEachRecordAtItsOwnDate()
    {
        var snapshot = BuildHandBuilt(out _, out _);

        var thisMonth = Period(snapshot, SnapPeriodKeys.ThisMonth);
        Assert.Equal((187.50m, false, 20m, false), (thisMonth.Revenue, thisMonth.RevenuePending, thisMonth.Expenses, thisMonth.ExpensesPending));

        var lastYear = Period(snapshot, SnapPeriodKeys.LastYear);
        Assert.Equal((240m, false), (lastYear.Revenue, lastYear.RevenuePending));
        Assert.True(lastYear.ExpensesPending);
        Assert.True(lastYear.NetProfitPending);

        var cashFlow = snapshot.Figures.CashFlow;
        Assert.Equal(24, cashFlow.Count);
        Assert.Equal(MonthStart.ToString("yyyy-MM", CultureInfo.InvariantCulture), cashFlow[^1].Month);
        Assert.Equal((thisMonth.Revenue, thisMonth.Expenses), (cashFlow[^1].MoneyIn, cashFlow[^1].MoneyOut));
    }

    [Fact]
    public void HandBuilt_ReceivablesPayablesAndBalances_AreInTheCompanyCurrency()
    {
        var snapshot = BuildHandBuilt(out _, out _);

        var receivables = snapshot.Figures.Receivables;
        Assert.Equal((355m, 2, 280m, 1, false), (receivables.Outstanding, receivables.OutstandingCount, receivables.Overdue, receivables.OverdueCount, receivables.Pending));
        Assert.Equal((75m, 280m, 0m, 0m, 0m, 355m),
            (receivables.Aging.Current, receivables.Aging.Days1To30, receivables.Aging.Days31To60, receivables.Aging.Days61To90, receivables.Aging.Over90, receivables.Aging.Total));

        var payables = snapshot.Figures.Payables;
        Assert.Equal((70m, 1, 70m, 1, false), (payables.Outstanding, payables.OutstandingCount, payables.Overdue, payables.OverdueCount, payables.Pending));

        var customer = Assert.Single(snapshot.Lists.Customers);
        Assert.Equal((355m, 280m, 2, 187.50m, false), (customer.Balance, customer.Overdue, customer.OpenInvoiceCount, customer.LifetimeSales, customer.Pending));

        var supplier = Assert.Single(snapshot.Lists.Suppliers);
        Assert.Equal((172.50m, 70m, false), (supplier.TotalSpent, supplier.Owed, supplier.Pending));
        Assert.Equal(("EXP-2", "PRD-1", "CAT-1", "Office supplies", "CreditCard", "CAD"),
            (supplier.Defaults!.TransactionId, supplier.Defaults.ProductId, supplier.Defaults.CategoryId, supplier.Defaults.CategoryName,
                supplier.Defaults.PaymentMethod, supplier.Defaults.Currency));
    }

    [Fact]
    public void HandBuilt_RowsShowTheCompanyCurrencyAtTheirOwnRate_OrTheirOwnCurrencyWhileWaiting()
    {
        var snapshot = BuildHandBuilt(out _, out _);

        var sale = Assert.Single(snapshot.Lists.Transactions, t => t.Id == "REV-1");
        Assert.Equal((137.50m, 12.50m, 125m, "USD", 110m, false, SnapTransactionKind.Revenue, "Acme"),
            (sale.Total, sale.Tax, sale.Subtotal, sale.Currency, sale.OriginalTotal, sale.Pending, sale.Kind, sale.CounterpartyName));

        var waiting = Assert.Single(snapshot.Lists.Transactions, t => t.Id == "EXP-3");
        Assert.Equal((30m, "EUR", true), (waiting.Total, waiting.Currency, waiting.Pending));

        var paper = Assert.Single(snapshot.Lists.Transactions, t => t.Id == "EXP-2");
        Assert.Equal(("CAT-1", "Office supplies", "Copy paper"), (paper.CategoryId, paper.CategoryName, Assert.Single(paper.Lines).ProductName));

        var bill = Assert.Single(snapshot.Lists.Transactions, t => t.Id == "EXP-4");
        Assert.Equal((true, false, DateOnly.FromDateTime(Today.AddDays(-5))), (bill.IsBill, bill.IsPaid, bill.DueDate));

        var partPaid = Assert.Single(snapshot.Lists.Invoices, i => i.Id == "INV-2");
        Assert.Equal((125m, 75m, 50m, 60m, "USD", false, true), (partPaid.Total, partPaid.Balance, partPaid.AmountPaid, partPaid.OriginalBalance,
            partPaid.Currency, partPaid.IsOverdue, partPaid.IsOpen));
        Assert.Equal(50m, Assert.Single(partPaid.Payments).Amount);

        var late = Assert.Single(snapshot.Lists.Invoices, i => i.Id == "INV-1");
        Assert.Equal((280m, 280m, true), (late.Total, late.Balance, late.IsOverdue));

        var draft = Assert.Single(snapshot.Lists.Invoices, i => i.Id == "INV-3");
        Assert.Equal((true, false), (draft.IsDraft, draft.IsOpen));
    }

    [Fact]
    public void HandBuilt_AgingMatchesTheReceivablesAgingReport()
    {
        var snapshot = BuildHandBuilt(out var data, out var rules);

        var report = new AccountingReportDataService(data, new ReportFilters { StartDate = MonthStart, EndDate = Today })
        {
            SalesTaxRules = rules
        }.GetReportData(AccountingReportType.AccountsReceivableAging);
        var total = Assert.Single(report.Rows, r => r.RowType == AccountingRowType.TotalRow);
        var aging = snapshot.Figures.Receivables.Aging;

        Assert.Equal(new[] { aging.Current, aging.Days1To30, aging.Days31To60, aging.Days61To90, aging.Over90, aging.Total }
            .Select(v => CurrencyInfo.FormatAmount(v, "CAD")), total.Values);
    }

    [Fact]
    public void HandBuilt_FiguresMatchTheDesktop() => AssertMatchesDesktop(BuildHandBuilt(out var data, out var rules), data, rules);

    #endregion

    #region The sample company

    [Fact]
    public async Task SampleCompany_FiguresMatchTheDesktop()
    {
        var rules = SalesTaxRulesService.BuiltInOnly();
        var data = await SnapshotV2TestSupport.OpenShippedSampleAsync(rules);
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(data));
        SnapshotV2TestSupport.UseRates(data.Settings.Localization.Currency, SnapshotV2TestSupport.DaysToPrice(data).Select(d => (d, 1m)));

        var snapshot = SnapshotBuilderV2.Build(data, SnapshotV2TestSupport.Context(rules));

        Assert.NotEmpty(snapshot.Lists.Transactions);
        Assert.NotEmpty(snapshot.Lists.Invoices);
        Assert.NotEmpty(snapshot.Figures.SalesTax);
        Assert.Contains(snapshot.Figures.Periods, p => p.Revenue != 0 && !p.RevenuePending);
        AssertMatchesDesktop(snapshot, data, rules);
    }

    #endregion

    #region Against the desktop

    private void AssertMatchesDesktop(PhoneSnapshot snapshot, CompanyData data, SalesTaxRulesService rules)
    {
        Assert.Equal(data.Settings.Localization.Currency, snapshot.Company.Currency.Code);
        AssertPeriodsMatchTheDashboard(snapshot, data);
        AssertInvoiceAndStockCardsMatch(snapshot, data);
        AssertSalesTaxMatchesThePage(snapshot, rules);
        AssertReportsMatch(snapshot, data, rules);
        AssertSalesByCustomerMatchesTheReport(snapshot, data, rules);
    }

    /// <summary>Each period as the dashboard's Total Revenue, Total Expenses and Net Profit cards show it with that range picked.</summary>
    private static void AssertPeriodsMatchTheDashboard(PhoneSnapshot snapshot, CompanyData data)
    {
        Assert.Equal(Periods.Select(p => p.Key), snapshot.Figures.Periods.Select(p => p.Key));
        foreach (var (key, preset) in Periods)
        {
            var period = Period(snapshot, key);
            var (start, end) = DatePresetNames.GetDateRange(preset);
            Assert.Equal((DateOnly.FromDateTime(start), DateOnly.FromDateTime(end)), (period.From, period.To));

            Assert.Equal(DashboardCalculations.FormatRevenue(data, start, end), Shown(period.Revenue, period.RevenuePending));
            Assert.Equal(DashboardCalculations.FormatExpenses(data, start, end), Shown(period.Expenses, period.ExpensesPending));
            Assert.Equal(CurrencyService.FormatNetProfitOrPending(data, start, end), Shown(period.NetProfit, period.NetProfitPending));

            var (previousStart, previousEnd) = ComparisonPeriod.For(DateRangePresetExtensions.ParseDateRange(preset), start, end);
            var revenueChange = DashboardFigures.RevenueChange(data, start, end, previousStart, previousEnd);
            var expensesChange = DashboardFigures.ExpensesChange(data, start, end, previousStart, previousEnd);
            var profitChange = DashboardFigures.NetProfitChange(data, start, end, previousStart, previousEnd);
            Assert.Equal((revenueChange, expensesChange, profitChange), (period.Change.Revenue, period.Change.Expenses, period.Change.NetProfit));
            Assert.Equal(DashboardCalculations.FormatPercentageChange(revenueChange), DashboardCalculations.FormatPercentageChange(period.Change.Revenue));
        }
    }

    /// <summary>The Outstanding Invoices, Overdue Invoices and Inventory Value cards.</summary>
    private static void AssertInvoiceAndStockCardsMatch(PhoneSnapshot snapshot, CompanyData data)
    {
        var outstanding = DashboardFigures.OutstandingInvoices(data);
        var overdue = DashboardFigures.OverdueInvoices(data);
        var outstandingCard = CurrencyService.FormatSumDisplayFromUSD(outstanding, i => i.Balance, i => i.OriginalCurrency, i => i.BalanceUSD, i => i.IssueDate);
        var overdueCard = CurrencyService.FormatSumDisplayFromUSD(overdue, i => i.Balance, i => i.OriginalCurrency, i => i.BalanceUSD, i => i.IssueDate);

        var receivables = snapshot.Figures.Receivables;
        Assert.Equal(outstandingCard == CurrencyService.PendingMarker || overdueCard == CurrencyService.PendingMarker, receivables.Pending);
        if (!receivables.Pending)
        {
            Assert.Equal(outstandingCard, CurrencyService.Format(receivables.Outstanding));
            Assert.Equal(overdueCard, CurrencyService.Format(receivables.Overdue));
        }
        Assert.Equal((outstanding.Count, overdue.Count), (receivables.OutstandingCount, receivables.OverdueCount));
        Assert.Equal(receivables.Outstanding, receivables.Aging.Total);

        // Each bucket is rounded on its own, so together they can be a cent apart per bucket from the total.
        var buckets = receivables.Aging.Current + receivables.Aging.Days1To30 + receivables.Aging.Days31To60 + receivables.Aging.Days61To90 + receivables.Aging.Over90;
        Assert.InRange(buckets - receivables.Aging.Total, -0.05m, 0.05m);

        // Each customer's balance comes from the same invoices, so the balances add up to the card.
        Assert.InRange(snapshot.Lists.Customers.Sum(c => c.Balance) - receivables.Outstanding, -0.01m * snapshot.Lists.Customers.Count, 0.01m * snapshot.Lists.Customers.Count);

        var stock = snapshot.Figures.Stock;
        Assert.Equal(CurrencyService.FormatStockValue(data.Inventory), Shown(stock.Value, stock.Pending));
        Assert.Equal((data.Inventory.Count, DashboardFigures.LowStockCount(data.Inventory)), (stock.ItemCount, stock.LowStockCount));
    }

    /// <summary>Every period row on the Sales Tax page, with its status and amounts.</summary>
    private static void AssertSalesTaxMatchesThePage(PhoneSnapshot snapshot, SalesTaxRulesService rules)
    {
        SalesTaxRulesUpdateService.Updater = () => new SalesTaxRulesUpdateService(rules, new SnapshotV2TestSupport.NotFoundHandler());
        var page = new SalesTaxPageViewModel(rules);
        try
        {
            var rows = page.Groups.SelectMany(g => g.Rows).ToList();
            Assert.NotEmpty(rows);
            Assert.Equal(rows.Count, snapshot.Figures.SalesTax.Count);
            foreach (var row in rows)
            {
                var shown = Assert.Single(snapshot.Figures.SalesTax, s => s.RegistrationId == row.Registration.Id
                    && s.PeriodStart == DateOnly.FromDateTime(row.Period.Start) && s.PeriodEnd == DateOnly.FromDateTime(row.Period.End));
                var where = $"{row.Registration.Id} {row.PeriodName}";

                Assert.True(row.Status == StatusText(shown.Status), $"{where}: the page says {row.Status}, the phone {shown.Status}");
                Assert.Equal((row.IsFiled, row.Currency, row.PeriodName), (shown.Filed, shown.Currency, shown.PeriodLabel));
                Assert.Equal(row.Period.DueDate is { } due ? DateOnly.FromDateTime(due) : null, shown.DueDate);
                if (!row.IsFiled)
                    Assert.True(row.IsWaitingForRate == shown.Pending, $"{where}: waiting {row.IsWaitingForRate}, pending {shown.Pending}");
                if (shown.Pending)
                    continue;

                var decimals = CurrencyInfo.GetByCode(row.Currency).DecimalPlaces;
                decimal Rounded(decimal amount) => Math.Round(amount, decimals, MidpointRounding.AwayFromZero);
                Assert.True((Rounded(row.Amounts.Collected), Rounded(row.Amounts.Refunded), Rounded(row.Amounts.ClaimedBack), Rounded(row.Amounts.Owed))
                            == (shown.Collected, shown.Refunded, shown.Claimable, shown.Owed),
                    $"{where}: the page has {row.Amounts}, the phone {shown.Collected}/{shown.Refunded}/{shown.Claimable}/{shown.Owed}");
            }
        }
        finally
        {
            page.Cleanup();
        }
    }

    /// <summary>The Income Statement and Balance Sheet for each period the phone carries, row for row.</summary>
    private static void AssertReportsMatch(PhoneSnapshot snapshot, CompanyData data, SalesTaxRulesService rules)
    {
        Assert.Equal(new[] { SnapPeriodKeys.ThisMonth, SnapPeriodKeys.ThisQuarter, SnapPeriodKeys.ThisYear, SnapPeriodKeys.LastYear },
            snapshot.Figures.Reports.Select(r => r.PeriodKey));
        foreach (var set in snapshot.Figures.Reports)
        {
            var (start, end) = DatePresetNames.GetDateRange(Periods.Single(p => p.Key == set.PeriodKey).Preset);
            var service = new AccountingReportDataService(data, new ReportFilters { StartDate = start, EndDate = end }) { SalesTaxRules = rules };
            AssertTableMatches(service.GetReportData(AccountingReportType.IncomeStatement), set.ProfitAndLoss);
            AssertTableMatches(service.GetReportData(AccountingReportType.BalanceSheet), set.BalanceSheet);
        }
    }

    /// <summary>Each period's customers and total as the Sales by Customer report shows them.</summary>
    private static void AssertSalesByCustomerMatchesTheReport(PhoneSnapshot snapshot, CompanyData data, SalesTaxRulesService rules)
    {
        Assert.Equal(Periods.Select(p => p.Key), snapshot.Figures.SalesByCustomer.Select(s => s.PeriodKey));
        foreach (var (key, preset) in Periods)
        {
            var (start, end) = DatePresetNames.GetDateRange(preset);
            var report = new AccountingReportDataService(data, new ReportFilters { StartDate = start, EndDate = end }) { SalesTaxRules = rules }
                .GetReportData(AccountingReportType.SalesByCustomer);
            var shown = Assert.Single(snapshot.Figures.SalesByCustomer, s => s.PeriodKey == key);
            var code = snapshot.Company.Currency.Code;
            string Net(decimal amount) => amount < 0 ? $"({CurrencyInfo.FormatAmount(-amount, code)})" : CurrencyInfo.FormatAmount(amount, code);

            Assert.Equal(Assert.Single(report.Rows, r => r.RowType == AccountingRowType.TotalRow).Values[2], Net(shown.Total));
            foreach (var customer in shown.Customers.Where(c => c.Name is not null))
                Assert.Contains(Net(customer.Amount), report.Rows.Where(r => r.Label == customer.Name).Select(r => r.Values[2]));
        }
    }

    private static void AssertTableMatches(AccountingTableData report, SnapReportTable shown)
    {
        Assert.Equal((report.Title, report.Subtitle), (shown.Title, shown.Subtitle));
        Assert.Equal($"Amounts in {shown.Currency}", report.Subtitle);

        var rows = report.Rows.Where(r => r.RowType is not (AccountingRowType.BlankRow or AccountingRowType.SeparatorLine)).ToList();
        Assert.Equal(rows.Count, shown.Rows.Count);
        var currency = CurrencyInfo.GetByCode(shown.Currency);
        for (var i = 0; i < rows.Count; i++)
        {
            var expected = rows[i];
            var actual = shown.Rows[i];
            var heading = expected.RowType == AccountingRowType.SectionHeader;
            var amount = heading || string.IsNullOrWhiteSpace(expected.Values.LastOrDefault()) ? null : expected.Values[^1].Trim();
            Assert.Equal((expected.Label, amount, expected.IndentLevel, heading), (actual.Label, actual.Amount, actual.Level, actual.Kind == SnapReportRowKind.Header));

            if (amount == null || amount == CurrencyService.PendingMarker)
            {
                Assert.Null(actual.Value);
                continue;
            }
            Assert.True(actual.Value.HasValue, $"{report.Title} {expected.Label}: {amount} was not read back");
            var value = actual.Value.Value;
            Assert.True(amount == currency.Format(value) || amount == $"({currency.Format(-value)})",
                $"{report.Title} {expected.Label}: {amount} read back as {value}");
        }
    }

    #endregion

    private static SnapPeriod Period(PhoneSnapshot snapshot, string key) => Assert.Single(snapshot.Figures.Periods, p => p.Key == key);

    private static string Shown(decimal amount, bool pending) => pending ? CurrencyService.PendingMarker : CurrencyService.Format(amount);

    private static string StatusText(SnapSalesTaxStatus status) => status == SnapSalesTaxStatus.NothingToPay ? "Nothing to pay" : status.ToString();
}
