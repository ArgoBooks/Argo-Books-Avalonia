using System.Net;
using System.Reflection;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Assets;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Inventory;
using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.TaxReturn;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Mileage;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Services.TaxReturn;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>The tax return summary: a year's figures on the lines of the T2125 or Schedule C.</summary>
[Collection("ExchangeRateSingleton")]
public class TaxSummaryTests : IDisposable
{
    private const int Year = 2025;
    private static readonly DateTime YearEnd = new(Year, 12, 31);

    private const string StandardRateNote = "The standard mileage rate replaces your actual car costs, lease payments and the car's depreciation.";
    private const string FirstYearNote = "You can use the standard mileage rate for a vehicle only if you used it in the first year you drove that vehicle for business.";

    private readonly ExchangeRateService? _prior = SetInstance(null);

    public void Dispose() => SetInstance(_prior);

    #region Helpers

    private static ExchangeRateService? SetInstance(ExchangeRateService? service)
    {
        var prop = typeof(ExchangeRateService).GetProperty(nameof(ExchangeRateService.Instance), BindingFlags.Public | BindingFlags.Static)!;
        var prior = (ExchangeRateService?)prop.GetValue(null);
        prop.SetValue(null, service);
        return prior;
    }

    /// <summary>Caches one USD to CAD rate for every date the company has a record on, the year's end and the previous year's end.</summary>
    private static Task UseCadRateAsync(CompanyData data, decimal rate = 1m) =>
        SeedCadRatesAsync(DisplayCurrency.ReportDates(data, YearEnd).Append(YearEnd.AddYears(-1)), rate);

    private static async Task SeedCadRatesAsync(IEnumerable<DateTime> dates, decimal rate = 1m)
    {
        var service = new ExchangeRateService(new MockPlatformService(), new HttpClient(new FixedRateHandler(rate)));
        SetInstance(service);
        foreach (var date in dates.Select(d => d.Date).Distinct())
            await service.GetExchangeRateAsync("USD", "CAD", date);
    }

    private static CompanyData Canadian() => Company("Canada", "CAD");

    private static CompanyData American() => Company("United States", "USD");

    private static CompanyData Company(string country, string currency)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = country;
        data.Settings.Localization.Currency = currency;
        return data;
    }

    private static string CurrencyOf(CompanyData data) => data.Settings.Localization.Currency;

    /// <summary>A sale in the company's currency, worth <paramref name="amount"/> divided by <paramref name="rate"/> in USD.</summary>
    private static void Sell(CompanyData data, decimal amount, decimal costOfGoods = 0m, decimal rate = 1m) =>
        data.Revenues.Add(new Revenue
        {
            Id = $"R{data.Revenues.Count + 1}", Date = new DateTime(Year, 6, 15), OriginalCurrency = CurrencyOf(data),
            Subtotal = amount, Total = amount, TotalUSD = amount / rate,
            LineItems = [new LineItem { Description = "Sale", Quantity = 1, UnitPrice = amount, CostOfGoodsUSD = costOfGoods / rate }]
        });

    /// <summary>Spending on a category of that name, which is created with a product the first time.</summary>
    private static void Spend(CompanyData data, string category, decimal amount, decimal rate = 1m)
    {
        var id = "CAT-" + category;
        if (data.GetCategory(id) == null)
        {
            data.Categories.Add(new Category { Id = id, Name = category, Type = CategoryType.Expense });
            data.Products.Add(new Product { Id = "P-" + category, Name = category, CategoryId = id });
        }
        data.Expenses.Add(new Expense
        {
            Id = $"E{data.Expenses.Count + 1}", Date = new DateTime(Year, 5, 1), OriginalCurrency = CurrencyOf(data),
            Amount = amount, Total = amount, TotalUSD = amount / rate,
            LineItems = [new LineItem { ProductId = "P-" + category, Description = category, Quantity = 1, UnitPrice = amount }]
        });
    }

    private static void Refund(CompanyData data, decimal amount, decimal rate = 1m) =>
        data.Payments.Add(new Payment
        {
            Id = $"PAY-R{data.Payments.Count + 1}", Date = new DateTime(Year, 7, 1), OriginalCurrency = CurrencyOf(data),
            Amount = -amount, AmountUSD = -amount / rate, IsRefund = true
        });

    private static void WriteOff(CompanyData data, decimal amount, decimal rate = 1m) =>
        data.Payments.Add(new Payment
        {
            Id = $"PAY-W{data.Payments.Count + 1}", Date = new DateTime(Year, 8, 1), OriginalCurrency = CurrencyOf(data),
            Amount = -amount, AmountUSD = -amount / rate, IsRefund = true, IsBadDebt = true
        });

    private static void PayRun(CompanyData data, decimal gross, decimal employerShare) =>
        data.PayRuns.Add(new PayRun
        {
            Id = $"PR{data.PayRuns.Count + 1}", PayDate = new DateTime(Year, 6, 30), Status = PayRunStatus.Approved,
            Lines = [new PayRunLine { GrossPay = gross, CppEmployer = employerShare }]
        });

    private static FixedAsset StraightLine(string name, decimal cost, decimal years, DateTime bought, string currency, AssetType type = AssetType.Equipment) => new()
    {
        Id = "AST-" + name, Name = name, Type = type, PurchaseDate = bought, Cost = cost, Currency = currency,
        Method = DepreciationMethod.StraightLine, UsefulLifeYears = years
    };

    /// <summary>An asset on CRA's yearly method: half the rate in the year it was bought, the full rate after.</summary>
    private static FixedAsset Cca(string name, decimal cost, decimal ratePercent, DateTime bought, string currency = "CAD") => new()
    {
        Id = "AST-" + name, Name = name, Type = AssetType.Equipment, PurchaseDate = bought, Cost = cost, Currency = currency,
        Method = DepreciationMethod.DecliningBalance, RatePercent = ratePercent, FirstYearFactor = 0.5m, CcaClass = "8"
    };

    private static void Choose(CompanyData data, TaxForm form, string category, string line) =>
        data.TaxCategoryLines.Add(new TaxCategoryLine { CategoryId = "CAT-" + category, Form = form, Line = line });

    private static void Drive(CompanyData data, DateTime date, decimal distance) =>
        data.Trips.Add(new Trip
        {
            Id = $"TRIP-{data.Trips.Count + 1:D5}", CarId = MileageLog.EnsureMainCar(data).Id,
            Date = date, WhereTo = "Client", Purpose = "Site visit", Distance = distance
        });

    private static void Readings(CompanyData data, int year, decimal? start, decimal? end) =>
        data.MileageYears.Add(new MileageYear { Year = year, CarId = MileageLog.EnsureMainCar(data).Id, OdometerStart = start, OdometerEnd = end });

    private static TaxSummaryYear StandardRateYear(int year, decimal vehiclePercent = 100m) =>
        new() { Year = year, VehiclePercent = vehiclePercent, UseStandardMileageRate = true };

    private static TaxSummaryLine? Line(TaxSummary summary, string code) =>
        summary.Sections.SelectMany(s => s.Lines).SingleOrDefault(l => l.Line.Code == code);

    private static decimal? Amount(TaxSummary summary, string code) => Line(summary, code)?.Amount;

    private static IncomeStatementFigures Figures(CompanyData data, string currency) =>
        new AccountingReportDataService(data, new ReportFilters { StartDate = new DateTime(Year, 1, 1), EndDate = YearEnd })
            .IncomeStatementFiguresIn(currency);

    private static decimal ParseAmount(string formatted)
    {
        var value = decimal.Parse(new string(formatted.Where(c => char.IsDigit(c) || c == '.').ToArray()),
            System.Globalization.CultureInfo.InvariantCulture);
        return formatted.StartsWith('(') ? -value : value;
    }

    /// <summary>A year with sales, a refund, stock sold, ordinary expenses, a pay run, a write-off, an asset in use and one sold at a gain.</summary>
    private static void FillAYear(CompanyData data, FixedAsset inUse, FixedAsset sold, decimal rate = 1m)
    {
        Sell(data, 20000m, costOfGoods: 4000m, rate);
        Refund(data, 500m, rate);
        Spend(data, "Advertising", 1000m, rate);
        Spend(data, "Insurance", 600m, rate);
        Spend(data, "Office Supplies", 300m, rate);
        PayRun(data, 2000m, 100m);
        WriteOff(data, 200m, rate);
        data.Assets.Add(inUse);
        sold.DisposedDate = new DateTime(Year, 4, 1);
        sold.DisposalKind = AssetDisposalKind.Sold;
        sold.SalePrice = 4000m;
        data.Assets.Add(sold);
    }

    #endregion

    [Fact]
    public async Task NetIncome_MatchesTheIncomeStatement()
    {
        var american = American();
        FillAYear(american,
            StraightLine("Printer", 6000m, 5m, new DateTime(Year - 1, 1, 1), "USD"),
            StraightLine("Old press", 6000m, 5m, new DateTime(Year - 3, 1, 1), "USD"));

        var scheduleC = TaxSummaryService.Build(american, TaxForm.ScheduleC, Year);
        var usFigures = Figures(american, "USD");

        Assert.True(scheduleC.CanDownload);
        Assert.NotEqual(0m, usFigures.GainOnDisposal);
        Assert.Equal(usFigures.NetIncome - usFigures.GainOnDisposal, Amount(scheduleC, "C29"));
        Assert.Equal(Amount(scheduleC, "C29"), Amount(scheduleC, "C31"));
        Assert.Equal(Amount(scheduleC, "C31"), scheduleC.NetIncome);

        const decimal rate = 1.25m;
        var canadian = Canadian();
        FillAYear(canadian,
            Cca("Shelving", 10000m, 20m, new DateTime(Year - 1, 3, 1)),
            Cca("Old press", 5000m, 30m, new DateTime(Year - 2, 2, 1)), rate);
        await UseCadRateAsync(canadian, rate);

        var t2125 = TaxSummaryService.Build(canadian, TaxForm.T2125, Year);
        var caFigures = Figures(canadian, "CAD");
        var report = new AccountingReportDataService(canadian, new ReportFilters { StartDate = new DateTime(Year, 1, 1), EndDate = YearEnd })
            .GetReportData(AccountingReportType.IncomeStatement);
        var reportNet = ParseAmount(report.Rows.Single(r => r.Label == "NET INCOME").Values[0]);

        Assert.False(t2125.NeedsRates);
        Assert.True(t2125.CanDownload);
        Assert.Equal(20000m - 500m, Amount(t2125, "8000"));
        Assert.Equal("Sales $20,000.00 (3A), less returns and refunds $500.00 (3B). Neither amount includes GST/HST, so the GST/HST part of line 3B is $0.00.",
            Line(t2125, "8000")!.Detail);
        Assert.NotEqual(0m, caFigures.GainOnDisposal);
        Assert.Equal(reportNet - caFigures.GainOnDisposal, Amount(t2125, "9369"));
        Assert.Equal(Amount(t2125, "9369"), Amount(t2125, "9946"));
        Assert.Equal(Amount(t2125, "9946"), t2125.NetIncome);
    }

    [Fact]
    public async Task CostOfGoodsCategory_MovesWithoutChangingNetIncome()
    {
        var data = Canadian();
        Sell(data, 10000m);
        Spend(data, "Subcontractors", 2000m);
        Spend(data, "Advertising", 500m);
        await UseCadRateAsync(data);

        Choose(data, TaxForm.T2125, "Subcontractors", "8860");
        var asExpense = TaxSummaryService.Build(data, TaxForm.T2125, Year);
        data.TaxCategoryLines.Clear();
        var asCost = TaxSummaryService.Build(data, TaxForm.T2125, Year);

        Assert.DoesNotContain(asExpense.Sections, s => s.Title == "Cost of goods sold");
        Assert.Equal(2500m, Amount(asExpense, "9368"));
        Assert.Contains(asCost.Categories, r => r is { Name: "Subcontractors", Line: "8360", Guessed: true });
        Assert.Equal(2000m, Amount(asCost, "8360"));
        Assert.Equal(2000m, Amount(asCost, "8518"));
        Assert.Equal(8000m, Amount(asCost, "8519"));
        Assert.Equal(500m, Amount(asCost, "9368"));
        Assert.Equal(Amount(asExpense, "9369"), Amount(asCost, "9369"));
        Assert.Equal(7500m, asCost.NetIncome);
        Assert.Equal(asExpense.NetIncome, asCost.NetIncome);
    }

    [Fact]
    public async Task PurchasesLine_BreaksDownIntoTheStockBoughtAndItsCategories()
    {
        var data = Canadian();
        Sell(data, 5000m, costOfGoods: 300m);
        Spend(data, "Inventory Purchases", 1000m);
        await UseCadRateAsync(data);

        var purchases = Line(TaxSummaryService.Build(data, TaxForm.T2125, Year), "8320")!;

        Assert.Equal(1300m, purchases.Amount);
        Assert.Equal(purchases.Amount, purchases.Sources.Sum(s => s.Amount));
        Assert.Contains(purchases.Sources, s => s is { Name: "Stock bought, from inventory records", Amount: 300m });
    }

    [Fact]
    public async Task NegativePurchases_HidesTheInventoryRows()
    {
        var data = Canadian();
        Sell(data, 5000m, costOfGoods: 200m);
        // 100 units at $10 at the start of the year and none at the end, more than the $200 of stock sold.
        data.Inventory.Add(new InventoryItem { Id = "INV-1", ProductId = "P-W", InStock = 0m, UnitCost = 10m });
        data.StockAdjustments.Add(new StockAdjustment
        {
            Id = "ADJ-1", InventoryItemId = "INV-1", AdjustmentType = AdjustmentType.Remove, Quantity = 100m, Timestamp = new DateTime(Year, 6, 1)
        });
        await UseCadRateAsync(data);

        var summary = TaxSummaryService.Build(data, TaxForm.T2125, Year);

        Assert.Null(Line(summary, "8300"));
        Assert.Null(Line(summary, "8320"));
        Assert.Null(Line(summary, "8500"));
        Assert.Equal(200m, Amount(summary, "8518"));
        Assert.Contains(summary.Notes, n => n.Contains("couldn't be worked out separately") && n.Contains("stock records"));
        Assert.True(summary.CanDownload);
    }

    [Fact]
    public async Task QuickMethod_KeptTaxIsIncome()
    {
        var rules = SalesTaxTestRules.Service("CA");
        var cra = SalesTaxSchemesTests.Registration("CA", "ca-cra", "quick", "services");
        var data = SalesTaxSchemesTests.Company("Canada", "ON", "CAD", cra);
        SalesTaxSchemesTests.Sale(data, rules, "CA:hst-on", 10000.00m, new DateTime(Year, 2, 15), "CAD");
        await UseCadRateAsync(data);

        var summary = TaxSummaryService.Build(data, TaxForm.T2125, Year, rules);

        // 1,300.00 collected less the 994.40 remittance is adjusted gross sales (3F); the 113.00 credit is other income.
        Assert.Equal(10305.60m, Amount(summary, "8000"));
        Assert.Contains("$305.60", Line(summary, "8000")!.Detail);
        Assert.Equal(113.00m, Amount(summary, "8230"));
        Assert.Equal(10418.60m, Amount(summary, "8299"));
        Assert.Equal(10418.60m, Amount(summary, "9369"));
    }

    [Fact]
    public async Task HomeOffice_CannotCreateALoss()
    {
        var data = Canadian();
        Sell(data, 6000m);
        Spend(data, "Advertising", 5000m);
        Spend(data, "Home Costs", 5000m);
        Choose(data, TaxForm.T2125, "Home Costs", "9945");
        data.TaxSummaryYears.Add(new TaxSummaryYear { Year = Year, VehiclePercent = 100m, HomePercent = 50m });
        await UseCadRateAsync(data);

        var profit = TaxSummaryService.Build(data, TaxForm.T2125, Year);

        Assert.True(profit.ShowsHome);
        Assert.Equal(5000m, Amount(profit, "9368"));
        Assert.Equal(1000m, Amount(profit, "9369"));
        Assert.Equal(1000m, Amount(profit, "9945"));
        Assert.Equal(0m, Amount(profit, "9946"));
        Assert.Equal("50% of your home", Line(profit, "9945")!.Detail);
        Assert.Contains(profit.Notes, n => n.Contains("$1,500.00") && n.Contains("carries forward"));

        Spend(data, "Advertising", 2000m);
        var loss = TaxSummaryService.Build(data, TaxForm.T2125, Year);

        Assert.Equal(-1000m, Amount(loss, "9369"));
        Assert.Equal(0m, Amount(loss, "9945"));
        Assert.Equal(-1000m, loss.NetIncome);
        Assert.Contains(loss.Notes, n => n.Contains("$2,500.00") && n.Contains("carries forward"));
    }

    [Fact]
    public void SimplifiedHomeOffice_CapsAtThreeHundredSquareFeetAndProfit()
    {
        var inputs = new TaxSummaryYear { Year = Year, VehiclePercent = 100m, HomeSquareFeet = 2000m, BusinessSquareFeet = 400m };
        var large = American();
        Sell(large, 10000m);
        large.TaxSummaryYears.Add(inputs);
        var small = American();
        Sell(small, 900m);
        small.TaxSummaryYears.Add(inputs);
        var losing = American();
        Sell(losing, 1000m);
        Spend(losing, "Advertising", 3000m);
        losing.TaxSummaryYears.Add(inputs);

        var capped = TaxSummaryService.Build(large, TaxForm.ScheduleC, Year);
        var limited = TaxSummaryService.Build(small, TaxForm.ScheduleC, Year);
        var loss = TaxSummaryService.Build(losing, TaxForm.ScheduleC, Year);

        Assert.True(capped.ShowsHome);
        Assert.Equal(10000m, Amount(capped, "C29"));
        Assert.Equal(1500m, Amount(capped, "C30"));
        Assert.Equal(8500m, Amount(capped, "C31"));
        Assert.Contains(capped.Notes, n => n.Contains("simplified method"));
        Assert.Equal(900m, Amount(limited, "C29"));
        Assert.Equal(900m, Amount(limited, "C30"));
        Assert.Equal(0m, limited.NetIncome);
        Assert.Equal(-2000m, Amount(loss, "C29"));
        Assert.Equal(0m, Amount(loss, "C30"));
        Assert.Equal(-2000m, Amount(loss, "C31"));
    }

    [Fact]
    public void Meals_AreHalved()
    {
        var data = American();
        Sell(data, 5000m);
        Spend(data, "Client Meals", 620m);

        var summary = TaxSummaryService.Build(data, TaxForm.ScheduleC, Year);
        var meals = Line(summary, "C24b")!;

        Assert.Equal(310m, meals.Amount);
        Assert.Equal("50% of $620.00", meals.Detail);
        Assert.Equal([new TaxSummarySource("Client Meals", 620m)], meals.Sources);
        Assert.Equal(310m, Amount(summary, "C28"));
    }

    [Fact]
    public void VehicleShare_AppliesToCategoriesAndVehicleAssets()
    {
        var data = American();
        Sell(data, 20000m);
        Spend(data, "Vehicle Fuel", 1000m);
        data.Assets.Add(StraightLine("Van", 12000m, 5m, new DateTime(Year - 1, 1, 1), "USD", AssetType.Vehicle));
        data.Assets.Add(StraightLine("Printer", 1200m, 1m, new DateTime(Year, 1, 1), "USD"));
        data.TaxSummaryYears.Add(new TaxSummaryYear { Year = Year, VehiclePercent = 85m });

        var summary = TaxSummaryService.Build(data, TaxForm.ScheduleC, Year);

        Assert.True(summary.ShowsVehicle);
        Assert.Equal(850m, Amount(summary, "C9"));
        Assert.Equal("85% business use", Line(summary, "C9")!.Detail);
        Assert.Equal(2400m * 0.85m + 1200m, Amount(summary, "C13"));
        Assert.Equal("Vehicles at 85% business use", Line(summary, "C13")!.Detail);
        Assert.Equal(850m + 3240m, Amount(summary, "C28"));
    }

    [Fact]
    public async Task ParkingInsideTheVehicleLine_TakesNoShare()
    {
        var data = Canadian();
        Sell(data, 20000m);
        Spend(data, "Vehicle Fuel", 1000m);
        Spend(data, "Parking", 200m);
        Spend(data, "Vehicle Loan Interest", 400m);
        Spend(data, "Truck Lease", 3000m);
        data.TaxSummaryYears.Add(new TaxSummaryYear { Year = Year, VehiclePercent = 50m });
        await UseCadRateAsync(data);

        var summary = TaxSummaryService.Build(data, TaxForm.T2125, Year);

        Assert.Equal(2400m, Amount(summary, "9281"));
        Assert.Equal("50% business use, plus business parking at its full amount", Line(summary, "9281")!.Detail);
        Assert.Equal(
            ["Parking", "Truck Lease", "Vehicle Fuel", "Vehicle Loan Interest"],
            Line(summary, "9281")!.Sources.Select(s => s.Name).Order().ToList());
        Assert.DoesNotContain(summary.Sections.SelectMany(s => s.Lines), l => l.Line.Parent != null);
    }

    [Fact]
    public void ScheduleCInsideLines_ParkingFullLeaseShared()
    {
        var data = American();
        Sell(data, 20000m);
        Spend(data, "Vehicle Fuel", 1000m);
        Spend(data, "Tolls & Parking", 100m);
        Spend(data, "Equipment Rental", 800m);
        Spend(data, "Truck Lease", 1200m);
        Spend(data, "Car Loan", 300m);
        data.TaxSummaryYears.Add(new TaxSummaryYear { Year = Year, VehiclePercent = 50m });

        var summary = TaxSummaryService.Build(data, TaxForm.ScheduleC, Year);

        Assert.Equal(600m, Amount(summary, "C9"));
        Assert.Equal("50% business use, plus parking and tolls at their full amount", Line(summary, "C9")!.Detail);
        Assert.Equal(1400m, Amount(summary, "C20a"));
        Assert.Equal("Vehicle lease at 50% business use", Line(summary, "C20a")!.Detail);
        Assert.Equal(150m, Amount(summary, "C16b"));
        Assert.Equal("50% business use", Line(summary, "C16b")!.Detail);
    }

    [Fact]
    public async Task T2125VehicleInterestOrLeasing_AddsTheChartsNote()
    {
        const string note = "Interest and leasing on a passenger vehicle have monthly limits (Charts B and C of the T2125). Check them before you file.";
        var data = Canadian();
        Sell(data, 20000m);
        Spend(data, "Vehicle Fuel", 1000m);
        await UseCadRateAsync(data);

        Assert.DoesNotContain(TaxSummaryService.Build(data, TaxForm.T2125, Year).Notes, n => n == note);

        Spend(data, "Truck Lease", 3000m);
        await UseCadRateAsync(data);

        Assert.Contains(TaxSummaryService.Build(data, TaxForm.T2125, Year).Notes, n => n == note);
    }

    [Fact]
    public async Task WagesEmployerShareAndBadDebts_LandOnTheirLines()
    {
        var american = American();
        Sell(american, 10000m);
        PayRun(american, 1000m, 50m);
        WriteOff(american, 200m);

        var scheduleC = TaxSummaryService.Build(american, TaxForm.ScheduleC, Year);

        Assert.Equal(1000m, Amount(scheduleC, "C26"));
        Assert.Equal(50m, Amount(scheduleC, "C23"));
        Assert.Equal(200m, Amount(scheduleC, "C27b"));
        Assert.Equal("Written-off invoices", Line(scheduleC, "C27b")!.Sources.Single().Name);

        var canadian = Canadian();
        Sell(canadian, 10000m);
        PayRun(canadian, 1000m, 50m);
        WriteOff(canadian, 200m);
        await UseCadRateAsync(canadian);

        var t2125 = TaxSummaryService.Build(canadian, TaxForm.T2125, Year);

        Assert.Equal(1050m, Amount(t2125, "9060"));
        Assert.Equal([new TaxSummarySource("Pay runs", 1000m), new TaxSummarySource("Employer contributions", 50m)], Line(t2125, "9060")!.Sources);
        Assert.Equal(200m, Amount(t2125, "8590"));
        Assert.Equal("Written-off invoices", Line(t2125, "8590")!.Sources.Single().Name);
    }

    [Fact]
    public async Task AssetWithoutCcaClass_IsLeftOutWithANote()
    {
        var data = Canadian();
        Sell(data, 10000m);
        data.Assets.Add(Cca("Shelving", 10000m, 20m, new DateTime(Year - 1, 3, 1)));
        data.Assets.Add(StraightLine("Laptop", 2400m, 2m, new DateTime(Year, 1, 1), "CAD"));
        await UseCadRateAsync(data);

        var summary = TaxSummaryService.Build(data, TaxForm.T2125, Year);

        Assert.Equal(1800m, Amount(summary, "9936"));
        Assert.Equal([new TaxSummarySource("Shelving", 1800m)], Line(summary, "9936")!.Sources);
        Assert.Contains(summary.Notes, n => n.Contains("Laptop") && n.Contains("CCA class"));
        Assert.True(summary.CanDownload);
    }

    [Fact]
    public void ScheduleC_TakesAllDepreciation()
    {
        var data = American();
        Sell(data, 10000m);
        data.Assets.Add(Cca("Shelving", 10000m, 20m, new DateTime(Year - 1, 3, 1), "USD"));
        data.Assets.Add(StraightLine("Laptop", 2400m, 2m, new DateTime(Year, 1, 1), "USD"));

        var summary = TaxSummaryService.Build(data, TaxForm.ScheduleC, Year);

        Assert.Equal(1800m + 1200m, Amount(summary, "C13"));
        Assert.Contains(summary.Notes, n => n.Contains("Form 4562"));
    }

    [Fact]
    public void UnassignedCategory_IsAProblemAndBlocksDownload()
    {
        var data = American();
        Sell(data, 5000m);
        Spend(data, "Travel & Meals", 300m);
        Spend(data, "Equipment and Vehicles", 800m);
        Spend(data, "Advertising", 100m);

        var two = TaxSummaryService.Build(data, TaxForm.ScheduleC, Year);

        Assert.Equal(["Choose a line for 2 categories on the Categories tab before downloading: Equipment and Vehicles, Travel & Meals."], two.Problems);
        Assert.False(two.CanDownload);
        Assert.Contains(two.Categories, r => r is { Name: "Travel & Meals", Line: null, Guessed: false });

        Choose(data, TaxForm.ScheduleC, "Travel & Meals", "C24a");
        var one = TaxSummaryService.Build(data, TaxForm.ScheduleC, Year);

        Assert.Equal(["Choose a line for 1 category on the Categories tab before downloading: Equipment and Vehicles."], one.Problems);
        Assert.Contains(one.Categories, r => r is { Name: "Travel & Meals", Line: "C24a", Guessed: false });
    }

    [Fact]
    public void LeftOutCategory_IsANoteNotAProblem()
    {
        var data = American();
        Sell(data, 5000m);
        Spend(data, "Fines", 250m);
        Spend(data, "Advertising", 100m);
        Choose(data, TaxForm.ScheduleC, "Fines", TaxLines.LeftOut);

        var summary = TaxSummaryService.Build(data, TaxForm.ScheduleC, Year);

        Assert.Empty(summary.Problems);
        Assert.True(summary.CanDownload);
        Assert.Equal(100m, Amount(summary, "C28"));
        Assert.DoesNotContain(summary.Sections.SelectMany(s => s.Lines).SelectMany(l => l.Sources), s => s.Name == "Fines");
        Assert.Contains(summary.Notes, n => n.Contains("Fines") && n.Contains("$250.00"));
    }

    [Fact]
    public void WaitingConversion_IsAProblemAndBlocksDownload()
    {
        var data = American();
        Sell(data, 5000m);
        Spend(data, "Advertising", 100m);
        data.Expenses.Add(new Expense { Id = "E-W", Date = new DateTime(Year, 5, 2), OriginalCurrency = "EUR", Amount = 50m, Total = 50m, IsPendingConversion = true });

        var one = TaxSummaryService.Build(data, TaxForm.ScheduleC, Year);

        Assert.Equal(["1 sale, expense or refund is still waiting for its exchange rate, so it isn't counted yet."], one.Problems);
        Assert.False(one.CanDownload);

        data.Revenues.Add(new Revenue { Id = "R-W", Date = new DateTime(Year, 5, 3), OriginalCurrency = "EUR", Subtotal = 80m, Total = 80m, IsPendingConversion = true });
        data.Payments.Add(new Payment { Id = "PAY-W", Date = new DateTime(Year, 7, 2), OriginalCurrency = "EUR", Amount = -30m, IsRefund = true, IsPendingConversion = true });
        var three = TaxSummaryService.Build(data, TaxForm.ScheduleC, Year);

        Assert.Equal(["3 sales, expenses and refunds are still waiting for their exchange rates, so they aren't counted yet."], three.Problems);
        Assert.False(three.CanDownload);
    }

    [Fact]
    public async Task CurrentYear_NeedsOnlyRatesUpToToday()
    {
        // On every day but 31 December itself, the current year's last day is still ahead and has no rate to cache.
        var year = DateTime.Today.Year;
        var data = Canadian();
        data.Revenues.Add(new Revenue
        {
            Id = "R1", Date = new DateTime(year, 1, 1), OriginalCurrency = "CAD", Subtotal = 1000m, Total = 1000m, TotalUSD = 1000m,
            LineItems = [new LineItem { Description = "Sale", Quantity = 1, UnitPrice = 1000m }]
        });
        await SeedCadRatesAsync(TaxSummaryService.RateDates(data, year));

        var summary = TaxSummaryService.Build(data, TaxForm.T2125, year);

        Assert.False(summary.NeedsRates);
        Assert.True(summary.CanDownload);
        Assert.Equal(1000m, Amount(summary, "8299"));
    }

    [Fact]
    public void RateDates_IncludeThePreviousYearEndAndNothingLater()
    {
        var year = DateTime.Today.Year;
        var data = Canadian();
        data.Revenues.Add(new Revenue { Id = "R1", Date = new DateTime(year, 1, 1), OriginalCurrency = "CAD", Total = 10m });
        data.Expenses.Add(new Expense { Id = "E1", Date = DateTime.Today.AddDays(1), OriginalCurrency = "CAD", Total = 10m });
        data.Assets.Add(StraightLine("Van", 12000m, 5m, new DateTime(year - 2, 6, 1), "CAD"));

        var dates = TaxSummaryService.RateDates(data, year);

        Assert.Contains(new DateTime(year - 1, 12, 31), dates);
        Assert.Contains(new DateTime(year, 1, 1), dates);
        Assert.Contains(new DateTime(year - 2, 6, 1), dates);
        Assert.Contains(DateTime.Today, dates);
        Assert.All(dates, d => Assert.True(d <= DateTime.Today));
        Assert.Contains(new DateTime(year - 1, 12, 31), TaxSummaryService.RateDates(data, year - 1));
    }

    [Fact]
    public void Inputs_CopyTheLatestEarlierYear()
    {
        var data = new CompanyData();
        var y2023 = new TaxSummaryYear { Year = 2023, VehiclePercent = 85m, HomePercent = 10m, HomeSquareFeet = 2000m, BusinessSquareFeet = 200m };
        data.TaxSummaryYears.Add(y2023);
        data.TaxSummaryYears.Add(new TaxSummaryYear { Year = 2021, VehiclePercent = 70m, HomePercent = 5m });

        var copied = TaxSummaryService.InputsFor(data, 2025);

        Assert.NotSame(y2023, copied);
        Assert.Equal(2025, copied.Year);
        Assert.Equal(85m, copied.VehiclePercent);
        Assert.Equal(10m, copied.HomePercent);
        Assert.Equal(2000m, copied.HomeSquareFeet);
        Assert.Equal(200m, copied.BusinessSquareFeet);
        Assert.Same(y2023, TaxSummaryService.InputsFor(data, 2023));
        Assert.Equal(70m, TaxSummaryService.InputsFor(data, 2022).VehiclePercent);

        var first = TaxSummaryService.InputsFor(data, 2020);
        Assert.Equal((2020, 100m, 0m, 0m, 0m), (first.Year, first.VehiclePercent, first.HomePercent, first.HomeSquareFeet, first.BusinessSquareFeet));
        Assert.Equal(2, data.TaxSummaryYears.Count);
    }

    [Fact]
    public void YearsAndForm_FollowTheBooks()
    {
        var data = American();
        data.Revenues.Add(new Revenue { Id = "R1", Date = new DateTime(2023, 2, 1), OriginalCurrency = "USD", Total = 10m });
        data.Expenses.Add(new Expense { Id = "E1", Date = new DateTime(2025, 2, 1), OriginalCurrency = "USD", Total = 10m });
        data.Expenses.Add(new Expense { Id = "E2", Date = new DateTime(2023, 9, 1), OriginalCurrency = "USD", Total = 10m });

        Assert.Equal([2025, 2023], TaxSummaryService.Years(data));
        Assert.Equal(TaxForm.ScheduleC, TaxSummaryService.FormFor(data));
        Assert.Equal(TaxForm.T2125, TaxSummaryService.FormFor(Canadian()));
        Assert.Null(TaxSummaryService.FormFor(Company("France", "EUR")));
    }

    [Theory]
    [InlineData("Canada", null, TaxForm.T2125, null)]
    [InlineData("Canada", "Sole Proprietorship", TaxForm.T2125, null)]
    [InlineData("Canada", "Partnership", TaxForm.T2125, null)]
    [InlineData("Canada", "Other", TaxForm.T2125, null)]
    [InlineData("Canada", "LLC", TaxForm.T2125, null)]
    [InlineData("Canada", "Corporation", null, OtherTaxReturn.CanadianCorporation)]
    [InlineData("Canada", "Co-operative", null, OtherTaxReturn.CanadianCoOperative)]
    [InlineData("Canada", "Non-Profit", null, OtherTaxReturn.CanadianNonProfit)]
    [InlineData("United States", null, TaxForm.ScheduleC, null)]
    [InlineData("United States", "", TaxForm.ScheduleC, null)]
    [InlineData("United States", "Sole Proprietorship", TaxForm.ScheduleC, null)]
    [InlineData("United States", "LLC", TaxForm.ScheduleC, null)]
    [InlineData("United States", "Other", TaxForm.ScheduleC, null)]
    [InlineData("United States", "Corporation", TaxForm.ScheduleC, null)]
    [InlineData("United States", "Partnership", null, OtherTaxReturn.UsPartnership)]
    [InlineData("United States", "S Corporation", null, OtherTaxReturn.UsSCorporation)]
    [InlineData("United States", "C Corporation", null, OtherTaxReturn.UsCCorporation)]
    [InlineData("United States", "Non-Profit", null, OtherTaxReturn.UsNonProfit)]
    [InlineData("France", "Corporation", null, null)]
    public void Form_FollowsTheBusinessType(string country, string? businessType, TaxForm? form, OtherTaxReturn? other)
    {
        var data = Company(country, "USD");
        data.Settings.Company.BusinessType = businessType;

        Assert.Equal(form, TaxSummaryService.FormFor(data));
        Assert.Equal(other, TaxSummaryService.OtherReturnFor(data));
        Assert.Equal(country != "France", TaxSummaryService.HasSummary(data));
    }

    [Fact]
    public void Years_LeaveOutNextYear()
    {
        var data = American();
        var thisYear = DateTime.Today.Year;
        data.Revenues.Add(new Revenue { Id = "R1", Date = new DateTime(thisYear, 1, 1), OriginalCurrency = "USD", Total = 10m });
        data.Expenses.Add(new Expense { Id = "E1", Date = new DateTime(thisYear + 1, 1, 15), OriginalCurrency = "USD", Total = 10m });

        Assert.Equal([thisYear], TaxSummaryService.Years(data));
    }

    [Fact]
    public void LogPercent_ReplacesTheTypedShare()
    {
        var data = American();
        Sell(data, 20000m);
        Spend(data, "Vehicle Fuel", 1000m);
        data.Assets.Add(StraightLine("Van", 12000m, 5m, new DateTime(Year - 1, 1, 1), "USD", AssetType.Vehicle));
        Drive(data, new DateTime(Year, 3, 1), 4000m);
        Drive(data, new DateTime(Year, 9, 1), 4420m);
        Readings(data, Year, 41800m, 53000m);
        data.TaxSummaryYears.Add(new TaxSummaryYear { Year = Year, VehiclePercent = 40m });

        var summary = TaxSummaryService.Build(data, TaxForm.ScheduleC, Year);

        Assert.Equal(752m, Amount(summary, "C9"));
        Assert.Equal("8,420 of 11,200 miles for business (75.2%)", Line(summary, "C9")!.Detail);
        Assert.Equal(75.2m, summary.LogPercent);
        Assert.Equal(75.2m, summary.VehiclePercent);
        Assert.Equal(40m, summary.Inputs.VehiclePercent);
        Assert.Equal(1804.80m, Amount(summary, "C13"));
        Assert.Equal("Vehicles at 75.2% business use", Line(summary, "C13")!.Detail);
        Assert.True(summary.CanDownload);
    }

    [Fact]
    public void VehicleRow_ShowsWhenTheYearHasTrips()
    {
        var data = American();
        Sell(data, 5000m);

        Assert.False(TaxSummaryService.Build(data, TaxForm.ScheduleC, Year).ShowsVehicle);

        Drive(data, new DateTime(Year, 4, 1), 120m);

        Assert.True(TaxSummaryService.Build(data, TaxForm.ScheduleC, Year).ShowsVehicle);
    }

    [Fact]
    public void MissingReadings_UseTheTypedShareWithANote()
    {
        var data = American();
        Sell(data, 20000m);
        Spend(data, "Vehicle Fuel", 1000m);
        Drive(data, new DateTime(Year, 4, 1), 300m);
        data.TaxSummaryYears.Add(new TaxSummaryYear { Year = Year, VehiclePercent = 60m });

        var summary = TaxSummaryService.Build(data, TaxForm.ScheduleC, Year);

        Assert.Equal(600m, Amount(summary, "C9"));
        Assert.Equal("60% business use", Line(summary, "C9")!.Detail);
        Assert.Null(summary.LogPercent);
        Assert.Equal(60m, summary.VehiclePercent);
        Assert.Contains("Add the odometer readings for 2025 on the Mileage page to work out business use from your trips.", summary.Notes);
        Assert.True(summary.CanDownload);
    }

    [Fact]
    public async Task TripsAboveTheReadings_BlockTheDownload()
    {
        var canadian = Canadian();
        Sell(canadian, 5000m);
        Drive(canadian, new DateTime(Year, 4, 1), 500m);
        Readings(canadian, Year, 1000m, 1300m);
        await UseCadRateAsync(canadian);

        var t2125 = TaxSummaryService.Build(canadian, TaxForm.T2125, Year);

        Assert.False(t2125.NeedsRates);
        Assert.Null(t2125.LogPercent);
        Assert.Equal(["Your mileage log for 2025 has more business km than the odometer readings show. Check the readings on the Mileage page."], t2125.Problems);
        Assert.False(t2125.CanDownload);

        var american = American();
        Sell(american, 5000m);
        Drive(american, new DateTime(Year, 4, 1), 500m);
        Readings(american, Year, 1000m, 1300m);

        var scheduleC = TaxSummaryService.Build(american, TaxForm.ScheduleC, Year);

        Assert.Equal(["Your mileage log for 2025 has more business miles than the odometer readings show. Check the readings on the Mileage page."], scheduleC.Problems);
        Assert.False(scheduleC.CanDownload);
    }

    [Fact]
    public void Inputs_StartFromTheLatestEarlierYearsLog()
    {
        var keptByLog = American();
        keptByLog.TaxSummaryYears.Add(StandardRateYear(2024, 50m));
        Drive(keptByLog, new DateTime(2024, 5, 1), 800m);
        Readings(keptByLog, 2024, 10000m, 11000m);

        var fromLog = TaxSummaryService.InputsFor(keptByLog, 2025);

        Assert.Equal(80m, fromLog.VehiclePercent);
        Assert.True(fromLog.UseStandardMileageRate);
        Assert.Equal(50m, TaxSummaryService.InputsFor(keptByLog, 2024).VehiclePercent);
        Assert.Single(keptByLog.TaxSummaryYears);

        var typedSince = American();
        Drive(typedSince, new DateTime(2023, 5, 1), 800m);
        Readings(typedSince, 2023, 10000m, 11000m);
        typedSince.TaxSummaryYears.Add(new TaxSummaryYear { Year = 2024, VehiclePercent = 50m });

        Assert.Equal(50m, TaxSummaryService.InputsFor(typedSince, 2025).VehiclePercent);
    }

    [Fact]
    public void StandardRate_SplitsAtJulyFirst()
    {
        const int year = 2026;
        var data = American();
        data.TaxSummaryYears.Add(StandardRateYear(year));
        Drive(data, new DateTime(year, 6, 30), 100m);
        Drive(data, new DateTime(year, 7, 1), 200m);
        for (var day = 4; day <= 6; day++)
            Drive(data, new DateTime(year, 5, day), 1.1m);

        var summary = TaxSummaryService.Build(data, TaxForm.ScheduleC, year);
        var line = Line(summary, "C9")!;

        Assert.True(summary.UsesStandardRate);
        Assert.Equal(72.50m + 152.00m + 3 * 0.80m, line.Amount);
        Assert.Equal("103.3 miles at 72.5¢ and 200 miles at 76¢", line.Detail);
        Assert.Equal([new TaxSummarySource("Standard mileage rate", 226.90m)], line.Sources);
    }

    [Fact]
    public void StandardRate_LeavesOutCarCostsLeaseAndDepreciation()
    {
        var data = American();
        Sell(data, 20000m);
        Spend(data, "Vehicle Fuel", 500m);
        Spend(data, "Parking", 40m);
        Spend(data, "Truck Lease", 1200m);
        Spend(data, "Car Loan", 300m);
        Spend(data, "Equipment Rental", 800m);
        data.Assets.Add(StraightLine("Van", 12000m, 5m, new DateTime(Year - 1, 1, 1), "USD", AssetType.Vehicle));
        data.TaxSummaryYears.Add(StandardRateYear(Year));
        Drive(data, new DateTime(Year, 3, 1), 400m);
        Drive(data, new DateTime(Year, 8, 1), 600m);
        Readings(data, Year, 0m, 2000m);

        var summary = TaxSummaryService.Build(data, TaxForm.ScheduleC, Year);

        Assert.Equal(50m, summary.LogPercent);
        Assert.Equal(740m, Amount(summary, "C9"));
        Assert.Equal("1,000 miles at 70¢, plus parking and tolls", Line(summary, "C9")!.Detail);
        Assert.Equal(["Standard mileage rate", "Parking"], Line(summary, "C9")!.Sources.Select(s => s.Name).ToList());
        Assert.Equal(800m, Amount(summary, "C20a"));
        Assert.Null(Line(summary, "C20a")!.Detail);
        Assert.Null(Line(summary, "C13"));
        Assert.Equal(150m, Amount(summary, "C16b"));
        Assert.Equal("1,000 of 2,000 miles for business (50%)", Line(summary, "C16b")!.Detail);
        Assert.Equal(740m + 800m + 150m, Amount(summary, "C28"));
        Assert.Contains(StandardRateNote, summary.Notes);
        Assert.Contains(FirstYearNote, summary.Notes);
        Assert.Empty(summary.Problems);
    }

    /// <summary>The "Mileage paid back" category, with an expense of that amount in it.</summary>
    private static string PaidBack(CompanyData data, decimal amount)
    {
        var (productId, categoryId) = MileagePayback.EnsureMileageProduct(data);
        data.Expenses.Add(new Expense
        {
            Id = $"E{data.Expenses.Count + 1}", Date = new DateTime(Year, 5, 1), OriginalCurrency = CurrencyOf(data),
            Amount = amount, Total = amount, TotalUSD = amount,
            LineItems = [new LineItem { ProductId = productId, Description = "Mileage", Quantity = 1, UnitPrice = amount }]
        });
        return categoryId;
    }

    private static PayRun MileageRun(CompanyData data, string id, decimal gross, decimal mileage, PayRunStatus status = PayRunStatus.Approved) =>
        new()
        {
            Id = id, PayDate = new DateTime(Year, 6, 30), Status = status,
            Lines = [new PayRunLine { GrossPay = gross, Mileage = mileage }]
        };

    [Fact]
    public void MileagePaidBack_GuessesLine9060AndC27b()
    {
        Assert.Equal("9060", TaxLineGuess.For(TaxForm.T2125, "Mileage paid back"));
        Assert.Equal("C27b", TaxLineGuess.For(TaxForm.ScheduleC, "Mileage paid back"));
    }

    [Fact]
    public async Task MileagePaidBack_IsNotCutByBusinessUse_OnTheVehicleLine()
    {
        var data = Canadian();
        Sell(data, 20000m);
        Spend(data, "Vehicle Fuel", 1000m);
        var categoryId = PaidBack(data, 300m);
        data.TaxCategoryLines.Add(new TaxCategoryLine { CategoryId = categoryId, Form = TaxForm.T2125, Line = "9281" });
        data.TaxSummaryYears.Add(new TaxSummaryYear { Year = Year, VehiclePercent = 50m });
        await UseCadRateAsync(data);

        var summary = TaxSummaryService.Build(data, TaxForm.T2125, Year);

        Assert.Equal(800m, Amount(summary, "9281"));
        Assert.Contains(Line(summary, "9281")!.Sources, s => s.Name == "Mileage paid back" && s.Amount == 300m);
    }

    [Fact]
    public void MileagePaidBack_IsKept_WithTheStandardMileageRate()
    {
        var data = American();
        Sell(data, 20000m);
        Spend(data, "Vehicle Fuel", 500m);
        var categoryId = PaidBack(data, 300m);
        data.TaxCategoryLines.Add(new TaxCategoryLine { CategoryId = categoryId, Form = TaxForm.ScheduleC, Line = "C9" });
        data.TaxSummaryYears.Add(StandardRateYear(Year));
        Drive(data, new DateTime(Year, 3, 1), 1000m);

        var summary = TaxSummaryService.Build(data, TaxForm.ScheduleC, Year);

        Assert.Equal(700m + 300m, Amount(summary, "C9"));
        Assert.Equal(["Standard mileage rate", "Mileage paid back"], Line(summary, "C9")!.Sources.Select(s => s.Name).ToList());
    }

    [Fact]
    public void MileagePaidBack_WithoutParking_AddsNoParkingNote()
    {
        var data = American();
        Sell(data, 20000m);
        var categoryId = PaidBack(data, 300m);
        data.TaxCategoryLines.Add(new TaxCategoryLine { CategoryId = categoryId, Form = TaxForm.ScheduleC, Line = "C9" });
        data.TaxSummaryYears.Add(StandardRateYear(Year));
        Drive(data, new DateTime(Year, 3, 1), 1000m);

        var standard = TaxSummaryService.Build(data, TaxForm.ScheduleC, Year);
        data.TaxSummaryYears.Clear();
        data.TaxSummaryYears.Add(new TaxSummaryYear { Year = Year, VehiclePercent = 50m });
        var shared = TaxSummaryService.Build(data, TaxForm.ScheduleC, Year);

        Assert.DoesNotContain("parking", Line(standard, "C9")!.Detail!, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("parking", Line(shared, "C9")!.Detail ?? "", StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MileagePaidBack_OnTheParkingLine_AddsNoParkingNote()
    {
        var data = Canadian();
        Sell(data, 20000m);
        Spend(data, "Vehicle Fuel", 1000m);
        var categoryId = PaidBack(data, 300m);
        data.TaxCategoryLines.Add(new TaxCategoryLine { CategoryId = categoryId, Form = TaxForm.T2125, Line = "9281P" });
        data.TaxSummaryYears.Add(new TaxSummaryYear { Year = Year, VehiclePercent = 50m });
        await UseCadRateAsync(data);

        var summary = TaxSummaryService.Build(data, TaxForm.T2125, Year);

        Assert.Equal(800m, Amount(summary, "9281"));
        Assert.DoesNotContain("parking", Line(summary, "9281")!.Detail!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PayRunMileage_CountsUnderTheMileageCategory()
    {
        var data = Canadian();
        var (_, categoryId) = MileagePayback.EnsureMileageProduct(data);
        data.PayRuns.Add(MileageRun(data, "PR1", 2000m, 120m));
        await UseCadRateAsync(data);

        var figures = Figures(data, "CAD");

        Assert.Equal(120m, figures.ExpenseByCategoryId[categoryId]);
        Assert.Equal(2000m, figures.Wages);
        Assert.Equal(-2120m, figures.NetIncome);
        Assert.Equal(120m, PayrollBooks.MileageBetween(data, new DateTime(Year, 1, 1), YearEnd));
    }

    /// <summary>The figures by category ID and the net income by category name come from two paths, which must count pay-run mileage alike.</summary>
    [Fact]
    public async Task PayRunMileage_WithItsCategoryGone_CountsTheSameByIdAndByName()
    {
        var data = Canadian();
        var (_, categoryId) = MileagePayback.EnsureMileageProduct(data);
        data.Categories.RemoveAll(c => c.Id == categoryId);
        data.PayRuns.Add(MileageRun(data, "PR1", 2000m, 120m));
        await UseCadRateAsync(data);

        var figures = Figures(data, "CAD");

        var byId = figures.Sales - figures.Refunds - figures.CostOfGoods + figures.GainOnDisposal
                   - (figures.ExpenseByCategoryId.Values.Sum() + figures.Wages + figures.EmployerContributions + figures.Depreciation + figures.BadDebts);
        Assert.Equal(byId, figures.NetIncome);
        Assert.Equal(-2120m, figures.NetIncome);
    }

    [Fact]
    public async Task VoidedPayRunMileage_CancelsOut()
    {
        var data = Canadian();
        var (_, categoryId) = MileagePayback.EnsureMileageProduct(data);
        data.PayRuns.Add(MileageRun(data, "PR1", 2000m, 120m, PayRunStatus.Void));
        var reversal = MileageRun(data, "PR2", -2000m, -120m);
        reversal.VoidsPayRunId = "PR1";
        data.PayRuns.Add(reversal);
        await UseCadRateAsync(data);

        var figures = Figures(data, "CAD");

        Assert.Equal(0m, figures.ExpenseByCategoryId.GetValueOrDefault(categoryId));
        Assert.Equal(0m, figures.Wages);
        Assert.Equal(0m, PayrollBooks.MileageBetween(data, new DateTime(Year, 1, 1), YearEnd));
    }

    [Fact]
    public void TwoBusinessCars_AddTheCombinedNote()
    {
        var data = American();
        Sell(data, 5000m);
        data.Cars.Add(new Car { Id = "CAR-1", Name = "Van", Kind = CarKind.Business });
        data.Cars.Add(new Car { Id = "CAR-2", Name = "Truck", Kind = CarKind.Business });
        data.Trips.Add(new Trip { Id = "T1", CarId = "CAR-1", Date = new DateTime(Year, 3, 1), WhereTo = "A", Purpose = "B", Distance = 10m });
        data.Trips.Add(new Trip { Id = "T2", CarId = "CAR-2", Date = new DateTime(Year, 3, 2), WhereTo = "A", Purpose = "B", Distance = 10m });

        var two = TaxSummaryService.Build(data, TaxForm.ScheduleC, Year);
        data.Cars.RemoveAt(1);
        var one = TaxSummaryService.Build(data, TaxForm.ScheduleC, Year);

        Assert.Contains("Business use combines all your business cars.", two.Notes);
        Assert.DoesNotContain("Business use combines all your business cars.", one.Notes);
    }

    [Fact]
    public void StandardMileageRate_UsesBusinessCarsOnly()
    {
        var data = American();
        data.TaxSummaryYears.Add(StandardRateYear(Year));
        Drive(data, new DateTime(Year, 3, 1), 100m);
        data.Cars.Add(new Car { Id = "CAR-P", Name = "Sam's", Kind = CarKind.Personal, OwnerName = "Sam" });
        data.Trips.Add(new Trip { Id = "TP", CarId = "CAR-P", Date = new DateTime(Year, 3, 2), WhereTo = "A", Purpose = "B", Distance = 500m });

        var summary = TaxSummaryService.Build(data, TaxForm.ScheduleC, Year);

        Assert.Equal(70m, Amount(summary, "C9"));
    }

    [Fact]
    public void StandardRate_WithoutTripsOrAKnownRate_IsAProblem()
    {
        var data = American();
        Sell(data, 5000m);
        data.TaxSummaryYears.Add(StandardRateYear(2025));
        data.TaxSummaryYears.Add(StandardRateYear(2023));
        Drive(data, new DateTime(2023, 4, 1), 50m);

        var noTrips = TaxSummaryService.Build(data, TaxForm.ScheduleC, 2025);
        var noRate = TaxSummaryService.Build(data, TaxForm.ScheduleC, 2023);

        Assert.Equal(["Log your business trips for 2025 on the Mileage page to use the standard mileage rate."], noTrips.Problems);
        Assert.False(noTrips.CanDownload);
        Assert.Equal(["The IRS mileage rate for 2023 isn't in Argo Books yet. Turn off the standard mileage rate or update Argo Books."], noRate.Problems);
        Assert.False(noRate.CanDownload);
        Assert.Null(Line(noRate, "C9"));
    }

    [Fact]
    public async Task StandardRate_IsIgnoredOnT2125()
    {
        var data = Canadian();
        Sell(data, 20000m);
        Spend(data, "Vehicle Fuel", 1000m);
        Drive(data, new DateTime(Year, 4, 1), 300m);
        data.TaxSummaryYears.Add(StandardRateYear(Year, 50m));
        await UseCadRateAsync(data);

        var summary = TaxSummaryService.Build(data, TaxForm.T2125, Year);

        Assert.False(summary.UsesStandardRate);
        Assert.Equal(500m, Amount(summary, "9281"));
        Assert.DoesNotContain(summary.Sections.SelectMany(s => s.Lines).SelectMany(l => l.Sources), s => s.Name == "Standard mileage rate");
        Assert.DoesNotContain(StandardRateNote, summary.Notes);
        Assert.DoesNotContain(FirstYearNote, summary.Notes);
    }

    #region Tax Summary report by agency

    private static readonly SalesTaxRulesService CaRules = SalesTaxTestRules.Service("CA");

    private static readonly ReportFilters Q1 = new() { StartDate = new DateTime(2027, 1, 1), EndDate = new DateTime(2027, 3, 31) };

    private static AccountingTableData Report(CompanyData data, AccountingReportType type, ReportFilters filters, SalesTaxRulesService? rules = null) =>
        new AccountingReportDataService(data, filters) { SalesTaxRules = rules ?? CaRules }.GetReportData(type);

    /// <summary>The rows under an agency's heading, down to and including its "Owed to" line.</summary>
    private static List<AccountingRow> Group(AccountingTableData report, string agency)
    {
        var start = report.Rows.FindIndex(r => r.RowType == AccountingRowType.SectionHeader && r.Label == agency);
        Assert.True(start >= 0, $"no group for {agency}; rows were: {string.Join(" | ", report.Rows.Select(r => r.Label))}");
        var end = report.Rows.FindIndex(start, r => r.RowType == AccountingRowType.SubtotalRow);
        return report.Rows.GetRange(start, end - start + 1);
    }

    private static decimal RowAmount(IEnumerable<AccountingRow> rows, string label) =>
        ParseAmount(rows.Single(r => r.Label == label).Values[0]);

    private static decimal NetOf(AccountingTableData report) =>
        ParseAmount(report.Rows.Single(r => r.RowType == AccountingRowType.GrandTotalRow).Values[0]);

    [Fact]
    public void TaxSummaryReport_TheBcCompany_GroupsByAgencyAndPart()
    {
        var cra = SalesTaxSchemesTests.Registration("CA", "ca-cra", "regular", "");
        var bc = SalesTaxSchemesTests.Registration("CA", "ca-bc", "regular", "");
        var data = SalesTaxSchemesTests.Company("Canada", "BC", "CAD", cra, bc);
        SalesTaxSchemesTests.Sale(data, CaRules, "CA:gst-pst-bc", 100.00m, new DateTime(2027, 1, 15), "CAD");

        var summary = Report(data, AccountingReportType.TaxSummary, Q1);
        var balanceSheet = Report(data, AccountingReportType.BalanceSheet, Q1);

        var craRows = Group(summary, "Canada Revenue Agency");
        Assert.Equal(5.00m, RowAmount(craRows, "GST collected"));
        Assert.Equal(5.00m, RowAmount(craRows, "Owed to Canada Revenue Agency"));
        var bcRows = Group(summary, "British Columbia Ministry of Finance");
        Assert.Equal(7.00m, RowAmount(bcRows, "PST collected"));
        Assert.Equal(7.00m, RowAmount(bcRows, "Owed to British Columbia Ministry of Finance"));
        Assert.DoesNotContain(summary.Rows, r => r.Label.Contains('%'));

        var payable = Assert.Single(balanceSheet.Rows, r => r.Label.Contains("Payable") && r.Label.Contains("GST"));
        Assert.Equal(5.00m + 7.00m, ParseAmount(payable.Values[0]));
        Assert.Equal(12.00m, NetOf(summary));
    }

    [Fact]
    public void TaxSummaryReport_AQuickMethodRegistration_ShowsWhatItOwesAndKeeps()
    {
        var (data, _) = SalesTaxSchemesTests.QuickMethodCompany(CaRules);

        var summary = Report(data, AccountingReportType.TaxSummary, Q1);

        var craRows = Group(summary, "Canada Revenue Agency");
        Assert.Equal(1300.00m, RowAmount(craRows, "HST collected"));
        Assert.Equal(881.40m, RowAmount(craRows, "Owed on sales under the Quick Method"));
        Assert.Equal(-418.60m, RowAmount(craRows, "Tax kept under the Quick Method"));
        Assert.Equal(881.40m, RowAmount(craRows, "Owed to Canada Revenue Agency"));
        Assert.Equal(881.40m, NetOf(summary));
    }

    /// <summary>Zedland with a second VAT part at 10%, also named VAT, on a "reduced" code.</summary>
    private static SalesTaxRules ZedlandWithReducedRate()
    {
        var zz = SalesTaxTestRules.Fixture("ZZ");
        zz.Parts.Add(SalesTaxTestRules.Part("zz-vat-reduced", "zz-tax", 10m));
        zz.Parts[^1].Name = "VAT";
        zz.Codes.Add(new TaxCodeRule { Id = "reduced", Name = "VAT {rate} (reduced)", Treatment = TaxTreatment.Standard, Parts = [new CodePartRule { PartId = "zz-vat-reduced" }] });
        return zz;
    }

    /// <summary>A third member of the Zed bloc, Xland, whose VAT is 25% like Yland's.</summary>
    private static SalesTaxRules Xland()
    {
        var zx = SalesTaxTestRules.Fixture("ZY");
        zx.Country = "ZX";
        zx.Name = "Xland";
        zx.Agencies[0].Id = "zx-tax";
        zx.Agencies[0].Name = "Xland Tax Office";
        zx.Parts[0].Id = "zx-vat";
        zx.Parts[0].AgencyId = "zx-tax";
        foreach (var code in zx.Codes)
            foreach (var part in code.Parts)
                part.PartId = "zx-vat";
        return zx;
    }

    [Fact]
    public void TaxSummaryReport_TwoVatRates_AreALineEach()
    {
        var rules = SalesTaxTestRules.With(ZedlandWithReducedRate(), SalesTaxTestRules.Fixture("ZY"), SalesTaxTestRules.Fixture("ZB"));
        var data = SalesTaxSchemesTests.Company("Zedland", null, "USD", SalesTaxSchemesTests.Registration("ZZ", "zz-tax", "regular", ""));
        SalesTaxSchemesTests.Sale(data, rules, "ZZ:standard", 100.00m, new DateTime(2027, 1, 15), "USD");
        SalesTaxSchemesTests.Sale(data, rules, "ZZ:reduced", 100.00m, new DateTime(2027, 1, 16), "USD");

        var rows = Group(Report(data, AccountingReportType.TaxSummary, Q1, rules), "Zedland Tax Office");

        Assert.Equal(20.00m, RowAmount(rows, "VAT 20% collected"));
        Assert.Equal(20.00m, RowAmount(rows, "VAT 20% net"));
        Assert.Equal(10.00m, RowAmount(rows, "VAT 10% collected"));
        Assert.Equal(10.00m, RowAmount(rows, "VAT 10% net"));
        Assert.Equal(30.00m, RowAmount(rows, "Owed to Zedland Tax Office"));
    }

    [Fact]
    public void TaxSummaryReport_TheOneStopShop_HasALinePerMemberState()
    {
        var rules = SalesTaxTestRules.With(SalesTaxTestRules.Fixture("ZZ"), SalesTaxTestRules.Fixture("ZY"), Xland(), SalesTaxTestRules.Fixture("ZB"));
        var oss = new TaxRegistration { Id = "oss", Country = "ZZ", AgencyId = "zz-oss", IsOss = true, Frequency = SalesTaxFrequency.Quarterly };
        var data = SalesTaxSchemesTests.Company("Zedland", null, "USD", SalesTaxSchemesTests.Registration("ZZ", "zz-tax", "regular", ""), oss);
        SalesTaxSchemesTests.Sale(data, rules, "ZY:standard", 100.00m, new DateTime(2027, 1, 15), "USD");
        SalesTaxSchemesTests.Sale(data, rules, "ZX:standard", 200.00m, new DateTime(2027, 1, 16), "USD");

        var rows = Group(Report(data, AccountingReportType.TaxSummary, Q1, rules), "One Stop Shop");

        Assert.Equal(25.00m, RowAmount(rows, "VAT (Yland Tax Office) collected"));
        Assert.Equal(50.00m, RowAmount(rows, "VAT (Xland Tax Office) collected"));
        Assert.Equal(75.00m, RowAmount(rows, "Owed to One Stop Shop"));
    }

    // Each part's lines add up to its net, and the nets and the part-less tax add up to what the agency is owed.
    [Fact]
    public void TaxSummaryReport_ShowsRefundsClaimsReverseChargeAndUncodedTax()
    {
        var rules = SalesTaxTestRules.Service();
        var data = SalesTaxSchemesTests.Company("Zedland", null, "USD", SalesTaxSchemesTests.Registration("ZZ", "zz-tax", "regular", ""));
        var sale = SalesTaxSchemesTests.Sale(data, rules, "ZZ:standard", 1000.00m, new DateTime(2027, 1, 15), "USD");
        data.Payments.Add(new Payment
        {
            Id = "PAY-1", RevenueId = sale.Id, Date = new DateTime(2027, 2, 10), OriginalCurrency = "USD",
            Amount = -120.00m, AmountUSD = -120.00m, IsRefund = true, RefundTaxAmount = 20.00m
        });
        SalesTaxSchemesTests.Purchase(data, rules, "ZZ:standard", 100.00m, new DateTime(2027, 2, 1), "USD");
        SalesTaxSchemesTests.Purchase(data, rules, "ZZ:reverse-charge-purchase", 1000.00m, new DateTime(2027, 2, 2), "USD");
        data.Revenues.Add(new Revenue
        {
            Id = "REV-OLD", Date = new DateTime(2027, 3, 1), OriginalCurrency = "USD",
            Total = 115.00m, TotalUSD = 115.00m, TaxAmount = 15.00m, TaxAmountUSD = 15.00m
        });
        SalesTaxSchemesTests.Sale(data, rules, "ZZ:standard", 50.00m, new DateTime(2027, 3, 2), "EUR").IsPendingConversion = true;

        var summary = Report(data, AccountingReportType.TaxSummary, Q1, rules);
        var rows = Group(summary, "Zedland Tax Office");

        Assert.Equal(200.00m, RowAmount(rows, "VAT collected"));
        Assert.Equal(-20.00m, RowAmount(rows, "VAT refunded"));
        Assert.Equal(-220.00m, RowAmount(rows, "VAT claimable"));
        Assert.Equal(200.00m, RowAmount(rows, "VAT reverse charge"));
        Assert.Equal(160.00m, RowAmount(rows, "VAT net"));
        Assert.Equal(15.00m, RowAmount(rows, "Tax without a tax code"));
        Assert.Equal(175.00m, RowAmount(rows, "Owed to Zedland Tax Office"));
        Assert.Equal(175.00m, rows.Where(r => r.IndentLevel == 1).Sum(r => ParseAmount(r.Values[0])));
        Assert.Equal("Some transactions are waiting for an exchange rate and are not counted until it arrives.", summary.Footnote);
    }

    // Under a scheme the collected and kept lines add up to what the sales owe, and the lines a step out add up to what the agency is owed.
    [Fact]
    public void TaxSummaryReport_TheQuickMethodLines_AddDownTheColumn()
    {
        var (data, _) = SalesTaxSchemesTests.QuickMethodCompany(CaRules);
        SalesTaxSchemesTests.Purchase(data, CaRules, "CA:hst-on", 100.00m, new DateTime(2027, 3, 2), "CAD");

        var rows = Group(Report(data, AccountingReportType.TaxSummary, Q1), "Canada Revenue Agency");

        var details = rows.Where(r => r.IndentLevel == 2).Sum(r => ParseAmount(r.Values[0]));
        Assert.Equal(RowAmount(rows, "Owed on sales under the Quick Method"), details);
        Assert.Equal(RowAmount(rows, "Owed to Canada Revenue Agency"), rows.Where(r => r.IndentLevel == 1).Sum(r => ParseAmount(r.Values[0])));
    }

    // A company in a country Argo Books hasn't checked keeps today's report, row for row.
    [Fact]
    public void TaxSummaryReport_TheEgyptCompany_IsUnchanged()
    {
        var egypt = new TaxRegistration { Id = "eg", Country = "EG", AgencyId = "custom:EG", Frequency = SalesTaxFrequency.Quarterly, IsHome = true };
        var data = SalesTaxSchemesTests.Company("Egypt", null, "USD", egypt);
        data.Revenues.Add(new Revenue
        {
            Id = "REV-1", Date = new DateTime(2027, 2, 10), OriginalCurrency = "USD", Subtotal = 1000m, Total = 1140m, TotalUSD = 1140m,
            TaxRate = 14m, TaxAmount = 140m, TaxAmountUSD = 140m, TaxCodeId = "custom:tax-14",
            TaxParts = [new RecordedTaxPart { AgencyId = "custom:EG", PartId = "custom:tax-14", Name = "Tax", Percent = 14m, Taxable = 1000m, Amount = 140m }]
        });
        data.Expenses.Add(new Expense
        {
            Id = "EXP-1", Date = new DateTime(2027, 3, 1), OriginalCurrency = "USD", Amount = 500m, Total = 570m, TotalUSD = 570m,
            TaxRate = 14m, TaxAmount = 70m, TaxAmountUSD = 70m, TaxCodeId = "custom:tax-14",
            TaxParts = [new RecordedTaxPart { AgencyId = "custom:EG", PartId = "custom:tax-14", Name = "Tax", Percent = 14m, Taxable = 500m, Amount = 70m }]
        });

        var summary = Report(data, AccountingReportType.TaxSummary, Q1);

        Assert.Equal(
        [
            "TAX COLLECTED|Amount", "Tax Collected at 14%|$140.00", "Total Tax Collected|$140.00", "|",
            "TAX PAID|", "Tax Paid at 14%|$70.00", "Total Tax Paid|$70.00", "|",
            "|", "NET TAX LIABILITY|$70.00"
        ], summary.Rows.Select(r => $"{r.Label}|{string.Join(",", r.Values)}"));
    }

    // $0.07 of tax in a $0.57 price that includes it is 14% of $0.50, which 15% also gives to the cent.
    [Fact]
    public void TaxSummaryReport_ASaleWithTaxIncluded_IsLabelledFromItsAmountBeforeTax()
    {
        var data = new CompanyData();
        data.Revenues.Add(new Revenue
        {
            Id = "REV-2024-00001", Date = new DateTime(2024, 6, 1), OriginalCurrency = "USD",
            Amount = 100m, TaxRate = 15m, TaxAmount = 15m, TaxAmountUSD = 15m, Total = 115m, TotalUSD = 115m
        });
        data.Revenues.Add(new Revenue
        {
            Id = "REV-2024-00002", Date = new DateTime(2024, 6, 1), OriginalCurrency = "USD", PricesIncludeTax = true,
            Amount = 0.57m, TaxRate = 14m, TaxAmount = 0.07m, TaxAmountUSD = 0.07m, Total = 0.57m, TotalUSD = 0.57m,
            Notes = "Imported from the Argo Books API (rev_1)"
        });

        var summary = Report(data, AccountingReportType.TaxSummary, new ReportFilters { StartDate = new DateTime(2024, 1, 1), EndDate = new DateTime(2024, 12, 31) });

        var row = Assert.Single(summary.Rows, r => r.Label.Contains('%'));
        Assert.Contains("15%", row.Label);
    }

    // 0% of a 1,050.00 GST-only sale less the uncapped 2.8% (29.40) is part of 3F; only the 1% credit (10.50) goes on line 8230.
    [Fact]
    public async Task QuickMethod_OntarioGoods_PutsOnlyTheOnePercentCreditOnLine8230()
    {
        var cra = SalesTaxSchemesTests.Registration("CA", "ca-cra", "quick", "goods");
        var data = SalesTaxSchemesTests.Company("Canada", "ON", "CAD", cra);
        SalesTaxSchemesTests.Sale(data, CaRules, "CA:gst", 1000.00m, new DateTime(Year, 2, 16), "CAD");
        await UseCadRateAsync(data);

        var summary = TaxSummaryService.Build(data, TaxForm.T2125, Year, CaRules);

        Assert.Equal(10.50m, Amount(summary, "8230"));
        Assert.Equal(1079.40m, Amount(summary, "8000"));
        Assert.Contains("$79.40", Line(summary, "8000")!.Detail);
        Assert.Equal(1089.90m, Amount(summary, "8299"));
    }

    [Fact]
    public async Task QuickMethod_Line8230_StopsAtThreeHundred()
    {
        var cra = SalesTaxSchemesTests.Registration("CA", "ca-cra", "quick", "services");
        var data = SalesTaxSchemesTests.Company("Canada", "ON", "CAD", cra);
        SalesTaxSchemesTests.Sale(data, CaRules, "CA:hst-on", 40000.00m, new DateTime(Year, 2, 15), "CAD");
        await UseCadRateAsync(data);

        var summary = TaxSummaryService.Build(data, TaxForm.T2125, Year, CaRules);

        Assert.Equal(300.00m, Amount(summary, "8230"));
    }

    [Fact]
    public async Task T2125_NamesTheSchemeTheKeptTaxCameFrom()
    {
        var zz = SalesTaxSchemesTests.Registration("ZZ", "zz-tax", "flat", "general");
        var data = SalesTaxSchemesTests.Company("Canada", "ON", "CAD", zz);
        SalesTaxSchemesTests.Sale(data, CaRules, "ZZ:standard", 12000.00m, new DateTime(Year, 2, 1), "EUR", includesTax: true);
        await UseCadRateAsync(data);

        var summary = TaxSummaryService.Build(data, TaxForm.T2125, Year, CaRules);

        var detail = Line(summary, "8000")!.Detail;
        Assert.Contains("under the Flat rate scheme", detail);
        Assert.DoesNotContain("Quick Method", detail);
    }

    private static readonly SalesTaxRulesService UsRules = SalesTaxTestRules.Service("US");

    private const string NotRegistered = "Tax collected for places you're not registered in";

    /// <summary>A Texas company registered in Texas with a 100.00 sale taxed for California, as a Shopify order brings in.</summary>
    private static CompanyData TexasCompanyWithACaliforniaSale(bool californiaRegistrationRemoved)
    {
        var texas = SalesTaxSchemesTests.Registration("US", "us-tx", "regular", "");
        var california = SalesTaxSchemesTests.Registration("US", "us-ca", "regular", "");
        california.IsHome = false;
        var data = californiaRegistrationRemoved
            ? SalesTaxSchemesTests.Company("United States", "TX", "USD", texas, california)
            : SalesTaxSchemesTests.Company("United States", "TX", "USD", texas);
        var sale = SalesTaxSchemesTests.Sale(data, UsRules, "US:ca", 100.00m, new DateTime(2027, 1, 15), "USD");
        sale.SupplyPlace = new SupplyPlace { Country = "US", Region = "CA" };
        data.Settings.Company.SalesTaxRegistrations.Remove(california);
        return data;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TaxForAStateWithoutARegistration_IsItsOwnLineInThePayableAndTheSummary(bool californiaRegistrationRemoved)
    {
        var data = TexasCompanyWithACaliforniaSale(californiaRegistrationRemoved);

        var balanceSheet = Report(data, AccountingReportType.BalanceSheet, Q1, UsRules);
        var summary = Report(data, AccountingReportType.TaxSummary, Q1, UsRules);

        Assert.Equal(7.25m, RowAmount(balanceSheet.Rows, NotRegistered));
        Assert.Equal(7.25m, RowAmount(balanceSheet.Rows, "TOTAL LIABILITIES"));
        var rows = Group(summary, NotRegistered);
        Assert.Equal(7.25m, ParseAmount(rows.Single(r => r.Label.EndsWith(" collected", StringComparison.Ordinal)).Values[0]));
        Assert.Equal(7.25m, ParseAmount(rows[^1].Values[0]));
        Assert.Equal(7.25m, NetOf(summary));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TaxForAStateWithoutARegistration_IsALineInTheLiabilityReport_SoItsTotalMatchesTheBalanceSheet(bool californiaRegistrationRemoved)
    {
        var data = TexasCompanyWithACaliforniaSale(californiaRegistrationRemoved);

        var balanceSheet = Report(data, AccountingReportType.BalanceSheet, Q1, UsRules);
        var liability = Report(data, AccountingReportType.SalesTaxLiability, Q1, UsRules);

        Assert.Equal(7.25m, ParseAmount(liability.Rows.Single(r => r.Label == NotRegistered).Values[^1]));
        Assert.Equal(RowAmount(balanceSheet.Rows, "TOTAL LIABILITIES"), ParseAmount(liability.Rows.Single(r => r.Label == "TOTAL").Values[^1]));
    }

    #endregion

    private sealed class FixedRateHandler(decimal rate) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var payload = $$"""{ "success": true, "base": "USD", "rates": { "CAD": {{rate.ToString(System.Globalization.CultureInfo.InvariantCulture)}} } }""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(payload, Encoding.UTF8, "application/json") });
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

    [Fact]
    public void AFinancialYear_IsNamedByTheYearItEndsIn_AndCoversItsOwnDays()
    {
        var data = American();
        data.Settings.Company.FinancialYearStartMonth = 2;
        data.Settings.Company.FinancialYearStartDay = 1;
        Sell(data, 100m);
        data.Revenues.Add(new Revenue
        {
            Id = "R-JAN", Date = new DateTime(2026, 1, 20), OriginalCurrency = "USD", Subtotal = 50m, Total = 50m, TotalUSD = 50m,
            LineItems = [new LineItem { Description = "Sale", Quantity = 1, UnitPrice = 50m }]
        });
        data.Revenues.Add(new Revenue
        {
            Id = "R-FEB", Date = new DateTime(2026, 2, 1), OriginalCurrency = "USD", Subtotal = 7m, Total = 7m, TotalUSD = 7m,
            LineItems = [new LineItem { Description = "Sale", Quantity = 1, UnitPrice = 7m }]
        });

        Assert.Equal((new DateTime(2025, 2, 1), new DateTime(2026, 1, 31)), TaxSummaryService.Period(data, 2026));
        Assert.Equal(150m, Amount(TaxSummaryService.Build(data, TaxForm.ScheduleC, 2026), "C1"));
        Assert.Contains(2027, TaxSummaryService.Years(data));
        Assert.Contains(2026, TaxSummaryService.Years(data));
    }

    [Fact]
    public void ACalendarYearCompany_KeepsTheCalendarYear()
    {
        var data = Canadian();

        Assert.Equal((new DateTime(2026, 1, 1), new DateTime(2026, 12, 31)), TaxSummaryService.Period(data, 2026));
        Assert.Equal(DateTime.Today.Year, TaxSummaryService.CurrentYear(data));
    }
}
