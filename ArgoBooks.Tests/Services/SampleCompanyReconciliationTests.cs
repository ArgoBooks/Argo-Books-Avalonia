using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.Invariants;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// The formal reports for the whole sample company agree with each other, as a set of books has to:
/// the Balance Sheet balances, its cash and retained earnings match the Cash Flow Statement and the
/// Income Statement, its tax owed matches the Tax Summary, and the sales reports add up to revenue.
/// </summary>
[Collection("ExchangeRateSingleton")]
public class SampleCompanyReconciliationTests
{
    private static readonly SalesTaxRulesService Rules = SalesTaxTestRules.Service("CA");

    private static readonly Lazy<Task<(CompanyData Data, ExchangeRateService Rates)>> Sample = new(() => BuildSampleAsync(Rules));

    // Without Canada's rules no record gets a tax code, so its reports count tax from each record's tax amount alone.
    private static readonly SalesTaxRulesService NoRules = SalesTaxTestRules.With();

    private static readonly Lazy<Task<(CompanyData Data, ExchangeRateService Rates)>> Uncoded = new(() => BuildSampleAsync(NoRules));

    // Without a rate for every date the sample's CAD amounts wait for conversion and every report reads zero.
    private static async Task<(CompanyData, ExchangeRateService)> BuildSampleAsync(SalesTaxRulesService rules)
    {
        var path = SampleInventoryResolutionTests.SampleXlsxPath();
        Assert.True(File.Exists(path), $"Sample workbook not found from {Directory.GetCurrentDirectory()}");

        var rates = new ExchangeRateService(new BrowserPlatformService(), new HttpClient(new ReportHelpers.FixedRateHandler()));
        var prior = SetInstance(rates);
        try
        {
            var probe = await SampleCompanyTaxCodeTests.BuildAsync(rules, rates);
            var dates = DisplayCurrency.ReportDates(probe, null)
                .Concat(probe.Inventory.Select(i => i.LastUpdated))
                .Concat(probe.Assets.Select(a => a.PurchaseDate))
                .Append(DateTime.Today)
                .Select(d => d.Date)
                .Distinct();
            foreach (var date in dates)
                await rates.GetExchangeRateAsync("USD", "CAD", date);

            return (await SampleCompanyTaxCodeTests.BuildAsync(rules, rates), rates);
        }
        finally
        {
            SetInstance(prior);
        }
    }

    private static ExchangeRateService? SetInstance(ExchangeRateService? service) => ReportHelpers.SetInstance(service);

    private static Task<AccountingTableData> Report(AccountingReportType type, ReportFilters? filters = null, IncomeComparison comparison = IncomeComparison.None) =>
        Report(Sample, Rules, type, filters, comparison);

    private static async Task<AccountingTableData> Report(Lazy<Task<(CompanyData Data, ExchangeRateService Rates)>> sample, SalesTaxRulesService rules,
        AccountingReportType type, ReportFilters? filters = null, IncomeComparison comparison = IncomeComparison.None)
    {
        var (data, rates) = await sample.Value;
        var prior = SetInstance(rates);
        try
        {
            return new AccountingReportDataService(data, filters ?? new ReportFilters()) { SalesTaxRules = rules }.GetReportData(type, comparison);
        }
        finally
        {
            SetInstance(prior);
        }
    }

    private static decimal ParseAmount(string formatted) => ReportHelpers.ParseAmount(formatted);

    private static decimal Amount(AccountingTableData table, string label, int column = 0) =>
        ReportHelpers.Amount(table, label, column);

    private static decimal GrandTotal(AccountingTableData table) => ReportHelpers.GrandTotal(table);

    [Fact]
    public async Task Sample_HasSalesExpensesAndTax_SoTheChecksBelowMeanSomething()
    {
        var incomeStatement = await Report(AccountingReportType.IncomeStatement);
        var balanceSheet = await Report(AccountingReportType.BalanceSheet);

        Assert.True(Amount(incomeStatement, "Total Revenue") > 0);
        Assert.True(Amount(incomeStatement, "Total Operating Expenses") > 0);
        Assert.NotEqual(0m, Amount(balanceSheet, "GST/HST Payable"));
    }

    [Fact]
    public async Task BalanceSheet_Balances()
    {
        var balanceSheet = await Report(AccountingReportType.BalanceSheet);

        Assert.Equal(Amount(balanceSheet, "TOTAL ASSETS"), Amount(balanceSheet, "TOTAL LIABILITIES & EQUITY"));
    }

    [Fact]
    public async Task BalanceSheet_RetainedEarnings_AreTheIncomeStatementsNetIncomeToDate()
    {
        var balanceSheet = await Report(AccountingReportType.BalanceSheet);
        var incomeStatement = await Report(AccountingReportType.IncomeStatement);

        Assert.Equal(Amount(incomeStatement, "NET INCOME"), Amount(balanceSheet, "Retained Earnings"));
    }

    [Fact]
    public async Task BalanceSheet_Cash_IsTheCashFlowStatementsNetChangeSinceTheFirstRecord()
    {
        Assert.Null((await Sample.Value).Data.Settings.OpeningBalance);
        var balanceSheet = await Report(AccountingReportType.BalanceSheet);
        var cashFlow = await Report(AccountingReportType.CashFlowStatement);

        Assert.Equal(GrandTotal(cashFlow), Amount(balanceSheet, "Cash (Estimated)"));
    }

    [Fact]
    public async Task BalanceSheet_TaxOwed_IsTheTaxSummarysNetTax()
    {
        var balanceSheet = await Report(AccountingReportType.BalanceSheet);
        var taxSummary = await Report(AccountingReportType.TaxSummary);

        Assert.Equal(GrandTotal(taxSummary), Amount(balanceSheet, "GST/HST Payable"));
    }

    [Fact]
    public async Task SalesByCustomer_AddsUpToTheIncomeStatementsRevenue()
    {
        var salesByCustomer = await Report(AccountingReportType.SalesByCustomer);
        var incomeStatement = await Report(AccountingReportType.IncomeStatement);

        Assert.Equal(Amount(incomeStatement, "Total Revenue"), Amount(salesByCustomer, "Total", 2));
    }

    [Fact]
    public async Task SalesByCustomer_EachCustomersSales_AddUpToTheirRowOnTheSummary()
    {
        var (data, _) = await Sample.Value;
        var summary = await Report(AccountingReportType.SalesByCustomer);
        var uniqueNames = data.Customers.GroupBy(c => c.Name).Where(g => g.Count() == 1).Select(g => g.Single());

        var checkedAny = false;
        foreach (var customer in uniqueNames)
        {
            if (summary.Rows.All(r => r.Label != customer.Name))
                continue;

            var detail = await Report(AccountingReportType.SalesByCustomer, new ReportFilters { CustomerId = customer.Id });
            Assert.True(Amount(summary, customer.Name, 2) == Amount(detail, "Net Sales", 2), customer.Name);
            checkedAny = true;
        }

        Assert.True(checkedAny);
    }

    [Fact]
    public async Task TrialBalance_Balances_AndAgreesWithTheBalanceSheet()
    {
        var trialBalance = await Report(AccountingReportType.TrialBalance);
        var balanceSheet = await Report(AccountingReportType.BalanceSheet);

        Assert.True(Amount(trialBalance, "TOTAL", 0) > 0);
        Assert.Equal(Amount(trialBalance, "TOTAL", 0), Amount(trialBalance, "TOTAL", 1));
        Assert.Equal(Amount(balanceSheet, "Cash (Estimated)"), Amount(trialBalance, "Cash (Estimated)", 0));
    }

    [Fact]
    public async Task TrialBalance_ForPartOfTheYear_StillBalances()
    {
        var range = new ReportFilters { StartDate = DateTime.Today.AddMonths(-6), EndDate = DateTime.Today };

        var trialBalance = await Report(AccountingReportType.TrialBalance, range);

        Assert.Equal(Amount(trialBalance, "TOTAL", 0), Amount(trialBalance, "TOTAL", 1));
    }

    [Fact]
    public async Task OpenInvoices_AddUpToAccountsReceivable()
    {
        Assert.Equal(
            Amount(await Report(AccountingReportType.BalanceSheet), "Accounts Receivable"),
            Amount(await Report(AccountingReportType.OpenInvoices), "TOTAL", 5));
    }

    [Fact]
    public async Task UnpaidBills_AddUpToTheAgingReport()
    {
        Assert.Equal(
            Amount(await Report(AccountingReportType.AccountsPayableAging), "TOTAL", 5),
            Amount(await Report(AccountingReportType.UnpaidBills), "TOTAL", 4));
    }

    [Fact]
    public async Task InventoryValuation_AddsUpToTheBalanceSheet()
    {
        Assert.Equal(
            Amount(await Report(AccountingReportType.BalanceSheet), "Inventory"),
            Amount(await Report(AccountingReportType.InventoryValuation), "TOTAL", 4));
    }

    [Fact]
    public async Task SalesTaxLiability_AddsUpToSalesTaxPayable()
    {
        var balanceSheet = await Report(AccountingReportType.BalanceSheet);
        var taxPayable = balanceSheet.Rows.Single(r => r.Label.EndsWith("Payable", StringComparison.Ordinal) && r.IndentLevel > 0 && !r.Label.StartsWith("Accounts", StringComparison.Ordinal));

        Assert.Equal(ParseAmount(taxPayable.Values[0]), Amount(await Report(AccountingReportType.SalesTaxLiability), "TOTAL", 5));
    }

    [Fact]
    public async Task IncomeStatement_Comparisons_KeepTheSameNetIncome()
    {
        var range = new ReportFilters { StartDate = DateTime.Today.AddMonths(-6), EndDate = DateTime.Today };
        var plain = Amount(await Report(AccountingReportType.IncomeStatement, range), "NET INCOME");

        var lastYear = await Report(AccountingReportType.IncomeStatement, range, IncomeComparison.LastYear);
        var byMonth = await Report(AccountingReportType.IncomeStatement, range, IncomeComparison.ByMonth);

        Assert.Equal(plain, Amount(lastYear, "NET INCOME"));
        Assert.Equal(Math.Round(plain, MidpointRounding.AwayFromZero), ParseAmount(byMonth.Rows.Single(r => r.Label == "NET INCOME").Values[^1]));
    }

    [Fact]
    public async Task TaxCodes_ChangeNoTotal_ButTheMealsExpense_WhichIsTaxedOnlyUnderTheRules()
    {
        var (data, _) = await Sample.Value;
        var meal = data.Expenses.Single(e => e.TaxCodeId == "CA:meals-hst-on");
        var unclaimed = meal.TaxAmount - PurchaseTax.Claimable(meal, PurchaseTax.RuleFor(data, Rules));
        Assert.True(unclaimed > 0);

        var coded = await Report(Sample, Rules, AccountingReportType.IncomeStatement);
        var before = await Report(Uncoded, NoRules, AccountingReportType.IncomeStatement);
        Assert.Equal(Amount(before, "Total Revenue"), Amount(coded, "Total Revenue"));
        Assert.Equal(Math.Round(Amount(before, "Total Operating Expenses") + unclaimed, 2), Amount(coded, "Total Operating Expenses"));
        Assert.Equal(Math.Round(Amount(before, "NET INCOME") - unclaimed, 2), Amount(coded, "NET INCOME"));

        // Without the rules the lunch has no rate to charge, so only the coded sample pays its tax and claims back half of it.
        var claimed = meal.TaxAmount - unclaimed;

        // A registration counts each sale's own tax, where the company-wide figure counts a sale still waiting for its rate as nothing.
        var waiting = data.Revenues.Where(r => r.IsPendingConversion).Sum(r => r.TaxAmount);
        var payable = Amount(await Report(Sample, Rules, AccountingReportType.BalanceSheet), "GST/HST Payable");
        var payableBefore = Amount(await Report(Uncoded, NoRules, AccountingReportType.BalanceSheet), "GST/HST Payable");
        Assert.InRange(payable - (payableBefore - claimed + waiting), -0.01m, 0.01m);

        var codedCash = await Report(Sample, Rules, AccountingReportType.CashFlowStatement);
        var cashBefore = await Report(Uncoded, NoRules, AccountingReportType.CashFlowStatement);
        Assert.Equal(GrandTotal(cashBefore) - meal.TaxAmount, GrandTotal(codedCash));
    }
}
