using System.Net;
using System.Reflection;
using System.Text;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class OwnerMoneyStatementImportTests : ModalViewModelTestBase
{
    private static readonly DateTime Day = new(2026, 5, 1);

    private static readonly MethodInfo PopulateRows =
        typeof(BankStatementImportModalViewModel).GetMethod("PopulateRows", BindingFlags.NonPublic | BindingFlags.Instance)!;

    private static BankStatementLine Line(decimal amount, string description) => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        Date = Day,
        Description = description,
        Amount = amount
    };

    private static ImportLineRow OwnerRow(decimal amount, string description = "TRANSFER FROM OWNER")
    {
        var row = new ImportLineRow(Line(amount, description));
        row.ToggleOwnerMoneyCommand.Execute(null);
        return row;
    }

    private static async Task<BankStatementImportModalViewModel> ImportAsync(params ImportLineRow[] rows)
    {
        var vm = new BankStatementImportModalViewModel();
        foreach (var row in rows)
            vm.Rows.Add(row);
        await vm.ImportCommand.ExecuteAsync(null);
        return vm;
    }

    [Fact]
    public async Task OwnerMoneyRow_CreatesAnEntry_NotARevenue()
    {
        var row = new ImportLineRow(Line(300m, "TRANSFER FROM OWNER"));
        row.SetNewProduct("Widgets", null, "Sales", "Sales");
        row.SetNewCounterparty("Evan");
        row.ToggleOwnerMoneyCommand.Execute(null);

        await ImportAsync(row);

        var entry = Assert.Single(Company.OwnerMoney);
        Assert.Equal(OwnerMoneyDirection.In, entry.Direction);
        Assert.Equal(300m, entry.Amount);
        Assert.Equal(Day, entry.Date);
        Assert.Equal("TRANSFER FROM OWNER", entry.Description);
        Assert.Equal(Company.Settings.Localization.Currency, entry.Currency);
        Assert.Equal(ImportTracking.BankFile, entry.ImportSource);
        Assert.Empty(Company.Revenues);
        Assert.Empty(Company.Customers);
        Assert.Empty(Company.Products);
        Assert.Empty(Company.Settings.BankCategoryRules);
    }

    [Fact]
    public async Task OwnerMoneyRow_NeedsNoProductOrCustomer()
    {
        var vm = await ImportAsync(OwnerRow(300m));

        Assert.False(vm.HasValidationMessage);
        Assert.Single(Company.OwnerMoney);
    }

    [Fact]
    public async Task OwnerMoneyRow_NegativeAmount_IsMoneyOut()
    {
        await ImportAsync(OwnerRow(-120m, "OWNER DRAW"));

        var entry = Assert.Single(Company.OwnerMoney);
        Assert.Equal(OwnerMoneyDirection.Out, entry.Direction);
        Assert.Equal(120m, entry.Amount);
        Assert.Empty(Company.Expenses);
    }

    [Fact]
    public async Task UndoImport_RemovesOwnerMoneyEntries()
    {
        await ImportAsync(OwnerRow(300m), OwnerRow(-50m, "OWNER DRAW"));
        var entries = Company.OwnerMoney.ToList();
        Assert.Equal(2, entries.Count);

        Undo();

        Assert.Empty(Company.OwnerMoney);

        Redo();

        Assert.Equal(entries, Company.OwnerMoney);
    }

    [Fact]
    public void OwnerMoneyRow_IsLeftOutOfAiCategorizing()
    {
        var vm = new BankStatementImportModalViewModel();
        vm.Rows.Add(new ImportLineRow(Line(-40m, "FUEL")) { Index = 0 });
        var owner = OwnerRow(300m);
        owner.Index = 1;
        vm.Rows.Add(owner);

        var request = BankStatementImportModalViewModel.BuildCategorizationRequest(Company, vm.RowsToCategorize());

        Assert.Equal(0, Assert.Single(request.Lines).Index);
    }

    // An owner deposit already in the books is the same line, but a sale of the same amount and text is not.
    [Fact]
    public void OwnerMoneyRow_AlreadyInTheBooks_IsFlaggedOnlyAsOwnerMoney()
    {
        Company.OwnerMoney.Add(new OwnerMoneyEntry
        {
            Id = "OWN-00001", Date = Day, Direction = OwnerMoneyDirection.In, Amount = 300m, Description = "TRANSFER FROM OWNER"
        });
        var vm = new BankStatementImportModalViewModel();
        PopulateRows.Invoke(vm, [new List<BankStatementLine> { Line(300m, "TRANSFER FROM OWNER") }]);
        var row = vm.Rows[0];
        Assert.False(row.AlreadyImported);

        row.ToggleOwnerMoneyCommand.Execute(null);
        Assert.True(row.AlreadyImported);

        row.ToggleOwnerMoneyCommand.Execute(null);
        Assert.False(row.AlreadyImported);
    }

    [Fact]
    public async Task OwnerMoneyRow_SwitchedBack_KeepsItsPicks()
    {
        var row = new ImportLineRow(Line(300m, "CLIENT PAYMENT"));
        row.SetNewProduct("Consulting", null, "Services", "Services");
        row.SetNewCounterparty("Acme");

        row.ToggleOwnerMoneyCommand.Execute(null);
        row.ToggleOwnerMoneyCommand.Execute(null);
        await ImportAsync(row);

        Assert.Empty(Company.OwnerMoney);
        Assert.Single(Company.Revenues);
        Assert.Single(Company.Customers, c => c.Name == "Acme");
        Assert.Single(Company.Products, p => p.Name == "Consulting");
    }

    [Fact]
    public async Task OwnerMoneyRow_ZeroAmount_BlocksTheImport()
    {
        var row = OwnerRow(0m);

        var vm = await ImportAsync(row);

        Assert.Empty(Company.OwnerMoney);
        Assert.True(vm.HasValidationMessage);
        Assert.True(row.HasAmountError);
    }

    // Owner money is saved without a rate, so a company in another currency imports it even when no rate can be fetched.
    [Fact]
    public async Task OwnerMoneyRows_ImportWithoutWaitingForExchangeRates()
    {
        Company.Settings.Localization.Currency = "CAD";
        UseNoExchangeRates();
        RatesInstance.SetValue(null, new ExchangeRateService(new NoDiskPlatform(), new HttpClient(new NoRatesHandler())));

        await ImportAsync(OwnerRow(300m));

        Assert.Equal("CAD", Assert.Single(Company.OwnerMoney).Currency);
    }

    private static readonly PropertyInfo RatesInstance =
        typeof(ExchangeRateService).GetProperty(nameof(ExchangeRateService.Instance), BindingFlags.Public | BindingFlags.Static)!;

    private sealed class NoRatesHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{ "success": true, "base": "USD", "rates": {} }""", Encoding.UTF8, "application/json")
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
