using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.AccountantExports;
using Xunit;

namespace ArgoBooks.Tests.Services.AccountantExports;

/// <summary>The GIFI file a Canadian corporation's T2 software imports, checked against CRA's guide RC4088.</summary>
[Collection("ExchangeRateSingleton")]
public class GifiExportTests
{
    private static readonly DateTime CreatedAt = new(2026, 1, 15, 10, 30, 0);

    private static CompanyData Bakery()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Canada";
        data.Settings.Company.Name = "Café Érable Ltd.";
        data.Settings.Company.Address = "12 King St W";
        data.Settings.Company.City = "Toronto";
        data.Settings.Company.ProvinceState = "ON";
        data.Settings.Company.PostalCode = "M5H 1A1";
        data.Settings.Localization.Currency = "CAD";

        data.Categories.Add(new Category { Id = "CAT-REV-001", Type = CategoryType.Revenue, Name = "Bakery sales" });
        data.Categories.Add(new Category { Id = "CAT-EXP-001", Type = CategoryType.Expense, Name = "Shop rent" });
        data.Categories.Add(new Category { Id = "CAT-EXP-002", Type = CategoryType.Expense, Name = "Advertising" });
        data.Products.Add(new Product { Id = "PRD-001", Name = "Bread", CategoryId = "CAT-REV-001" });
        data.Products.Add(new Product { Id = "PRD-002", Name = "Rent", CategoryId = "CAT-EXP-001", Type = CategoryType.Expense });
        data.Products.Add(new Product { Id = "PRD-003", Name = "Flyers", CategoryId = "CAT-EXP-002", Type = CategoryType.Expense });

        data.OwnerMoney.Add(new OwnerMoneyEntry
        {
            Id = "OWN-00001", Direction = OwnerMoneyDirection.In, Amount = 5000m, Date = new DateTime(2025, 1, 5), Currency = "CAD"
        });
        data.Revenues.Add(new Revenue
        {
            Id = "REV-00001", Date = new DateTime(2025, 3, 10), OriginalCurrency = "CAD",
            LineItems = [new LineItem { ProductId = "PRD-001", Description = "Bread", Quantity = 10, UnitPrice = 100m, TaxRate = 0.13m }],
            Subtotal = 1000m, TaxRate = 13m, TaxAmount = 130m, TaxAmountUSD = 130m, Total = 1130m, TotalUSD = 1130m
        });
        data.Expenses.Add(Purchase("EXP-00001", new DateTime(2025, 4, 1), "PRD-002", 500m));
        data.Expenses.Add(Purchase("EXP-00002", new DateTime(2025, 5, 1), "PRD-003", 200m));
        return data;
    }

    private static Expense Purchase(string id, DateTime date, string productId, decimal amount) => new()
    {
        Id = id, Date = date, OriginalCurrency = "CAD",
        LineItems = [new LineItem { ProductId = productId, Description = id, Quantity = 1, UnitPrice = amount }],
        Amount = amount, Total = amount, TotalUSD = amount
    };

    /// <summary>Runs <paramref name="test"/> with a rate service holding one CAD to the US dollar on every date the books use.</summary>
    private static async Task WithParRatesAsync(CompanyData data, Action test)
    {
        var service = new ExchangeRateService(new NoDiskPlatform(), new HttpClient(new ParRatesHandler()));
        foreach (var date in DisplayCurrency.ReportDates(data, new DateTime(2025, 12, 31)).Append(new DateTime(2025, 1, 1)).Distinct())
            await service.GetExchangeRateAsync("USD", "CAD", date);
        var prior = (ExchangeRateService?)RatesInstance.GetValue(null);
        RatesInstance.SetValue(null, service);
        try
        {
            test();
        }
        finally
        {
            RatesInstance.SetValue(null, prior);
        }
    }

    [Fact]
    public async Task SampleBooks_GiveABalancedTrialBalanceUnderDefaultCodes()
    {
        var data = Bakery();
        await WithParRatesAsync(data, () =>
        {
            var year = GifiExport.Build(data, 2025, null);

            Assert.NotNull(year);
            Assert.Equal(new DateTime(2025, 1, 1), year.Start);
            Assert.Equal(new DateTime(2025, 12, 31), year.End);
            Assert.Equal(0m, year.Accounts.Sum(a => a.Balance));

            var balances = year.Accounts.ToDictionary(a => a.Key, a => a.Balance);
            Assert.Equal(5430m, balances[BookAccountKeys.Cash]);
            Assert.Equal(-130m, balances[BookAccountKeys.SalesTaxOwed]);
            Assert.Equal(-5000m, balances[BookAccountKeys.OwnerContributions]);
            Assert.Equal(-1000m, balances[BookAccountKeys.Revenue("CAT-REV-001")]);
            Assert.Equal(500m, balances[BookAccountKeys.Expense("CAT-EXP-001")]);
            Assert.Equal(200m, balances[BookAccountKeys.Expense("CAT-EXP-002")]);

            Assert.Equal("1002", year.Statement.CodeByAccount[BookAccountKeys.Cash]);
            Assert.Equal("2680", year.Statement.CodeByAccount[BookAccountKeys.SalesTaxOwed]);
            Assert.Equal("2780", year.Statement.CodeByAccount[BookAccountKeys.OwnerContributions]);
            Assert.Equal("8000", year.Statement.CodeByAccount[BookAccountKeys.Revenue("CAT-REV-001")]);
            Assert.Equal("8910", year.Statement.CodeByAccount[BookAccountKeys.Expense("CAT-EXP-001")]);
            Assert.Equal("8521", year.Statement.CodeByAccount[BookAccountKeys.Expense("CAT-EXP-002")]);
        });
    }

    [Fact]
    public async Task SampleBooks_WriteTheGfiFileLineByLine()
    {
        var data = Bakery();
        await WithParRatesAsync(data, () =>
        {
            var year = GifiExport.Build(data, 2025, null)!;
            var text = GifiFile.Write(year.Statement, GifiExport.CompanyOf(data), year.End, CreatedAt, "2.0.28");

            Assert.EndsWith("\r\n", text);
            Assert.DoesNotContain("\n", text.Replace("\r\n", ""));
            var lines = text[..^2].Split("\r\n");

            Assert.Equal(
                "\"GIFI01\",\"0001\",\"ASCII\",\"-\",\"L\",\"Argo Books\",\"\",\"\",\"\",\"\",\"Argo Books\",\"2.0.28\",\"02\",\"\"," +
                "\"Cafe Erable Ltd.\",\"\",\"12 King St W\",\"Toronto\",\"ON\",\"M5H 1A1\",\"\",\"202512310900\",\"202601151030\",\"\",",
                lines[0]);

            string[] expected =
            [
                "\"1002\",5430",
                "\"2599\",5430",
                "\"2680\",130",
                "\"2780\",5000",
                "\"3499\",5130",
                "\"3600\",300",
                "\"3620\",300",
                "\"3660\",0",
                "\"3680\",300",
                "\"3849\",300",
                "\"8000\",1000",
                "\"8299\",1000",
                "\"8521\",200",
                "\"8910\",500",
                "\"9368\",700",
                "\"9999\",300"
            ];
            Assert.Equal(expected, lines[1..]);

            var item = new Regex(@"^""(\d{4})"",(-?\d+)$");
            foreach (var line in lines[1..])
                Assert.Matches(item, line);

            var bytes = GifiFile.Encode(text);
            Assert.All(bytes, b => Assert.True(b is >= 0x20 and <= 0x7E or 0x0D or 0x0A));
            Assert.Equal(text, Encoding.ASCII.GetString(bytes));
        });
    }

    [Fact]
    public async Task SampleBooks_MeetRc4088sRequiredItemsAndTotals()
    {
        var data = Bakery();
        await WithParRatesAsync(data, () =>
        {
            var statement = GifiExport.Build(data, 2025, null)!.Statement;
            var codes = statement.Lines.Select(l => l.Code).ToList();

            foreach (var required in new[] { "2599", "3499", "3620", "3849", "8299", "9368", "9999" })
                Assert.Contains(required, codes);
            Assert.Equal(codes.Order(StringComparer.Ordinal), codes);
            Assert.Equal(codes.Distinct().Count(), codes.Count);

            Assert.Equal(statement.AmountOf("2599"), statement.AmountOf("3499") + statement.AmountOf("3620"));
            Assert.Equal(statement.AmountOf("3600"), statement.AmountOf("3849"));
            Assert.Equal(statement.AmountOf("3849"), statement.AmountOf("3660") + statement.AmountOf("3680"));
            Assert.Equal(statement.AmountOf("9999"), statement.AmountOf("3680"));
            Assert.Equal(statement.AmountOf("9999"), statement.AmountOf("8299") - statement.AmountOf("9368"));
        });
    }

    [Fact]
    public async Task OwnersCode_ReplacesTheDefault_OnlyOnTheSameStatement()
    {
        var data = Bakery();
        await WithParRatesAsync(data, () =>
        {
            var chosen = new Dictionary<string, string>
            {
                [BookAccountKeys.Expense("CAT-EXP-002")] = "8520",
                [BookAccountKeys.Cash] = "8000"
            };
            var statement = GifiExport.Build(data, 2025, chosen)!.Statement;

            Assert.Equal("8520", statement.CodeByAccount[BookAccountKeys.Expense("CAT-EXP-002")]);
            Assert.Equal(200, statement.AmountOf("8520"));
            Assert.Equal(0, statement.AmountOf("8521"));
            Assert.Equal("1002", statement.CodeByAccount[BookAccountKeys.Cash]);
            Assert.Equal(1000, statement.AmountOf("8000"));
        });
    }

    [Fact]
    public void Statement_OverdrawnBank_IsReportedAsBankOverdraft()
    {
        var statement = GifiStatement.Build(
        [
            new BookAccount(BookAccountKeys.Cash, "Cash", BookAccountKind.Asset, -250m),
            new BookAccount(BookAccountKeys.Expense(""), "Uncategorized", BookAccountKind.Expense, 250m)
        ]);

        Assert.Equal(0, statement.AmountOf("1002"));
        Assert.Equal(250, statement.AmountOf("2600"));
        Assert.Equal(250, statement.AmountOf("9270"));
        Assert.Equal(-250, statement.AmountOf("3600"));
        Assert.Equal(-250, statement.NetIncome);
        Assert.Equal(statement.TotalAssets, statement.TotalLiabilities + statement.TotalEquity);
    }

    [Fact]
    public void Statement_DrawsAboveContributions_AreDueFromTheShareholder()
    {
        var statement = GifiStatement.Build(
        [
            new BookAccount(BookAccountKeys.Cash, "Cash", BookAccountKind.Asset, -500m),
            new BookAccount(BookAccountKeys.OwnerContributions, "Owner Contributions", BookAccountKind.Equity, -1000m),
            new BookAccount(BookAccountKeys.OwnerDraws, "Owner Draws", BookAccountKind.Equity, 1500m)
        ]);

        Assert.Equal(0, statement.AmountOf("2780"));
        Assert.Equal(500, statement.AmountOf("1300"));
        Assert.Equal(500, statement.AmountOf("2600"));
        Assert.Equal(statement.TotalAssets, statement.TotalLiabilities + statement.TotalEquity);
    }

    [Fact]
    public void Statement_RoundsToDollars_AndRetainedEarningsTakesUpTheGap()
    {
        var statement = GifiStatement.Build(
        [
            new BookAccount(BookAccountKeys.Cash, "Cash", BookAccountKind.Asset, 0.60m),
            new BookAccount(BookAccountKeys.Receivables, "Accounts Receivable", BookAccountKind.Asset, 0.60m),
            new BookAccount(BookAccountKeys.Revenue(""), "Uncategorized", BookAccountKind.Revenue, -1.20m)
        ]);

        Assert.Equal(1, statement.AmountOf("1002"));
        Assert.Equal(1, statement.AmountOf("1060"));
        Assert.Equal(2, statement.TotalAssets);
        Assert.Equal(2, statement.AmountOf("3600"));
        Assert.Equal(statement.TotalAssets, statement.TotalLiabilities + statement.TotalEquity);
        Assert.Equal(statement.AmountOf("3849"), statement.AmountOf("3660") + statement.AmountOf("3680"));
    }

    [Fact]
    public void Statement_WithNoProfit_StillCarriesTheRequiredItemsAsNil()
    {
        var statement = GifiStatement.Build([new BookAccount(BookAccountKeys.Cash, "Cash", BookAccountKind.Asset, 0m)]);

        Assert.Equal(["2599", "3499", "3620", "3660", "3680", "3849", "8299", "9368", "9999"], statement.Lines.Select(l => l.Code));
        Assert.All(statement.Lines, l => Assert.Equal(0, l.Amount));
    }

    [Theory]
    [InlineData(BookAccountKeys.Cash, BookAccountKind.Asset)]
    [InlineData(BookAccountKeys.Receivables, BookAccountKind.Asset)]
    [InlineData(BookAccountKeys.Inventory, BookAccountKind.Asset)]
    [InlineData(BookAccountKeys.FixedAssets, BookAccountKind.Asset)]
    [InlineData(BookAccountKeys.AccumulatedDepreciation, BookAccountKind.Asset)]
    [InlineData(BookAccountKeys.Payables, BookAccountKind.Liability)]
    [InlineData(BookAccountKeys.SalesTaxOwed, BookAccountKind.Liability)]
    [InlineData(BookAccountKeys.UnregisteredTax, BookAccountKind.Liability)]
    [InlineData(BookAccountKeys.SecurityDeposits, BookAccountKind.Liability)]
    [InlineData(BookAccountKeys.PayrollOwing, BookAccountKind.Liability)]
    [InlineData(BookAccountKeys.TdsOwed, BookAccountKind.Liability)]
    [InlineData(BookAccountKeys.TcsOwed, BookAccountKind.Liability)]
    [InlineData(BookAccountKeys.Loans, BookAccountKind.Liability)]
    [InlineData(BookAccountKeys.OpeningBalance, BookAccountKind.Equity)]
    [InlineData(BookAccountKeys.OwnerContributions, BookAccountKind.Equity)]
    [InlineData(BookAccountKeys.OwnerDraws, BookAccountKind.Equity)]
    [InlineData(BookAccountKeys.OwnersEquity, BookAccountKind.Equity)]
    [InlineData(BookAccountKeys.RetainedEarnings, BookAccountKind.Equity)]
    [InlineData(BookAccountKeys.Refunds, BookAccountKind.Revenue)]
    [InlineData(BookAccountKeys.SalesTaxKept, BookAccountKind.Revenue)]
    [InlineData(BookAccountKeys.AssetDisposals, BookAccountKind.Revenue)]
    [InlineData(BookAccountKeys.CostOfGoodsSold, BookAccountKind.CostOfSales)]
    [InlineData(BookAccountKeys.Wages, BookAccountKind.Expense)]
    [InlineData(BookAccountKeys.EmployerContributions, BookAccountKind.Expense)]
    [InlineData(BookAccountKeys.Depreciation, BookAccountKind.Expense)]
    [InlineData(BookAccountKeys.BadDebts, BookAccountKind.Expense)]
    public void Defaults_AreRc4088ItemsOnTheAccountsOwnStatement(string key, BookAccountKind kind)
    {
        var code = GifiDefaults.CodeFor(new BookAccount(key, key, kind, 1m));

        var item = GifiCodes.Find(code);
        Assert.NotNull(item);
        Assert.Equal(GifiCodes.IsBalanceSheet(kind), item.IsBalanceSheet);
        Assert.Contains(item, GifiCodes.ChoicesFor(kind));
    }

    [Theory]
    [InlineData("Advertising", "8521")]
    [InlineData("Meals and entertainment", "8523")]
    [InlineData("Bank fees", "8715")]
    [InlineData("Insurance", "8690")]
    [InlineData("Legal fees", "8861")]
    [InlineData("Accounting", "8862")]
    [InlineData("Office rent", "8910")]
    [InlineData("Utilities", "9220")]
    [InlineData("Software", "9150")]
    [InlineData("Travel", "9200")]
    [InlineData("Office supplies", "8811")]
    [InlineData("Fournitures", "9130")]
    [InlineData("Odds and ends", "9270")]
    public void ExpenseCategories_StartOnTheItemTheirNameSuggests(string name, string code)
    {
        var account = new BookAccount(BookAccountKeys.Expense("CAT-1"), name, BookAccountKind.Expense, 1m);

        Assert.Equal(code, GifiDefaults.CodeFor(account));
        Assert.Equal(GifiSide.Expense, GifiCodes.Find(code)!.Side);
    }

    [Theory]
    [InlineData("Product sales", "8000")]
    [InlineData("Equipment rental", "8140")]
    [InlineData("Interest earned", "8090")]
    [InlineData("Commissions", "8120")]
    public void RevenueCategories_StartOnTheItemTheirNameSuggests(string name, string code)
    {
        var account = new BookAccount(BookAccountKeys.Revenue("CAT-1"), name, BookAccountKind.Revenue, -1m);

        Assert.Equal(code, GifiDefaults.CodeFor(account));
        Assert.Equal(GifiSide.Revenue, GifiCodes.Find(code)!.Side);
    }

    [Fact]
    public void Catalog_HoldsRc4088sItemsWithBothNames_AndLeavesOutTheTotals()
    {
        Assert.True(GifiCodes.All.Count > 500);
        Assert.All(GifiCodes.All, c =>
        {
            Assert.Matches(@"^\d{4}$", c.Code);
            Assert.False(string.IsNullOrWhiteSpace(c.EnglishName));
            Assert.False(string.IsNullOrWhiteSpace(c.FrenchName));
        });
        Assert.Equal("Retained earnings/deficit", GifiCodes.Find("3600")!.EnglishName);
        Assert.Equal("Trade sales of goods and services", GifiCodes.Find("8000")!.EnglishName);
        foreach (var total in new[] { "2599", "3499", "3620", "8299", "9368", "9999" })
            Assert.Null(GifiCodes.Find(total));
    }

    [Theory]
    [InlineData("1002", GifiSide.Asset)]
    [InlineData("2599", GifiSide.Asset)]
    [InlineData("2600", GifiSide.Liability)]
    [InlineData("3499", GifiSide.Liability)]
    [InlineData("3500", GifiSide.Equity)]
    [InlineData("3849", GifiSide.Equity)]
    [InlineData("8000", GifiSide.Revenue)]
    [InlineData("8320", GifiSide.CostOfSales)]
    [InlineData("8521", GifiSide.Expense)]
    [InlineData("9975", GifiSide.ExtraordinaryItem)]
    [InlineData("9990", GifiSide.IncomeTax)]
    public void Codes_FallOnTheirSideOfTheStatements(string code, GifiSide side) =>
        Assert.Equal(side, GifiCodes.SideOf(code));

    [Theory]
    [InlineData("Canada", true)]
    [InlineData("CA", true)]
    [InlineData("United States", false)]
    [InlineData("Germany", false)]
    [InlineData(null, false)]
    public void Gifi_IsOfferedOnlyToCanadianCompanies(string? country, bool offered) =>
        Assert.Equal(offered, AccountantExportAvailability.OffersGifi(country));

    [Fact]
    public void ToAscii_DropsAccentsAndQuotes()
    {
        Assert.Equal("Cafe Erable Ltee", GifiFile.ToAscii("Café Érable Ltée"));
        Assert.Equal("Joes 1 Shop", GifiFile.ToAscii("Joe\"s 1 Shop"));
    }

    private static readonly PropertyInfo RatesInstance =
        typeof(ExchangeRateService).GetProperty(nameof(ExchangeRateService.Instance), BindingFlags.Public | BindingFlags.Static)!;

    private sealed class ParRatesHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{ "success": true, "base": "USD", "rates": { "CAD": 1.0 } }""", Encoding.UTF8, "application/json")
            });
    }

    private sealed class NoDiskPlatform : IPlatformService
    {
        public PlatformType Platform => PlatformType.Linux;
        public string GetAppDataPath() => Path.GetTempPath();
        public string GetCachePath() => Path.GetTempPath();
        public void EnsureDirectoryExists(string path) { }
        public bool SupportsFileSystem => false;
        public bool SupportsNativeDialogs => false;
        public bool SupportsBiometrics => false;
        public Task<bool> IsBiometricAvailableAsync() => Task.FromResult(false);
        public Task<string> GetBiometricAvailabilityDetailsAsync() => Task.FromResult("");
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
