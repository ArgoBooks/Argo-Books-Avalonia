using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// Tests for the ReportChartDataService class.
/// </summary>
public class ReportChartDataServiceTests
{
    private static ReportFilters CreateDefaultFilters() => new()
    {
        StartDate = new DateTime(2024, 1, 1),
        EndDate = new DateTime(2024, 12, 31)
    };

    #region Revenue Chart Tests

    [Fact]
    public void GetRevenueOverTime_NullCompanyData_ReturnsEmptyList()
    {
        var service = new ReportChartDataService(null, CreateDefaultFilters());

        var result = service.GetRevenueOverTime();

        Assert.Empty(result);
    }

    [Fact]
    public void GetRevenueOverTime_EmptyRevenues_ReturnsEmptyList()
    {
        var data = new CompanyData();
        var service = new ReportChartDataService(data, CreateDefaultFilters());

        var result = service.GetRevenueOverTime();

        Assert.Empty(result);
    }

    [Fact]
    public void GetRevenueOverTime_WithData_ReturnsGroupedByDate()
    {
        var data = new CompanyData();
        data.Revenues.Add(new Revenue
        {
            Id = "R1",
            Date = new DateTime(2024, 6, 1),
            Subtotal = 100m,
            Total = 100m
        });
        data.Revenues.Add(new Revenue
        {
            Id = "R2",
            Date = new DateTime(2024, 6, 1),
            Subtotal = 200m,
            Total = 200m
        });
        var service = new ReportChartDataService(data, CreateDefaultFilters());

        var result = service.GetRevenueOverTime();

        Assert.Single(result); // Grouped by date
    }

    [Fact]
    public void GetRevenueDistribution_NullCompanyData_ReturnsEmptyList()
    {
        var service = new ReportChartDataService(null, CreateDefaultFilters());

        var result = service.GetRevenueDistribution();

        Assert.Empty(result);
    }

    #endregion

    #region Expense Chart Tests

    [Fact]
    public void GetExpensesOverTime_NullCompanyData_ReturnsEmptyList()
    {
        var service = new ReportChartDataService(null, CreateDefaultFilters());

        var result = service.GetExpensesOverTime();

        Assert.Empty(result);
    }

    [Fact]
    public void GetExpenseDistribution_NullCompanyData_ReturnsEmptyList()
    {
        var service = new ReportChartDataService(null, CreateDefaultFilters());

        var result = service.GetExpenseDistribution();

        Assert.Empty(result);
    }

    #endregion

    #region Profit Chart Tests

    [Fact]
    public void GetProfitOverTime_NullCompanyData_ReturnsEmptyList()
    {
        var service = new ReportChartDataService(null, CreateDefaultFilters());

        var result = service.GetProfitOverTime();

        Assert.Empty(result);
    }

    #endregion

    #region Combined Series Tests

    [Fact]
    public void GetRevenueVsExpenses_NullCompanyData_ReturnsEmptyList()
    {
        var service = new ReportChartDataService(null, CreateDefaultFilters());

        var result = service.GetRevenueVsExpenses();

        Assert.Empty(result);
    }

    #endregion

    #region Customer Chart Tests

    [Fact]
    public void GetTopCustomersByRevenue_NullCompanyData_ReturnsEmptyList()
    {
        var service = new ReportChartDataService(null, CreateDefaultFilters());

        var result = service.GetTopCustomersByRevenue();

        Assert.Empty(result);
    }

    // A customer's refunds in range come off their revenue, as on the Revenue card and the
    // dashboard's Top Customers widget.
    [Fact]
    public void GetTopCustomersByRevenue_SubtractsRefundsInRange()
    {
        var data = new CompanyData();
        data.Customers.Add(new Core.Models.Entities.Customer { Id = "C1", Name = "Ann" });
        data.Revenues.Add(new Revenue { Id = "R1", CustomerId = "C1", Date = new DateTime(2024, 3, 1), OriginalCurrency = "USD", Total = 100m });
        data.Payments.Add(new Payment { Id = "P1", CustomerId = "C1", IsRefund = true, Amount = -30m, OriginalCurrency = "USD", Date = new DateTime(2024, 3, 5) });
        data.Payments.Add(new Payment { Id = "P2", CustomerId = "C1", IsRefund = true, Amount = -50m, OriginalCurrency = "USD", Date = new DateTime(2025, 3, 5) });

        var result = new ReportChartDataService(data, CreateDefaultFilters()).GetTopCustomersByRevenue();

        Assert.Equal(70d, result.Single().Value);
    }

    // Refunds larger than the range's sales would make a negative slice, which the report pie draws
    // as its absolute value.
    [Fact]
    public void GetTopCustomersByRevenue_LeavesOutCustomersRefundedMoreThanTheyBought()
    {
        var data = new CompanyData();
        data.Customers.Add(new Core.Models.Entities.Customer { Id = "C1", Name = "Ann" });
        data.Revenues.Add(new Revenue { Id = "R1", CustomerId = "C1", Date = new DateTime(2024, 4, 1), OriginalCurrency = "USD", Total = 50m });
        data.Payments.Add(new Payment { Id = "P1", CustomerId = "C1", IsRefund = true, Amount = -600m, OriginalCurrency = "USD", Date = new DateTime(2024, 4, 5) });

        Assert.Empty(new ReportChartDataService(data, CreateDefaultFilters()).GetTopCustomersByRevenue());
    }

    [Fact]
    public void GetCustomerGrowth_NullCompanyData_ReturnsEmptyList()
    {
        var service = new ReportChartDataService(null, CreateDefaultFilters());

        var result = service.GetCustomerGrowth();

        Assert.Empty(result);
    }

    #endregion

    #region Returns/Losses Chart Tests

    [Fact]
    public void GetReturnsOverTime_NullCompanyData_ReturnsEmptyList()
    {
        var service = new ReportChartDataService(null, CreateDefaultFilters());

        var result = service.GetReturnsOverTime();

        Assert.Empty(result);
    }

    [Fact]
    public void GetLossesOverTime_NullCompanyData_ReturnsEmptyList()
    {
        var service = new ReportChartDataService(null, CreateDefaultFilters());

        var result = service.GetLossesOverTime();

        Assert.Empty(result);
    }

    #endregion

    #region Geography Chart Tests

    [Fact]
    public void GetWorldMapData_NullCompanyData_ReturnsEmptyDictionary()
    {
        var service = new ReportChartDataService(null, CreateDefaultFilters());

        var result = service.GetWorldMapData();

        Assert.Empty(result);
    }

    #endregion

    #region Partial-month clamping

    [Fact]
    public void GetAverageTransactionValueBySeries_ClampsPartialMonthToFilterWindow()
    {
        // A sale inside the filter window and another in the same calendar month but outside it.
        var data = new CompanyData();
        data.Revenues.Add(new Revenue { Id = "R1", Date = new DateTime(2024, 1, 10), Total = 100m, OriginalCurrency = "USD" });
        data.Revenues.Add(new Revenue { Id = "R2", Date = new DateTime(2024, 1, 25), Total = 1000m, OriginalCurrency = "USD" });

        var filters = new ReportFilters { StartDate = new DateTime(2024, 1, 5), EndDate = new DateTime(2024, 1, 15) };
        var series = new ReportChartDataService(data, filters).GetAverageTransactionValueBySeries();

        var revenue = series.First(s => s.Name == "Revenue");
        // Only the Jan 10 sale ($100) is within Jan 5-15; the Jan 25 sale must be excluded.
        Assert.Equal(100d, revenue.DataPoints.Single().Value);
    }

    private static double SumOf(List<Core.Models.Charts.ChartSeriesData> series, string name) =>
        series.Where(s => s.Name == name).SelectMany(s => s.DataPoints).Sum(p => p.Value);

    // A sale entered in the afternoon of a month's last day belongs to that month.
    [Fact]
    public void MonthBuckets_IncludeTheWholeLastDayOfTheMonth()
    {
        var data = new CompanyData();
        data.Revenues.Add(new Revenue
        {
            Id = "R1", Date = new DateTime(2024, 1, 31, 14, 30, 0), OriginalCurrency = "USD",
            Subtotal = 100m, TaxAmount = 8m, TaxAmountUSD = 8m, Total = 108m, TotalUSD = 108m
        });
        var service = new ReportChartDataService(data, CreateDefaultFilters());

        Assert.Equal(108d, SumOf(service.GetRevenueVsExpenses(), "Revenue"));
        Assert.Equal(1d, SumOf(service.GetTransactionCountBySeries(), "Revenue"));
        Assert.Equal(8d, SumOf(service.GetTaxCollectedVsPaid(), "Tax Collected"));
    }

    // A bill not paid yet is no purchase made, as on the Analytics Total Transactions card.
    [Fact]
    public void TransactionCount_LeavesOutUnpaidBills()
    {
        var data = new CompanyData();
        data.Expenses.Add(new Expense { Id = "E1", Date = new DateTime(2024, 1, 10), Total = 50m, TotalUSD = 50m });
        data.Expenses.Add(new Expense { Id = "E2", Date = new DateTime(2024, 1, 12), DueDate = new DateTime(2024, 2, 12), Total = 80m, TotalUSD = 80m });
        data.Expenses.Add(new Expense { Id = "E3", Date = new DateTime(2024, 3, 12), DueDate = new DateTime(2024, 4, 12), Total = 80m, TotalUSD = 80m });
        var service = new ReportChartDataService(data, CreateDefaultFilters());

        var counts = service.GetTransactionCountBySeries();

        Assert.Equal(1d, SumOf(counts, "Expenses"));
        Assert.Single(counts.First(s => s.Name == "Expenses").DataPoints);
    }

    // Accounting reports count the whole end day, so a sale in its final second has to reach the
    // charts beside them too.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DateRange_IncludesTheFinalSecondOfTheEndDay(bool usePreset)
    {
        var lastDay = new DateTime(DateTime.Today.Year - 1, 12, 31);
        var data = new CompanyData();
        data.Revenues.Add(new Revenue
        {
            Id = "R1", Date = lastDay.AddDays(1).AddMilliseconds(-500), OriginalCurrency = "USD",
            Subtotal = 100m, Total = 100m, TotalUSD = 100m
        });
        var filters = usePreset
            ? new ReportFilters { DatePresetName = DatePresetNames.LastYear }
            : new ReportFilters { DatePresetName = DatePresetNames.Custom, StartDate = lastDay.AddMonths(-1), EndDate = lastDay };

        Assert.Equal(100d, new ReportChartDataService(data, filters).GetRevenueOverTime().Sum(p => p.Value));
    }

    // A range that starts partway through a month counts only that month's tax from inside the range,
    // as the other month-bucketed charts do.
    [Fact]
    public void TaxCharts_ClampPartialMonthsToTheSelectedRange()
    {
        var data = new CompanyData();
        data.Revenues.Add(new Revenue
        {
            Id = "R1", Date = new DateTime(2024, 8, 3), OriginalCurrency = "USD",
            Subtotal = 100m, TaxAmount = 10m, TaxAmountUSD = 10m, Total = 110m, TotalUSD = 110m
        });
        data.Revenues.Add(new Revenue
        {
            Id = "R2", Date = new DateTime(2024, 8, 20), OriginalCurrency = "USD",
            Subtotal = 50m, TaxAmount = 5m, TaxAmountUSD = 5m, Total = 55m, TotalUSD = 55m
        });
        var filters = new ReportFilters { StartDate = new DateTime(2024, 8, 12), EndDate = new DateTime(2024, 9, 10) };
        var service = new ReportChartDataService(data, filters);

        Assert.Equal(5d, SumOf(service.GetTaxCollectedVsPaid(), "Tax Collected"));
        Assert.Equal(5d, SumOf(service.GetExpenseVsRevenueTax(), "Revenue Tax"));
    }

    // Tax on a sale not yet paid isn't collected (Rule 2), and a refund hands its tax back on the
    // refund's own date, as the Tax Summary report counts it.
    [Fact]
    public void TaxCharts_CountPaidSalesOnly_AndTakeRefundTaxOff()
    {
        var data = new CompanyData();
        data.Invoices.Add(new Invoice { Id = "INV-1", Total = 110m, TaxAmount = 10m });
        data.Revenues.Add(new Revenue
        {
            Id = "R1", Date = new DateTime(2024, 3, 5), OriginalCurrency = "USD", InvoiceId = "INV-1",
            Subtotal = 100m, TaxAmount = 10m, TaxAmountUSD = 10m, Total = 110m, TotalUSD = 110m
        });
        data.Revenues.Add(new Revenue
        {
            Id = "R2", Date = new DateTime(2024, 3, 6), OriginalCurrency = "USD",
            PaymentStatus = Core.Enums.RevenuePaymentStatus.Unpaid,
            Subtotal = 200m, TaxAmount = 20m, TaxAmountUSD = 20m, Total = 220m, TotalUSD = 220m
        });
        data.Payments.Add(new Payment
        {
            Id = "PAY-R", InvoiceId = "INV-1", IsRefund = true, Amount = -55m, AmountUSD = -55m,
            OriginalCurrency = "USD", Date = new DateTime(2024, 4, 2)
        });
        var service = new ReportChartDataService(data, CreateDefaultFilters());

        // $10 collected in March; the half refund in April hands $5 of it back.
        Assert.Equal(5d, SumOf(service.GetTaxCollectedVsPaid(), "Tax Collected"));
        Assert.Equal(5d, SumOf(service.GetExpenseVsRevenueTax(), "Revenue Tax"));
        Assert.Equal(5d, service.GetTaxLiabilityOverTime().Sum(p => p.Value));
        Assert.Equal(10d, service.GetTaxByProduct().Sum(p => p.Value));
    }

    // Return and loss amounts are in their sale's or purchase's currency, so the monthly totals convert
    // each record from that currency before summing rather than treating the sum as USD.
    [Fact]
    public void ReturnAndLossImpact_ConvertEachRecordFromItsOwnCurrency()
    {
        var data = new CompanyData();
        data.Revenues.Add(new Revenue { Id = "R-EUR", Date = new DateTime(2024, 5, 1), OriginalCurrency = "EUR", Total = 100m });
        data.Returns.Add(new Core.Models.Tracking.Return { Id = "RET-1", OriginalTransactionId = "R-EUR", ReturnDate = new DateTime(2024, 5, 3), RefundAmount = 40m });
        data.Returns.Add(new Core.Models.Tracking.Return { Id = "RET-2", OriginalTransactionId = "R-EUR", ReturnDate = new DateTime(2024, 5, 9), RefundAmount = 10m });
        data.LostDamaged.Add(new Core.Models.Tracking.LostDamaged { Id = "LOST-1", DateDiscovered = new DateTime(2024, 5, 4), ValueLost = 30m });
        var filters = new ReportFilters
        {
            StartDate = new DateTime(2024, 1, 1), EndDate = new DateTime(2024, 12, 31),
            IncludeReturns = true, IncludeLosses = true
        };
        var service = new ReportChartDataService(data, filters);
        var seen = new List<string>();
        decimal? Convert(decimal amount, string currency, DateTime date)
        {
            seen.Add(currency);
            return currency == "EUR" ? amount * 2m : amount;
        }

        Assert.Equal(100d, service.GetReturnFinancialImpact(Convert).Sum(p => p.Value));
        Assert.Equal(30d, service.GetLossFinancialImpact(Convert).Sum(p => p.Value));
        Assert.Equal(["EUR", "EUR"], seen.Take(2));
    }

    // The returns and losses comparisons count only what falls inside the range, and a month whose
    // only entries are outside it gets no bar.
    [Fact]
    public void ReturnAndLossComparisons_ClampPartialMonthsToTheSelectedRange()
    {
        var data = new CompanyData();
        data.Returns.Add(new Core.Models.Tracking.Return { Id = "RET-1", ReturnDate = new DateTime(2024, 8, 3) });
        data.Returns.Add(new Core.Models.Tracking.Return { Id = "RET-2", ReturnDate = new DateTime(2024, 8, 20) });
        data.Returns.Add(new Core.Models.Tracking.Return { Id = "RET-3", ReturnDate = new DateTime(2024, 9, 20) });
        data.LostDamaged.Add(new Core.Models.Tracking.LostDamaged { Id = "LOST-1", DateDiscovered = new DateTime(2024, 8, 3) });
        data.LostDamaged.Add(new Core.Models.Tracking.LostDamaged { Id = "LOST-2", DateDiscovered = new DateTime(2024, 8, 20) });
        data.LostDamaged.Add(new Core.Models.Tracking.LostDamaged { Id = "LOST-3", DateDiscovered = new DateTime(2024, 9, 20) });
        var filters = new ReportFilters
        {
            StartDate = new DateTime(2024, 8, 12), EndDate = new DateTime(2024, 9, 10),
            IncludeReturns = true, IncludeLosses = true
        };
        var service = new ReportChartDataService(data, filters);

        var returns = service.GetExpenseVsRevenueReturns();
        var losses = service.GetExpenseVsRevenueLosses();

        Assert.Equal(1d, SumOf(returns, "Revenue Returns"));
        Assert.Equal(1d, SumOf(losses, "Expense Losses"));
        Assert.Single(returns.First(s => s.Name == "Revenue Returns").DataPoints);
        Assert.Single(losses.First(s => s.Name == "Expense Losses").DataPoints);
    }

    [Fact]
    public void ReturnsComparison_SplitsCustomerReturnsFromReturnsToSuppliers()
    {
        var data = new CompanyData();
        data.Returns.Add(new Core.Models.Tracking.Return { Id = "RET-1", ReturnDate = new DateTime(2024, 8, 3) });
        data.Returns.Add(new Core.Models.Tracking.Return { Id = "RET-2", ReturnDate = new DateTime(2024, 8, 5), ReturnType = "Expense" });
        data.Returns.Add(new Core.Models.Tracking.Return { Id = "RET-3", ReturnDate = new DateTime(2024, 8, 9), ReturnType = "Expense" });
        var filters = new ReportFilters { StartDate = new DateTime(2024, 8, 1), EndDate = new DateTime(2024, 8, 31), IncludeReturns = true };

        var returns = new ReportChartDataService(data, filters).GetExpenseVsRevenueReturns();

        Assert.Equal((1d, 2d), (SumOf(returns, "Revenue Returns"), SumOf(returns, "Expense Returns")));
    }

    // A supplier's refund is money coming back, so it never adds to what returns cost.
    [Fact]
    public void ReturnFinancialImpact_LeavesOutReturnsToSuppliers()
    {
        var data = new CompanyData();
        data.Returns.Add(new Core.Models.Tracking.Return { Id = "RET-1", ReturnDate = new DateTime(2024, 8, 3), RefundAmount = 40m });
        data.Returns.Add(new Core.Models.Tracking.Return { Id = "RET-2", ReturnDate = new DateTime(2024, 8, 5), RefundAmount = 90m, ReturnType = "Expense" });
        var filters = new ReportFilters { StartDate = new DateTime(2024, 8, 1), EndDate = new DateTime(2024, 8, 31), IncludeReturns = true };
        var service = new ReportChartDataService(data, filters);

        Assert.Equal(40d, service.GetReturnFinancialImpact().Sum(p => p.Value));
        Assert.Equal(40d, service.GetReturnFinancialImpactDaily().Sum(p => p.Value));
    }

    // $500 paid Jan 5 and refunded Jan 20 nets to nothing, as it does on the Revenue card. The daily
    // series feeds the dashboard and Analytics chart and the non-USD report path.
    [Fact]
    public void RevenueVsExpensesDaily_TakesOffRefundsOnTheirOwnDay()
    {
        var data = new CompanyData();
        data.Revenues.Add(new Revenue
        {
            Id = "R1", InvoiceId = "INV-1", Date = new DateTime(2024, 1, 5), OriginalCurrency = "USD",
            Subtotal = 500m, Total = 500m, TotalUSD = 500m
        });
        data.Payments.Add(new Payment
        {
            Id = "PAY-2", InvoiceId = "INV-1", Date = new DateTime(2024, 1, 20), OriginalCurrency = "USD",
            Amount = -500m, AmountUSD = -500m, IsRefund = true
        });
        var filters = new ReportFilters { StartDate = new DateTime(2024, 1, 1), EndDate = new DateTime(2024, 1, 31) };
        var service = new ReportChartDataService(data, filters);

        Assert.Equal(0d, SumOf(service.GetRevenueVsExpensesDaily(), "Revenue"));
        Assert.Equal(0d, SumOf(service.GetRevenueVsExpensesConverted((usd, _) => usd), "Revenue"));
    }

    #endregion

    [Fact]
    public void TaxRateDistribution_TransactionWithTaxButNoRate_UsesTheRateItsTaxWorksOutTo()
    {
        // An imported sale of $100 plus $13 tax, with no rate saved: 13%.
        var data = new CompanyData();
        data.Revenues.Add(new Revenue { Id = "REV-1", Date = new DateTime(2024, 3, 5), OriginalCurrency = "USD", Total = 113m, TaxAmount = 13m });
        data.Revenues.Add(new Revenue { Id = "REV-2", Date = new DateTime(2024, 3, 6), OriginalCurrency = "USD", Total = 50m });
        var filters = new ReportFilters { StartDate = new DateTime(2024, 3, 1), EndDate = new DateTime(2024, 3, 31) };

        var (revenueRates, _, labels) = new ReportChartDataService(data, filters).GetTaxRateDistribution();

        Assert.Equal(new[] { "0%", "11-15%" }, labels);
        Assert.Equal(new[] { 1d, 1d }, revenueRates.Select(p => p.Value));
    }

    // A BC sale of 100.00 in January 2027 with 5.00 GST owed to CRA and 7.00 PST owed to BC.
    private static CompanyData BcCompany(SalesTaxRulesService rules)
    {
        var data = SalesTaxSchemesTests.Company("Canada", "BC", "CAD",
            SalesTaxSchemesTests.Registration("CA", "ca-cra", "regular", ""),
            SalesTaxSchemesTests.Registration("CA", "ca-bc", "regular", ""));
        SalesTaxSchemesTests.Sale(data, rules, "CA:gst-pst-bc", 100.00m, new DateTime(2027, 1, 15), "CAD");
        return data;
    }

    private static readonly ReportFilters Q1Of2027 = new() { StartDate = new DateTime(2027, 1, 1), EndDate = new DateTime(2027, 3, 31) };

    [Fact]
    public void TaxRateDistribution_TheBcSale_CountsItsGstAndPstRates()
    {
        var rules = SalesTaxTestRules.Service("CA");

        var (revenueRates, _, labels) = new ReportChartDataService(BcCompany(rules), Q1Of2027) { SalesTaxRules = rules }.GetTaxRateDistribution();

        // 5% is in the 1-5% bracket and 7% in the 6-10% one, where the sale's combined 12% would be 11-15%.
        Assert.Equal(new[] { "1-5%", "6-10%" }, labels);
        Assert.Equal(new[] { 1d, 1d }, revenueRates.Select(p => p.Value));
    }

    [Fact]
    public void TaxCollectedVsPaid_ByAgency_SplitsTheBcSale()
    {
        var rules = SalesTaxTestRules.Service("CA");
        var service = new ReportChartDataService(BcCompany(rules), Q1Of2027) { SalesTaxRules = rules };

        var split = service.GetTaxCollectedVsPaid(byAgency: true);

        Assert.Equal(5d, SumOf(split, "Canada Revenue Agency"));
        Assert.Equal(7d, SumOf(split, "British Columbia Ministry of Finance"));
        Assert.DoesNotContain(split, s => s.Name == "Tax Collected");
        Assert.Contains(split, s => s.Name == "Tax Paid");
        Assert.Equal(12d, SumOf(service.GetTaxCollectedVsPaid(), "Tax Collected"));
    }
}
