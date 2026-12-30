using System.Reflection;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Tests.Services.India;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>The accounting reports on T3's scrap sale: the ₹1,008 TCS is owed to the government until it is paid, and is never revenue.</summary>
[Collection("ExchangeRateSingleton")]
public class SalesTcsReportTests : IDisposable
{
    private readonly ExchangeRateService? _prior = SetInstance(null);

    public void Dispose() => SetInstance(_prior);

    private static ExchangeRateService? SetInstance(ExchangeRateService? service)
    {
        var prop = typeof(ExchangeRateService).GetProperty(nameof(ExchangeRateService.Instance), BindingFlags.Public | BindingFlags.Static)!;
        var prior = (ExchangeRateService?)prop.GetValue(null);
        prop.SetValue(null, service);
        return prior;
    }

    private static readonly ReportFilters AprilToDecember = new() { StartDate = new DateTime(2026, 4, 1), EndDate = new DateTime(2026, 12, 31) };

    private static AccountingTableData Report(CompanyData data, AccountingReportType type) =>
        new AccountingReportDataService(data, AprilToDecember).GetReportData(type);

    private static decimal Amount(AccountingTableData data, string label, int column = 0)
    {
        var formatted = data.Rows.Single(r => r.Label == label).Values[column];
        var value = decimal.Parse(new string(formatted.Where(c => char.IsDigit(c) || c == '.').ToArray()), System.Globalization.CultureInfo.InvariantCulture);
        return formatted.StartsWith('(') || formatted.StartsWith('-') ? -value : value;
    }

    /// <summary>The ₹51,408 sale sent on 20 December, its revenue made the way sending makes it.</summary>
    private static CompanyData Books()
    {
        var data = TcsSampleBooks.Books();
        var sale = TcsSampleBooks.Sale(data);
        sale.TotalUSD = sale.Total;
        sale.BalanceUSD = sale.Balance;
        data.Invoices.Add(sale);
        InvoiceSendService.CreateRevenueFromInvoice(sale, data);
        return data;
    }

    /// <summary>The customer pays in full on 28 December and the TCS reaches the government on 30 December.</summary>
    private static CompanyData PaidAndDeposited()
    {
        var data = Books();
        var sale = data.Invoices.Single();
        data.Payments.Add(new Payment
        {
            Id = "PAY-1", InvoiceId = sale.Id, CustomerId = sale.CustomerId, Date = new DateTime(2026, 12, 28), Amount = 51_408m, AmountUSD = 51_408m, OriginalCurrency = "INR"
        });
        sale.AmountPaid = 51_408m;
        sale.Balance = sale.BalanceUSD = 0m;
        SalesTcsBook.AddDeposit(data, new SupplierTdsDeposit { Month = new DateTime(2026, 12, 1), PaidOn = new DateTime(2026, 12, 30), Tax = 1_008m });
        return data;
    }

    [Fact]
    public void BalanceSheet_OwesTheGovernmentTheTcs_UntilItIsPaid()
    {
        var sheet = Report(Books(), AccountingReportType.BalanceSheet);

        Assert.Equal(1_008m, Amount(sheet, "TCS Payable"));
        Assert.Equal(Amount(sheet, "TOTAL ASSETS"), Amount(sheet, "TOTAL LIABILITIES & EQUITY"));

        var paid = Report(PaidAndDeposited(), AccountingReportType.BalanceSheet);
        Assert.DoesNotContain(paid.Rows, r => r.Label == "TCS Payable");
        Assert.Equal(50_400m, Amount(paid, "Cash (Estimated)"));
    }

    [Fact]
    public void CashFlow_PaysTheTcsWhenItIsDeposited()
    {
        var flow = Report(PaidAndDeposited(), AccountingReportType.CashFlowStatement);

        Assert.Equal(-1_008m, Amount(flow, "TCS Paid to the Government"));
        Assert.Equal(50_400m, Amount(flow, "Net Cash from Operating Activities"));
    }

    [Fact]
    public void TrialBalance_CreditsTcsPayable()
    {
        Assert.Equal(1_008m, Amount(Report(Books(), AccountingReportType.TrialBalance), "TCS Payable", 1));
    }

    [Fact]
    public void IncomeStatement_CountsTheSaleWithoutTheTcs()
    {
        var statement = Report(Books(), AccountingReportType.IncomeStatement);

        Assert.DoesNotContain(statement.Rows, r => r.Values.Any(v => v.Contains("51,408")));
    }
}
