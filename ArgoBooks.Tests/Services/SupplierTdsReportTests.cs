using System.Reflection;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>The accounting reports on Shree Ganesh Interiors' bills: the supplier is owed the bill less its TDS, the government the TDS until it is paid.</summary>
[Collection("ExchangeRateSingleton")]
public class SupplierTdsReportTests : IDisposable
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

    /// <summary>October's bill paid on 25 October less its ₹450, November's paid in full, December's still owed less its ₹630, and October's TDS paid on 6 November.</summary>
    private static CompanyData Books()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "India";
        data.Settings.Company.BusinessType = CompanyInfo.SoleProprietorship;
        data.Settings.Company.India = new CompanyIndia { Pan = "AKXPD4821M", Tan = "PNED12345F", TurnoverLastYear = 2_40_00_000m };
        data.Settings.Localization.Currency = "INR";
        data.Suppliers.Add(new Supplier
        {
            Id = "SUP-006", Name = "Shree Ganesh Interiors",
            India = new SupplierIndia { Pan = "AWZPS7711K", DeductTds = true, TdsPayment = TdsPayment.ContractWork }
        });
        data.InvalidateLookupCaches();

        Bill(data, "PUR-001", new DateTime(2026, 10, 18), 45_000m, paidOn: new DateTime(2026, 10, 25));
        Bill(data, "PUR-002", new DateTime(2026, 11, 25), 25_000m, paidOn: new DateTime(2026, 11, 30));
        Bill(data, "PUR-003", new DateTime(2026, 12, 22), 38_000m, paidOn: null);
        SupplierTdsBook.AddDeposit(data, new SupplierTdsDeposit { Month = new DateTime(2026, 10, 1), PaidOn = new DateTime(2026, 11, 6), Tax = 450m, BsrCode = "0510308", ChallanNumber = "00287" });
        return data;
    }

    private static void Bill(CompanyData data, string id, DateTime date, decimal total, DateTime? paidOn)
    {
        var bill = new Expense
        {
            Id = id, Date = date, Description = "Carpentry", SupplierId = "SUP-006", OriginalCurrency = "INR", Amount = total, Total = total, TotalUSD = total,
            DueDate = date.AddDays(30), PaidDate = paidOn, CreatedAt = date,
            LineItems = [new LineItem { Description = "Carpentry", Quantity = 1, UnitPrice = total }]
        };
        bill.Tds = SupplierTds.DeductionFor(data, bill);
        data.Expenses.Add(bill);
    }

    [Fact]
    public void BalanceSheet_OwesTheSupplierTheBillLessItsTds_AndTheGovernmentTheTdsNotYetPaid()
    {
        var sheet = Report(Books(), AccountingReportType.BalanceSheet);

        Assert.Equal(37_370m, Amount(sheet, "Trade Creditors"));
        Assert.Equal(630m, Amount(sheet, "TDS Payable"));
        Assert.Equal(-70_000m, Amount(sheet, "Cash (Estimated)"));
        Assert.Equal(38_000m, Amount(sheet, "TOTAL LIABILITIES"));
        Assert.Equal(Amount(sheet, "TOTAL ASSETS"), Amount(sheet, "TOTAL LIABILITIES & EQUITY"));
    }

    [Fact]
    public void BalanceSheet_DropsTheTdsOnceItIsPaid()
    {
        var data = Books();
        data.Expenses.Single(e => e.Id == "PUR-003").PaidDate = new DateTime(2026, 12, 28);
        SupplierTdsBook.AddDeposit(data, new SupplierTdsDeposit { Month = new DateTime(2026, 12, 1), PaidOn = new DateTime(2026, 12, 30), Tax = 630m });

        var sheet = Report(data, AccountingReportType.BalanceSheet);

        Assert.DoesNotContain(sheet.Rows, r => r.Label == "TDS Payable");
        Assert.Equal(-1_08_000m, Amount(sheet, "Cash (Estimated)"));
    }

    [Fact]
    public void CashFlow_PaysTheSupplierTheNetAmount_AndTheTdsWhenItIsDeposited()
    {
        var flow = Report(Books(), AccountingReportType.CashFlowStatement);

        Assert.Equal(-69_550m, Amount(flow, "Cash Paid for Expenses"));
        Assert.Equal(-450m, Amount(flow, "TDS Paid to the Government"));
        Assert.Equal(-70_000m, Amount(flow, "Net Cash from Operating Activities"));
    }

    [Fact]
    public void UnpaidBills_AndTheirAging_ShowWhatTheSupplierIsOwed()
    {
        var data = Books();

        Assert.Equal(37_370m, Amount(Report(data, AccountingReportType.AccountsPayableAging), "TOTAL", 5));
        Assert.Equal(37_370m, Amount(Report(data, AccountingReportType.UnpaidBills), "PUR-003", 4));
    }

    [Fact]
    public void TrialBalance_CreditsTdsPayable()
    {
        Assert.Equal(630m, Amount(Report(Books(), AccountingReportType.TrialBalance), "TDS Payable", 1));
    }

    [Fact]
    public void IncomeStatement_StillCountsTheWholeBill()
    {
        Assert.Equal(1_08_000m, Amount(Report(Books(), AccountingReportType.IncomeStatement), "Total Overheads"));
    }
}
