using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Insights;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// Tests for the InsightsService class. The display-currency tests install a freshly seeded
/// <see cref="ExchangeRateService.Instance"/> (and restore the prior one), sharing the
/// ExchangeRateSingleton collection so they don't race other singleton-mutating tests.
/// </summary>
[Collection("ExchangeRateSingleton")]
public class InsightsServiceTests
{
    private static readonly DateTime Date1 = new(2024, 3, 10);
    private static readonly DateTime Date2 = new(2024, 9, 20);

    #region GenerateInsightsAsync Tests

    [Fact]
    public async Task GenerateInsightsAsync_EmptyCompanyData_ReturnsInsufficientData()
    {
        var service = new InsightsService();
        var companyData = new CompanyData();
        var dateRange = new AnalysisDateRange
        {
            StartDate = DateTime.Now.AddMonths(-12),
            EndDate = DateTime.Now
        };

        var result = await service.GenerateInsightsAsync(companyData, dateRange);

        Assert.NotNull(result);
        Assert.False(result.HasSufficientData);
        Assert.NotNull(result.InsufficientDataMessage);
    }

    #endregion

    #region Forecast period

    // The Insights page passes the period being forecast ("Next Month" on Sep 11 is Oct 1 - Oct 31).
    // Saving it under the period after that made Past Predictions score it against the wrong month.
    [Fact]
    public async Task GenerateForecastAsync_FutureRange_SavesTheForecastUnderThatRange()
    {
        var service = new InsightsService();
        var data = DailyRevenue(DateTime.Today.AddDays(-120), DateTime.Today.AddDays(-1), 100m);
        var start = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(1);
        var end = start.AddMonths(1).AddSeconds(-1);

        await service.GenerateForecastAsync(data, AnalysisDateRange.Custom(start, end));

        var record = Assert.Single(data.ForecastRecords);
        Assert.Equal(start, record.PeriodStartDate);
        Assert.Equal(end, record.PeriodEndDate);
    }

    // Past Predictions scores each saved forecast, so only the one the page shows may be saved.
    [Fact]
    public async Task GenerateInsightsAsync_SavesNoForecast()
    {
        var today = DateTime.Today;
        var data = DailyRevenue(today.AddDays(-120), today.AddDays(-1), 100m);

        await new InsightsService().GenerateInsightsAsync(data, AnalysisDateRange.Custom(today.AddDays(-90), today));

        Assert.Empty(data.ForecastRecords);
    }

    // A business in its second month has one whole month behind it, which is no trend to forecast from.
    [Fact]
    public async Task GenerateForecastAsync_WithOneWholeMonth_ForecastsAndSavesNothing()
    {
        var today = new DateTime(2026, 12, 7);
        var data = DailyRevenue(new DateTime(2026, 11, 10), today.AddDays(-1), 100m);

        var forecast = await ServiceOn(today).GenerateForecastAsync(data, NextMonth(today));

        Assert.False(forecast.HasSufficientData);
        Assert.Empty(data.ForecastRecords);
    }

    // On Dec 3 only two days of December are in, so December can't be read as a whole month.
    [Fact]
    public async Task GenerateForecastAsync_EarlyInTheMonth_ForecastsNextMonthFromWholeMonths()
    {
        var today = new DateTime(2026, 12, 3);
        var data = new CompanyData();
        for (var month = new DateTime(2025, 12, 15); month < today.AddDays(-15); month = month.AddMonths(1))
            data.Revenues.Add(UsdRevenue($"R{month:yyyyMM}", month, 10000m));
        data.Revenues.Add(UsdRevenue("R20261202", new DateTime(2026, 12, 2), 700m));

        var forecast = await ServiceOn(today).GenerateForecastAsync(data, NextMonth(today));

        Assert.InRange(forecast.ForecastedRevenue / forecast.PeriodMonths, 9800m, 10200m);
    }

    // A return to a supplier isn't a sale coming back, so it can't raise the sales return rate.
    [Fact]
    public async Task GenerateInsightsAsync_ReturnsToSuppliers_LeaveTheReturnRateAlone()
    {
        var today = DateTime.Today;
        var data = DailyRevenue(today.AddDays(-240), today.AddDays(-1), 100m);
        for (var i = 1; i <= 5; i++)
            data.Returns.Add(new Core.Models.Tracking.Return { Id = $"RET-{i}", ReturnDate = today.AddDays(-i), ReturnType = "Expense" });

        var insights = await new InsightsService().GenerateInsightsAsync(data, AnalysisDateRange.Custom(today.AddDays(-30), today));

        Assert.DoesNotContain(insights.Anomalies, a => a.Title == "Return Rate Above Normal");
    }

    // Sales with no customer are walk-ins, not one customer who buys a lot.
    [Fact]
    public async Task GenerateInsightsAsync_WalkInSales_AreNotTheTopCustomer()
    {
        var today = DateTime.Today;
        var data = DailyRevenue(today.AddDays(-60), today.AddDays(-1), 100m);
        foreach (var customer in new[] { "CUS-1", "CUS-2", "CUS-3" })
            for (var day = 1; day <= 4; day++)
            {
                var sale = UsdRevenue($"{customer}-{day}", today.AddDays(-day), 100m);
                sale.CustomerId = customer;
                data.Revenues.Add(sale);
            }

        var insights = await new InsightsService().GenerateInsightsAsync(data, AnalysisDateRange.Custom(today.AddDays(-30), today));

        Assert.DoesNotContain(insights.Recommendations, r => r.Title == "Revenue Concentration Risk");
    }

    [Fact]
    public async Task GenerateInsightsAsync_WalkInSalesThatStopped_AreNotAnInactiveCustomer()
    {
        var today = DateTime.Today;
        var data = DailyRevenue(today.AddDays(-200), today.AddDays(-100), 100m);

        var insights = await new InsightsService().GenerateInsightsAsync(data, AnalysisDateRange.Custom(today.AddDays(-30), today));

        Assert.DoesNotContain(insights.Recommendations, r => r.Title == "Customer Retention Opportunity");
    }

    #endregion

    #region Trends for a future range

    // "Next Month" on Sep 11 analyses this month so far against the same days of last month.
    private static readonly DateTime TrendsToday = new(2026, 9, 11);

    [Fact]
    public void AnalyzeTrends_NextMonth_SteadyDailyRevenue_ReportsNoDecline()
    {
        var data = DailyRevenue(new DateTime(2026, 7, 1), TrendsToday, 100m);

        var trends = ServiceOn(TrendsToday).AnalyzeTrends(data, NextMonth(TrendsToday));

        Assert.DoesNotContain(trends, t => t.Title == "Revenue Decline Detected");
    }

    [Fact]
    public void AnalyzeTrends_NextMonth_CountsTodaysEntries()
    {
        var data = DailyRevenue(new DateTime(2026, 7, 1), TrendsToday, 100m);
        data.Revenues.Add(UsdRevenue("Today", TrendsToday.AddHours(15), 2000m));

        var trends = ServiceOn(TrendsToday).AnalyzeTrends(data, NextMonth(TrendsToday));

        // Sep 1-11 is 11 x 100 + 2000; Aug 1-11 is 11 x 100.
        var growth = Assert.Single(trends, t => t.Title == "Revenue Growth Detected");
        Assert.Equal(3100m, growth.MetricValue);
        Assert.Equal(181.8m, Math.Round(growth.PercentageChange!.Value, 1));
    }

    private static InsightsService ServiceOn(DateTime today) =>
        new(new LocalMLForecastingService(), new ForecastAccuracyService(), () => today);

    private static AnalysisDateRange NextMonth(DateTime today)
    {
        var start = new DateTime(today.Year, today.Month, 1).AddMonths(1);
        return AnalysisDateRange.Custom(start, start.AddMonths(1).AddSeconds(-1));
    }

    private static CompanyData DailyRevenue(DateTime from, DateTime through, decimal amount) =>
        AddDailyRevenue(new CompanyData(), from, through, amount);

    private static CompanyData AddDailyRevenue(CompanyData data, DateTime from, DateTime through, decimal amount)
    {
        for (var day = from; day <= through; day = day.AddDays(1))
            data.Revenues.Add(UsdRevenue($"R{day:yyyyMMdd}", day.AddHours(12), amount));
        return data;
    }

    #endregion

    #region Trends for a past range

    // Insights has to compare a period with the same one the dashboard does for that preset.

    [Fact]
    public void AnalyzeTrends_LastMonth_ComparesAgainstTheWholeMonthBefore()
    {
        var today = new DateTime(2026, 4, 15);
        var data = DailyRevenue(new DateTime(2026, 1, 29), new DateTime(2026, 1, 31), 100m);
        AddDailyRevenue(data, new DateTime(2026, 2, 1), new DateTime(2026, 2, 28), 50m);
        AddDailyRevenue(data, new DateTime(2026, 3, 1), new DateTime(2026, 3, 31), 100m);
        var lastMonth = Preset(DateRangePreset.LastMonth, new DateTime(2026, 3, 1), new DateTime(2026, 3, 31, 23, 59, 59));

        var trends = ServiceOn(today).AnalyzeTrends(data, lastMonth);

        // March is 31 x 100; February is 28 x 50. The 31 days before March would reach back to Jan 29.
        var growth = Assert.Single(trends, t => t.Title == "Revenue Growth Detected");
        Assert.Equal(3100m, growth.MetricValue);
        Assert.Equal(121.4m, Math.Round(growth.PercentageChange!.Value, 1));
    }

    [Fact]
    public void AnalyzeTrends_ThisMonth_ComparesAgainstTheSameDaysOfLastMonth()
    {
        var today = new DateTime(2026, 9, 11);
        var data = DailyRevenue(new DateTime(2026, 8, 1), new DateTime(2026, 8, 11), 100m);
        AddDailyRevenue(data, new DateTime(2026, 8, 12), new DateTime(2026, 8, 31), 50m);
        AddDailyRevenue(data, new DateTime(2026, 9, 1), today, 200m);
        var thisMonth = Preset(DateRangePreset.ThisMonth, new DateTime(2026, 9, 1), today.AddDays(1).AddTicks(-1));

        var trends = ServiceOn(today).AnalyzeTrends(data, thisMonth);

        // Sep 1-11 is 11 x 200; Aug 1-11 is 11 x 100. The 11 days just before are Aug 21-31 at 50.
        var growth = Assert.Single(trends, t => t.Title == "Revenue Growth Detected");
        Assert.Equal(2200m, growth.MetricValue);
        Assert.Equal(100m, Math.Round(growth.PercentageChange!.Value, 1));
    }

    [Fact]
    public void AnalyzeTrends_Last3Months_ComparesAgainstTheSameNumberOfDaysBefore()
    {
        var today = new DateTime(2026, 9, 11);
        var data = DailyRevenue(new DateTime(2026, 3, 1), new DateTime(2026, 6, 10), 100m);
        AddDailyRevenue(data, new DateTime(2026, 6, 11), today, 200m);
        var last3Months = new AnalysisDateRange
        {
            StartDate = new DateTime(2026, 6, 11),
            EndDate = today.AddDays(1).AddSeconds(-1),
            PresetName = "Last 3 Months"
        };

        var trends = ServiceOn(today).AnalyzeTrends(data, last3Months);

        // Jun 11 - Sep 11 is 93 x 200; the 93 days before, Mar 10 - Jun 10, are 93 x 100.
        var growth = Assert.Single(trends, t => t.Title == "Revenue Growth Detected");
        Assert.Equal(18600m, growth.MetricValue);
        Assert.Equal(100m, Math.Round(growth.PercentageChange!.Value, 1));
    }

    private static AnalysisDateRange Preset(DateRangePreset preset, DateTime start, DateTime end) =>
        new() { StartDate = start, EndDate = end, PresetName = preset.GetDisplayName() };

    #endregion

    #region FormatCurrency / display currency

    [Fact]
    public void FormatCurrency_UsdRun_IsCultureIndependent()
    {
        // A fresh service defaults to a USD run, so amounts stay in USD. The format (symbol + N0,
        // InvariantCulture) must not depend on the machine locale.
        var service = new InsightsService();
        var method = FormatCurrencyMethod();

        string Run(string culture)
        {
            string result = null!;
            var thread = new Thread(() =>
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo(culture);
                result = (string)method.Invoke(service, [1234m])!;
            });
            thread.Start();
            thread.Join();
            return result;
        }

        Assert.Equal("$1,234", Run("en-US"));
        Assert.Equal(Run("en-US"), Run("de-DE"));
    }

    [Fact]
    public async Task DisplayCurrency_NonUsdCompanyWithRates_ConvertsAtTransactionDateAndUsesSymbol()
    {
        // A EUR company with every conversion date cached resolves to EUR, converting each transaction at its own date.
        var service = await SeededServiceAsync(Date1, DateTime.Today);
        var prior = SetInstance(service);
        try
        {
            var data = new CompanyData();
            data.Settings.Localization.Currency = "EUR";
            data.Revenues.Add(UsdRevenue("R1", Date1, 100m));

            var insights = new InsightsService();
            ResolveDisplayCode(insights, data);

            var converted = ToDisplay(insights, 100m, Date1);
            Assert.Equal(90m, converted);

            var formatted = (string)FormatCurrencyMethod().Invoke(insights, [converted])!;
            Assert.Equal("€90", formatted);
        }
        finally
        {
            SetInstance(prior);
        }
    }

    [Fact]
    public async Task DisplayCurrency_FutureDatedInvoice_DoesNotSwitchTheRunToUsd()
    {
        // A future date never has a rate, and Insights converts nothing dated after today.
        var service = await SeededServiceAsync(Date1, DateTime.Today);
        var prior = SetInstance(service);
        try
        {
            var data = new CompanyData();
            data.Settings.Localization.Currency = "EUR";
            data.Revenues.Add(UsdRevenue("R1", Date1, 100m));
            data.Invoices.Add(new Invoice { Id = "INV-1", IssueDate = DateTime.Today.AddDays(7) });

            var insights = new InsightsService();
            ResolveDisplayCode(insights, data);

            Assert.Equal(90m, ToDisplay(insights, 100m, Date1));
        }
        finally
        {
            SetInstance(prior);
        }
    }

    [Fact]
    public async Task DisplayCurrency_MissingRate_FallsBackToUsd()
    {
        // The same company with one date uncached falls back to USD for the whole run, because a needed date cannot be converted.
        var service = await SeededServiceAsync(Date1);
        var prior = SetInstance(service);
        try
        {
            var data = new CompanyData();
            data.Settings.Localization.Currency = "EUR";
            data.Revenues.Add(UsdRevenue("R1", Date1, 100m));
            data.Revenues.Add(UsdRevenue("R2", Date2, 200m)); // Date2 rate not cached

            var insights = new InsightsService();
            ResolveDisplayCode(insights, data);

            Assert.Equal(100m, ToDisplay(insights, 100m, Date1));
            Assert.Equal("$100", (string)FormatCurrencyMethod().Invoke(insights, [100m])!);
        }
        finally
        {
            SetInstance(prior);
        }
    }

    #endregion

    #region Helpers

    private static MethodInfo FormatCurrencyMethod() =>
        typeof(InsightsService).GetMethod("FormatCurrency", BindingFlags.NonPublic | BindingFlags.Instance)!;

    private static void ResolveDisplayCode(InsightsService service, CompanyData data) =>
        typeof(InsightsService).GetMethod("ResolveDisplayCode", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(service, [data]);

    private static decimal ToDisplay(InsightsService service, decimal amountUSD, DateTime date) =>
        (decimal)typeof(InsightsService).GetMethod("ToDisplay", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(service, [amountUSD, date])!;

    private static Revenue UsdRevenue(string id, DateTime date, decimal total) => new()
    {
        Id = id,
        Date = date,
        Description = id,
        OriginalCurrency = "USD",
        Total = total,
        TotalUSD = total,
        TaxAmount = 0,
        TaxAmountUSD = 0
    };

    /// <summary>
    /// Builds an ExchangeRateService whose cache holds a USD->EUR rate (0.90) for each seeded date,
    /// via the real async fetch path against a stub handler. A date omitted here is never cached,
    /// exercising the missing-rate fallback.
    /// </summary>
    private static async Task<ExchangeRateService> SeededServiceAsync(params DateTime[] seedDates)
    {
        var service = new ExchangeRateService(new MockPlatformService(), new HttpClient(new FixedEurHandler()));
        foreach (var d in seedDates)
            await service.GetExchangeRateAsync("USD", "EUR", d);
        return service;
    }

    private static ExchangeRateService? SetInstance(ExchangeRateService? service)
    {
        var prop = typeof(ExchangeRateService)
            .GetProperty(nameof(ExchangeRateService.Instance), BindingFlags.Public | BindingFlags.Static)!;
        var prior = (ExchangeRateService?)prop.GetValue(null);
        prop.SetValue(null, service);
        return prior;
    }

    #endregion

    #region Stubs

    /// <summary>Returns a fixed USD->EUR rate of 0.90 for any date.</summary>
    private sealed class FixedEurHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            const string payload = """{ "success": true, "base": "USD", "rates": { "EUR": 0.9 } }""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            });
        }
    }

    private sealed class MockPlatformService : IPlatformService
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

    #endregion
}
