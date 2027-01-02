using System.Net;
using System.Reflection;
using System.Text;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The expense window's TDS card (design T1), where Shree Ganesh Interiors' December bill of ₹38,000 takes ₹630.</summary>
public class ExpenseTdsTests : ModalViewModelTestBase
{
    private const string Ganesh = "SUP-006";

    private static readonly PropertyInfo RatesInstance =
        typeof(ExchangeRateService).GetProperty(nameof(ExchangeRateService.Instance), BindingFlags.Public | BindingFlags.Static)!;

    public ExpenseTdsTests()
    {
        UseNoExchangeRates(); // This puts the shared rate service back after the test.
        RatesInstance.SetValue(null, new ExchangeRateService(new NoDiskPlatform(), new HttpClient(new RupeeHandler())));
        var company = Company.Settings.Company;
        company.Country = "India";
        company.ProvinceState = "MH";
        company.BusinessType = CompanyInfo.SoleProprietorship;
        company.India = new CompanyIndia { Pan = "AKXPD4821M", Tan = "PNED12345F", TurnoverLastYear = 2_40_00_000m };
        Company.Settings.Localization.Currency = "INR";
        Company.Settings.Localization.DateFormat = "DD/MM/YYYY";
        Company.Suppliers.Add(new Supplier
        {
            Id = Ganesh,
            Name = "Shree Ganesh Interiors",
            India = new SupplierIndia { Pan = "AWZPS7711K", DeductTds = true, TdsPayment = TdsPayment.ContractWork }
        });
        Company.Suppliers.Add(new Supplier { Id = "SUP-001", Name = "Gujarat Furniture Works" });
        Company.Products.Add(new Product { Id = "PRD-001", Name = "Carpentry and fitting", CostPrice = 38_000m });
        Company.InvalidateLookupCaches();
        AddBill("PUR-001", new DateTime(2026, 10, 18), 45_000m);
        AddBill("PUR-002", new DateTime(2026, 11, 25), 25_000m);
    }

    private void AddBill(string id, DateTime date, decimal amount)
    {
        var bill = new Expense
        {
            Id = id, Date = date, DueDate = date.AddDays(30), SupplierId = Ganesh, Amount = amount, Total = amount,
            OriginalCurrency = "INR", CreatedAt = date,
            LineItems = [new LineItem { ProductId = "PRD-001", Description = "Carpentry and fitting", Quantity = 1, UnitPrice = amount }]
        };
        bill.Tds = SupplierTds.DeductionFor(Company, bill);
        Company.Expenses.Add(bill);
    }

    private ExpenseModalsViewModel DecemberBill(string supplierId = Ganesh, decimal amount = 38_000m)
    {
        var vm = new ExpenseModalsViewModel();
        vm.OpenAddModal();
        vm.ModalDate = new DateTimeOffset(new DateTime(2026, 12, 22));
        vm.SelectedSupplier = vm.SupplierOptions.First(s => s.Id == supplierId);
        vm.ModalBillPaid = false;
        var line = vm.LineItems.First();
        line.SelectedProduct = vm.ProductOptions.First(p => p.Id == "PRD-001");
        line.Quantity = 1;
        line.UnitPrice = amount;
        return vm;
    }

    [Fact]
    public void DecembersBill_ShowsTheCardAsDesigned()
    {
        var card = DecemberBill().TdsCard;

        Assert.True(card.IsShown);
        Assert.True(card.TakesTds);
        Assert.Equal("Contract work (was section 194C) · 1%, individual", card.TdsBillKind);
        Assert.Equal("38,000.00", card.TdsThisBill);
        Assert.Equal("over ₹30,000", card.TdsThisBillLimit);
        Assert.Equal("This year with this supplier", card.TdsPeriodLabel);
        Assert.Equal("1,08,000.00", card.TdsThisYear);
        Assert.Equal("over ₹1,00,000", card.TdsThisYearLimit);
        Assert.Equal("380.00", card.TdsOnThisBill);
        Assert.True(card.HasEarlierBills);
        Assert.Equal("250.00", card.TdsOnEarlierBills);
        Assert.Equal("bill of 25/11/2026 (₹25,000), now over the yearly limit", card.TdsEarlierBillNote);
        Assert.Equal("630.00", card.TdsToTake);
        Assert.Equal("37,370.00", card.TdsPaySupplier);
        Assert.Equal($"Pay the ₹630 to the government by {new DateTime(2027, 1, 7):d MMMM yyyy}.", card.TdsDepositNote);
        Assert.Null(card.NoTdsLine);
    }

    [Fact]
    public void UnderBothLimits_TheCardShowsOneLine()
    {
        var card = DecemberBill(amount: 20_000m).TdsCard;

        Assert.True(card.IsShown);
        Assert.False(card.TakesTds);
        Assert.Equal("No TDS yet. This year with this supplier: ₹90,000 of ₹1,00,000.", card.NoTdsLine);
        Assert.False(card.ShowDepositNote);
    }

    [Fact]
    public void ASupplierWithoutTds_HasNoCard_AndTheBillKeepsNoTds()
    {
        var vm = DecemberBill(supplierId: "SUP-001");

        Assert.False(vm.TdsCard.IsShown);
    }

    [Fact]
    public async Task Saving_KeepsTheTdsOnTheBill_AndEditingShowsTheSameCard()
    {
        var vm = DecemberBill();
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        var december = Company.Expenses.Single(e => e.Date == new DateTime(2026, 12, 22));
        Assert.Equal(630m, december.Tds!.Total);
        Assert.Equal(380m, december.Tds.OnThisBill);
        Assert.Equal("PUR-002", december.Tds.Rows.Single(r => r.EarlierBillId != null).EarlierBillId);
        Assert.False(vm.TdsCard.IsShown);

        vm.OpenEditModal(new ExpenseDisplayItem { Id = december.Id });
        Assert.Equal("630.00", vm.TdsCard.TdsToTake);
        Assert.Equal("1,08,000.00", vm.TdsCard.TdsThisYear);
    }

    [Fact]
    public async Task EditingTheAmount_WorksTheTdsOutAgain_AndUndoPutsItBack()
    {
        var vm = DecemberBill();
        await vm.SaveTransactionCommand.ExecuteAsync(null);
        var december = Company.Expenses.Single(e => e.Date == new DateTime(2026, 12, 22));

        vm.OpenEditModal(new ExpenseDisplayItem { Id = december.Id });
        vm.LineItems.First().UnitPrice = 28_000m;
        Assert.Equal("No TDS yet. This year with this supplier: ₹98,000 of ₹1,00,000.", vm.TdsCard.NoTdsLine);
        await vm.SaveTransactionCommand.ExecuteAsync(null);
        Assert.Equal(0m, december.Tds!.Total);

        Undo();
        Assert.Equal(630m, december.Tds!.Total);
        Redo();
        Assert.Equal(0m, december.Tds!.Total);
    }

    [Fact]
    public async Task ABillEnteredLate_TakesTheTdsALaterUnpaidBillNowOwes_InTheSameUndoStep()
    {
        AddBill("PUR-003", new DateTime(2026, 12, 10), 20_000m);
        var december = Company.Expenses.Single(e => e.Id == "PUR-003");
        Assert.Empty(december.Tds!.Rows);

        var vm = DecemberBill(amount: 15_000m);
        vm.ModalDate = new DateTimeOffset(new DateTime(2026, 11, 30));
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        // With 30 November's ₹15,000 the year passes ₹1,00,000 on 10 December, which catches up 25 and 30 November at 1%.
        Assert.Equal(200m, december.Tds!.OnThisBill);
        Assert.Equal(400m, december.Tds.OnEarlierBills);
        Undo();
        Assert.Empty(december.Tds!.Rows);
        Redo();
        Assert.Equal(600m, december.Tds!.Total);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ABillEnteredLate_LeavesALaterBillThatIsPaidOrInAFiledQuarter(bool paid)
    {
        AddBill("PUR-003", paid ? new DateTime(2026, 12, 10) : new DateTime(2027, 1, 10), 20_000m);
        var later = Company.Expenses.Single(e => e.Id == "PUR-003");
        if (paid)
            later.PaidDate = new DateTime(2026, 12, 12);
        else
            SupplierTdsBook.MarkFiled(Company, 2026, ArgoBooks.Core.Services.Tds.TdsQuarter.Q4, new DateTime(2027, 4, 20), "123456789012345");

        var vm = DecemberBill(amount: 15_000m);
        vm.ModalDate = new DateTimeOffset(new DateTime(2026, 11, 30));
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        Assert.Empty(later.Tds!.Rows);
    }

    private async Task<Expense> SavedDecemberBill()
    {
        await DecemberBill().SaveTransactionCommand.ExecuteAsync(null);
        var december = Company.Expenses.Single(e => e.Date == new DateTime(2026, 12, 22));
        Assert.Equal(250m, december.Tds!.OnEarlierBills);
        return december;
    }

    // Without 25 November's ₹25,000 the year is ₹83,000, so December's ₹38,000 takes TDS only on itself, being over the ₹30,000 bill limit.
    private void AssertDecemberLosesTheCatchUp_AndUndoPutsItBack(Expense december)
    {
        Assert.Equal(0m, december.Tds!.OnEarlierBills);
        Assert.Equal(380m, december.Tds.Total);
        Undo();
        Assert.Equal(250m, december.Tds!.OnEarlierBills);
        Assert.Equal(630m, december.Tds.Total);
        Redo();
        Assert.Equal(380m, december.Tds!.Total);
    }

    [Fact]
    public async Task DeletingAnEarlierBill_TakesItsCatchUpOffTheLaterBill_InTheSameUndoStep()
    {
        var december = await SavedDecemberBill();

        new ExpenseModalsViewModel().DeleteExpense("PUR-002");

        AssertDecemberLosesTheCatchUp_AndUndoPutsItBack(december);
    }

    [Fact]
    public async Task DeletingAnEarlierBillWithOthers_TakesItsCatchUpOffTheLaterBill_InTheSameUndoStep()
    {
        var december = await SavedDecemberBill();

        new ExpenseModalsViewModel().DeleteMany(["PUR-002"]);

        AssertDecemberLosesTheCatchUp_AndUndoPutsItBack(december);
    }

    [Theory]
    [InlineData("SUP-001", 2026, 11, 25)]
    [InlineData(Ganesh, 2027, 4, 10)]
    public async Task MovingAnEarlierBillToAnotherSupplierOrYear_TakesItsCatchUpOffTheLaterBill(string supplierId, int year, int month, int day)
    {
        var december = await SavedDecemberBill();

        var vm = new ExpenseModalsViewModel();
        vm.OpenEditModal(new ExpenseDisplayItem { Id = "PUR-002" });
        vm.SelectedSupplier = vm.SupplierOptions.First(s => s.Id == supplierId);
        vm.ModalDate = new DateTimeOffset(new DateTime(year, month, day));
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        AssertDecemberLosesTheCatchUp_AndUndoPutsItBack(december);
    }

    [Fact]
    public async Task GivingAnEarlierBillAnotherSupplierWithOthers_TakesItsCatchUpOffTheLaterBill()
    {
        var december = await SavedDecemberBill();
        var moved = Company.Expenses.Single(e => e.Id == "PUR-002");

        new ExpenseModalsViewModel().SetCounterparty(["PUR-002"], "SUP-001");

        Assert.Null(moved.Tds);
        AssertDecemberLosesTheCatchUp_AndUndoPutsItBack(december);
        Undo();
        Assert.NotNull(moved.Tds);
    }

    [Fact]
    public async Task MovingTheBillThatCaughtUpPastALaterOne_TakesTdsOnEveryBillOnce()
    {
        var december = await SavedDecemberBill();
        AddBill("PUR-004", new DateTime(2027, 1, 15), 10_000m);

        var vm = new ExpenseModalsViewModel();
        vm.OpenEditModal(new ExpenseDisplayItem { Id = december.Id });
        vm.ModalDate = new DateTimeOffset(new DateTime(2027, 2, 1));
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        // The year is ₹1,18,000 whichever bill passes the limit, so each bill's whole amount is taxed once, on itself or on a later bill.
        var taxed = Company.Expenses
            .SelectMany(e => (e.Tds?.Rows ?? []).Select(r => (Bill: r.EarlierBillId ?? e.Id, r.Base)))
            .GroupBy(t => t.Bill).ToDictionary(g => g.Key, g => g.Sum(t => t.Base));
        Assert.Equal(Company.Expenses.ToDictionary(e => e.Id, e => e.Amount), taxed);
        Assert.Equal(1_180m, Company.Expenses.Sum(e => e.Tds?.Total ?? 0m));
    }

    [Fact]
    public async Task ABankLineForTheNetAmount_IsOfferedTheBill()
    {
        var vm = DecemberBill();
        await vm.SaveTransactionCommand.ExecuteAsync(null);
        var december = Company.Expenses.Single(e => e.Date == new DateTime(2026, 12, 22));
        var line = new BankStatementLine
        {
            Id = "LINE-1", Date = new DateTime(2027, 1, 20), Amount = -37_370m, Description = "SHREE GANESH INTERIORS", MatchStatus = BankLineMatchStatus.Unmatched
        };

        var result = new BankMatchingService().MatchDeterministic([line], Company, new BankMatchingOptions());

        var offered = line.MatchedRecordId ?? result.CandidatesByLineId.GetValueOrDefault(line.Id)?.FirstOrDefault()?.RecordId;
        Assert.Equal(december.Id, offered);
    }

    private sealed class RupeeHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{ "success": true, "base": "USD", "rates": { "INR": 85 } }""", Encoding.UTF8, "application/json")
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
