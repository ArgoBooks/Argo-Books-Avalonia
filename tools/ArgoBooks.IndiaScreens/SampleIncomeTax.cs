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
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.TaxReturn;

namespace ArgoBooks.IndiaScreens;

/// <summary>
/// Deshmukh Traders' books for April to December 2026, which give the Tax Return Summary's figures on screens I1 and I2:
/// ₹1,86,40,000 of sales, ₹38.6 lakh of stock, the I1 expense categories and ₹3,40,000 of books depreciation.
/// </summary>
internal static class SampleIncomeTax
{
    private const int Year = 2027;

    public static CompanyData Company(bool presumptive)
    {
        var data = new CompanyData();
        data.Settings.Company.Name = "Deshmukh Traders";
        data.Settings.Company.Country = "India";
        data.Settings.Company.BusinessType = CompanyInfo.SoleProprietorship;
        data.Settings.Localization.Currency = "INR";

        for (var month = 4; month <= 12; month++)
        {
            var date = new DateTime(2026, month, 15);
            var last = month == 12;
            Sell(data, date, last ? 19_43_200m : 19_42_400m, PaymentMethod.BankTransfer, costOfGoods: last ? 13_53_600m : 13_53_300m);
            Sell(data, date.AddDays(1), last ? 83_200m : 82_800m, PaymentMethod.Cash);
        }
        Sell(data, new DateTime(2026, 12, 10), 4_12_000m, PaymentMethod.BankTransfer, RevenuePaymentStatus.Pending);

        data.Inventory.Add(new InventoryItem { Id = "INV-1", ProductId = "P-STOCK", InStock = 38_60_000m, UnitCost = 1m });
        data.StockAdjustments.Add(new StockAdjustment
        {
            Id = "ADJ-1", InventoryItemId = "INV-1", AdjustmentType = AdjustmentType.Add, Quantity = 6_60_000m, Timestamp = new DateTime(2026, 6, 1)
        });

        var day = new DateTime(2026, 9, 30);
        Spend(data, "Rent", 4_05_000m, day);
        Spend(data, "Contract work", 1_08_000m, day);
        Spend(data, "Legal and professional fees", 1_35_000m, day);
        Spend(data, "Power and fuel", 75_600m, day);
        Spend(data, "Freight", 3_24_000m, day);
        Spend(data, "Advertising", 2_10_000m, day);
        Spend(data, "Repairs", 92_000m, day);
        Spend(data, "Other expenses", 1_93_650m, day);
        var bill = Spend(data, "Other expenses", 3_08_500m, new DateTime(2026, 12, 1));
        bill.DueDate = new DateTime(2027, 1, 31);
        Spend(data, "Salaries and wages", 22_51_840m, day);
        Spend(data, "Staff PF, ESI and welfare", 1_44_410m, day);

        data.Assets.Add(Asset("Delivery van", 12_00_000m, new DateTime(2026, 3, 10), 5m));
        data.Assets.Add(Asset("Shop fittings", 9_60_000m, new DateTime(2026, 8, 5), 2.5m));

        data.Settings.OpeningBalance = new OpeningBalance { Amount = -1_35_62_000m, Currency = "INR", Date = new DateTime(2026, 4, 1) };
        data.TaxSummaryYears.Add(new TaxSummaryYear { Year = Year, VehiclePercent = 100m, IndiaCashInHand = 42_300m, IndiaPresumptive = presumptive ? null : false });
        return data;
    }

    /// <summary>Gives every date the books convert at a rate of one from US dollars to rupees, and returns what puts the app's own rates back.</summary>
    public static async Task<Action> UseRatesAsync(CompanyData data)
    {
        var instance = typeof(ExchangeRateService).GetProperty(nameof(ExchangeRateService.Instance), BindingFlags.Public | BindingFlags.Static)!;
        var prior = instance.GetValue(null);
        var service = new ExchangeRateService(new MemoryPlatformService(), new HttpClient(new OneToOneHandler()));
        instance.SetValue(null, service);
        var dates = TaxSummaryService.RateDates(data, Year).Concat(DisplayCurrency.ReportDates(data, DateTime.Today)).Select(d => d.Date).Distinct();
        foreach (var date in dates.Where(d => d <= DateTime.Today))
            await service.GetExchangeRateAsync("USD", "INR", date);
        return () => instance.SetValue(null, prior);
    }

    private static void Sell(CompanyData data, DateTime date, decimal amount, PaymentMethod method,
        RevenuePaymentStatus status = RevenuePaymentStatus.Paid, decimal costOfGoods = 0m) =>
        data.Revenues.Add(new Revenue
        {
            Id = $"R{data.Revenues.Count + 1}", Date = date, OriginalCurrency = "INR", Subtotal = amount, Total = amount, TotalUSD = amount,
            PaymentMethod = method, PaymentStatus = status,
            LineItems = [new LineItem { Description = "Sale", Quantity = 1, UnitPrice = amount, CostOfGoodsUSD = costOfGoods == 0m ? null : costOfGoods }]
        });

    private static Expense Spend(CompanyData data, string category, decimal amount, DateTime date)
    {
        var id = "CAT-" + category;
        if (data.GetCategory(id) == null)
        {
            data.Categories.Add(new Category { Id = id, Name = category, Type = CategoryType.Expense });
            data.Products.Add(new Product { Id = "P-" + category, Name = category, CategoryId = id });
        }
        var expense = new Expense
        {
            Id = $"E{data.Expenses.Count + 1}", Date = date, OriginalCurrency = "INR", Amount = amount, Total = amount, TotalUSD = amount,
            PaymentMethod = PaymentMethod.BankTransfer,
            LineItems = [new LineItem { ProductId = "P-" + category, Description = category, Quantity = 1, UnitPrice = amount }]
        };
        data.Expenses.Add(expense);
        return expense;
    }

    private static FixedAsset Asset(string name, decimal cost, DateTime bought, decimal years) => new()
    {
        Id = "AST-" + name, Name = name, Type = AssetType.Equipment, PurchaseDate = bought, Cost = cost, Currency = "INR",
        Method = DepreciationMethod.StraightLine, UsefulLifeYears = years
    };

    private sealed class OneToOneHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            const string payload = """{ "success": true, "base": "USD", "rates": { "INR": 1 } }""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(payload, Encoding.UTF8, "application/json") });
        }
    }

    /// <summary>Keeps the sample's rates in memory, so they never reach the app's rate cache.</summary>
    private sealed class MemoryPlatformService : IPlatformService
    {
        public PlatformType Platform => PlatformType.Windows;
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
        public string GetMachineId() => "india-screens";
        public StringComparer PathComparer => StringComparer.OrdinalIgnoreCase;
    }
}
