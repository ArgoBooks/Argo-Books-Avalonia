using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Reports;
using static ArgoBooks.Tests.Services.Invariants.ReportHelpers;

namespace ArgoBooks.Tests.Services.Invariants;

/// <summary>
/// The checks <see cref="Services.SampleCompanyReconciliationTests"/> makes on the sample company, for any company:
/// the formal reports are added up from separate lists of records, so they have to agree with each other.
/// </summary>
internal static class ReportChecks
{
    public static List<string> Run(RandomCompany company)
    {
        var failures = new List<string>();
        var data = company.Data;
        var rates = company.Rates;

        AccountingTableData Report(AccountingReportType type, ReportFilters? filters = null, IncomeComparison comparison = IncomeComparison.None) =>
            ReportHelpers.Report(data, rates, type, filters, comparison);

        void Check(string name, Action check)
        {
            try
            {
                check();
            }
            catch (Exception ex)
            {
                failures.Add($"{name}: {ex.Message}");
            }
        }

        void Same(string name, decimal expected, decimal actual)
        {
            if (expected != actual)
                throw new InvalidOperationException($"expected {expected}, got {actual}");
        }

        var lastSixMonths = new ReportFilters { StartDate = RandomCompanyMaker.End.AddMonths(-6), EndDate = RandomCompanyMaker.End };

        Check("the company has sales, expenses and tax, so the checks mean something", () =>
        {
            var incomeStatement = Report(AccountingReportType.IncomeStatement);
            var balanceSheet = Report(AccountingReportType.BalanceSheet);
            if (Amount(incomeStatement, "Total Revenue") <= 0 || Amount(incomeStatement, "Total Operating Expenses") <= 0)
                throw new InvalidOperationException("no revenue or no expenses");
            if (AmountOrZero(balanceSheet, "GST/HST Payable") == 0)
                throw new InvalidOperationException("no sales tax owed");
        });

        Check("balance sheet balances (total assets, expected, against total liabilities and equity, actual)", () =>
        {
            var balanceSheet = Report(AccountingReportType.BalanceSheet);
            Same("", Amount(balanceSheet, "TOTAL ASSETS"), Amount(balanceSheet, "TOTAL LIABILITIES & EQUITY"));
        });

        Check("retained earnings equal net income (income statement, expected, against balance sheet, actual)", () =>
        {
            Same("", Amount(Report(AccountingReportType.IncomeStatement), "NET INCOME"),
                Amount(Report(AccountingReportType.BalanceSheet), "Retained Earnings"));
        });

        Check("cash equals the cash flow statement's net change (cash flow, expected, against balance sheet, actual)", () =>
        {
            if (data.Settings.OpeningBalance != null)
                throw new InvalidOperationException("the company has an opening balance");
            Same("", GrandTotal(Report(AccountingReportType.CashFlowStatement)),
                Amount(Report(AccountingReportType.BalanceSheet), "Cash (Estimated)"));
        });

        Check("tax owed equals the tax summary's net tax (tax summary, expected, against balance sheet, actual)", () =>
        {
            Same("", GrandTotal(Report(AccountingReportType.TaxSummary)),
                AmountOrZero(Report(AccountingReportType.BalanceSheet), "GST/HST Payable"));
        });

        Check("sales by customer add up to revenue (income statement, expected, against sales by customer, actual)", () =>
        {
            Same("", Amount(Report(AccountingReportType.IncomeStatement), "Total Revenue"),
                Amount(Report(AccountingReportType.SalesByCustomer), "Total", 2));
        });

        Check("each customer's sales add up to their row on the summary", () =>
        {
            var summary = Report(AccountingReportType.SalesByCustomer);
            foreach (var customer in data.Customers.GroupBy(c => c.Name).Where(g => g.Count() == 1).Select(g => g.Single()))
            {
                if (summary.Rows.All(r => r.Label != customer.Name))
                    continue;
                var detail = Report(AccountingReportType.SalesByCustomer, new ReportFilters { CustomerId = customer.Id });
                if (Amount(summary, customer.Name, 2) != Amount(detail, "Net Sales", 2))
                    throw new InvalidOperationException($"{customer.Name}: summary {Amount(summary, customer.Name, 2)}, detail {Amount(detail, "Net Sales", 2)}");
            }
        });

        Check("trial balance balances and agrees with the balance sheet", () =>
        {
            var trialBalance = Report(AccountingReportType.TrialBalance);
            Same("", Amount(trialBalance, "TOTAL", 0), Amount(trialBalance, "TOTAL", 1));
            Same("", Amount(Report(AccountingReportType.BalanceSheet), "Cash (Estimated)"), AmountOrZero(trialBalance, "Cash (Estimated)", 0) - AmountOrZero(trialBalance, "Cash (Estimated)", 1));
        });

        Check("trial balance for part of the time still balances", () =>
        {
            var trialBalance = Report(AccountingReportType.TrialBalance, lastSixMonths);
            Same("", Amount(trialBalance, "TOTAL", 0), Amount(trialBalance, "TOTAL", 1));
        });

        Check("accounts receivable is the open invoices plus unpaid sales with no invoice, less their credit notes (docs/Calculations.md section 10)", () =>
        {
            var unpaidSales = data.Revenues
                .Where(r => string.IsNullOrEmpty(r.InvoiceId) && r.PaymentStatus is not (RevenuePaymentStatus.Paid or RevenuePaymentStatus.Complete))
                .Sum(r =>
                {
                    var credited = data.Returns.Where(x => x.OriginalTransactionId == r.Id && x.CreditNoteId != null)
                        .Sum(x => data.Payments.Where(p => p.Id == x.CreditNoteId).Sum(p => Math.Abs(p.Amount)));
                    var inCad = (r.Total - credited) * (r.OriginalCurrency == "USD" ? UsdToCad : 1m);
                    return inCad;
                });
            var openInvoices = AmountOrZero(Report(AccountingReportType.OpenInvoices), "TOTAL", 5);
            Same("", Math.Round(openInvoices + unpaidSales, 2, MidpointRounding.AwayFromZero),
                AmountOrZero(Report(AccountingReportType.BalanceSheet), "Accounts Receivable"));
        });

        Check("unpaid bills add up to the payables aging (aging, expected, against unpaid bills, actual)", () =>
        {
            Same("", AmountOrZero(Report(AccountingReportType.AccountsPayableAging), "TOTAL", 5),
                AmountOrZero(Report(AccountingReportType.UnpaidBills), "TOTAL", 4));
        });

        Check("inventory valuation adds up to the balance sheet's inventory", () =>
        {
            Same("", AmountOrZero(Report(AccountingReportType.BalanceSheet), "Inventory"),
                AmountOrZero(Report(AccountingReportType.InventoryValuation), "TOTAL", 4));
        });

        Check("sales tax liability adds up to sales tax payable", () =>
        {
            var balanceSheet = Report(AccountingReportType.BalanceSheet);
            var payable = balanceSheet.Rows.Where(r => r.Label.EndsWith("Payable", StringComparison.Ordinal)
                                                       && r.IndentLevel > 0
                                                       && !r.Label.StartsWith("Accounts", StringComparison.Ordinal)).ToList();
            var onBalanceSheet = payable.Count == 0 ? 0m : ParseAmount(payable.Single().Values[0]);
            Same("", onBalanceSheet, AmountOrZero(Report(AccountingReportType.SalesTaxLiability), "TOTAL", 5));
        });

        Check("income statement comparisons keep the same net income", () =>
        {
            var plain = Amount(Report(AccountingReportType.IncomeStatement, lastSixMonths), "NET INCOME");
            var lastYear = Report(AccountingReportType.IncomeStatement, lastSixMonths, IncomeComparison.LastYear);
            var byMonth = Report(AccountingReportType.IncomeStatement, lastSixMonths, IncomeComparison.ByMonth);
            Same("last year", plain, Amount(lastYear, "NET INCOME"));
            // The monthly view rounds the exact figure to whole dollars, so it can differ from the cents figure by half a dollar plus the half cent that figure was rounded by.
            var wholeDollars = ParseAmount(byMonth.Rows.Single(r => r.Label == "NET INCOME").Values[^1]);
            if (Math.Abs(wholeDollars - plain) > 0.505m)
                throw new InvalidOperationException($"by month: expected about {plain}, got {wholeDollars}");
        });

        return failures;
    }

    /// <summary>The figures of the main reports as text, to compare one state of the books with another.</summary>
    public static List<string> Digest(RandomCompany company)
    {
        var lines = new List<string>();
        foreach (var type in new[]
                 {
                     AccountingReportType.BalanceSheet, AccountingReportType.IncomeStatement, AccountingReportType.TrialBalance,
                     AccountingReportType.TaxSummary, AccountingReportType.OpenInvoices, AccountingReportType.SalesByCustomer,
                     AccountingReportType.CashFlowStatement
                 })
        {
            var table = ReportHelpers.Report(company.Data, company.Rates, type);
            lines.AddRange(table.Rows.Select(r => $"{type}|{r.Label}|{string.Join("|", r.Values)}"));
        }
        return lines;
    }
}
