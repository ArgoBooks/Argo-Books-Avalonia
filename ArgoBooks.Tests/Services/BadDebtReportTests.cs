using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>Where a written-off invoice shows in the reports and the sales tax figures (docs/Calculations.md §8).</summary>
public class BadDebtReportTests
{
    private static readonly DateTime SaleDate = new(2024, 3, 1);
    private static readonly DateTime WrittenOffOn = new(2024, 5, 10);

    private static ReportFilters Through(DateTime end) => new() { StartDate = new DateTime(2024, 1, 1), EndDate = end };

    private static readonly ReportFilters Year2024 = Through(new DateTime(2024, 12, 31));

    // An unpaid invoice for 113 (100 + 13 tax) issued Mar 1, fully written off on May 10.
    private static (CompanyData Data, Payment WriteOff) WrittenOffInvoice(string currency = "USD", decimal totalUSD = 113m)
    {
        var data = new CompanyData();
        data.Customers.Add(new Customer { Id = "CUS-1", Name = "Acme" });
        var invoice = new Invoice
        {
            Id = "INV-1", InvoiceNumber = "INV-1", CustomerId = "CUS-1", OriginalCurrency = currency,
            IssueDate = SaleDate, DueDate = SaleDate.AddDays(30), Subtotal = 100m, TaxAmount = 13m,
            Total = 113m, TotalUSD = totalUSD, Balance = 113m, BalanceUSD = totalUSD, Status = InvoiceStatus.Sent
        };
        data.Invoices.Add(invoice);
        data.Revenues.Add(new Revenue
        {
            Id = "SAL-1", InvoiceId = "INV-1", CustomerId = "CUS-1", Date = SaleDate, OriginalCurrency = currency,
            Amount = 100m, TaxAmount = 13m, Total = 113m, TotalUSD = totalUSD, PaymentStatus = RevenuePaymentStatus.Unpaid,
            LineItems = [new LineItem { Description = "Chair", Quantity = 1, UnitPrice = 100m }]
        });

        var writeOff = BadDebts.Create(data, invoice, WrittenOffOn);
        writeOff.AmountUSD = -totalUSD;
        data.Payments.Add(writeOff);
        BadDebts.Recalculate(data, invoice);
        return (data, writeOff);
    }

    private static AccountingTableData Report(CompanyData data, AccountingReportType type, ReportFilters? filters = null) =>
        new AccountingReportDataService(data, filters ?? Year2024).GetReportData(type);

    private static decimal Parse(string formatted)
    {
        var value = decimal.Parse(new string(formatted.Where(c => char.IsDigit(c) || c == '.').ToArray()),
            System.Globalization.CultureInfo.InvariantCulture);
        return formatted.StartsWith('(') || formatted.StartsWith('-') ? -value : value;
    }

    private static decimal AmountOf(AccountingTableData report, string label) =>
        Parse(report.Rows.Single(r => r.Label == label).Values[0]);

    [Fact]
    public void IncomeStatement_ShowsBadDebtsExpense_RevenueNotReduced()
    {
        var (data, _) = WrittenOffInvoice();

        var report = Report(data, AccountingReportType.IncomeStatement);

        Assert.Equal(100m, AmountOf(report, "Bad Debts"));
        Assert.DoesNotContain(report.Rows, r => r.Label == "Refunds");
        Assert.Equal(100m, AmountOf(report, "Total Revenue"));
        Assert.Equal(0m, AmountOf(report, "NET INCOME"));
    }

    // A write-off waiting for its exchange rate counts as 0, so the report shows Pending instead of a Bad Debts expense of nothing.
    [Fact]
    public void IncomeStatement_WriteOffWaitingForItsRate_ShowsPending()
    {
        var (data, writeOff) = WrittenOffInvoice();
        writeOff.IsPendingConversion = true;
        writeOff.AmountUSD = 0m;

        var report = Report(data, AccountingReportType.IncomeStatement);

        Assert.Equal("Pending", report.Rows.Single(r => r.Label == "Bad Debts").Values[0]);
        Assert.Equal("Pending", report.Rows.Single(r => r.Label == "Total Operating Expenses").Values[0]);
        Assert.Equal("Pending", report.Rows.Single(r => r.Label == "NET INCOME").Values[0]);
    }

    [Fact]
    public void GeneralLedger_ListsWriteOffUnderBadDebts()
    {
        var (data, _) = WrittenOffInvoice();

        var report = Report(data, AccountingReportType.GeneralLedger);

        var badDebtRows = report.Rows
            .SkipWhile(r => r.Label != "BAD DEBTS").Skip(1)
            .TakeWhile(r => r.RowType == AccountingRowType.DataRow)
            .ToList();
        var entry = Assert.Single(badDebtRows);
        Assert.Contains("Written off for Acme", entry.Values);
        Assert.Equal(100m, Parse(entry.Values[2]));

        // The sale is the only other entry and it is a credit, so no entry outside Bad Debts is a debit.
        var otherEntries = report.Rows
            .Where(r => r.RowType == AccountingRowType.DataRow && !badDebtRows.Contains(r))
            .ToList();
        Assert.DoesNotContain(otherEntries, r => r.Values[2].Length > 0);
        Assert.DoesNotContain(otherEntries, r => r.Values.Any(v => v.Contains("Written off") || v.StartsWith("Credit note")));
    }

    [Fact]
    public void BalanceSheet_ReceivableGone_TaxPayableDown()
    {
        var (data, _) = WrittenOffInvoice();

        var atYearEnd = Report(data, AccountingReportType.BalanceSheet);
        Assert.Equal(0m, AmountOf(atYearEnd, "Accounts Receivable"));
        Assert.DoesNotContain(atYearEnd.Rows, r => r.Label == "Sales Tax Payable");

        var beforeWriteOff = Report(data, AccountingReportType.BalanceSheet, Through(new DateTime(2024, 4, 30)));
        Assert.Equal(113m, AmountOf(beforeWriteOff, "Accounts Receivable"));
        Assert.Equal(13m, AmountOf(beforeWriteOff, "Sales Tax Payable"));
    }

    [Fact]
    public void SalesTax_TaxComesOffTheWriteOffsPeriod()
    {
        var (data, _) = WrittenOffInvoice();

        var q1 = SalesTaxPeriods.For(data, SalesTaxPeriods.Containing(SaleDate, SalesTaxFrequency.Quarterly), (usd, _) => usd);
        var q2 = SalesTaxPeriods.For(data, SalesTaxPeriods.Containing(WrittenOffOn, SalesTaxFrequency.Quarterly), (usd, _) => usd);

        Assert.Equal(13m, q1.Net);
        Assert.Equal(-13m, q2.Net);
    }

    [Fact]
    public void ForeignCurrencyInvoice_LeavesNoReceivable()
    {
        var (data, _) = WrittenOffInvoice("EUR", totalUSD: 120m);

        var report = Report(data, AccountingReportType.BalanceSheet);

        Assert.Equal(0m, AmountOf(report, "Accounts Receivable"));
    }

    [Fact]
    public void ForPaidSales_LeavesOutWriteOffs()
    {
        var (data, _) = WrittenOffInvoice();
        var invoices = ProfitCalculator.BuildInvoiceLookup(data.Invoices);
        var start = new DateTime(2024, 1, 1);
        var end = new DateTime(2024, 12, 31);

        Assert.DoesNotContain(RefundAggregator.ForPaidSales(data), p => p.IsBadDebt);
        Assert.Equal(0m, RefundAggregator.GetRefundedInDateRangeUSD(data.Payments, start, end));
        Assert.Equal(0m, RefundAggregator.GetRefundedPreTaxInDateRangeUSD(data.Payments, invoices, start, end));
        Assert.Equal(13m, RefundAggregator.GetRefundedTaxInDateRangeUSD(data.Payments, invoices, start, end));
    }

    [Fact]
    public void CashFlow_IgnoresWriteOff()
    {
        var (data, _) = WrittenOffInvoice();

        var report = Report(data, AccountingReportType.CashFlowStatement);

        Assert.Equal(0m, AmountOf(report, "NET CHANGE IN CASH"));
    }

    [Fact]
    public void StatementActivity_LabelsTheInvoiceWrittenOff()
    {
        var (data, _) = WrittenOffInvoice();
        var filters = new ReportFilters
        {
            CustomerId = "CUS-1", StatementShowsActivity = true, StartDate = new DateTime(2024, 1, 1), EndDate = new DateTime(2024, 12, 31)
        };

        var statement = Report(data, AccountingReportType.CustomerStatement, filters);

        Assert.Contains(statement.Rows, r => r.Label == "Invoice INV-1 (written off)");
        Assert.DoesNotContain(statement.Rows, r => r.Label.Contains("(now paid)"));
    }

    [Fact]
    public void CustomerSalesDetail_LeavesOutWriteOffs()
    {
        var (data, _) = WrittenOffInvoice();
        var filters = new ReportFilters { StartDate = new DateTime(2024, 1, 1), EndDate = new DateTime(2024, 12, 31), CustomerId = "CUS-1" };

        var detail = Report(data, AccountingReportType.SalesByCustomer, filters);

        Assert.DoesNotContain(detail.Rows, r => r.Values.Any(v => v.Contains("Written off")));
        Assert.Equal(100m, Parse(detail.Rows.Single(r => r.Label == "Net Sales").Values[2]));
    }
}
