using System.Net;
using System.Reflection;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Assets;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Models.TaxReturn;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Mileage;
using ArgoBooks.Core.Services.TaxReturn;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>The tax return summary on the UK's self-employment pages and Australia's business and professional items schedule.</summary>
[Collection("ExchangeRateSingleton")]
public class TaxSummaryUkAuTests : IDisposable
{
    /// <summary>The 2025-26 tax year, which both countries name by the year it ends in.</summary>
    private const int Year = 2026;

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

    /// <summary>Caches a rate of one from US dollars to pounds and Australian dollars for every date the year's summary converts at.</summary>
    private static async Task UseRatesAsync(CompanyData data, int year = Year)
    {
        var service = new ExchangeRateService(new MockPlatformService(), new HttpClient(new OneToOneHandler()));
        SetInstance(service);
        foreach (var date in TaxSummaryService.RateDates(data, year))
        {
            await service.GetExchangeRateAsync("USD", "GBP", date);
            await service.GetExchangeRateAsync("USD", "AUD", date);
        }
    }

    private static CompanyData British(string? businessType = null) => Company("United Kingdom", "GBP", businessType);

    private static CompanyData Australian(string? businessType = null) => Company("Australia", "AUD", businessType);

    private static CompanyData Company(string country, string currency, string? businessType)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = country;
        data.Settings.Company.BusinessType = businessType;
        data.Settings.Localization.Currency = currency;
        return data;
    }

    private static string CurrencyOf(CompanyData data) => data.Settings.Localization.Currency;

    private static void Sell(CompanyData data, DateTime date, decimal amount, decimal costOfGoods = 0m) =>
        data.Revenues.Add(new Revenue
        {
            Id = $"R{data.Revenues.Count + 1}", Date = date, OriginalCurrency = CurrencyOf(data),
            Subtotal = amount, Total = amount, TotalUSD = amount,
            LineItems = [new LineItem { Description = "Sale", Quantity = 1, UnitPrice = amount, CostOfGoodsUSD = costOfGoods }]
        });

    private static void Spend(CompanyData data, string category, decimal amount, DateTime date)
    {
        var id = "CAT-" + category;
        if (data.GetCategory(id) == null)
        {
            data.Categories.Add(new Category { Id = id, Name = category, Type = CategoryType.Expense });
            data.Products.Add(new Product { Id = "P-" + category, Name = category, CategoryId = id });
        }
        data.Expenses.Add(new Expense
        {
            Id = $"E{data.Expenses.Count + 1}", Date = date, OriginalCurrency = CurrencyOf(data),
            Amount = amount, Total = amount, TotalUSD = amount,
            LineItems = [new LineItem { ProductId = "P-" + category, Description = category, Quantity = 1, UnitPrice = amount }]
        });
    }

    private static void Refund(CompanyData data, decimal amount, DateTime date) =>
        data.Payments.Add(new Payment
        {
            Id = $"PAY-R{data.Payments.Count + 1}", Date = date, OriginalCurrency = CurrencyOf(data),
            Amount = -amount, AmountUSD = -amount, IsRefund = true
        });

    private static void WriteOff(CompanyData data, decimal amount, DateTime date) =>
        data.Payments.Add(new Payment
        {
            Id = $"PAY-W{data.Payments.Count + 1}", Date = date, OriginalCurrency = CurrencyOf(data),
            Amount = -amount, AmountUSD = -amount, IsRefund = true, IsBadDebt = true
        });

    private static FixedAsset Asset(string name, decimal cost, DateTime bought, string currency, AssetType type = AssetType.Equipment, decimal years = 3m) => new()
    {
        Id = "AST-" + name, Name = name, Type = type, PurchaseDate = bought, Cost = cost, Currency = currency,
        Method = DepreciationMethod.StraightLine, UsefulLifeYears = years
    };

    private static void Choose(CompanyData data, TaxForm form, string category, string line) =>
        data.TaxCategoryLines.Add(new TaxCategoryLine { CategoryId = "CAT-" + category, Form = form, Line = line });

    private static void Drive(CompanyData data, DateTime date, decimal distance, string? carId = null) =>
        data.Trips.Add(new Trip
        {
            Id = $"TRIP-{data.Trips.Count + 1:D5}", CarId = carId ?? MileageLog.EnsureMainCar(data).Id,
            Date = date, WhereTo = "Client", Purpose = "Site visit", Distance = distance
        });

    private static TaxSummaryLine? Line(TaxSummary summary, string code) =>
        summary.Sections.SelectMany(s => s.Lines).SingleOrDefault(l => l.Line.Code == code);

    private static decimal? Amount(TaxSummary summary, string code) => Line(summary, code)?.Amount;

    private static TaxSummary BuildFor(CompanyData data, int year = Year) => TaxSummaryService.Build(data, year)!;

    #endregion

    [Fact]
    public async Task UkSmallBusiness_LandsOnTheShortPagesBoxes()
    {
        var data = British();
        var day = new DateTime(2025, 6, 15);
        Sell(data, day, 40000m);
        Refund(data, 500m, day);
        Spend(data, "Inventory Purchases", 3000m, day);
        Spend(data, "Vehicle Fuel", 1000m, day);
        Spend(data, "Wages", 5000m, day);
        Spend(data, "Rent", 2400m, day);
        Spend(data, "Insurance", 600m, day);
        Spend(data, "Accounting Fees", 800m, day);
        Spend(data, "Bank Fees", 120m, day);
        Spend(data, "Loan Interest", 200m, day);
        Spend(data, "Office Supplies", 300m, day);
        Spend(data, "Advertising", 1000m, day);
        WriteOff(data, 200m, day);
        data.TaxSummaryYears.Add(new TaxSummaryYear { Year = Year, VehiclePercent = 50m });
        await UseRatesAsync(data);

        var summary = BuildFor(data);

        Assert.Equal(TaxForm.SA103S, summary.Form);
        Assert.Equal("GBP", summary.Currency);
        Assert.Equal("2025-26", summary.YearName);
        Assert.True(summary.CanDownload);
        Assert.Equal(39500m, Amount(summary, "S9"));
        Assert.Equal("9", Line(summary, "S9")!.Line.Number);
        Assert.Equal(3000m, Amount(summary, "U17"));
        Assert.Equal("11", Line(summary, "U17")!.Line.Number);
        Assert.Equal(500m, Amount(summary, "U20"));
        Assert.Equal("Car and van costs at 50% business use", Line(summary, "U20")!.Detail);
        Assert.Equal(5000m, Amount(summary, "U19"));
        Assert.Equal(3000m, Amount(summary, "U21"));
        Assert.Equal(800m, Amount(summary, "U28"));
        Assert.Equal(320m, Amount(summary, "S17"));
        Assert.Equal(300m, Amount(summary, "U23"));
        Assert.Equal(1200m, Amount(summary, "U30"));
        Assert.Equal(["Advertising", "Written-off invoices"], Line(summary, "U30")!.Sources.Select(s => s.Name).Order().ToList());
        Assert.Equal(14120m, Amount(summary, "S20"));
        Assert.Equal(25380m, Amount(summary, "S21"));
        Assert.Null(Line(summary, "S22"));
        Assert.Equal(25380m, Amount(summary, "S28"));
        Assert.Null(Line(summary, "S32"));
        Assert.Equal(25380m, summary.NetIncome);
        Assert.DoesNotContain(summary.Sections.SelectMany(s => s.Lines), l => l.Line.Parent != null);
        Assert.Contains(summary.Notes, n => n.Contains("box 8") && n.Contains("traditional accounting"));
    }

    [Fact]
    public async Task UkTurnover_PicksTheShortPagesBelowNinetyThousandAndTheFullPagesFromIt()
    {
        var under = British();
        Sell(under, new DateTime(2025, 6, 15), 89999.99m);
        Spend(under, "Advertising", 1000m, new DateTime(2025, 7, 1));
        await UseRatesAsync(under);

        var shortPages = BuildFor(under);

        Assert.Equal(TaxForm.SA103S, shortPages.Form);
        Assert.Equal(89999.99m, shortPages.Turnover);
        Assert.Contains("short version", TaxSummaryModalViewModel.PagesTextFor(shortPages));

        var at = British();
        Sell(at, new DateTime(2025, 6, 15), 90000m);
        Spend(at, "Advertising", 1000m, new DateTime(2025, 7, 1));
        Spend(at, "Bank Fees", 100m, new DateTime(2025, 7, 1));
        Spend(at, "Loan Interest", 50m, new DateTime(2025, 7, 1));
        await UseRatesAsync(at);

        var full = BuildFor(at);

        Assert.Equal(TaxForm.SA103F, full.Form);
        Assert.Contains("full version", TaxSummaryModalViewModel.PagesTextFor(full));
        Assert.Equal(90000m, Amount(full, "F15"));
        Assert.Equal(1000m, Amount(full, "U24"));
        Assert.Equal("24", Line(full, "U24")!.Line.Number);
        Assert.Equal(100m, Amount(full, "U26"));
        Assert.Equal(50m, Amount(full, "U25"));
        Assert.Equal(1150m, Amount(full, "F31"));
        Assert.Equal(88850m, Amount(full, "F47"));
        Assert.Null(Line(full, "F57"));
        Assert.Equal(88850m, Amount(full, "F64"));
        Assert.Contains(full.Notes, n => n.Contains("box 10"));
    }

    [Fact]
    public async Task UkChoices_CarryBetweenTheShortAndFullPages()
    {
        var data = British();
        Sell(data, new DateTime(2025, 6, 15), 10000m);
        Spend(data, "Flyers", 400m, new DateTime(2025, 6, 15));
        Choose(data, TaxForm.SA103F, "Flyers", "U24");
        await UseRatesAsync(data);

        var shortPages = TaxSummaryService.Build(data, TaxForm.SA103S, Year);
        var full = TaxSummaryService.Build(data, TaxForm.SA103F, Year);

        Assert.Contains(shortPages.Categories, r => r is { Name: "Flyers", Line: "U24", Guessed: false });
        Assert.Equal(400m, Amount(shortPages, "U30"));
        Assert.Equal(400m, Amount(full, "U24"));
    }

    [Fact]
    public async Task Entertainment_IsLeftOutWhileTravelMealsAreClaimed()
    {
        var uk = British();
        Sell(uk, new DateTime(2025, 6, 15), 10000m);
        Spend(uk, "Client Entertainment", 500m, new DateTime(2025, 6, 15));
        Spend(uk, "Meals", 200m, new DateTime(2025, 6, 15));
        Spend(uk, "Travel & Meals", 300m, new DateTime(2025, 6, 15));
        await UseRatesAsync(uk);

        var ukSummary = BuildFor(uk);

        Assert.Contains(ukSummary.Categories, r => r is { Name: "Client Entertainment", Line: TaxLines.LeftOut, Guessed: true });
        Assert.Contains(ukSummary.Categories, r => r is { Name: "Meals", Line: TaxLines.LeftOut });
        Assert.Equal(300m, Amount(ukSummary, "U20"));
        Assert.Equal(300m, Amount(ukSummary, "S20"));
        Assert.Contains(ukSummary.Notes, n => n.Contains("Client Entertainment") && n.Contains("Meals") && n.Contains("not deductible"));
        Assert.Empty(ukSummary.Problems);

        var au = Australian();
        Sell(au, new DateTime(2025, 8, 15), 10000m);
        Spend(au, "Entertainment", 500m, new DateTime(2025, 8, 15));
        Spend(au, "Travel & Meals", 300m, new DateTime(2025, 8, 15));
        await UseRatesAsync(au);

        var auSummary = BuildFor(au);

        Assert.Contains(auSummary.Categories, r => r is { Name: "Entertainment", Line: TaxLines.LeftOut });
        Assert.Equal(300m, Amount(auSummary, "AP"));
        Assert.Equal(300m, Amount(auSummary, "AT"));
        Assert.Contains(auSummary.Notes, n => n.Contains("Entertainment") && n.Contains("not deductible"));
    }

    [Fact]
    public async Task UkAssets_ClaimTheAnnualInvestmentAllowanceOnEquipmentBoughtInTheYear()
    {
        var data = British();
        Sell(data, new DateTime(2025, 6, 15), 30000m);
        Spend(data, "Advertising", 1000m, new DateTime(2025, 6, 15));
        data.Assets.Add(Asset("Laptop", 1800m, new DateTime(2025, 9, 1), "GBP", AssetType.ComputerEquipment));
        data.Assets.Add(Asset("Printer", 900m, new DateTime(2024, 1, 1), "GBP"));
        data.Assets.Add(Asset("Van", 15000m, new DateTime(2025, 5, 1), "GBP", AssetType.Vehicle, 5m));
        await UseRatesAsync(data);

        var summary = BuildFor(data);

        Assert.Equal(1000m, Amount(summary, "S20"));
        Assert.Equal(29000m, Amount(summary, "S21"));
        Assert.Equal(1800m, Amount(summary, "S23"));
        Assert.Equal([new TaxSummarySource("Laptop", 1800m)], Line(summary, "S23")!.Sources);
        Assert.Equal(27200m, Amount(summary, "S28"));
        Assert.Equal(27200m, summary.NetIncome);
        Assert.Contains(summary.Notes, n => n.Contains("depreciation in your books isn't an allowable expense"));
        Assert.Contains(summary.Notes, n => n.Contains("Van") && n.Contains("writing-down allowance"));
        Assert.Contains(summary.Notes, n => n.StartsWith("Printer, bought before this tax year"));
        Assert.True(summary.CanDownload);

        var full = TaxSummaryService.Build(data, TaxForm.SA103F, Year);

        Assert.Equal(1800m, Amount(full, "F49"));
        Assert.Equal(1800m, Amount(full, "F57"));
        Assert.Equal(27200m, Amount(full, "F64"));
    }

    [Fact]
    public async Task UkLoss_GoesOnTheLossBoxes()
    {
        var data = British();
        Sell(data, new DateTime(2025, 6, 15), 1000m);
        Spend(data, "Advertising", 1500m, new DateTime(2025, 6, 15));
        await UseRatesAsync(data);

        var summary = BuildFor(data);

        Assert.Null(Line(summary, "S21"));
        Assert.Equal(500m, Amount(summary, "S22"));
        Assert.Null(Line(summary, "S28"));
        Assert.Equal(500m, Amount(summary, "S32"));
        Assert.Equal(-500m, summary.NetIncome);
    }

    [Fact]
    public async Task AuSmallBusiness_LandsOnItsLabels()
    {
        var data = Australian();
        var day = new DateTime(2025, 9, 15);
        Sell(data, day, 50000m, costOfGoods: 10000m);
        Refund(data, 1000m, day);
        Spend(data, "Contractors", 2000m, day);
        Spend(data, "Superannuation", 900m, day);
        Spend(data, "Equipment Rental", 600m, day);
        Spend(data, "Rent", 6000m, day);
        Spend(data, "Loan Interest", 400m, day);
        Spend(data, "Vehicle Fuel", 1000m, day);
        Spend(data, "Repairs", 250m, day);
        Spend(data, "Advertising", 700m, day);
        Spend(data, "Wages", 8000m, day);
        WriteOff(data, 300m, day);
        data.Assets.Add(Asset("Oven", 3000m, new DateTime(2024, 7, 1), "AUD"));
        data.TaxSummaryYears.Add(new TaxSummaryYear { Year = Year, VehiclePercent = 60m });
        await UseRatesAsync(data);

        var summary = BuildFor(data);

        Assert.Equal(TaxForm.BpiSchedule, summary.Form);
        Assert.Equal("AUD", summary.Currency);
        Assert.True(summary.CanDownload);
        Assert.Equal(49000m, Amount(summary, "AIJ"));
        Assert.Equal("J", Line(summary, "AIJ")!.Line.Number);
        Assert.Equal(49000m, Amount(summary, "AIT"));
        Assert.Equal(10000m, Amount(summary, "AL"));
        Assert.Equal(10000m, Amount(summary, "ACS"));
        Assert.Contains(summary.Sections, s => s.Title == "Cost of sales");
        Assert.Equal(2000m, Amount(summary, "AF"));
        Assert.Equal(900m, Amount(summary, "AG"));
        Assert.Equal(300m, Amount(summary, "AI"));
        Assert.Equal(600m, Amount(summary, "AJ"));
        Assert.Equal(6000m, Amount(summary, "AK"));
        Assert.Equal(400m, Amount(summary, "AQ"));
        Assert.Equal(1000m, Amount(summary, "AM"));
        Assert.Equal(600m, Amount(summary, "AN"));
        Assert.Equal("60% business use", Line(summary, "AN")!.Detail);
        Assert.Equal(250m, Amount(summary, "AO"));
        Assert.Equal(8700m, Amount(summary, "AP"));
        Assert.Equal(10000m + 20750m, Amount(summary, "AT"));
        Assert.Equal(49000m - 30750m, Amount(summary, "AC"));
        Assert.Equal(18250m, summary.NetIncome);
        Assert.Contains(summary.Notes, n => n.Contains("instant asset write-off"));
        Assert.Contains(summary.Notes, n => n.Contains("exclude GST"));
    }

    [Fact]
    public void TaxYears_RunFromAprilSixthAndJulyFirst()
    {
        var uk = British();
        var au = Australian();

        Assert.Equal((new DateTime(2025, 4, 6), new DateTime(2026, 4, 5)), TaxSummaryService.Period(uk, 2026));
        Assert.Equal((new DateTime(2025, 7, 1), new DateTime(2026, 6, 30)), TaxSummaryService.Period(au, 2026));
        Assert.Equal("2025-26", TaxFormProfile.For(TaxForm.SA103S).YearName(2026));
        Assert.Equal("2025-26", TaxFormProfile.For(TaxForm.BpiSchedule).YearName(2026));
        Assert.Equal("2099-00", TaxFormProfile.For(TaxForm.SA103F).YearName(2100));
        Assert.Equal("2026", TaxFormProfile.For(TaxForm.T2125).YearName(2026));

        uk.Revenues.Add(new Revenue { Id = "R1", Date = new DateTime(2025, 4, 5), OriginalCurrency = "GBP", Total = 10m });
        uk.Revenues.Add(new Revenue { Id = "R2", Date = new DateTime(2025, 4, 6), OriginalCurrency = "GBP", Total = 10m });
        au.Revenues.Add(new Revenue { Id = "R1", Date = new DateTime(2025, 6, 30), OriginalCurrency = "AUD", Total = 10m });
        au.Revenues.Add(new Revenue { Id = "R2", Date = new DateTime(2025, 7, 1), OriginalCurrency = "AUD", Total = 10m });

        Assert.Equal([2026, 2025], TaxSummaryService.Years(uk));
        Assert.Equal([2026, 2025], TaxSummaryService.Years(au));
    }

    [Fact]
    public async Task ACalendarYearCompany_StillGetsTheTaxYearWithANote()
    {
        var data = British();
        data.Settings.Company.FinancialYearStartMonth = 1;
        data.Settings.Company.FinancialYearStartDay = 1;
        Sell(data, new DateTime(2025, 4, 5), 100m);
        Sell(data, new DateTime(2025, 4, 6), 200m);
        Sell(data, new DateTime(2026, 4, 5), 400m);
        Sell(data, new DateTime(2026, 4, 6), 800m);
        await UseRatesAsync(data);

        var summary = BuildFor(data);

        Assert.Equal(600m, Amount(summary, "S9"));
        Assert.Contains("These figures cover the tax year from 6 April 2025 to 5 April 2026 rather than your financial year, so enter 5 April 2026 as the date your books are made up to (box 7).", summary.Notes);

        var au = Australian();
        au.Settings.Company.FinancialYearStartMonth = 1;
        au.Settings.Company.FinancialYearStartDay = 1;
        Sell(au, new DateTime(2025, 6, 30), 100m);
        Sell(au, new DateTime(2025, 7, 1), 200m);
        Sell(au, new DateTime(2026, 6, 30), 400m);
        Sell(au, new DateTime(2026, 7, 1), 800m);
        await UseRatesAsync(au);

        var auSummary = BuildFor(au);

        Assert.Equal(600m, Amount(auSummary, "AIJ"));
        Assert.Contains("These figures cover the income year from 1 July 2025 to 30 June 2026 rather than your financial year.", auSummary.Notes);
        Assert.DoesNotContain(BuildFor(Australian()).Notes, n => n.Contains("rather than your financial year"));
    }

    [Fact]
    public async Task UkMileageRate_PricesEachVehiclesFirstTenThousandMilesAt45p()
    {
        var data = British();
        Sell(data, new DateTime(2025, 6, 15), 40000m);
        Spend(data, "Vehicle Fuel", 1500m, new DateTime(2025, 6, 15));
        Spend(data, "Car Loan", 300m, new DateTime(2025, 6, 15));
        Spend(data, "Parking", 60m, new DateTime(2025, 6, 15));
        Drive(data, new DateTime(2025, 5, 1), 9000m);
        Drive(data, new DateTime(2025, 11, 1), 2000m);
        data.Cars.Add(new Car { Id = "CAR-2", Name = "Second van", Kind = CarKind.Business });
        Drive(data, new DateTime(2026, 2, 1), 500m, "CAR-2");
        Drive(data, new DateTime(2026, 4, 6), 700m, "CAR-2");
        data.Assets.Add(Asset("Van", 15000m, new DateTime(2025, 5, 1), "GBP", AssetType.Vehicle, 5m));
        data.TaxSummaryYears.Add(new TaxSummaryYear { Year = Year, VehiclePercent = 80m, UseStandardMileageRate = true });
        await UseRatesAsync(data);

        var summary = BuildFor(data);
        var line = Line(summary, "U20")!;

        Assert.True(summary.UsesStandardRate);
        Assert.Equal(10500m * 0.45m + 1000m * 0.25m + 60m, line.Amount);
        Assert.Equal("10,500 miles at 45p and 1,000 miles at 25p, plus other travel costs", line.Detail);
        Assert.Equal(["Simplified expenses mileage rate", "Parking"], line.Sources.Select(s => s.Name).ToList());
        Assert.Null(Line(summary, "S17"));
        Assert.Null(Line(summary, "S23"));
        Assert.DoesNotContain(summary.Notes, n => n.Contains("writing-down allowance") && n.Contains("Van"));
        Assert.Contains(summary.Notes, n => n.StartsWith("The simplified expenses mileage rate replaces"));
        Assert.Empty(summary.Problems);

        data.TaxSummaryYears.Single().UseStandardMileageRate = false;
        var actual = BuildFor(data);

        Assert.Equal(1500m * 0.8m + 60m, Amount(actual, "U20"));
        Assert.Equal(240m, Amount(actual, "S17"));
    }

    [Fact]
    public async Task AuCentsPerKilometre_StopsAtFiveThousandKmForEachCar()
    {
        var data = Australian();
        Sell(data, new DateTime(2025, 8, 15), 40000m);
        Spend(data, "Vehicle Fuel", 1500m, new DateTime(2025, 8, 15));
        Spend(data, "Car Lease", 2400m, new DateTime(2025, 8, 15));
        Spend(data, "Tolls", 80m, new DateTime(2025, 8, 15));
        Drive(data, new DateTime(2025, 8, 1), 4000m);
        Drive(data, new DateTime(2026, 2, 1), 2000m);
        data.Assets.Add(Asset("Ute", 30000m, new DateTime(2024, 7, 1), "AUD", AssetType.Vehicle, 5m));
        data.TaxSummaryYears.Add(new TaxSummaryYear { Year = Year, VehiclePercent = 70m, UseStandardMileageRate = true });
        await UseRatesAsync(data);

        var summary = BuildFor(data);

        Assert.Equal(4400m, Amount(summary, "AN"));
        Assert.Equal("5,000 km at 88c", Line(summary, "AN")!.Detail);
        Assert.Null(Line(summary, "AJ"));
        Assert.Null(Line(summary, "AM"));
        Assert.Equal(80m, Amount(summary, "AP"));
        Assert.Contains("1,000 km of business driving went past the limit for the year, so it isn't claimed.", summary.Notes);
        Assert.Contains(summary.Notes, n => n.Contains("Write S in the type box at label N"));
        Assert.Empty(summary.Problems);

        var none = Australian();
        Sell(none, new DateTime(2025, 8, 15), 1000m);
        none.TaxSummaryYears.Add(new TaxSummaryYear { Year = Year, UseStandardMileageRate = true });
        await UseRatesAsync(none);

        Assert.Equal(["Log your business trips for 2025-26 on the Mileage page to use the cents per kilometre method."], BuildFor(none).Problems);
    }

    [Fact]
    public async Task HomeShare_GoesInsideTheRentAndOtherExpensesLines()
    {
        var uk = British();
        Sell(uk, new DateTime(2025, 6, 15), 10000m);
        Spend(uk, "Home Costs", 3000m, new DateTime(2025, 6, 15));
        Spend(uk, "Rent", 1200m, new DateTime(2025, 6, 15));
        Choose(uk, TaxForm.SA103F, "Home Costs", "U21H");
        uk.TaxSummaryYears.Add(new TaxSummaryYear { Year = Year, VehiclePercent = 100m, HomePercent = 10m });
        await UseRatesAsync(uk);

        var ukSummary = BuildFor(uk);

        Assert.True(ukSummary.ShowsHome);
        Assert.Equal(1500m, Amount(ukSummary, "U21"));
        Assert.Equal("Home costs at 10% business use", Line(ukSummary, "U21")!.Detail);
        Assert.Contains(ukSummary.Notes, n => n.Contains("£10, £18 or £26 a month"));

        var au = Australian();
        Sell(au, new DateTime(2025, 8, 15), 10000m);
        Spend(au, "Home Costs", 3000m, new DateTime(2025, 8, 15));
        Choose(au, TaxForm.BpiSchedule, "Home Costs", "APH");
        au.TaxSummaryYears.Add(new TaxSummaryYear { Year = Year, VehiclePercent = 100m, HomePercent = 20m });
        await UseRatesAsync(au);

        var auSummary = BuildFor(au);

        Assert.Equal(600m, Amount(auSummary, "AP"));
        Assert.Contains(auSummary.Notes, n => n.Contains("fixed rate method"));
        Assert.DoesNotContain(BuildFor(British()).Notes, n => n.Contains("£10, £18 or £26 a month"));
    }

    [Theory]
    [InlineData("United Kingdom", null, TaxForm.SA103S, null)]
    [InlineData("United Kingdom", "Sole Proprietorship", TaxForm.SA103S, null)]
    [InlineData("United Kingdom", "Other", TaxForm.SA103S, null)]
    [InlineData("United Kingdom", "Partnership", null, OtherTaxReturn.UkPartnership)]
    [InlineData("United Kingdom", "LLP", null, OtherTaxReturn.UkPartnership)]
    [InlineData("United Kingdom", "Limited Company", null, OtherTaxReturn.UkLimitedCompany)]
    [InlineData("United Kingdom", "Corporation", null, OtherTaxReturn.UkLimitedCompany)]
    [InlineData("United Kingdom", "Charity", null, OtherTaxReturn.UkCharity)]
    [InlineData("Australia", null, TaxForm.BpiSchedule, null)]
    [InlineData("Australia", "Sole Proprietorship", TaxForm.BpiSchedule, null)]
    [InlineData("Australia", "Partnership", null, OtherTaxReturn.AuPartnership)]
    [InlineData("Australia", "Limited Company", null, OtherTaxReturn.AuCompany)]
    [InlineData("Australia", "Corporation", null, OtherTaxReturn.AuCompany)]
    [InlineData("Australia", "Trust", null, OtherTaxReturn.AuTrust)]
    [InlineData("Australia", "Non-Profit", null, OtherTaxReturn.AuNonProfit)]
    public void Form_FollowsTheBusinessType(string country, string? businessType, TaxForm? form, OtherTaxReturn? other)
    {
        var data = Company(country, "GBP", businessType);

        Assert.Equal(form, TaxSummaryService.FormFor(data));
        Assert.Equal(other, TaxSummaryService.OtherReturnFor(data));
        Assert.True(TaxSummaryService.HasSummary(data));
    }

    [Theory]
    [InlineData(OtherTaxReturn.UkPartnership, "SA800")]
    [InlineData(OtherTaxReturn.UkLimitedCompany, "CT600")]
    [InlineData(OtherTaxReturn.UkCharity, "CT600")]
    [InlineData(OtherTaxReturn.AuPartnership, "partnership tax return")]
    [InlineData(OtherTaxReturn.AuCompany, "company tax return")]
    [InlineData(OtherTaxReturn.AuTrust, "trust tax return")]
    [InlineData(OtherTaxReturn.AuNonProfit, "company tax return")]
    public void OtherReturn_NamesItsReturnAndTheIncomeStatement(OtherTaxReturn other, string returnName)
    {
        string note = TaxSummaryModalViewModel.OtherReturnNote(other);

        Assert.Contains(returnName, note);
        Assert.Contains("Income Statement", note);
    }

    [Theory]
    [InlineData("Advertising", "U24", "AP")]
    [InlineData("Bank & Card Fees", "U26", "AP")]
    [InlineData("Credit Card Interest", "U26", "AQ")]
    [InlineData("Loan Interest", "U25", "AQ")]
    [InlineData("Insurance", "U21", "AP")]
    [InlineData("Office Supplies", "U23", "AP")]
    [InlineData("Phone & Internet", "U23", "AP")]
    [InlineData("Utilities", "U21", "AP")]
    [InlineData("Rent", "U21", "AK")]
    [InlineData("Business Rates", "U21", "AP")]
    [InlineData("Software & Subscriptions", "U23", "AP")]
    [InlineData("Postage", "U23", "AP")]
    [InlineData("Shipping", "U30", "AP")]
    [InlineData("Inventory Purchases", "U17", "AL")]
    [InlineData("Raw Materials", "U17", "AL")]
    [InlineData("Subcontractors", "U19", "AF")]
    [InlineData("Contractors", "U19", "AF")]
    [InlineData("Commission", "U17", "AF")]
    [InlineData("Wages", "U19", "AP")]
    [InlineData("Superannuation", "U19", "AG")]
    [InlineData("Professional Services", "U28", "AP")]
    [InlineData("Repairs", "U22", "AO")]
    [InlineData("Travel", "U20", "AP")]
    [InlineData("Travel & Meals", "U20", "AP")]
    [InlineData("Vehicle Fuel", "U20V", "AN")]
    [InlineData("Parking", "U20", "AP")]
    [InlineData("Highway Tolls", "U20", "AP")]
    [InlineData("Car Loan", "U25V", "AQV")]
    [InlineData("Truck Lease", "U20V", "AJV")]
    [InlineData("Equipment Rental", "U30", "AJ")]
    [InlineData("Mileage paid back", "U20", "AP")]
    [InlineData("Entertainment", TaxLines.LeftOut, TaxLines.LeftOut)]
    [InlineData("Meals", TaxLines.LeftOut, TaxLines.LeftOut)]
    [InlineData("Travel & Entertainment", null, null)]
    [InlineData("VAT Payments", null, null)]
    [InlineData("Income Tax", null, null)]
    [InlineData("Taxes & Licenses", null, null)]
    [InlineData("Licenses & Dues", "U30", "AP")]
    [InlineData("Equipment", null, null)]
    public void StarterCategories_GetTheExpectedUkAndAustralianGuesses(string name, string? uk, string? au)
    {
        Assert.Equal(uk, TaxLineGuess.For(TaxForm.SA103S, name));
        Assert.Equal(uk, TaxLineGuess.For(TaxForm.SA103F, name));
        Assert.Equal(au, TaxLineGuess.For(TaxForm.BpiSchedule, name));
    }

    [Fact]
    public void EveryUkAndAustralianGuess_IsALineTheFormOffers()
    {
        var probes = new[]
        {
            "meal", "interest", "credit card interest", "subcontract", "contractor", "equipment rental", "vehicle", "advertis", "insurance",
            "bank", "property tax", "business rates", "licen", "legal", "rent", "repair", "travel", "travel meals", "phone", "utilities",
            "postage", "shipping", "software", "office", "inventory", "materials", "stationery", "supplies", "superannuation", "wage",
            "commission", "training", "parking", "toll", "vehicle loan", "vehicle lease", "mileage paid back"
        };

        foreach (var form in new[] { TaxForm.SA103S, TaxForm.SA103F, TaxForm.BpiSchedule })
        {
            var pickable = TaxLines.For(form).Where(l => l.Pickable).Select(l => l.Code).Append(TaxLines.LeftOut).ToHashSet();
            Assert.All(probes.Select(p => TaxLineGuess.For(form, p)).OfType<string>(), code => Assert.Contains(code, pickable));
        }

        var shortCodes = TaxLines.For(TaxForm.SA103S).Where(l => l.Pickable).Select(l => l.Code).Order();
        var fullCodes = TaxLines.For(TaxForm.SA103F).Where(l => l.Pickable).Select(l => l.Code).Order();
        Assert.Equal(fullCodes, shortCodes);
    }

    [Theory]
    [InlineData(TaxForm.SA103S, "SA103S-2025-26.pdf")]
    [InlineData(TaxForm.SA103F, "SA103F-2025-26.pdf")]
    [InlineData(TaxForm.BpiSchedule, "BPI-2025-26.pdf")]
    public void Pdf_RendersAndNamesTheFormAndTaxYear(TaxForm form, string fileName)
    {
        var expense = TaxLines.For(form).First(l => l.Pickable);
        var lines = new List<TaxSummaryLine>
        {
            new(expense, 1240m, "A detail line", [new TaxSummarySource("Advertising", 1240m)]),
            new(TaxLines.For(form).First(l => l.Kind == TaxLineKind.Total), 1240m, null, [])
        };
        var summary = new TaxSummary(form, Year, TaxFormProfile.For(form).Currency, false,
            [new TaxSummarySection("Expenses", lines)], [], ["A note."], [],
            new TaxSummaryYear { Year = Year, VehiclePercent = 85, HomePercent = 10, UseStandardMileageRate = true },
            true, true, 0m);

        byte[] pdf = TaxSummaryPdfRenderer.Render(summary, new CompanyInfo { Name = "Acme" });

        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
        Assert.Equal(fileName, TaxSummaryPdfRenderer.FileName(summary));
    }

    private sealed class OneToOneHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            const string payload = """{ "success": true, "base": "USD", "rates": { "GBP": 1, "AUD": 1, "CAD": 1, "EUR": 1 } }""";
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
}
