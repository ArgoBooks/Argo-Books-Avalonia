using System.Net;
using System.Reflection;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Assets;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Inventory;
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

/// <summary>The tax return summary on New Zealand's IR3B and the extracts from accounts of Ireland's Form 11.</summary>
[Collection("ExchangeRateSingleton")]
public class TaxSummaryNzIeTests : IDisposable
{
    /// <summary>New Zealand's 2025-26 income year, named by the year it ends in.</summary>
    private const int NzYear = 2026;

    private const int IeYear = 2025;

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

    /// <summary>Caches a rate of one from US dollars to New Zealand dollars and euros for every date the year's summary converts at.</summary>
    private static async Task UseRatesAsync(CompanyData data, int year)
    {
        var service = new ExchangeRateService(new MockPlatformService(), new HttpClient(new OneToOneHandler()));
        SetInstance(service);
        foreach (var date in TaxSummaryService.RateDates(data, year))
        {
            await service.GetExchangeRateAsync("USD", "NZD", date);
            await service.GetExchangeRateAsync("USD", "EUR", date);
        }
    }

    private static CompanyData Kiwi(string? businessType = null) => Company("New Zealand", "NZD", businessType);

    private static CompanyData Irish(string? businessType = null) => Company("Ireland", "EUR", businessType);

    private static CompanyData Company(string country, string currency, string? businessType)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = country;
        data.Settings.Company.BusinessType = businessType;
        data.Settings.Localization.Currency = currency;
        return data;
    }

    private static string CurrencyOf(CompanyData data) => data.Settings.Localization.Currency;

    private static void Sell(CompanyData data, DateTime date, decimal amount) =>
        data.Revenues.Add(new Revenue
        {
            Id = $"R{data.Revenues.Count + 1}", Date = date, OriginalCurrency = CurrencyOf(data),
            Subtotal = amount, Total = amount, TotalUSD = amount,
            LineItems = [new LineItem { Description = "Sale", Quantity = 1, UnitPrice = amount }]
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

    private static void Drive(CompanyData data, DateTime date, decimal distance) =>
        data.Trips.Add(new Trip
        {
            Id = $"TRIP-{data.Trips.Count + 1:D5}", CarId = MileageLog.EnsureMainCar(data).Id,
            Date = date, WhereTo = "Client", Purpose = "Site visit", Distance = distance
        });

    private static TaxSummaryLine? Line(TaxSummary summary, string code) =>
        summary.Sections.SelectMany(s => s.Lines).SingleOrDefault(l => l.Line.Code == code);

    private static decimal? Amount(TaxSummary summary, string code) => Line(summary, code)?.Amount;

    #endregion

    [Fact]
    public async Task NzSmallBusiness_LandsOnTheIr3bBoxes()
    {
        var data = Kiwi();
        var day = new DateTime(2025, 6, 15);
        Sell(data, day, 60000m);
        Refund(data, 1000m, day);
        Spend(data, "ACC Levies", 350m, day);
        Spend(data, "Advertising", 1200m, day);
        Spend(data, "Phone & Internet", 600m, day);
        Spend(data, "Client Entertainment", 500m, day);
        Spend(data, "Insurance", 800m, day);
        Spend(data, "Loan Interest", 200m, day);
        Spend(data, "Accounting Fees", 900m, day);
        Spend(data, "Vehicle Fuel", 2000m, day);
        Spend(data, "Electricity", 400m, day);
        Spend(data, "Rent", 6000m, day);
        Spend(data, "Repairs", 300m, day);
        Spend(data, "Wages", 10000m, day);
        Spend(data, "Travel & Meals", 700m, day);
        Spend(data, "Office Supplies", 250m, day);
        Spend(data, "Bank Fees", 100m, day);
        WriteOff(data, 150m, day);
        data.Assets.Add(Asset("Laptop", 3000m, new DateTime(2024, 4, 1), "NZD"));
        data.TaxSummaryYears.Add(new TaxSummaryYear { Year = NzYear, VehiclePercent = 60m });
        await UseRatesAsync(data, NzYear);

        var summary = TaxSummaryService.Build(data, NzYear)!;

        Assert.Equal(TaxForm.IR3B, summary.Form);
        Assert.Equal("NZD", summary.Currency);
        Assert.Equal("2025-26", summary.YearName);
        Assert.True(summary.CanDownload);
        Assert.Equal("Income and cost of sales", summary.Sections[0].Title);
        Assert.Equal(59000m, Amount(summary, "N1"));
        Assert.Equal(0m, Amount(summary, "N5"));
        Assert.Equal(59000m, Amount(summary, "N6"));
        Assert.Equal(59000m, Amount(summary, "N8"));
        Assert.Null(Line(summary, "N2"));
        Assert.Equal(350m, Amount(summary, "N9"));
        Assert.Equal(1200m, Amount(summary, "N10"));
        Assert.Equal(150m, Amount(summary, "N11"));
        Assert.Equal(600m, Amount(summary, "N12"));
        Assert.Equal(1000m, Amount(summary, "N13"));
        Assert.Equal(250m, Amount(summary, "N14"));
        Assert.StartsWith("50% of", Line(summary, "N14")!.Detail);
        Assert.Equal(800m, Amount(summary, "N16"));
        Assert.Equal(200m, Amount(summary, "N17"));
        Assert.Equal(900m, Amount(summary, "N18"));
        Assert.Equal(1200m, Amount(summary, "N19"));
        Assert.Equal("60% business use", Line(summary, "N19")!.Detail);
        Assert.Equal(400m, Amount(summary, "N20"));
        Assert.Equal(6000m, Amount(summary, "N21"));
        Assert.Equal(300m, Amount(summary, "N22"));
        Assert.Equal(10000m, Amount(summary, "N23"));
        Assert.Equal(700m, Amount(summary, "N24"));
        Assert.Equal(350m, Amount(summary, "N25"));
        Assert.Equal(24400m, Amount(summary, "N26"));
        Assert.Equal(34600m, Amount(summary, "N27"));
        Assert.Equal(34600m, Amount(summary, "N29"));
        Assert.Equal(34600m, summary.NetIncome);
        Assert.Contains(summary.Notes, n => n.StartsWith("Box 14 counts entertainment at 50%"));
        Assert.Contains(summary.Notes, n => n.Contains("up to $1,000"));
        Assert.Contains(summary.Notes, n => n.Contains("exclude GST"));
        Assert.DoesNotContain(summary.Notes, n => n.Contains("rather than your financial year"));
    }

    [Fact]
    public async Task NzHomeOffice_TakesTheHomeShareInTheTotal()
    {
        var data = Kiwi();
        Sell(data, new DateTime(2025, 6, 15), 10000m);
        Spend(data, "Home Office Costs", 4000m, new DateTime(2025, 6, 15));
        Choose(data, TaxForm.IR3B, "Home Office Costs", "N15");
        data.TaxSummaryYears.Add(new TaxSummaryYear { Year = NzYear, VehiclePercent = 100m, HomePercent = 15m });
        await UseRatesAsync(data, NzYear);

        var summary = TaxSummaryService.Build(data, NzYear)!;

        Assert.True(summary.ShowsHome);
        Assert.Equal(600m, Amount(summary, "N15"));
        Assert.Equal("15% business use", Line(summary, "N15")!.Detail);
        Assert.Equal(600m, Amount(summary, "N26"));
        Assert.Equal(9400m, Amount(summary, "N29"));
        Assert.Contains(summary.Notes, n => n.Contains("square metre rate"));
    }

    [Fact]
    public async Task NzKilometreRates_CountTheFirstTierAtTheBusinessShareOf14000Km()
    {
        var data = Kiwi();
        Sell(data, new DateTime(2025, 6, 15), 40000m);
        Spend(data, "Vehicle Fuel", 2000m, new DateTime(2025, 6, 15));
        Spend(data, "Parking", 50m, new DateTime(2025, 6, 15));
        Drive(data, new DateTime(2025, 5, 1), 8000m);
        Drive(data, new DateTime(2025, 11, 1), 4000m);
        Drive(data, new DateTime(2026, 4, 1), 900m);
        data.Assets.Add(Asset("Ute", 30000m, new DateTime(2024, 4, 1), "NZD", AssetType.Vehicle, 5m));
        data.TaxSummaryYears.Add(new TaxSummaryYear { Year = NzYear, VehiclePercent = 50m, UseStandardMileageRate = true });
        await UseRatesAsync(data, NzYear);

        var summary = TaxSummaryService.Build(data, NzYear)!;
        var line = Line(summary, "N19")!;

        Assert.True(summary.UsesStandardRate);
        Assert.Equal(7000m * 1.20m + 5000m * 0.37m, line.Amount);
        Assert.Equal("7,000 km at $1.20 and 5,000 km at 37c", line.Detail);
        Assert.Equal(["Kilometre rate"], line.Sources.Select(s => s.Name).ToList());
        Assert.Null(Line(summary, "N13"));
        Assert.Equal(50m, Amount(summary, "N24"));
        Assert.Contains("The first rate covers the business part of the first 14,000 km each vehicle travels in the year, which at 50% business use is 7,000 km.", summary.Notes);
        Assert.Contains(summary.Notes, n => n.StartsWith("The kilometre rate replaces"));
        Assert.Empty(summary.Problems);

        data.TaxSummaryYears.Single().UseStandardMileageRate = false;
        var actual = TaxSummaryService.Build(data, NzYear)!;

        Assert.Equal(1000m, Amount(actual, "N19"));
        Assert.Equal(3000m, Amount(actual, "N13"));
    }

    [Fact]
    public async Task NzKilometreRates_PriceEachTripAtItsCarsFuel()
    {
        var data = Kiwi();
        Sell(data, new DateTime(2025, 6, 15), 40000m);
        Drive(data, new DateTime(2025, 5, 1), 2000m);
        MileageLog.EnsureMainCar(data).Fuel = CarFuel.Petrol;
        data.Cars.Add(new Car { Id = "CAR-EV", Name = "Leaf", Kind = CarKind.Business, Fuel = CarFuel.Electric });
        data.Trips.Add(new Trip
        {
            Id = "TRIP-EV", CarId = "CAR-EV", Date = new DateTime(2025, 6, 1),
            WhereTo = "Client", Purpose = "Site visit", Distance = 3000m
        });
        data.TaxSummaryYears.Add(new TaxSummaryYear { Year = NzYear, VehiclePercent = 100m, UseStandardMileageRate = true });
        await UseRatesAsync(data, NzYear);

        var line = Line(TaxSummaryService.Build(data, NzYear)!, "N19")!;

        Assert.Equal(2000m * 1.20m + 3000m * 1.22m, line.Amount);
        Assert.Equal("2,000 km at $1.20 and 3,000 km at $1.22", line.Detail);
    }

    [Fact]
    public void TaxYears_RunFromAprilFirstInNewZealandAndFollowTheAccountsInIreland()
    {
        var nz = Kiwi();
        var ie = Irish();

        Assert.Equal((new DateTime(2025, 4, 1), new DateTime(2026, 3, 31)), TaxSummaryService.Period(nz, 2026));
        Assert.Equal((new DateTime(2025, 1, 1), new DateTime(2025, 12, 31)), TaxSummaryService.Period(ie, 2025));
        Assert.Equal("2025-26", TaxFormProfile.For(TaxForm.IR3B).YearName(2026));
        Assert.Equal("2025", TaxFormProfile.For(TaxForm.Form11).YearName(2025));

        nz.Revenues.Add(new Revenue { Id = "R1", Date = new DateTime(2025, 3, 31), OriginalCurrency = "NZD", Total = 10m });
        nz.Revenues.Add(new Revenue { Id = "R2", Date = new DateTime(2025, 4, 1), OriginalCurrency = "NZD", Total = 10m });
        Assert.Equal([2026, 2025], TaxSummaryService.Years(nz));

        ie.Settings.Company.FinancialYearStartMonth = 7;
        ie.Settings.Company.FinancialYearStartDay = 1;
        Assert.Equal((new DateTime(2024, 7, 1), new DateTime(2025, 6, 30)), TaxSummaryService.Period(ie, 2025));
    }

    [Fact]
    public async Task OtherYearNotes_NameTheDatesTheFiguresCover()
    {
        var nz = Kiwi();
        nz.Settings.Company.FinancialYearStartMonth = 1;
        nz.Settings.Company.FinancialYearStartDay = 1;
        Sell(nz, new DateTime(2025, 3, 31), 100m);
        Sell(nz, new DateTime(2025, 4, 1), 200m);
        Sell(nz, new DateTime(2026, 3, 31), 400m);
        Sell(nz, new DateTime(2026, 4, 1), 800m);
        await UseRatesAsync(nz, NzYear);

        var nzSummary = TaxSummaryService.Build(nz, NzYear)!;

        Assert.Equal(600m, Amount(nzSummary, "N1"));
        Assert.Contains("These figures cover the income year from 1 April 2025 to 31 March 2026 rather than your financial year.", nzSummary.Notes);

        var ie = Irish();
        ie.Settings.Company.FinancialYearStartMonth = 7;
        ie.Settings.Company.FinancialYearStartDay = 1;
        Sell(ie, new DateTime(2024, 6, 30), 100m);
        Sell(ie, new DateTime(2024, 7, 1), 200m);
        Sell(ie, new DateTime(2025, 6, 30), 400m);
        Sell(ie, new DateTime(2025, 7, 1), 800m);
        await UseRatesAsync(ie, IeYear);

        var ieSummary = TaxSummaryService.Build(ie, IeYear)!;

        Assert.Equal(600m, Amount(ieSummary, "I128"));
        Assert.Contains("Enter 1 July 2024 to 30 June 2025 as the accounts information period (lines 124 and 125).", ieSummary.Notes);
        Assert.Contains(ieSummary.Notes, n => n.Contains("2025 Form 11"));
    }

    [Fact]
    public async Task IeAccounts_AddBackThePrivateMotorShareEntertainmentAndDepreciation()
    {
        var data = Irish();
        var day = new DateTime(2025, 6, 15);
        Sell(data, day, 80000m);
        Refund(data, 2000m, day);
        Spend(data, "Wages", 20000m, day);
        Spend(data, "Vehicle Fuel", 4000m, day);
        Spend(data, "Travel", 1000m, day);
        Spend(data, "Accounting Fees", 1500m, day);
        Spend(data, "Rent", 9000m, day);
        Spend(data, "Repairs", 500m, day);
        Spend(data, "Client Entertainment", 800m, day);
        Spend(data, "Insurance", 700m, day);
        Spend(data, "Advertising", 1300m, day);
        WriteOff(data, 400m, day);
        data.Assets.Add(Asset("Laptop", 2400m, new DateTime(2025, 1, 1), "EUR", AssetType.ComputerEquipment));
        data.Assets.Add(Asset("Printer", 1600m, new DateTime(2020, 6, 1), "EUR", years: 4m));
        data.Assets.Add(Asset("Old press", 8000m, new DateTime(2016, 1, 1), "EUR", years: 10m));
        data.Assets.Add(Asset("Car", 30000m, new DateTime(2024, 1, 1), "EUR", AssetType.Vehicle, 5m));
        data.TaxSummaryYears.Add(new TaxSummaryYear { Year = IeYear, VehiclePercent = 75m });
        await UseRatesAsync(data, IeYear);

        var summary = TaxSummaryService.Build(data, IeYear)!;

        Assert.Equal(TaxForm.Form11, summary.Form);
        Assert.Equal("EUR", summary.Currency);
        Assert.True(summary.CanDownload);
        Assert.Equal(78000m, Amount(summary, "I128"));
        Assert.Null(Line(summary, "I131"));
        Assert.Equal(78000m, Amount(summary, "I132"));
        Assert.Equal(20000m, Amount(summary, "I133"));
        Assert.Equal(1500m, Amount(summary, "I137"));
        Assert.Equal(5000m, Amount(summary, "I138"));
        Assert.Equal(500m, Amount(summary, "I139"));
        Assert.Equal(9000m, Amount(summary, "I140"));
        Assert.Equal(7600m, Amount(summary, "I141"));
        Assert.Equal(400m, Amount(summary, "I142"));
        Assert.Equal(2800m, Amount(summary, "I143"));
        Assert.Equal(31200m, Amount(summary, "I157"));
        Assert.Null(Line(summary, "I158"));

        Assert.Equal(1000m, Amount(summary, "I160"));
        Assert.Equal("The private share, from 75% business use", Line(summary, "I160")!.Detail);
        Assert.Equal(800m, Amount(summary, "I161"));
        Assert.Equal("Entertainment isn't deductible, so it's added back", Line(summary, "I161")!.Detail);
        Assert.Null(Line(summary, "I162"));
        Assert.Equal(7600m, Amount(summary, "I167"));
        Assert.Equal(40600m, Amount(summary, "I108A"));
        Assert.Null(Line(summary, "I108B"));

        Assert.Equal(500m, Amount(summary, "I114"));
        Assert.Equal([new TaxSummarySource("Laptop", 300m), new TaxSummarySource("Printer", 200m)],
            Line(summary, "I114")!.Sources.OrderBy(s => s.Name).ToList());
        Assert.Contains(summary.Notes, n => n.StartsWith("Wear and tear on Car isn't included"));
        Assert.Equal(40100m, summary.NetIncome);
        Assert.Equal(["Income", "Trading account items", "Expenses", "Profit or loss per accounts", "Adjustments to profit or loss per accounts",
            "Profit assessable", "Capital allowances", "Capital account and balance sheet items"], summary.Sections.Select(s => s.Title).ToList());
    }

    [Fact]
    public async Task IeHomeCosts_StayInTheAccountsWithThePrivateShareAddedBack()
    {
        var data = Irish();
        Sell(data, new DateTime(2025, 6, 15), 20000m);
        Spend(data, "Home Heating", 1200m, new DateTime(2025, 6, 15));
        Choose(data, TaxForm.Form11, "Home Heating", "I143H");
        data.TaxSummaryYears.Add(new TaxSummaryYear { Year = IeYear, VehiclePercent = 100m, HomePercent = 20m });
        await UseRatesAsync(data, IeYear);

        var summary = TaxSummaryService.Build(data, IeYear)!;

        Assert.True(summary.ShowsHome);
        Assert.Equal(1200m, Amount(summary, "I143"));
        Assert.Equal(960m, Amount(summary, "I162"));
        Assert.Equal("The private share, from 20% business use of your home", Line(summary, "I162")!.Detail);
        Assert.Equal(18800m, Amount(summary, "I157"));
        Assert.Equal(19760m, Amount(summary, "I108A"));
    }

    [Fact]
    public async Task IeBalanceSheet_ComesFromTheBalanceSheetOnTheYearsLastDay()
    {
        var data = Irish();
        data.OwnerMoney.Add(new OwnerMoneyEntry { Id = "OWN-1", Date = new DateTime(2025, 2, 1), Currency = "EUR", Amount = 5000m, Direction = OwnerMoneyDirection.In });
        data.OwnerMoney.Add(new OwnerMoneyEntry { Id = "OWN-2", Date = new DateTime(2025, 9, 1), Currency = "EUR", Amount = 2000m, Direction = OwnerMoneyDirection.Out });
        data.OwnerMoney.Add(new OwnerMoneyEntry { Id = "OWN-3", Date = new DateTime(2024, 9, 1), Currency = "EUR", Amount = 1000m, Direction = OwnerMoneyDirection.In });
        await UseRatesAsync(data, IeYear);

        var summary = TaxSummaryService.Build(data, IeYear)!;

        Assert.Equal(5000m, Amount(summary, "I145"));
        Assert.Equal(2000m, Amount(summary, "I146"));
        Assert.Equal(4000m, Amount(summary, "I150"));
        Assert.Equal(4000m, Amount(summary, "I147A"));
        Assert.Equal(4000m, Amount(summary, "I156A"));
        Assert.Null(Line(summary, "I147B"));
        Assert.Null(Line(summary, "I151"));
        Assert.Contains(summary.Notes, n => n.StartsWith("Lines 145 to 156 come from your Balance Sheet on 31 December 2025."));
        Assert.True(summary.CanDownload);
    }

    [Theory]
    [InlineData("New Zealand", null, TaxForm.IR3B, null)]
    [InlineData("New Zealand", "Sole Proprietorship", TaxForm.IR3B, null)]
    [InlineData("New Zealand", "Other", TaxForm.IR3B, null)]
    [InlineData("New Zealand", "Partnership", null, OtherTaxReturn.NzPartnership)]
    [InlineData("New Zealand", "Look-Through Company", null, OtherTaxReturn.NzPartnership)]
    [InlineData("New Zealand", "Limited Company", null, OtherTaxReturn.NzCompany)]
    [InlineData("New Zealand", "Trust", null, OtherTaxReturn.NzTrust)]
    [InlineData("New Zealand", "Non-Profit", null, OtherTaxReturn.NzNonProfit)]
    [InlineData("Ireland", null, TaxForm.Form11, null)]
    [InlineData("Ireland", "Sole Proprietorship", TaxForm.Form11, null)]
    [InlineData("Ireland", "Partnership", null, OtherTaxReturn.IePartnership)]
    [InlineData("Ireland", "Limited Company", null, OtherTaxReturn.IeCompany)]
    [InlineData("Ireland", "Corporation", null, OtherTaxReturn.IeCompany)]
    [InlineData("Ireland", "Charity", null, OtherTaxReturn.IeCharity)]
    public void Form_FollowsTheBusinessType(string country, string? businessType, TaxForm? form, OtherTaxReturn? other)
    {
        var data = Company(country, "EUR", businessType);

        Assert.Equal(form, TaxSummaryService.FormFor(data));
        Assert.Equal(other, TaxSummaryService.OtherReturnFor(data));
        Assert.True(TaxSummaryService.HasSummary(data));
    }

    [Theory]
    [InlineData(OtherTaxReturn.NzPartnership, "IR7")]
    [InlineData(OtherTaxReturn.NzCompany, "IR4")]
    [InlineData(OtherTaxReturn.NzTrust, "IR6")]
    [InlineData(OtherTaxReturn.NzNonProfit, "IR9")]
    [InlineData(OtherTaxReturn.IePartnership, "Form 1 (Firms)")]
    [InlineData(OtherTaxReturn.IeCompany, "CT1")]
    [InlineData(OtherTaxReturn.IeCharity, "CT1")]
    public void OtherReturn_NamesItsReturnAndTheIncomeStatement(OtherTaxReturn other, string returnName)
    {
        string note = TaxSummaryModalViewModel.OtherReturnNote(other);

        Assert.Contains(returnName, note);
        Assert.Contains("Income Statement", note);
    }

    [Theory]
    [InlineData("Advertising", "N10", "I143")]
    [InlineData("Insurance", "N16", "I143")]
    [InlineData("Accounting Fees", "N18", "I137")]
    [InlineData("Legal Fees", "N18", "I137")]
    [InlineData("Professional Services", "N25", "I137")]
    [InlineData("Phone & Internet", "N12", "I143")]
    [InlineData("Electricity", "N20", "I143")]
    [InlineData("Utilities", "N25", "I143")]
    [InlineData("Rent", "N21", "I140")]
    [InlineData("Repairs", "N22", "I139")]
    [InlineData("Wages", "N23", "I133")]
    [InlineData("KiwiSaver", "N23", null)]
    [InlineData("Superannuation", "N23", "I133")]
    [InlineData("Subcontractors", "N25", "I136")]
    [InlineData("Travel", "N24", "I138")]
    [InlineData("Travel & Meals", "N24", "I138")]
    [InlineData("Vehicle Fuel", "N19", "I138V")]
    [InlineData("Parking", "N24", "I138")]
    [InlineData("Car Loan", "N19", "I138V")]
    [InlineData("Truck Lease", "N19", "I138V")]
    [InlineData("Equipment Rental", "N25", "I140")]
    [InlineData("Loan Interest", "N17", "I143")]
    [InlineData("Credit Card Interest", "N17", "I143")]
    [InlineData("Bank Fees", "N25", "I143")]
    [InlineData("Entertainment", "N14", "I143E")]
    [InlineData("Meals", "N14", "I143E")]
    [InlineData("Staff Party", null, "I134")]
    [InlineData("Inventory Purchases", "N3", "I131")]
    [InlineData("ACC Levies", "N9", null)]
    [InlineData("Training", "N25", "I134")]
    [InlineData("Postage", "N12", "I143")]
    [InlineData("Software", "N25", "I143")]
    [InlineData("Mileage paid back", "N19", "I138")]
    [InlineData("Income Tax", null, null)]
    [InlineData("GST Payments", null, null)]
    [InlineData("VAT Payments", null, null)]
    [InlineData("Provisional Tax", null, null)]
    [InlineData("Travel & Entertainment", null, null)]
    [InlineData("Equipment", null, null)]
    public void StarterCategories_GetTheExpectedNewZealandAndIrishGuesses(string name, string? nz, string? ie)
    {
        Assert.Equal(nz, TaxLineGuess.For(TaxForm.IR3B, name));
        Assert.Equal(ie, TaxLineGuess.For(TaxForm.Form11, name));
    }

    [Theory]
    [InlineData(TaxForm.SA103S)]
    [InlineData(TaxForm.SA103F)]
    [InlineData(TaxForm.BpiSchedule)]
    [InlineData(TaxForm.IR3B)]
    [InlineData(TaxForm.Form11)]
    public void Pension_GetsNoGuess_SinceItMayBeTheOwnersOwn(TaxForm form)
    {
        Assert.Null(TaxLineGuess.For(form, "Pension"));
        Assert.Null(TaxLineGuess.For(form, "Pension Contributions"));
    }

    [Fact]
    public void Superannuation_StillGuessesStaffCostsInTheUkAndAustralia_AndKiwiSaverOnlyInNewZealand()
    {
        Assert.Equal("U19", TaxLineGuess.For(TaxForm.SA103S, "Superannuation"));
        Assert.Equal("U19", TaxLineGuess.For(TaxForm.SA103F, "Superannuation"));
        Assert.Equal("AG", TaxLineGuess.For(TaxForm.BpiSchedule, "Superannuation"));
        Assert.Equal("N23", TaxLineGuess.For(TaxForm.IR3B, "KiwiSaver"));
        Assert.Null(TaxLineGuess.For(TaxForm.SA103S, "KiwiSaver"));
        Assert.Null(TaxLineGuess.For(TaxForm.BpiSchedule, "KiwiSaver"));
        Assert.Null(TaxLineGuess.For(TaxForm.Form11, "KiwiSaver"));
    }

    [Theory]
    [InlineData("Legal & Professional Fees", "N18")]
    [InlineData("Professional Accounting Fees", "N18")]
    [InlineData("Professional Bookkeeping", "N18")]
    [InlineData("Professional Services", "N25")]
    [InlineData("Consulting", "N25")]
    [InlineData("Power Tools", null)]
    [InlineData("Power", "N20")]
    public void NzOnlyRules_LeaveLegalAccountingAndToolsToTheirOwnBoxes(string name, string? nz)
    {
        Assert.Equal(nz, TaxLineGuess.For(TaxForm.IR3B, name));
    }

    [Fact]
    public async Task IeVatRefundDue_GoesWithTheDebtorsRatherThanAsANegativeTaxCreditor()
    {
        var data = Irish();
        var day = new DateTime(2025, 6, 15);
        data.OwnerMoney.Add(new OwnerMoneyEntry { Id = "OWN-1", Date = new DateTime(2025, 2, 1), Currency = "EUR", Amount = 30000m, Direction = OwnerMoneyDirection.In });
        data.Categories.Add(new Category { Id = "CAT-Supplies", Name = "Office Supplies", Type = CategoryType.Expense });
        data.Products.Add(new Product { Id = "P-Supplies", Name = "Office Supplies", CategoryId = "CAT-Supplies" });
        data.Expenses.Add(new Expense
        {
            Id = "E1", Date = day, OriginalCurrency = "EUR",
            Amount = 20000m, TaxAmount = 4000m, TaxAmountUSD = 4000m, Total = 24000m, TotalUSD = 24000m,
            LineItems = [new LineItem { ProductId = "P-Supplies", Description = "Office Supplies", Quantity = 1, UnitPrice = 20000m }]
        });
        await UseRatesAsync(data, IeYear);

        var summary = TaxSummaryService.Build(data, IeYear)!;

        Assert.Null(Line(summary, "I155"));
        Assert.Equal(4000m, Amount(summary, "I149"));
        Assert.Equal(6000m, Amount(summary, "I150"));
        Assert.Equal(10000m, Amount(summary, "I147A"));
        Assert.Equal(10000m, Amount(summary, "I156A"));
    }

    [Fact]
    public async Task IeStockThatCantBeSplit_SaysLine132IsAfterTheBooksCostAndLine131NeedsFillingIn()
    {
        var data = Irish();
        data.Revenues.Add(new Revenue
        {
            Id = "R1", Date = new DateTime(2025, 6, 15), OriginalCurrency = "EUR", Subtotal = 5000m, Total = 5000m, TotalUSD = 5000m,
            LineItems = [new LineItem { Description = "Sale", Quantity = 1, UnitPrice = 5000m, CostOfGoodsUSD = 200m }]
        });
        // 100 units at 10 at the start of the year and none at the end, more than the 200 of stock sold.
        data.Inventory.Add(new InventoryItem { Id = "INV-1", ProductId = "P-W", InStock = 0m, UnitCost = 10m });
        data.StockAdjustments.Add(new StockAdjustment
        {
            Id = "ADJ-1", InventoryItemId = "INV-1", AdjustmentType = AdjustmentType.Remove, Quantity = 100m, Timestamp = new DateTime(IeYear, 6, 1)
        });
        await UseRatesAsync(data, IeYear);

        var summary = TaxSummaryService.Build(data, IeYear)!;

        Assert.Equal(4800m, Amount(summary, "I132"));
        Assert.DoesNotContain(summary.Notes, n => n.Contains("only the total cost of goods sold is shown"));
        Assert.Contains(summary.Notes, n => n.Contains("line 132") && n.Contains("cost of goods sold") && n.Contains("line 131"));
    }

    [Fact]
    public void EveryNewZealandAndIrishGuess_IsALineTheFormOffers()
    {
        var probes = new[]
        {
            "meal", "interest", "credit card interest", "subcontract", "contractor", "equipment rental", "vehicle", "advertis", "insurance",
            "bank", "property tax", "business rates", "licen", "legal", "consult", "rent", "repair", "travel", "travel meals", "phone", "power",
            "utilities", "postage", "shipping", "software", "office", "inventory", "materials", "stationery", "supplies", "superannuation",
            "kiwisaver", "pension", "wage", "commission", "training", "parking", "toll", "vehicle loan", "vehicle lease", "mileage paid back",
            "acc levies", "staff party", "entertainment"
        };

        foreach (var form in new[] { TaxForm.IR3B, TaxForm.Form11 })
        {
            var pickable = TaxLines.For(form).Where(l => l.Pickable).Select(l => l.Code).Append(TaxLines.LeftOut).ToHashSet();
            Assert.All(probes.Select(p => TaxLineGuess.For(form, p)).OfType<string>(), code => Assert.Contains(code, pickable));
        }
    }

    [Theory]
    [InlineData(TaxForm.IR3B, 2026, "IR3B-2025-26.pdf")]
    [InlineData(TaxForm.Form11, 2025, "Form11-2025.pdf")]
    public void Pdf_RendersAndNamesTheFormAndTaxYear(TaxForm form, int year, string fileName)
    {
        var expense = TaxLines.For(form).First(l => l.Pickable);
        var lines = new List<TaxSummaryLine>
        {
            new(expense, 1240m, "A detail line", [new TaxSummarySource("Advertising", 1240m)]),
            new(TaxLines.For(form).First(l => l.Kind == TaxLineKind.Total), 1240m, null, [])
        };
        var summary = new TaxSummary(form, year, TaxFormProfile.For(form).Currency, false,
            [new TaxSummarySection("Expenses", lines)], [], ["A note."], [],
            new TaxSummaryYear { Year = year, VehiclePercent = 85, HomePercent = 10, UseStandardMileageRate = form == TaxForm.IR3B },
            true, true, 0m);

        byte[] pdf = TaxSummaryPdfRenderer.Render(summary, new CompanyInfo { Name = "Acme" });

        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
        Assert.Equal(fileName, TaxSummaryPdfRenderer.FileName(summary));
    }

    private sealed class OneToOneHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            const string payload = """{ "success": true, "base": "USD", "rates": { "NZD": 1, "EUR": 1, "GBP": 1, "AUD": 1, "CAD": 1 } }""";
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
