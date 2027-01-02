using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Charts;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services;

/// <summary>
/// Service for generating chart data for reports.
/// </summary>
public class ReportChartDataService(CompanyData? companyData, ReportFilters filters)
{
    // Keyed on the level too, so a country result is never served to a request for states.
    private readonly Dictionary<(ChartDataType, GeoLevel), object> _cache = new();

    /// <summary>The rules that name each agency in the tax charts; null uses the app's shared rules.</summary>
    public SalesTaxRulesService? SalesTaxRules { get; init; }

    /// <summary>
    /// Gets the date range based on filters (delegates to shared ReportFilters.GetDateRange).
    /// </summary>
    private (DateTime Start, DateTime End) GetDateRange() => filters.GetDateRange(companyData?.GetEarliestDate(), FinancialYear.For(companyData));

    #region Revenue Charts

    /// <summary>
    /// Gets revenue over time data (in USD for consistent calculations).
    /// </summary>
    public List<ChartDataPoint> GetRevenueOverTime()
    {
        if (companyData?.Revenues == null)
            return [];

        var (startDate, endDate) = GetDateRange();

        var grossByDay = NetRevenueByDayUSD(startDate, endDate);

        return grossByDay
            .OrderBy(kv => kv.Key)
            .Select(kv => new ChartDataPoint
            {
                Label = kv.Key.ToString("MMM dd"),
                Value = (double)kv.Value,
                Date = kv.Key
            })
            .ToList();
    }

    /// <summary>
    /// Gets revenue distribution by category (in USD).
    /// Allocates multi-line-item transactions proportionally across categories.
    /// </summary>
    public List<ChartDataPoint> GetRevenueDistribution(Func<decimal, DateTime, decimal>? toDisplay = null)
    {
        if (companyData?.Revenues == null)
            return [];

        var (startDate, endDate) = GetDateRange();

        var categoryTotals = new Dictionary<string, decimal>();

        foreach (var s in companyData.Revenues
            .Where(s => s.Date >= startDate && s.Date <= endDate)
            .Where(RevenueAggregator.IsCollected))
        {
            AddGrossByCategory(categoryTotals, s, toDisplay);
        }

        return categoryTotals
            .Select(kvp => new ChartDataPoint { Label = kvp.Key, Value = (double)kvp.Value })
            .OrderByDescending(p => p.Value)
            .ToList();
    }

    #endregion

    #region Expense Charts

    /// <summary>
    /// Gets expenses over time data (in USD for consistent calculations).
    /// </summary>
    public List<ChartDataPoint> GetExpensesOverTime()
    {
        if (companyData?.Expenses == null)
            return [];

        var (startDate, endDate) = GetDateRange();

        return ExpensesByDayUSD(startDate, endDate)
            .OrderBy(kv => kv.Key)
            .Select(kv => new ChartDataPoint
            {
                Label = kv.Key.ToString("MMM dd"),
                Value = (double)kv.Value,
                Date = kv.Key
            })
            .ToList();
    }

    /// <summary>
    /// Gets expense distribution by category (in USD).
    /// Allocates multi-line-item transactions proportionally across categories.
    /// </summary>
    public List<ChartDataPoint> GetExpenseDistribution(Func<decimal, DateTime, decimal>? toDisplay = null)
    {
        if (companyData?.Expenses == null)
            return [];

        var (startDate, endDate) = GetDateRange();

        var categoryTotals = new Dictionary<string, decimal>();

        foreach (var p in PaidExpenses.Where(p => p.Date >= startDate && p.Date <= endDate))
        {
            // Wages and remittances have no product to take a category from, so they get their own slice.
            if (PayrollExpenseIds.Contains(p.Id))
                categoryTotals[Payroll] = categoryTotals.GetValueOrDefault(Payroll) + (toDisplay != null ? toDisplay(p.EffectiveTotalUSD, p.Date) : p.EffectiveTotalUSD);
            else
                AddGrossByCategory(categoryTotals, p, toDisplay);
        }

        return categoryTotals
            .Select(kvp => new ChartDataPoint { Label = kvp.Key, Value = (double)kvp.Value })
            .OrderByDescending(p => p.Value)
            .ToList();
    }

    /// <summary>The group for money no category can take. Not "Other", which pie charts already use for their smallest slices put together.</summary>
    private const string Uncategorized = "Uncategorized";

    private const string Payroll = "Payroll";

    private HashSet<string>? _payrollExpenseIds;

    /// <summary>Every expense a pay run recorded: wages paid to employees and remittances paid to the tax agencies.</summary>
    private HashSet<string> PayrollExpenseIds => _payrollExpenseIds ??= PayrollBooks.ExpenseIds(companyData!);

    /// <summary>
    /// Adds a transaction's gross USD amount to its lines' product categories, shared out by
    /// <see cref="LineAllocation"/>; what no line can take goes to "Uncategorized". Each share is converted at
    /// the transaction's own date before adding up (Rule 4); without a converter it stays USD.
    /// </summary>
    private void AddGrossByCategory(Dictionary<string, decimal> categoryTotals, Transaction txn,
        Func<decimal, DateTime, decimal>? toDisplay)
    {
        void Add(string category, decimal amount) => categoryTotals[category] = categoryTotals.GetValueOrDefault(category) + amount;

        var allocation = toDisplay != null
            ? LineAllocation.Allocate(txn, LineAllocationBasis.Gross, toDisplay)
            : LineAllocation.Allocate(txn, LineAllocationBasis.Gross);
        if (!allocation.IsSplit)
        {
            Add(Uncategorized, allocation.UnallocatedUSD);
            return;
        }

        foreach (var (li, amount) in allocation.Shares)
        {
            var product = li.ProductId != null ? companyData!.GetProduct(li.ProductId) : null;
            var categoryName = product?.CategoryId != null
                ? companyData!.GetCategory(product.CategoryId)?.Name ?? Uncategorized
                : Uncategorized;
            Add(categoryName, amount);
        }
    }

    #endregion

    #region Financial Charts

    /// <summary>
    /// Gets profit over time data (in USD for consistent calculations).
    /// </summary>
    public List<ChartDataPoint> GetProfitOverTime()
    {
        if (companyData == null)
            return [];

        var (startDate, endDate) = GetDateRange();

        // ProfitCalculator owns the formula (pre-tax revenue − expenses − pre-tax refunds), keyed by the day each component happened. See docs/Calculations.md §2 and §8.
        return ProfitCalculator.CalculateNetProfitByDayUSD(companyData, startDate, endDate)
            .OrderBy(kv => kv.Key)
            .Select(kv => new ChartDataPoint
            {
                Label = kv.Key.ToString("MMM dd"),
                Value = (double)kv.Value,
                Date = kv.Key
            })
            .ToList();
    }

    /// <summary>
    /// Gets revenue vs expenses comparison data.
    /// </summary>
    public List<ChartSeriesData> GetRevenueVsExpenses()
    {
        if (companyData == null)
            return [];

        var (startDate, endDate) = GetDateRange();

        // Built from the daily series so wide ranges keep refund-only days and bucket by week as the
        // converted path does.
        var daily = GetRevenueVsExpensesDaily();
        var bucket = GetTimeBucket(startDate, endDate);
        return bucket == TimeBucket.Day || daily.Count == 0 ? daily : RebucketSeriesSum(daily, bucket);
    }

    /// <summary>
    /// Gets revenue vs expenses data grouped by day for granular display.
    /// </summary>
    public List<ChartSeriesData> GetRevenueVsExpensesDaily()
    {
        if (companyData == null)
            return [];

        var (startDate, endDate) = GetDateRange();

        var salesByDay = NetRevenueByDayUSD(startDate, endDate);
        var purchasesByDay = ExpensesByDayUSD(startDate, endDate);

        var allDays = salesByDay.Keys.Union(purchasesByDay.Keys).OrderBy(d => d).ToList();

        if (allDays.Count == 0)
            return [];

        var revenueData = allDays.Select(key => new ChartDataPoint
        {
            Label = key.ToString("MMM dd"),
            Value = (double)salesByDay.GetValueOrDefault(key),
            Date = key
        }).ToList();

        var expenseData = allDays.Select(key => new ChartDataPoint
        {
            Label = key.ToString("MMM dd"),
            Value = (double)purchasesByDay.GetValueOrDefault(key),
            Date = key
        }).ToList();

        return
        [
            new ChartSeriesData { Name = ChartSeriesData.ExpensesName, Color = AppColors.ExpenseRed, DataPoints = expenseData },
            new ChartSeriesData { Name = ChartSeriesData.RevenueName, Color = AppColors.Success, DataPoints = revenueData }
        ];
    }

    /// <summary>
    /// Revenue vs Expenses already in the display currency: converts each DAY's value at that day's OWN
    /// rate (via <paramref name="toDisplay"/>) BEFORE bucketing to the report's granularity. A wide
    /// range must never convert a month total at the month-start date, whose exact-date rate is usually
    /// uncached, because that falls back to the raw USD figure. Mirrors the dashboard / analytics path
    /// (docs/Calculations.md Rule 4).
    /// </summary>
    public List<ChartSeriesData> GetRevenueVsExpensesConverted(Func<decimal, DateTime, decimal> toDisplay)
    {
        var daily = GetRevenueVsExpensesDaily();
        if (daily.Count == 0)
            return daily;

        foreach (var series in daily)
            foreach (var point in series.DataPoints)
                if (point.Date.HasValue)
                    point.Value = (double)toDisplay((decimal)point.Value, point.Date.Value);

        var (startDate, endDate) = GetDateRange();
        var bucket = GetTimeBucket(startDate, endDate);
        return bucket == TimeBucket.Day ? daily : RebucketSeriesSum(daily, bucket);
    }

    #endregion

    #region Transaction Charts

    /// <summary>
    /// Gets average transaction value over time with separate series for revenue and expense transactions.
    /// </summary>
    public List<ChartSeriesData> GetAverageTransactionValueBySeries(Func<decimal, DateTime, decimal>? toDisplay = null)
    {
        if (companyData == null)
            return [];

        var (startDate, endDate) = GetDateRange();

        var allMonths = GetMonthsBetween(startDate, endDate).ToList();

        // Filter to only months with actual transaction data
        var monthsWithData = allMonths.Where(month => MonthHasTransactions(month, startDate, endDate)).ToList();

        if (monthsWithData.Count == 0)
            return [];

        var revenueData = monthsWithData.Select(month =>
        {
            // Clamp month bounds to the filter window so a partial month only averages data inside
            // the user's selection (matches GetRevenueVsExpenses).
            var (clampedStart, clampedEnd) = MonthWindow(month, startDate, endDate);

            // Paid-only: average should reflect typical collected revenue,
            // not paddled by unpaid invoices that may never come in.
            var transactions = companyData.Revenues
                .Where(s => s.Date >= clampedStart && s.Date <= clampedEnd)
                .Where(RevenueAggregator.IsCollected)
                .Select(s => toDisplay != null ? toDisplay(s.EffectiveTotalUSD, s.Date) : s.EffectiveTotalUSD)
                .ToList();

            return new ChartDataPoint
            {
                Label = month.ToString("MMM yyyy"),
                Value = transactions.Count > 0 ? (double)transactions.Average() : 0,
                Date = month
            };
        }).ToList();

        var expenseData = monthsWithData.Select(month =>
        {
            var (clampedStart, clampedEnd) = MonthWindow(month, startDate, endDate);

            var transactions = PaidExpenses
                .Where(p => p.Date >= clampedStart && p.Date <= clampedEnd)
                .Select(p => toDisplay != null ? toDisplay(p.EffectiveTotalUSD, p.Date) : p.EffectiveTotalUSD)
                .ToList();

            return new ChartDataPoint
            {
                Label = month.ToString("MMM yyyy"),
                Value = transactions.Count > 0 ? (double)transactions.Average() : 0,
                Date = month
            };
        }).ToList();

        return
        [
            new ChartSeriesData { Name = ChartSeriesData.ExpensesName, Color = AppColors.ExpenseRed, DataPoints = expenseData },
            new ChartSeriesData { Name = ChartSeriesData.RevenueName, Color = AppColors.Success, DataPoints = revenueData }
        ];
    }

    /// <summary>
    /// Gets transaction count over time with separate series for revenue and expense transactions.
    /// </summary>
    public List<ChartSeriesData> GetTransactionCountBySeries()
    {
        if (companyData == null)
            return [];

        var (startDate, endDate) = GetDateRange();

        var allMonths = GetMonthsBetween(startDate, endDate).ToList();

        // Filter to only months with actual transaction data
        var monthsWithData = allMonths.Where(month => MonthHasTransactions(month, startDate, endDate)).ToList();

        if (monthsWithData.Count == 0)
            return [];

        var revenueData = monthsWithData.Select(month =>
        {
            var (clampedStart, clampedEnd) = MonthWindow(month, startDate, endDate);

            return new ChartDataPoint
            {
                Label = month.ToString("MMM yyyy"),
                // Match the paired "Average Transaction Value" chart, which averages only collected revenue. Counting unpaid invoices here would make Count * Avg disagree with Total Revenue.
                Value = companyData.Revenues
                    .Where(RevenueAggregator.IsCollected)
                    .Count(s => s.Date >= clampedStart && s.Date <= clampedEnd),
                Date = month
            };
        }).ToList();

        var expenseData = monthsWithData.Select(month =>
        {
            var (clampedStart, clampedEnd) = MonthWindow(month, startDate, endDate);

            return new ChartDataPoint
            {
                Label = month.ToString("MMM yyyy"),
                Value = PaidExpenses.Count(p => p.Date >= clampedStart && p.Date <= clampedEnd),
                Date = month
            };
        }).ToList();

        return
        [
            new ChartSeriesData { Name = ChartSeriesData.ExpensesName, Color = AppColors.ExpenseRed, DataPoints = expenseData },
            new ChartSeriesData { Name = ChartSeriesData.RevenueName, Color = AppColors.Success, DataPoints = revenueData }
        ];
    }

    /// <summary>
    /// Gets average transaction value over time grouped by day with separate series for revenue and expense transactions.
    /// </summary>
    public List<ChartSeriesData> GetAverageTransactionValueDailyBySeries()
    {
        if (companyData == null)
            return [];

        var (startDate, endDate) = GetDateRange();

        var revenueValuesByDate = new Dictionary<DateTime, List<decimal>>();
        var expenseValuesByDate = new Dictionary<DateTime, List<decimal>>();

        // Only average collected revenue, unpaid invoices aren't actual
        // transactions in cash-basis terms.
        foreach (var revenue in companyData.Revenues
                     .Where(s => s.Date >= startDate && s.Date <= endDate)
                     .Where(RevenueAggregator.IsCollected))
        {
            var date = revenue.Date.Date;
            if (!revenueValuesByDate.ContainsKey(date))
                revenueValuesByDate[date] = [];
            revenueValuesByDate[date].Add(revenue.EffectiveTotalUSD);
        }

        foreach (var expense in PaidExpenses.Where(p => p.Date >= startDate && p.Date <= endDate))
        {
            var date = expense.Date.Date;
            if (!expenseValuesByDate.ContainsKey(date))
                expenseValuesByDate[date] = [];
            expenseValuesByDate[date].Add(expense.EffectiveTotalUSD);
        }

        // Combine all dates
        var allDates = revenueValuesByDate.Keys.Union(expenseValuesByDate.Keys).OrderBy(d => d).ToList();

        if (allDates.Count == 0)
            return [];

        var revenueData = allDates.Select(date => new ChartDataPoint
        {
            Label = date.ToString("MMM dd"),
            Value = revenueValuesByDate.TryGetValue(date, out var values) && values.Count > 0 ? (double)values.Average() : 0,
            Date = date
        }).ToList();

        var expenseData = allDates.Select(date => new ChartDataPoint
        {
            Label = date.ToString("MMM dd"),
            Value = expenseValuesByDate.TryGetValue(date, out var values) && values.Count > 0 ? (double)values.Average() : 0,
            Date = date
        }).ToList();

        return
        [
            new ChartSeriesData { Name = ChartSeriesData.ExpensesName, Color = AppColors.ExpenseRed, DataPoints = expenseData },
            new ChartSeriesData { Name = ChartSeriesData.RevenueName, Color = AppColors.Success, DataPoints = revenueData }
        ];
    }

    /// <summary>
    /// Gets transaction count over time grouped by day with separate series for revenue and expense transactions.
    /// </summary>
    public List<ChartSeriesData> GetTransactionCountDailyBySeries()
    {
        if (companyData == null)
            return [];

        var (startDate, endDate) = GetDateRange();

        var revenueCountsByDate = new Dictionary<DateTime, int>();
        var expenseCountsByDate = new Dictionary<DateTime, int>();

        // Match the paired daily Average chart, count only collected revenue.
        foreach (var revenue in companyData.Revenues
                     .Where(s => s.Date >= startDate && s.Date <= endDate)
                     .Where(RevenueAggregator.IsCollected))
        {
            var date = revenue.Date.Date;
            revenueCountsByDate[date] = revenueCountsByDate.GetValueOrDefault(date, 0) + 1;
        }

        foreach (var expense in PaidExpenses.Where(p => p.Date >= startDate && p.Date <= endDate))
        {
            var date = expense.Date.Date;
            expenseCountsByDate[date] = expenseCountsByDate.GetValueOrDefault(date, 0) + 1;
        }

        // Combine all dates
        var allDates = revenueCountsByDate.Keys.Union(expenseCountsByDate.Keys).OrderBy(d => d).ToList();

        if (allDates.Count == 0)
            return [];

        var revenueData = allDates.Select(date => new ChartDataPoint
        {
            Label = date.ToString("MMM dd"),
            Value = revenueCountsByDate.GetValueOrDefault(date, 0),
            Date = date
        }).ToList();

        var expenseData = allDates.Select(date => new ChartDataPoint
        {
            Label = date.ToString("MMM dd"),
            Value = expenseCountsByDate.GetValueOrDefault(date, 0),
            Date = date
        }).ToList();

        return
        [
            new ChartSeriesData { Name = ChartSeriesData.ExpensesName, Color = AppColors.ExpenseRed, DataPoints = expenseData },
            new ChartSeriesData { Name = ChartSeriesData.RevenueName, Color = AppColors.Success, DataPoints = revenueData }
        ];
    }

    #endregion

    #region Geographic Charts

    /// <summary>
    /// Gets sales by customer country.
    /// </summary>
    public List<ChartDataPoint> GetRevenueByCountryOfOrigin(
        Func<decimal, DateTime, decimal>? toDisplay = null, GeoLevel level = GeoLevel.Country,
        Func<string?, string?, string?>? regionName = null)
    {
        return GetRevenueByCustomerCountry(toDisplay, level, regionName);
    }

    // A region or a city name means little alone, so each one carries what contains it.
    private static string GeoLabel(Address? address, GeoLevel level, Func<string?, string?, string?>? regionName)
    {
        if (address == null) return "Unknown";

        var region = string.IsNullOrWhiteSpace(address.State)
            ? string.Empty
            : regionName?.Invoke(address.Country, address.State) ?? address.State;

        return level switch
        {
            GeoLevel.City => Join(address.City, string.IsNullOrWhiteSpace(region) ? address.Country : region),
            GeoLevel.Region => Join(region, address.Country),
            _ => string.IsNullOrWhiteSpace(address.Country) ? "Unknown" : address.Country
        };
    }

    private static string Join(string? name, string? within) =>
        string.IsNullOrWhiteSpace(name) ? "Unknown"
        : string.IsNullOrWhiteSpace(within) ? name
        : $"{name}, {within}";

    /// <summary>
    /// Gets sales grouped by customer country.
    /// Used for geographic distribution charts showing where customers are located.
    /// </summary>
    public List<ChartDataPoint> GetRevenueByCustomerCountry(
        Func<decimal, DateTime, decimal>? toDisplay = null, GeoLevel level = GeoLevel.Country,
        Func<string?, string?, string?>? regionName = null)
    {
        if (companyData?.Revenues == null)
            return [];

        var (startDate, endDate) = GetDateRange();

        // When a display converter is supplied, convert each transaction's USD amount at its OWN
        // date before grouping (Calculations.md Rule 4). Default (null) keeps USD.
        decimal Display(decimal amountUSD, DateTime date) => toDisplay != null ? toDisplay(amountUSD, date) : amountUSD;

        return companyData.Revenues
            .Where(s => s.Date >= startDate && s.Date <= endDate)
            .Where(RevenueAggregator.IsCollected)
            .GroupBy(s =>
            {
                var customer = companyData.GetCustomer(s.CustomerId ?? "");
                return GeoLabel(customer?.Address, level, regionName);
            })
            .Select(g => new ChartDataPoint
            {
                Label = g.Key,
                Value = (double)g.Sum(s => Display(s.EffectiveTotalUSD, s.Date))
            })
            // Filter out "Unknown" entries with zero or negligible value
            .Where(p => p.Label != "Unknown" || p.Value > 0.01)
            .OrderByDescending(p => p.Value)
            .ToList();
    }

    /// <summary>
    /// Gets world map data (countries with sales totals) by customer country.
    /// Returns country names as keys.
    /// </summary>
    public Dictionary<string, double> GetWorldMapData(Func<decimal, DateTime, decimal>? toDisplay = null)
    {
        if (companyData?.Revenues == null)
            return [];

        var (startDate, endDate) = GetDateRange();

        return companyData.Revenues
            .Where(s => s.Date >= startDate && s.Date <= endDate)
            .Where(RevenueAggregator.IsCollected)
            .GroupBy(s =>
            {
                var customer = companyData.GetCustomer(s.CustomerId ?? "");
                return customer?.Address.Country;
            })
            .Where(g => g.Key != null)
            // Convert each revenue at its OWN date before summing per country
            // (docs/Calculations.md Rule 4); null keeps USD.
            .ToDictionary(g => g.Key!, g => (double)g.Sum(s =>
                toDisplay != null ? toDisplay(s.EffectiveTotalUSD, s.Date) : s.EffectiveTotalUSD));
    }

    /// <summary>
    /// Gets world map data by supplier country from purchases.
    /// Returns country names as keys.
    /// </summary>
    public Dictionary<string, double> GetWorldMapDataBySupplier()
    {
        if (companyData?.Expenses == null)
            return [];

        var (startDate, endDate) = GetDateRange();

        return PaidExpenses
            .Where(p => p.Date >= startDate && p.Date <= endDate)
            .GroupBy(p =>
            {
                var supplier = companyData.GetSupplier(p.SupplierId ?? "");
                return supplier?.Address.Country;
            })
            .Where(g => g.Key != null && !string.IsNullOrEmpty(g.Key))
            .ToDictionary(g => g.Key!, g => (double)g.Sum(p => p.EffectiveTotalUSD));
    }

    /// <summary>
    /// Gets purchases by supplier country.
    /// </summary>
    public List<ChartDataPoint> GetExpensesByCountryOfDestination(
        Func<decimal, DateTime, decimal>? toDisplay = null, GeoLevel level = GeoLevel.Country,
        Func<string?, string?, string?>? regionName = null)
    {
        if (companyData?.Expenses == null)
            return [];

        var (startDate, endDate) = GetDateRange();

        // When a display converter is supplied, convert each transaction's USD amount at its OWN
        // date before grouping (Calculations.md Rule 4). Default (null) keeps USD.
        decimal Display(decimal amountUSD, DateTime date) => toDisplay != null ? toDisplay(amountUSD, date) : amountUSD;

        return PaidExpenses
            // Wages and remittances are not bought from a supplier anywhere.
            .Where(p => p.Date >= startDate && p.Date <= endDate && !PayrollExpenseIds.Contains(p.Id))
            .GroupBy(p =>
            {
                var supplier = companyData.GetSupplier(p.SupplierId ?? "");
                return GeoLabel(supplier?.Address, level, regionName);
            })
            .Select(g => new ChartDataPoint
            {
                Label = g.Key,
                Value = (double)g.Sum(p => Display(p.EffectiveTotalUSD, p.Date))
            })
            .OrderByDescending(p => p.Value)
            .ToList();
    }

    /// <summary>
    /// Gets purchases by supplier company name.
    /// </summary>
    public List<ChartDataPoint> GetExpensesBySupplierCompany(Func<decimal, DateTime, decimal>? toDisplay = null)
    {
        if (companyData?.Expenses == null)
            return [];

        var (startDate, endDate) = GetDateRange();

        // When a display converter is supplied, convert each transaction's USD amount at its OWN
        // date before grouping (Calculations.md Rule 4). Default (null) keeps USD.
        decimal Display(decimal amountUSD, DateTime date) => toDisplay != null ? toDisplay(amountUSD, date) : amountUSD;

        return PaidExpenses
            .Where(p => p.Date >= startDate && p.Date <= endDate)
            .GroupBy(p => companyData.GetSupplier(p.SupplierId ?? "")?.Name ?? "Unknown")
            .Where(g => g.Key != "Unknown")
            .Select(g => new ChartDataPoint
            {
                Label = g.Key,
                Value = (double)g.Sum(p => Display(p.EffectiveTotalUSD, p.Date))
            })
            .OrderByDescending(p => p.Value)
            .ToList();
    }

    /// <summary>
    /// Gets sales by customer company (destination companies).
    /// Only includes customers with CompanyName set.
    /// </summary>
    public List<ChartDataPoint> GetRevenueByCompanyOfDestination(Func<decimal, DateTime, decimal>? toDisplay = null)
    {
        if (companyData?.Revenues == null)
            return [];

        var (startDate, endDate) = GetDateRange();

        // When a display converter is supplied, convert each transaction's USD amount at its OWN
        // date before grouping (Calculations.md Rule 4). Default (null) keeps USD.
        decimal Display(decimal amountUSD, DateTime date) => toDisplay != null ? toDisplay(amountUSD, date) : amountUSD;

        return companyData.Revenues
            .Where(s => s.Date >= startDate && s.Date <= endDate && !string.IsNullOrEmpty(s.CustomerId))
            .Where(RevenueAggregator.IsCollected)
            .Select(s => new { Revenue = s, Customer = companyData.GetCustomer(s.CustomerId ?? "") })
            .Where(x => x.Customer != null && !string.IsNullOrEmpty(x.Customer.CompanyName))
            .GroupBy(x => x.Customer!.CompanyName)
            .Select(g => new ChartDataPoint
            {
                Label = g.Key!,
                Value = (double)g.Sum(x => Display(x.Revenue.EffectiveTotalUSD, x.Revenue.Date))
            })
            .OrderByDescending(p => p.Value)
            .ToList();
    }

    /// <summary>
    /// Gets average shipping costs over time.
    /// </summary>
    public List<ChartDataPoint> GetAverageShippingCosts(Func<decimal, DateTime, decimal>? toDisplay = null)
    {
        if (companyData == null)
            return [];

        var (startDate, endDate) = GetDateRange();

        var allMonths = GetMonthsBetween(startDate, endDate).ToList();

        // Cash-basis: only count shipping on revenue rows that were actually collected. Unpaid invoices shouldn't influence the shipping average, see Calculations.md §2 Rule 2.
        var monthsWithData = allMonths.Where(month =>
        {
            var monthStart = new DateTime(month.Year, month.Month, 1);
            var monthEnd = monthStart.AddMonths(1).AddTicks(-1);

            var hasSales = companyData.Revenues
                .Where(RevenueAggregator.IsCollected)
                .Any(s => s.Date >= monthStart && s.Date <= monthEnd);
            var hasPurchases = companyData.Expenses.Any(p => p.Date >= monthStart && p.Date <= monthEnd);

            return hasSales || hasPurchases;
        }).ToList();

        return monthsWithData.Select(month =>
        {
            var (clampedStart, clampedEnd) = MonthWindow(month, startDate, endDate);

            var shippingCosts = new List<decimal>();

            shippingCosts.AddRange(companyData.Revenues
                .Where(s => s.Date >= clampedStart && s.Date <= clampedEnd)
                .Where(RevenueAggregator.IsCollected)
                .Select(s => toDisplay != null ? toDisplay(s.EffectiveShippingCostUSD, s.Date) : s.EffectiveShippingCostUSD));

            shippingCosts.AddRange(PaidExpenses
                .Where(p => p.Date >= clampedStart && p.Date <= clampedEnd)
                .Select(p => toDisplay != null ? toDisplay(p.EffectiveShippingCostUSD, p.Date) : p.EffectiveShippingCostUSD));

            return new ChartDataPoint
            {
                Label = month.ToString("MMM yyyy"),
                Value = shippingCosts.Count > 0 ? (double)shippingCosts.Average() : 0,
                Date = month
            };
        }).ToList();
    }

    /// <summary>
    /// Gets average shipping costs over time grouped by day (in USD).
    /// </summary>
    public List<ChartDataPoint> GetAverageShippingCostsDaily()
    {
        if (companyData == null)
            return [];

        var (startDate, endDate) = GetDateRange();

        var shippingByDate = new Dictionary<DateTime, List<decimal>>();

        // Cash-basis: only count shipping on collected revenue rows.
        foreach (var revenue in companyData.Revenues
                     .Where(s => s.Date >= startDate && s.Date <= endDate)
                     .Where(RevenueAggregator.IsCollected))
        {
            var date = revenue.Date.Date;
            if (!shippingByDate.ContainsKey(date))
                shippingByDate[date] = [];
            shippingByDate[date].Add(revenue.EffectiveShippingCostUSD);
        }

        foreach (var purchase in PaidExpenses.Where(p => p.Date >= startDate && p.Date <= endDate))
        {
            var date = purchase.Date.Date;
            if (!shippingByDate.ContainsKey(date))
                shippingByDate[date] = [];
            shippingByDate[date].Add(purchase.EffectiveShippingCostUSD);
        }

        return shippingByDate
            .OrderBy(kvp => kvp.Key)
            .Select(kvp => new ChartDataPoint
            {
                Label = kvp.Key.ToString("MMM dd"),
                Value = kvp.Value.Count > 0 ? (double)kvp.Value.Average() : 0,
                Date = kvp.Key
            })
            .ToList();
    }

    #endregion

    #region Accountant Charts

    public List<ChartDataPoint> GetTransactionsByAccountant()
    {
        if (companyData == null)
            return [];

        var (startDate, endDate) = GetDateRange();

        var accountantData = new Dictionary<string, int>();

        // Revenue by accountant
        foreach (var revenue in companyData.Revenues.Where(s => s.Date >= startDate && s.Date <= endDate))
        {
            var accountantName = companyData.GetAccountant(revenue.AccountantId ?? "")?.Name ?? "Unknown";
            accountantData.TryAdd(accountantName, 0);
            accountantData[accountantName] += 1;
        }

        // Expenses by accountant
        foreach (var expense in companyData.Expenses.Where(p => p.Date >= startDate && p.Date <= endDate))
        {
            var accountantName = companyData.GetAccountant(expense.AccountantId ?? "")?.Name ?? "Unknown";
            accountantData.TryAdd(accountantName, 0);
            accountantData[accountantName] += 1;
        }

        return accountantData
            .Select(kvp => new ChartDataPoint { Label = kvp.Key, Value = kvp.Value })
            .OrderByDescending(p => p.Value)
            .ToList();
    }

    #endregion

    #region Customer Charts

    public List<ChartDataPoint> GetTopCustomersByRevenue(Func<decimal, DateTime, decimal>? toDisplay = null)
    {
        if (companyData?.Revenues == null)
            return [];

        var (startDate, endDate) = GetDateRange();

        // In the display currency when a converter is given, USD otherwise.
        return TopCustomers.Rank(companyData.Revenues, RefundAggregator.ForPaidSales(companyData), startDate, endDate,
                toDisplay ?? ((amountUSD, _) => amountUSD))
            .Select(c =>
            {
                var customer = companyData.GetCustomer(c.Customer.CustomerId);
                return new ChartDataPoint
                {
                    Label = customer?.Name ?? customer?.CompanyName ?? "Unknown",
                    Value = (double)c.Amount
                };
            })
            .ToList();
    }

    /// <summary>
    /// Gets customer payment status breakdown (Paid, Pending, Overdue).
    /// Uses Sales.PaymentStatus to match ChartLoaderService behavior.
    /// </summary>
    public List<ChartDataPoint> GetCustomerPaymentStatus()
    {
        if (companyData?.Revenues == null)
            return [];

        var (startDate, endDate) = GetDateRange();

        var salesInRange = companyData.Revenues
            .Where(s => s.Date >= startDate && s.Date <= endDate)
            .ToList();

        if (salesInRange.Count == 0)
            return [];

        var paid = salesInRange.Count(RevenueAggregator.IsCollected);
        var pending = salesInRange.Count(s => s.PaymentStatus == RevenuePaymentStatus.Pending);
        var overdue = salesInRange.Count(s => s.PaymentStatus == RevenuePaymentStatus.Overdue);

        var result = new List<ChartDataPoint>();
        if (paid > 0) result.Add(new ChartDataPoint { Label = "Paid", Value = paid });
        if (pending > 0) result.Add(new ChartDataPoint { Label = "Pending", Value = pending });
        if (overdue > 0) result.Add(new ChartDataPoint { Label = "Overdue", Value = overdue });

        return result;
    }

    /// <summary>
    /// Gets customer growth over time (new customers acquired).
    /// </summary>
    public List<ChartDataPoint> GetCustomerGrowth()
    {
        if (companyData?.Customers == null)
            return [];

        var (startDate, endDate) = GetDateRange();

        // Group customers by their first transaction date (approximated by earliest revenue)
        var customerFirstTransaction = companyData.Revenues
            .Where(s => !string.IsNullOrEmpty(s.CustomerId))
            .GroupBy(s => s.CustomerId)
            .ToDictionary(g => g.Key!, g => g.Min(s => s.Date));

        return customerFirstTransaction
            .Where(kvp => kvp.Value >= startDate && kvp.Value <= endDate)
            .GroupBy(kvp => new DateTime(kvp.Value.Year, kvp.Value.Month, 1))
            .OrderBy(g => g.Key)
            .Select(g => new ChartDataPoint
            {
                Label = g.Key.ToString("MMM yyyy"),
                Value = g.Count(),
                Date = g.Key
            })
            .ToList();
    }

    /// <summary>
    /// Gets customer lifetime value (average revenue per customer).
    /// </summary>
    /// <param name="toDisplay">Converts each sale at its own date, so customers are sorted into the bands in the currency the bands are labelled in. Null keeps USD.</param>
    public List<ChartDataPoint> GetCustomerLifetimeValue(Func<decimal, DateTime, decimal>? toDisplay = null)
    {
        if (companyData?.Revenues == null)
            return [];

        var (startDate, endDate) = GetDateRange();

        // Lifetime value = collected revenue per customer. Unpaid invoices would inflate every bucket and misclassify which segment a customer falls into.
        var customerRevenue = companyData.Revenues
            .Where(s => s.Date >= startDate && s.Date <= endDate && !string.IsNullOrEmpty(s.CustomerId))
            .Where(RevenueAggregator.IsCollected)
            .GroupBy(s => s.CustomerId)
            .Select(g => new
            {
                CustomerId = g.Key,
                TotalRevenue = g.Sum(s => toDisplay != null ? toDisplay(s.EffectiveTotalUSD, s.Date) : s.EffectiveTotalUSD)
            })
            .ToList();

        if (!customerRevenue.Any())
            return [];

        // Return distribution of customer lifetime values
        var ranges = new[]
        {
            (0m, 100m, "$0-100"),
            (100m, 500m, "$100-500"),
            (500m, 1000m, "$500-1K"),
            (1000m, 5000m, "$1K-5K"),
            (5000m, decimal.MaxValue, "$5K+")
        };

        return ranges
            .Select(r => new ChartDataPoint
            {
                Label = r.Item3,
                Value = customerRevenue.Count(c => c.TotalRevenue >= r.Item1 && c.TotalRevenue < r.Item2)
            })
            .Where(p => p.Value > 0)
            .ToList();
    }

    /// <summary>
    /// Gets active vs inactive customers count.
    /// </summary>
    public List<ChartDataPoint> GetActiveVsInactiveCustomers()
    {
        if (companyData?.Customers == null)
            return [];

        var (startDate, endDate) = GetDateRange();

        var activeCustomerIds = companyData.Revenues
            .Where(s => s.Date >= startDate && s.Date <= endDate && !string.IsNullOrEmpty(s.CustomerId))
            .Select(s => s.CustomerId)
            .Distinct()
            .ToHashSet();

        var activeCount = activeCustomerIds.Count;
        var inactiveCount = companyData.Customers.Count - activeCount;

        var result = new List<ChartDataPoint>();
        if (activeCount > 0) result.Add(new ChartDataPoint { Label = "Active", Value = activeCount });
        if (inactiveCount > 0) result.Add(new ChartDataPoint { Label = "Inactive", Value = inactiveCount });

        return result;
    }

    /// <summary>
    /// Gets rentals per customer distribution.
    /// </summary>
    public List<ChartDataPoint> GetRentalsPerCustomer()
    {
        if (companyData?.Rentals == null)
            return [];

        var (startDate, endDate) = GetDateRange();

        return companyData.Rentals
            .Where(r => r.StartDate >= startDate && r.StartDate <= endDate && !string.IsNullOrEmpty(r.CustomerId))
            .GroupBy(r => r.CustomerId)
            .Select(g =>
            {
                var customer = companyData.GetCustomer(g.Key);
                var customerName = customer?.Name ?? customer?.CompanyName ?? "Unknown";
                return new ChartDataPoint
                {
                    Label = customerName,
                    Value = g.Count()
                };
            })
            .OrderByDescending(p => p.Value)
            .Take(10)
            .ToList();
    }

    #endregion

    #region Returns Charts

    public List<ChartDataPoint> GetReturnsOverTime()
    {
        if (companyData?.Returns == null || !filters.IncludeReturns)
            return [];

        var (startDate, endDate) = GetDateRange();

        return companyData.Returns
            .Where(r => r.ReturnDate >= startDate && r.ReturnDate <= endDate)
            .GroupBy(r => r.ReturnDate.Date)
            .OrderBy(g => g.Key)
            .Select(g => new ChartDataPoint
            {
                Label = g.Key.ToString("MMM dd"),
                Value = g.Count(),
                Date = g.Key
            })
            .ToList();
    }

    /// <summary>
    /// Gets returns by reason.
    /// </summary>
    public List<ChartDataPoint> GetReturnReasons()
    {
        if (companyData?.Returns == null || !filters.IncludeReturns)
            return [];

        var (startDate, endDate) = GetDateRange();

        // Returns have Items, each with a Reason - group by all item reasons
        return companyData.Returns
            .Where(r => r.ReturnDate >= startDate && r.ReturnDate <= endDate)
            .SelectMany(r => r.Items)
            .GroupBy(item => string.IsNullOrEmpty(item.Reason) ? "Unknown" : item.Reason)
            .Select(g => new ChartDataPoint
            {
                Label = g.Key,
                Value = g.Count()
            })
            .OrderByDescending(p => p.Value)
            .ToList();
    }

    /// <summary>
    /// Gets the financial impact of customer returns (refund amounts) by month. With
    /// <paramref name="toDisplay"/>, each amount is converted from its sale's currency at the return's
    /// date before summing, as in <see cref="GetReturnFinancialImpactDaily"/>.
    /// </summary>
    public List<ChartDataPoint> GetReturnFinancialImpact(Func<decimal, string, DateTime, decimal?>? toDisplay = null)
    {
        if (companyData?.Returns == null || !filters.IncludeReturns)
            return [];

        var (startDate, endDate) = GetDateRange();

        return companyData.Returns
            .Where(r => r.ReturnType != "Expense" && r.ReturnDate >= startDate && r.ReturnDate <= endDate)
            .GroupBy(r => new DateTime(r.ReturnDate.Year, r.ReturnDate.Month, 1))
            .OrderBy(g => g.Key)
            .Select(g => new ChartDataPoint
            {
                Label = g.Key.ToString("MMM yyyy"),
                Value = (double)g.Sum(r => toDisplay == null
                    ? r.RefundAmount
                    : toDisplay(r.RefundAmount, ReturnLossAmounts.CurrencyOf(companyData, r), r.ReturnDate) ?? 0m),
                Date = g.Key
            })
            .ToList();
    }

    /// <summary>
    /// Gets the financial impact of customer returns (refund amounts) grouped by day. With
    /// <paramref name="toDisplay"/>, each amount is converted from its sale's currency at the return's date, and one whose rate
    /// is unavailable (null) counts as 0.
    /// </summary>
    public List<ChartDataPoint> GetReturnFinancialImpactDaily(Func<decimal, string, DateTime, decimal?>? toDisplay = null)
    {
        if (companyData?.Returns == null || !filters.IncludeReturns)
            return [];

        var (startDate, endDate) = GetDateRange();

        return companyData.Returns
            .Where(r => r.ReturnType != "Expense" && r.ReturnDate >= startDate && r.ReturnDate <= endDate)
            .GroupBy(r => r.ReturnDate.Date)
            .OrderBy(g => g.Key)
            .Select(g => new ChartDataPoint
            {
                Label = g.Key.ToString("MMM dd"),
                Value = (double)g.Sum(r => toDisplay == null
                    ? r.RefundAmount
                    : toDisplay(r.RefundAmount, ReturnLossAmounts.CurrencyOf(companyData, r), r.ReturnDate) ?? 0m),
                Date = g.Key
            })
            .ToList();
    }

    public List<ChartDataPoint> GetReturnsByCategory()
    {
        if (companyData?.Returns == null || !filters.IncludeReturns)
            return [];

        var (startDate, endDate) = GetDateRange();

        // Returns have Items with ProductId - group by category of each returned item
        return companyData.Returns
            .Where(r => r.ReturnDate >= startDate && r.ReturnDate <= endDate)
            .SelectMany(r => r.Items)
            .GroupBy(item =>
            {
                var product = companyData.GetProduct(item.ProductId);
                var category = product != null ? companyData.GetCategory(product.CategoryId ?? "") : null;
                return category?.Name ?? "Unknown";
            })
            .Select(g => new ChartDataPoint
            {
                Label = g.Key,
                Value = g.Count()
            })
            .OrderByDescending(p => p.Value)
            .ToList();
    }

    public List<ChartDataPoint> GetReturnsByProduct()
    {
        if (companyData?.Returns == null || !filters.IncludeReturns)
            return [];

        var (startDate, endDate) = GetDateRange();

        // Returns have Items with ProductId - group by product name of each returned item
        return companyData.Returns
            .Where(r => r.ReturnDate >= startDate && r.ReturnDate <= endDate)
            .SelectMany(r => r.Items)
            .GroupBy(item => companyData.GetProduct(item.ProductId)?.Name ?? "Unknown")
            .Select(g => new ChartDataPoint
            {
                Label = g.Key,
                Value = g.Count()
            })
            .OrderByDescending(p => p.Value)
            .ToList();
    }

    /// <summary>
    /// Gets returns comparison over time: returns from customers against returns to suppliers.
    /// </summary>
    public List<ChartSeriesData> GetExpenseVsRevenueReturns()
    {
        if (companyData?.Returns == null || !filters.IncludeReturns)
            return [];

        var (startDate, endDate) = GetDateRange();

        var allMonths = GetMonthsBetween(startDate, endDate).ToList();

        // Filter to only months with actual return data
        var monthsWithData = allMonths.Where(month =>
        {
            var (clampedStart, clampedEnd) = MonthWindow(month, startDate, endDate);
            return companyData.Returns.Any(r => r.ReturnDate >= clampedStart && r.ReturnDate <= clampedEnd);
        }).ToList();

        if (monthsWithData.Count == 0)
            return [];

        List<ChartDataPoint> CountPerMonth(Func<Models.Tracking.Return, bool> isOfType) => monthsWithData.Select(month =>
        {
            var (clampedStart, clampedEnd) = MonthWindow(month, startDate, endDate);

            return new ChartDataPoint
            {
                Label = month.ToString("MMM yyyy"),
                Value = companyData.Returns
                    .Count(r => isOfType(r) && r.ReturnDate >= clampedStart && r.ReturnDate <= clampedEnd),
                Date = month
            };
        }).ToList();

        var revenueReturns = CountPerMonth(r => r.ReturnType != "Expense");
        var expenseReturns = CountPerMonth(r => r.ReturnType == "Expense");

        return
        [
            new ChartSeriesData { Name = "Revenue Returns", Color = AppColors.ExpenseRed, DataPoints = revenueReturns },
            new ChartSeriesData { Name = "Expense Returns", Color = AppColors.PurpleDark, DataPoints = expenseReturns }
        ];
    }

    #endregion

    #region Losses Charts

    public List<ChartDataPoint> GetLossesOverTime()
    {
        if (companyData?.LostDamaged == null || !filters.IncludeLosses)
            return [];

        var (startDate, endDate) = GetDateRange();

        return companyData.LostDamaged
            .Where(l => l.DateDiscovered >= startDate && l.DateDiscovered <= endDate)
            .GroupBy(l => l.DateDiscovered.Date)
            .OrderBy(g => g.Key)
            .Select(g => new ChartDataPoint
            {
                Label = g.Key.ToString("MMM dd"),
                Value = g.Count(),
                Date = g.Key
            })
            .ToList();
    }

    public List<ChartDataPoint> GetLossReasons()
    {
        if (companyData?.LostDamaged == null || !filters.IncludeLosses)
            return [];

        var (startDate, endDate) = GetDateRange();

        return companyData.LostDamaged
            .Where(l => l.DateDiscovered >= startDate && l.DateDiscovered <= endDate)
            .GroupBy(l => l.Reason.ToString())
            .Select(g => new ChartDataPoint
            {
                Label = g.Key,
                Value = g.Count()
            })
            .OrderByDescending(p => p.Value)
            .ToList();
    }

    /// <summary>
    /// Gets loss financial impact by month. With <paramref name="toDisplay"/>, each value is converted
    /// from its sale's or purchase's currency at the loss's date before summing.
    /// </summary>
    public List<ChartDataPoint> GetLossFinancialImpact(Func<decimal, string, DateTime, decimal?>? toDisplay = null)
    {
        if (companyData?.LostDamaged == null || !filters.IncludeLosses)
            return [];

        var (startDate, endDate) = GetDateRange();

        return companyData.LostDamaged
            .Where(l => l.DateDiscovered >= startDate && l.DateDiscovered <= endDate)
            .GroupBy(l => new DateTime(l.DateDiscovered.Year, l.DateDiscovered.Month, 1))
            .OrderBy(g => g.Key)
            .Select(g => new ChartDataPoint
            {
                Label = g.Key.ToString("MMM yyyy"),
                Value = (double)g.Sum(l => toDisplay == null
                    ? l.ValueLost
                    : toDisplay(l.ValueLost, ReturnLossAmounts.CurrencyOf(companyData, l), l.DateDiscovered) ?? 0m),
                Date = g.Key
            })
            .ToList();
    }

    /// <summary>
    /// Gets loss financial impact grouped by day. With <paramref name="toDisplay"/>, each value is
    /// converted from its sale's or purchase's currency at the loss's date, and one whose rate is
    /// unavailable (null) counts as 0.
    /// </summary>
    public List<ChartDataPoint> GetLossFinancialImpactDaily(Func<decimal, string, DateTime, decimal?>? toDisplay = null)
    {
        if (companyData?.LostDamaged == null || !filters.IncludeLosses)
            return [];

        var (startDate, endDate) = GetDateRange();

        return companyData.LostDamaged
            .Where(l => l.DateDiscovered >= startDate && l.DateDiscovered <= endDate)
            .GroupBy(l => l.DateDiscovered.Date)
            .OrderBy(g => g.Key)
            .Select(g => new ChartDataPoint
            {
                Label = g.Key.ToString("MMM dd"),
                Value = (double)g.Sum(l => toDisplay == null
                    ? l.ValueLost
                    : toDisplay(l.ValueLost, ReturnLossAmounts.CurrencyOf(companyData, l), l.DateDiscovered) ?? 0m),
                Date = g.Key
            })
            .ToList();
    }

    public List<ChartDataPoint> GetLossesByCategory()
    {
        if (companyData?.LostDamaged == null || !filters.IncludeLosses)
            return [];

        var (startDate, endDate) = GetDateRange();

        return companyData.LostDamaged
            .Where(l => l.DateDiscovered >= startDate && l.DateDiscovered <= endDate)
            .GroupBy(l =>
            {
                var product = companyData.GetProduct(l.ProductId);
                var category = product != null ? companyData.GetCategory(product.CategoryId ?? "") : null;
                return category?.Name ?? "Unknown";
            })
            .Select(g => new ChartDataPoint
            {
                Label = g.Key,
                Value = g.Count()
            })
            .OrderByDescending(p => p.Value)
            .ToList();
    }

    public List<ChartDataPoint> GetLossesByProduct()
    {
        if (companyData?.LostDamaged == null || !filters.IncludeLosses)
            return [];

        var (startDate, endDate) = GetDateRange();

        return companyData.LostDamaged
            .Where(l => l.DateDiscovered >= startDate && l.DateDiscovered <= endDate)
            .GroupBy(l => companyData.GetProduct(l.ProductId)?.Name ?? "Unknown")
            .Select(g => new ChartDataPoint
            {
                Label = g.Key,
                Value = g.Count()
            })
            .OrderByDescending(p => p.Value)
            .ToList();
    }

    /// <summary>
    /// Gets losses by reason type over time.
    /// Note: Current model tracks inventory losses (all are expense-side). No revenue losses exist in the data model.
    /// </summary>
    public List<ChartSeriesData> GetExpenseVsRevenueLosses()
    {
        if (companyData?.LostDamaged == null || !filters.IncludeLosses)
            return [];

        var (startDate, endDate) = GetDateRange();

        var allMonths = GetMonthsBetween(startDate, endDate).ToList();

        // Filter to only months with actual loss data
        var monthsWithData = allMonths.Where(month =>
        {
            var (clampedStart, clampedEnd) = MonthWindow(month, startDate, endDate);
            return companyData.LostDamaged.Any(l => l.DateDiscovered >= clampedStart && l.DateDiscovered <= clampedEnd);
        }).ToList();

        if (monthsWithData.Count == 0)
            return [];

        // All lost/damaged inventory are expense-side losses
        var expenseLosses = monthsWithData.Select(month =>
        {
            var (clampedStart, clampedEnd) = MonthWindow(month, startDate, endDate);

            return new ChartDataPoint
            {
                Label = month.ToString("MMM yyyy"),
                Value = companyData.LostDamaged
                    .Count(l => l.DateDiscovered >= clampedStart && l.DateDiscovered <= clampedEnd),
                Date = month
            };
        }).ToList();

        // No revenue losses in current model - return empty series
        var revenueLosses = monthsWithData.Select(month => new ChartDataPoint
        {
            Label = month.ToString("MMM yyyy"),
            Value = 0,
            Date = month
        }).ToList();

        return
        [
            new ChartSeriesData { Name = "Expense Losses", Color = AppColors.Error, DataPoints = expenseLosses },
            new ChartSeriesData { Name = "Revenue Losses", Color = AppColors.PurpleDark, DataPoints = revenueLosses }
        ];
    }

    #endregion

    #region Tax Charts

    // Tax figures follow Rule 2 (paid sales only) and, like the Tax Summary report, take the tax a
    // refund handed back off on the refund's own date (docs/Calculations.md §8).
    private Dictionary<string, Invoice>? _invoicesById;

    private IEnumerable<Revenue> CollectedRevenues => companyData!.Revenues.Where(RevenueAggregator.IsCollected);

    // Money charts count only expenses whose money has gone out, as they count only collected revenue (Calculations.md Rule 2).
    private IEnumerable<Expense> PaidExpenses => companyData!.Expenses.Where(ExpenseAggregator.IsPaid);

    private IEnumerable<Payment> Refunds => RefundAggregator.ForPaidSales(companyData!).Where(p => p.IsRefund);

    private Dictionary<string, Invoice> InvoicesById => _invoicesById ??= ProfitCalculator.BuildInvoiceLookup(companyData!.Invoices);

    private Dictionary<Payment, decimal>? _feesReturned;

    // A refund that gave back its payment's processing fee handed back tax only on the rest, as the tax pages count it.
    private decimal RefundTaxUSD(Payment refund) =>
        RefundAggregator.TaxPortionUSD(refund, InvoicesById, (_feesReturned ??= RefundAggregator.FeesReturned(companyData!.Payments)).GetValueOrDefault(refund));

    private PurchaseTaxRule? _purchaseTaxRule;

    private PurchaseTaxRule ClaimRule => _purchaseTaxRule ??= PurchaseTax.RuleFor(companyData);

    private decimal NetTaxCollected(DateTime start, DateTime end, Func<decimal, DateTime, decimal>? toDisplay)
    {
        decimal Display(decimal usd, DateTime date) => toDisplay != null ? toDisplay(usd, date) : usd;
        return CollectedRevenues.Where(r => r.Date >= start && r.Date <= end).Sum(r => Display(r.EffectiveTaxAmountUSD, r.Date))
               - RefundAggregator.GetRefundedTaxInDateRangeDisplay(RefundAggregator.ForPaidSales(companyData!), InvoicesById, start, end, Display);
    }

    /// <summary>The net tax collected in the window by agency, each record's tax shared over its parts by their amounts; tax on records without parts is under the empty key.</summary>
    private Dictionary<string, decimal> NetTaxCollectedByAgency(DateTime start, DateTime end, Func<decimal, DateTime, decimal>? toDisplay)
    {
        decimal Display(decimal usd, DateTime date) => toDisplay != null ? toDisplay(usd, date) : usd;
        var byAgency = new Dictionary<string, decimal>();
        void Share(IReadOnlyList<RecordedTaxPart> parts, decimal amount)
        {
            var charged = parts.Where(p => !p.ReverseCharge && p.Amount != 0).ToList();
            var whole = charged.Sum(p => p.Amount);
            if (whole == 0)
            {
                byAgency[""] = byAgency.GetValueOrDefault("") + amount;
                return;
            }
            foreach (var part in charged)
                byAgency[part.AgencyId] = byAgency.GetValueOrDefault(part.AgencyId) + amount * part.Amount / whole;
        }

        foreach (var revenue in CollectedRevenues.Where(r => r.Date >= start && r.Date <= end))
            Share(revenue.TaxParts, Display(revenue.EffectiveTaxAmountUSD, revenue.Date));
        foreach (var refund in RefundAggregator.ForPaidSales(companyData!).Where(p => p.IsRefund && p.Date >= start && p.Date <= end))
            Share(SalesTaxReturns.SaleOf(companyData!, refund, InvoicesById).Parts, -Display(RefundTaxUSD(refund), refund.Date));
        return byAgency;
    }

    private bool HasTaxData(DateTime start, DateTime end) =>
        CollectedRevenues.Any(r => r.Date >= start && r.Date <= end && (r.TaxAmountUSD > 0 || r.TaxAmount > 0)) ||
        companyData!.Expenses.Any(e => e.Date >= start && e.Date <= end && (e.TaxAmountUSD != 0 || e.TaxAmount != 0)) ||
        Refunds.Any(p => p.Date >= start && p.Date <= end && RefundTaxUSD(p) != 0);

    /// <summary>
    /// Gets tax collected (from revenues) and tax paid (from expenses) over time.
    /// Returns two series: "Tax Collected" and "Tax Paid"; by agency, the tax collected is one series per agency, named after it, with "Tax Collected" left for records without tax parts.
    /// </summary>
    public List<ChartSeriesData> GetTaxCollectedVsPaid(Func<decimal, DateTime, decimal>? toDisplay = null, bool byAgency = false)
    {
        if (companyData == null)
            return [];

        var (startDate, endDate) = GetDateRange();

        var allMonths = GetMonthsBetween(startDate, endDate).ToList();

        // Filter to only months with tax data
        var monthsWithData = allMonths.Where(month =>
        {
            var (clampedStart, clampedEnd) = MonthWindow(month, startDate, endDate);
            return HasTaxData(clampedStart, clampedEnd);
        }).ToList();

        if (monthsWithData.Count == 0)
            return [];

        var taxCollected = monthsWithData.Select(month =>
        {
            var (clampedStart, clampedEnd) = MonthWindow(month, startDate, endDate);

            return new ChartDataPoint
            {
                Label = month.ToString("MMM yyyy"),
                Value = (double)NetTaxCollected(clampedStart, clampedEnd, toDisplay),
                Date = month
            };
        }).ToList();

        var taxPaid = monthsWithData.Select(month =>
        {
            var (clampedStart, clampedEnd) = MonthWindow(month, startDate, endDate);

            return new ChartDataPoint
            {
                Label = month.ToString("MMM yyyy"),
                Value = (double)PaidExpenses
                    .Where(e => e.Date >= clampedStart && e.Date <= clampedEnd)
                    .Sum(e => toDisplay != null ? toDisplay(e.EffectiveTaxAmountUSD, e.Date) : e.EffectiveTaxAmountUSD),
                Date = month
            };
        }).ToList();

        var paidSeries = new ChartSeriesData { Name = "Tax Paid", Color = "#EF4444", DataPoints = taxPaid };
        if (!byAgency)
            return [new ChartSeriesData { Name = "Tax Collected", Color = "#22C55E", DataPoints = taxCollected }, paidSeries];

        var byMonth = monthsWithData.Select(month =>
        {
            var (clampedStart, clampedEnd) = MonthWindow(month, startDate, endDate);
            return (Month: month, Amounts: NetTaxCollectedByAgency(clampedStart, clampedEnd, toDisplay));
        }).ToList();
        var agencies = byMonth.SelectMany(m => m.Amounts)
            .GroupBy(a => a.Key)
            .OrderByDescending(g => g.Sum(a => a.Value))
            .Select(g => g.Key)
            .ToList();

        var series = agencies.Select(agency => new ChartSeriesData
        {
            Name = agency.Length == 0 ? "Tax Collected" : SalesTaxRegistrations.AgencyName(companyData, agency, SalesTaxRules),
            DataPoints = byMonth.Select(m => new ChartDataPoint
            {
                Label = m.Month.ToString("MMM yyyy"),
                Value = (double)m.Amounts.GetValueOrDefault(agency),
                Date = m.Month
            }).ToList()
        }).ToList();
        series.Add(paidSeries);
        return series;
    }

    /// <summary>
    /// Gets net tax liability (collected less the tax on expenses claimed back) over time as daily data points.
    /// </summary>
    public List<ChartDataPoint> GetTaxLiabilityOverTime()
    {
        if (companyData == null)
            return [];

        var (startDate, endDate) = GetDateRange();

        // Get all dates with any tax data
        var revenueDates = CollectedRevenues
            .Where(r => r.Date >= startDate && r.Date <= endDate && (r.TaxAmountUSD > 0 || r.TaxAmount > 0))
            .Select(r => r.Date.Date);
        var expenseDates = PaidExpenses
            .Where(e => e.Date >= startDate && e.Date <= endDate && (e.TaxAmountUSD != 0 || e.TaxAmount != 0))
            .Select(e => e.Date.Date);
        var refundDates = Refunds
            .Where(p => p.Date >= startDate && p.Date <= endDate && RefundTaxUSD(p) != 0)
            .Select(p => p.Date.Date);

        var allDates = revenueDates.Concat(expenseDates).Concat(refundDates).Distinct().OrderBy(d => d).ToList();

        if (allDates.Count == 0)
            return [];

        // Grouped once rather than rescanning every record for each day. Each day still sums its
        // records in list order, the same figures NetTaxCollected gives for a one-day window.
        var revenuesByDay = CollectedRevenues.ToLookup(r => r.Date.Date);
        var refundsByDay = Refunds.ToLookup(p => p.Date.Date);
        var expensesByDay = PaidExpenses.ToLookup(e => e.Date.Date);

        return allDates.Select(date =>
        {
            var collected = revenuesByDay[date].Sum(r => r.EffectiveTaxAmountUSD)
                            - refundsByDay[date].Sum(p => RefundTaxUSD(p));
            var paid = expensesByDay[date].Sum(e => PurchaseTax.ClaimableUSD(e, ClaimRule));

            return new ChartDataPoint
            {
                Label = date.ToString("MMM dd"),
                Value = (double)(collected - paid),
                Date = date
            };
        }).ToList();
    }

    /// <summary>
    /// Gets tax amounts grouped by product category. Each transaction's tax is shared across its
    /// lines (<see cref="LineAllocation"/>); one whose lines can't take it goes under Uncategorized.
    /// </summary>
    public List<ChartDataPoint> GetTaxByCategory(Func<decimal, DateTime, decimal>? toDisplay = null) =>
        GetTaxByLine(toDisplay,
            li => li.ProductId != null ? companyData!.GetProduct(li.ProductId)?.CategoryId : null,
            id => companyData!.GetCategory(id)?.Name,
            Uncategorized);

    /// <summary>
    /// Collected revenue and expense tax in the date range, shared across each transaction's lines
    /// and grouped by the id <paramref name="groupOf"/> gives each line, labelled by
    /// <paramref name="nameOf"/>. A line whose group has no name, and a transaction whose lines
    /// can't take its tax, go under <paramref name="noGroupLabel"/>.
    /// </summary>
    private List<ChartDataPoint> GetTaxByLine(
        Func<decimal, DateTime, decimal>? toDisplay, Func<LineItem, string?> groupOf, Func<string, string?> nameOf, string noGroupLabel)
    {
        if (companyData == null)
            return [];

        var (startDate, endDate) = GetDateRange();
        var taxed = CollectedRevenues.Cast<Transaction>().Concat(PaidExpenses)
            .Where(t => t.Date >= startDate && t.Date <= endDate && (t.TaxAmountUSD != 0 || t.TaxAmount != 0))
            .ToList();
        if (taxed.Count == 0)
            return [];

        const string other = "";
        var byGroup = new Dictionary<string, decimal>();
        void Add(string? group, decimal amount)
        {
            var key = group != null && nameOf(group) != null ? group : other;
            byGroup[key] = byGroup.GetValueOrDefault(key) + amount;
        }

        foreach (var txn in taxed)
        {
            // Each transaction's tax converts at its own date before grouping (Calculations.md Rule 4); without a converter it stays USD.
            var allocation = toDisplay != null
                ? LineAllocation.Allocate(txn, LineAllocationBasis.Tax, toDisplay)
                : LineAllocation.Allocate(txn, LineAllocationBasis.Tax);
            if (!allocation.IsSplit)
            {
                Add(null, allocation.UnallocatedUSD);
                continue;
            }
            foreach (var (line, tax) in allocation.Shares)
            {
                if (tax != 0)
                    Add(groupOf(line), tax);
            }
        }

        return byGroup
            .Select(kv => new ChartDataPoint { Label = kv.Key == other ? noGroupLabel : nameOf(kv.Key)!, Value = (double)kv.Value })
            .OrderByDescending(p => p.Value)
            .ToList();
    }

    /// <summary>
    /// Gets transaction count grouped by tax rate bracket, split by Revenue and Expense.
    /// Returns two series for stacked bar chart.
    /// </summary>
    public (List<ChartDataPoint> RevenueRates, List<ChartDataPoint> ExpenseRates, string[] Labels) GetTaxRateDistribution()
    {
        if (companyData == null)
            return ([], [], []);

        var (startDate, endDate) = GetDateRange();

        string GetBracket(decimal rate) => rate switch
        {
            0 => "0%",
            <= 5 => "1-5%",
            <= 10 => "6-10%",
            <= 15 => "11-15%",
            <= 20 => "16-20%",
            _ => "20%+"
        };

        var allBrackets = new[] { "0%", "1-5%", "6-10%", "11-15%", "16-20%", "20%+" };

        // Transaction.TaxRate is stored as percentage (e.g., 8 for 8%) by ViewModels.
        // A transaction imported from a spreadsheet keeps its tax but not its rate, so the rate is worked out from the two.
        static decimal RateOf(Transaction t) =>
            t.TaxRate != 0 || t.EffectiveTaxAmountUSD == 0 || t.EffectiveSubtotalUSD <= 0
                ? t.TaxRate
                : Math.Round(t.EffectiveTaxAmountUSD / t.EffectiveSubtotalUSD * 100, 2);

        // A record with tax parts counts once at each part's rate, such as 5% GST and 7% PST, rather than at their sum.
        static IEnumerable<decimal> RatesOf(Transaction t) =>
            t.TaxParts.Where(p => !p.ReverseCharge).Select(p => p.Percent).Distinct().ToList() is { Count: > 0 } percents ? percents : [RateOf(t)];

        var revenueRates = companyData.Revenues
            .Where(r => r.Date >= startDate && r.Date <= endDate)
            .SelectMany(RatesOf)
            .ToList();

        var expenseRates = PaidExpenses
            .Where(e => e.Date >= startDate && e.Date <= endDate)
            .SelectMany(RatesOf)
            .ToList();

        if (revenueRates.Count == 0 && expenseRates.Count == 0)
            return ([], [], []);

        var revGrouped = revenueRates.GroupBy(GetBracket).ToDictionary(g => g.Key, g => (double)g.Count());
        var expGrouped = expenseRates.GroupBy(GetBracket).ToDictionary(g => g.Key, g => (double)g.Count());

        // Only include brackets that have data
        var usedBrackets = allBrackets.Where(b => revGrouped.ContainsKey(b) || expGrouped.ContainsKey(b)).ToArray();

        var revPoints = usedBrackets.Select(b => new ChartDataPoint
        {
            Label = b,
            Value = revGrouped.GetValueOrDefault(b, 0)
        }).ToList();

        var expPoints = usedBrackets.Select(b => new ChartDataPoint
        {
            Label = b,
            Value = expGrouped.GetValueOrDefault(b, 0)
        }).ToList();

        return (revPoints, expPoints, usedBrackets);
    }

    /// <summary>
    /// Gets tax amounts grouped by product, shared across each transaction's lines like
    /// <see cref="GetTaxByCategory"/>.
    /// </summary>
    public List<ChartDataPoint> GetTaxByProduct(Func<decimal, DateTime, decimal>? toDisplay = null) =>
        GetTaxByLine(toDisplay, li => li.ProductId, id => companyData!.GetProduct(id)?.Name, "No product");

    /// <summary>
    /// Gets expense tax vs revenue tax over time as two series.
    /// </summary>
    public List<ChartSeriesData> GetExpenseVsRevenueTax(Func<decimal, DateTime, decimal>? toDisplay = null)
    {
        if (companyData == null)
            return [];

        var (startDate, endDate) = GetDateRange();

        var allMonths = GetMonthsBetween(startDate, endDate).ToList();

        var monthsWithData = allMonths.Where(month =>
        {
            var (clampedStart, clampedEnd) = MonthWindow(month, startDate, endDate);
            return HasTaxData(clampedStart, clampedEnd);
        }).ToList();

        if (monthsWithData.Count == 0)
            return [];

        var revenueTax = monthsWithData.Select(month =>
        {
            var (clampedStart, clampedEnd) = MonthWindow(month, startDate, endDate);

            return new ChartDataPoint
            {
                Label = month.ToString("MMM yyyy"),
                Value = (double)NetTaxCollected(clampedStart, clampedEnd, toDisplay),
                Date = month
            };
        }).ToList();

        var expenseTax = monthsWithData.Select(month =>
        {
            var (clampedStart, clampedEnd) = MonthWindow(month, startDate, endDate);

            return new ChartDataPoint
            {
                Label = month.ToString("MMM yyyy"),
                Value = (double)PaidExpenses
                    .Where(e => e.Date >= clampedStart && e.Date <= clampedEnd)
                    .Sum(e => toDisplay != null ? toDisplay(e.EffectiveTaxAmountUSD, e.Date) : e.EffectiveTaxAmountUSD),
                Date = month
            };
        }).ToList();

        return
        [
            new ChartSeriesData { Name = "Revenue Tax", Color = "#22C55E", DataPoints = revenueTax },
            new ChartSeriesData { Name = "Expense Tax", Color = "#EF4444", DataPoints = expenseTax }
        ];
    }

    #endregion

    #region Helper Methods

    /// <summary>
    /// Determines the appropriate time bucket size based on the span of the date range.
    /// Returns day/week/month to keep chart data points in a readable range.
    /// </summary>
    public enum TimeBucket { Day, Week, Month, Year }

    public static TimeBucket GetTimeBucket(DateTime startDate, DateTime endDate)
    {
        var days = (endDate - startDate).TotalDays;
        return days switch
        {
            < 90 => TimeBucket.Day,
            < 365 => TimeBucket.Week,
            _ => TimeBucket.Month
        };
    }

    /// <summary>
    /// Groups a date into the appropriate bucket key based on the chosen time bucket.
    /// </summary>
    public static DateTime GetBucketKey(DateTime date, TimeBucket bucket)
    {
        return bucket switch
        {
            TimeBucket.Day => date.Date,
            TimeBucket.Week => date.Date.AddDays(-(int)date.DayOfWeek),
            TimeBucket.Month => new DateTime(date.Year, date.Month, 1),
            TimeBucket.Year => new DateTime(date.Year, 1, 1),
            _ => date.Date
        };
    }

    /// <summary>
    /// Formats a bucket key as a label appropriate for the time bucket.
    /// </summary>
    public static string GetBucketLabel(DateTime bucketKey, TimeBucket bucket)
    {
        return bucket switch
        {
            TimeBucket.Day => bucketKey.ToString("MMM dd"),
            TimeBucket.Week => bucketKey.ToString("MMM dd"),
            TimeBucket.Month => bucketKey.ToString("MMM yyyy"),
            TimeBucket.Year => bucketKey.ToString("yyyy"),
            _ => bucketKey.ToString("MMM dd")
        };
    }

    /// <summary>
    /// Re-buckets a list of daily ChartDataPoints into the specified bucket size by summing values.
    /// </summary>
    public static List<ChartDataPoint> RebucketSum(List<ChartDataPoint> dailyPoints, TimeBucket bucket)
    {
        return dailyPoints
            .Where(p => p.Date.HasValue)
            .GroupBy(p => GetBucketKey(p.Date!.Value, bucket))
            .OrderBy(g => g.Key)
            .Select(g => new ChartDataPoint
            {
                Label = GetBucketLabel(g.Key, bucket),
                Value = g.Sum(p => p.Value),
                Date = g.Key
            })
            .ToList();
    }

    /// <summary>
    /// Re-buckets a list of daily ChartSeriesData into the specified bucket size by summing values.
    /// </summary>
    public static List<ChartSeriesData> RebucketSeriesSum(List<ChartSeriesData> dailySeries, TimeBucket bucket)
    {
        return dailySeries.Select(series => new ChartSeriesData
        {
            Name = series.Name,
            Color = series.Color,
            DataPoints = RebucketSum(series.DataPoints, bucket)
        }).ToList();
    }

    /// <summary>The part of a calendar month inside the filter window.</summary>
    private static (DateTime Start, DateTime End) MonthWindow(DateTime month, DateTime start, DateTime end)
    {
        var monthStart = new DateTime(month.Year, month.Month, 1);
        var monthEnd = monthStart.AddMonths(1).AddTicks(-1);
        return (monthStart < start ? start : monthStart, monthEnd > end ? end : monthEnd);
    }

    private bool MonthHasTransactions(DateTime month, DateTime start, DateTime end)
    {
        var (windowStart, windowEnd) = MonthWindow(month, start, end);
        return companyData!.Revenues.Where(RevenueAggregator.IsCollected).Any(s => s.Date >= windowStart && s.Date <= windowEnd)
               || PaidExpenses.Any(p => p.Date >= windowStart && p.Date <= windowEnd);
    }

    /// <summary>
    /// Collected revenue per day in USD, less each refund on the day it was issued, so the revenue
    /// charts match the Revenue stat card (Calculations.md §8, §11).
    /// </summary>
    private Dictionary<DateTime, decimal> NetRevenueByDayUSD(DateTime start, DateTime end)
    {
        var byDay = RevenueAggregator.GroupCollectedRevenueByDayUSD(companyData!.Revenues, start, end);

        foreach (var (day, refunded) in RefundAggregator.GroupRefundsByDayUSD(RefundAggregator.ForPaidSales(companyData), start, end))
            byDay[day] = byDay.GetValueOrDefault(day) - refunded;

        return byDay;
    }

    private Dictionary<DateTime, decimal> ExpensesByDayUSD(DateTime start, DateTime end) =>
        ExpenseAggregator.GroupExpensesByDayUSD(companyData!.Expenses, start, end);

    /// <summary>
    /// Gets the months between two dates.
    /// Handles extreme dates (DateTime.MinValue/MaxValue) by clamping to reasonable ranges.
    /// </summary>
    private static IEnumerable<DateTime> GetMonthsBetween(DateTime startDate, DateTime endDate)
    {
        // Clamp dates to avoid DateTime overflow when using MinValue/MaxValue
        var minSafeDate = new DateTime(1900, 1, 1);
        var maxSafeDate = new DateTime(2100, 12, 31);

        if (startDate < minSafeDate) startDate = minSafeDate;
        if (endDate > maxSafeDate) endDate = maxSafeDate;
        if (startDate > endDate) yield break;

        var current = new DateTime(startDate.Year, startDate.Month, 1);
        var end = new DateTime(endDate.Year, endDate.Month, 1);

        // Safety limit to prevent infinite loops (max 1200 months = 100 years)
        var maxIterations = 1200;
        var iterations = 0;

        while (current <= end && iterations < maxIterations)
        {
            yield return current;
            current = current.AddMonths(1);
            iterations++;
        }
    }

    /// <summary>
    /// Gets chart data for a specific chart type.
    /// Results are cached per chart type for the lifetime of this service instance.
    /// </summary>
    public object GetChartData(ChartDataType chartType, Func<decimal, DateTime, decimal>? toDisplay = null,
        GeoLevel level = GeoLevel.Country, Func<string?, string?, string?>? regionName = null)
    {
        // A supplied converter bypasses the cache both ways: a USD result is never served to a request that wants one converted, and a converted result never enters the USD cache.
        if (toDisplay != null)
            return ComputeChartData(chartType, toDisplay, level, regionName);

        if (_cache.TryGetValue((chartType, level), out var cached))
            return cached;

        var result = ComputeChartData(chartType, null, level, regionName);
        _cache[(chartType, level)] = result;
        return result;
    }

    /// <summary>
    /// Computes chart data for a specific chart type.
    /// </summary>
    private object ComputeChartData(ChartDataType chartType, Func<decimal, DateTime, decimal>? toDisplay = null,
        GeoLevel level = GeoLevel.Country, Func<string?, string?, string?>? regionName = null)
    {
        return chartType switch
        {
            // Revenue charts
            ChartDataType.TotalRevenue => GetRevenueOverTime(),
            ChartDataType.RevenueDistribution => GetRevenueDistribution(toDisplay),

            // Expense charts
            ChartDataType.TotalExpenses => GetExpensesOverTime(),
            ChartDataType.ExpensesDistribution => GetExpenseDistribution(toDisplay),

            // Financial charts
            ChartDataType.TotalProfits => GetProfitOverTime(),
            ChartDataType.RevenueVsExpenses => GetRevenueVsExpenses(),

            // Transaction charts
            ChartDataType.AverageTransactionValue => GetAverageTransactionValueBySeries(toDisplay),
            ChartDataType.TotalTransactions => GetTransactionCountBySeries(),
            ChartDataType.AverageShippingCosts => GetAverageShippingCosts(toDisplay),

            // Geographic charts
            ChartDataType.WorldMap => GetWorldMapData(toDisplay),
            ChartDataType.CountriesOfOrigin => GetRevenueByCountryOfOrigin(toDisplay, level, regionName),
            ChartDataType.CountriesOfDestination => GetExpensesByCountryOfDestination(toDisplay, level, regionName),
            ChartDataType.CompaniesOfOrigin => GetExpensesBySupplierCompany(toDisplay),
            ChartDataType.CompaniesOfDestination => GetRevenueByCompanyOfDestination(toDisplay),

            // Accountant charts
            ChartDataType.AccountantsTransactions => GetTransactionsByAccountant(),

            // Customer charts
            ChartDataType.TopCustomersByRevenue => GetTopCustomersByRevenue(toDisplay),
            ChartDataType.CustomerPaymentStatus => GetCustomerPaymentStatus(),
            ChartDataType.CustomerGrowth => GetCustomerGrowth(),
            ChartDataType.CustomerLifetimeValue => GetCustomerLifetimeValue(toDisplay),
            ChartDataType.ActiveVsInactiveCustomers => GetActiveVsInactiveCustomers(),
            ChartDataType.RentalsPerCustomer => GetRentalsPerCustomer(),

            // Returns charts
            ChartDataType.ReturnsOverTime => GetReturnsOverTime(),
            ChartDataType.ReturnReasons => GetReturnReasons(),
            ChartDataType.ReturnFinancialImpact => GetReturnFinancialImpact(),
            ChartDataType.ReturnsByCategory => GetReturnsByCategory(),
            ChartDataType.ReturnsByProduct => GetReturnsByProduct(),
            ChartDataType.ExpenseVsRevenueReturns => GetExpenseVsRevenueReturns(),

            // Losses charts
            ChartDataType.LossesOverTime => GetLossesOverTime(),
            ChartDataType.LossReasons => GetLossReasons(),
            ChartDataType.LossFinancialImpact => GetLossFinancialImpact(),
            ChartDataType.LossesByCategory => GetLossesByCategory(),
            ChartDataType.LossesByProduct => GetLossesByProduct(),
            ChartDataType.ExpenseVsRevenueLosses => GetExpenseVsRevenueLosses(),

            // Taxes charts
            ChartDataType.TaxCollectedVsPaid => GetTaxCollectedVsPaid(toDisplay),
            ChartDataType.TaxLiabilityTrend => GetTaxLiabilityOverTime(),
            ChartDataType.TaxByCategory => GetTaxByCategory(toDisplay),
            ChartDataType.TaxRateDistribution => GetTaxRateDistribution(),
            ChartDataType.TaxByProduct => GetTaxByProduct(toDisplay),
            ChartDataType.ExpenseVsRevenueTax => GetExpenseVsRevenueTax(toDisplay),

            _ => new List<ChartDataPoint>()
        };
    }

    #endregion
}
