using ArgoBooks.Core.Services;
using ArgoBooks.Services;
using ArgoBooks.ViewModels;
using Xunit;
using ArgoBooks.Core.Models.Common;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// Drives the real ReceiptsModalsViewModel bulk-create flow: an approved scanned receipt becomes an
/// expense plus a receipt row, and undo/redo add and remove both together.
/// </summary>
public class ReceiptsModalsViewModelTests : ModalViewModelTestBase
{
    private static BulkScanItem ApprovedExpenseItem(decimal total, DateTime? date = null) => new()
    {
        IsApproved = true,
        IsRevenueOverride = false,
        LineItemProductIds = [null],
        ScanResult = new ReceiptScanResult
        {
            TotalAmount = total,
            Subtotal = total,
            TaxAmount = 0m,
            SupplierName = "Acme",
            TransactionDate = date ?? new DateTime(2026, 3, 1),
            PaymentMethod = "Cash",
            LineItems =
            [
                new() { Description = "Item", Quantity = 1, UnitPrice = total }
            ]
        }
    };

    // With no exchange rate service, a JPY receipt has no exact-date rate and is saved pending
    // (Calculations.md Rule 4).
    private void UseCurrencyWithNoRate()
    {
        Company.Settings.Localization.Currency = "JPY";
        UseNoExchangeRates();
    }

    private static void CreateSuggestedSupplier(ReceiptsModalsViewModel vm, string name)
    {
        vm.SuggestedSupplierName = name;
        vm.CreateSuggestedSupplierCommand.Execute(null);
    }

    private static void CreateSuggestedProduct(ReceiptsModalsViewModel vm, string name)
    {
        var line = new ScannedLineItemViewModel
        {
            Description = name, Quantity = "1", UnitPrice = "5", TotalPrice = "5",
            ShowCreateProductSuggestion = true, SuggestedProductName = name
        };
        vm.LineItems.Add(line);
        vm.CreateSuggestedProductCommand.Execute(line);
    }

    private static void FillSingleScan(ReceiptsModalsViewModel vm, bool isRevenue)
    {
        vm.IsRevenue = isRevenue;
        vm.ExtractedDate = new DateTimeOffset(DateTime.Today);
        vm.ExtractedSubtotal = "50";
        vm.ExtractedTotal = "50";
        if (!isRevenue)
            vm.SelectedSupplier = new SupplierOption { Id = "SUP-001", Name = "Acme" };
        vm.LineItems.Add(new ScannedLineItemViewModel
        {
            Description = "Item", Quantity = "1", UnitPrice = "50", TotalPrice = "50",
            SelectedProduct = new ProductOption { Id = "PRD-001", Name = "Item" }
        });
    }

    [Fact]
    public async Task CreateApprovedReceipts_CreatesExpenseAndReceipt()
    {
        Company.Settings.Localization.Currency = "USD";
        var vm = new ReceiptsModalsViewModel();
        vm.BulkItems.Add(ApprovedExpenseItem(50m));

        await vm.CreateAllApprovedTransactionsCommand.ExecuteAsync(null);

        Assert.Equal(50m, Company.Expenses.Single().Total);
        Assert.Single(Company.Receipts);
    }

    [Fact]
    public async Task CreateApprovedReceipts_PaidByUpi_SavesUpi()
    {
        Company.Settings.Localization.Currency = "INR";
        Company.Settings.Company.Country = "India";
        var vm = new ReceiptsModalsViewModel();
        var item = ApprovedExpenseItem(1_450m);
        item.ScanResult!.PaymentMethod = "UPI";
        vm.BulkItems.Add(item);

        await vm.CreateAllApprovedTransactionsCommand.ExecuteAsync(null);

        Assert.Equal(Core.Enums.PaymentMethod.Upi, Company.Expenses.Single().PaymentMethod);
    }

    [Fact]
    public async Task CreateApprovedReceipts_UndoThenRedo_RestoresExpenseAndReceipt()
    {
        Company.Settings.Localization.Currency = "USD";
        var vm = new ReceiptsModalsViewModel();
        vm.BulkItems.Add(ApprovedExpenseItem(50m));
        await vm.CreateAllApprovedTransactionsCommand.ExecuteAsync(null);

        Undo();
        Assert.Empty(Company.Expenses);
        Assert.Empty(Company.Receipts);

        Redo();
        Assert.Equal(50m, Company.Expenses.Single().Total);
        Assert.Single(Company.Receipts);
    }

    [Fact]
    public void CloseBulkReview_WithoutSaving_RemovesEverythingTheReviewCreated()
    {
        Company.Settings.Localization.Currency = "USD";
        var vm = new ReceiptsModalsViewModel();
        vm.BulkItems.Add(ApprovedExpenseItem(50m));
        CreateSuggestedSupplier(vm, "Acme");
        CreateSuggestedSupplier(vm, "Globex");
        CreateSuggestedProduct(vm, "Onions");

        vm.CloseBulkReviewCommand.Execute(null);

        Assert.Empty(Company.Suppliers);
        Assert.Empty(Company.Products);
        Assert.Empty(Company.Categories);
    }

    [Fact]
    public async Task CreateApprovedReceipts_UndoRemovesCreatedEntities_RedoRestoresThem()
    {
        Company.Settings.Localization.Currency = "USD";
        var vm = new ReceiptsModalsViewModel();
        var item = ApprovedExpenseItem(50m);
        vm.BulkItems.Add(item);
        CreateSuggestedSupplier(vm, "Acme");
        CreateSuggestedProduct(vm, "Onions");
        item.SelectedSupplierId = Company.Suppliers.Single().Id;
        item.LineItemProductIds = [Company.Products.Single().Id];

        await vm.CreateAllApprovedTransactionsCommand.ExecuteAsync(null);
        Assert.Single(Company.Suppliers);
        Assert.Single(Company.Products);
        Assert.Single(Company.Categories);

        Undo();
        Assert.Empty(Company.Suppliers);
        Assert.Empty(Company.Products);
        Assert.Empty(Company.Categories);

        Redo();
        Assert.Single(Company.Suppliers);
        Assert.Single(Company.Products);
        Assert.Single(Company.Categories);
    }

    // Suggestions accepted while looking at a receipt that was then skipped aren't used by anything
    // saved, so saving leaves them out the same way closing without saving does.
    [Fact]
    public async Task CreateApprovedReceipts_LeavesOutWhatWasCreatedForSkippedReceipts()
    {
        Company.Settings.Localization.Currency = "USD";
        var vm = new ReceiptsModalsViewModel();
        var saved = ApprovedExpenseItem(50m);
        var skipped = ApprovedExpenseItem(20m);
        skipped.IsApproved = false;
        vm.BulkItems.Add(saved);
        vm.BulkItems.Add(skipped);

        CreateSuggestedSupplier(vm, "Acme");
        saved.SelectedSupplierId = Company.Suppliers.Single().Id;
        CreateSuggestedSupplier(vm, "Globex");
        CreateSuggestedProduct(vm, "Onions");

        await vm.CreateAllApprovedTransactionsCommand.ExecuteAsync(null);

        Assert.Equal("Acme", Company.Suppliers.Single().Name);
        Assert.Empty(Company.Products);
        Assert.Empty(Company.Categories);

        Undo();
        Assert.Empty(Company.Suppliers);

        Redo();
        Assert.Equal("Acme", Company.Suppliers.Single().Name);
        Assert.Empty(Company.Products);
    }

    // Scanned files often share a name (Scan.jpg, IMG_0001.jpg). Keyed by name, the second file's
    // preview overwrote the first one's.
    [Fact]
    public async Task ScanPreview_TwoFilesWithTheSameName_EachKeepsItsOwnPreview()
    {
        var sharedName = $"Scan_{Guid.NewGuid():N}.jpg";

        var first = Assert.Single(await ReceiptsModalsViewModel.RenderPreviewPagesAsync([1, 1, 1], sharedName, isPdf: false, "ScanPreview"));
        var second = Assert.Single(await ReceiptsModalsViewModel.RenderPreviewPagesAsync([2, 2, 2], sharedName, isPdf: false, "ScanPreview"));

        Assert.Equal(new byte[] { 1, 1, 1 }, await File.ReadAllBytesAsync(first));
        Assert.Equal(new byte[] { 2, 2, 2 }, await File.ReadAllBytesAsync(second));
    }

    [Fact]
    public async Task CreateApprovedReceipts_Pending_UndoDropsQueueEntry_RedoRestoresIt()
    {
        UseCurrencyWithNoRate();
        var vm = new ReceiptsModalsViewModel();
        vm.BulkItems.Add(ApprovedExpenseItem(50m, DateTime.Today));
        await vm.CreateAllApprovedTransactionsCommand.ExecuteAsync(null);
        var expense = Company.Expenses.Single();
        Assert.True(expense.IsPendingConversion);
        Assert.Equal(expense.Id, Assert.Single(Company.PendingConversions).TransactionId);

        Undo();
        Assert.Empty(Company.PendingConversions);

        Redo();
        Assert.Equal(expense.Id, Assert.Single(Company.PendingConversions).TransactionId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SingleScan_Pending_UndoDropsQueueEntry_RedoRestoresIt(bool isRevenue)
    {
        UseCurrencyWithNoRate();
        var vm = new ReceiptsModalsViewModel();
        FillSingleScan(vm, isRevenue);

        await vm.CreateTransactionCommand.ExecuteAsync(null);
        var id = isRevenue ? Company.Revenues.Single().Id : Company.Expenses.Single().Id;
        Assert.Equal(id, Assert.Single(Company.PendingConversions).TransactionId);

        Undo();
        Assert.Empty(Company.PendingConversions);

        Redo();
        Assert.Equal(id, Assert.Single(Company.PendingConversions).TransactionId);
    }

    /// <summary>Opens a scan in the review form, the way stepping through a bulk scan does.</summary>
    private static ReceiptsModalsViewModel ReviewScan(ReceiptScanResult scan)
    {
        var vm = new ReceiptsModalsViewModel();
        var item = new BulkScanItem { Status = BulkScanStatus.Succeeded, ScanResult = scan, HasAiSuggestionsRun = true };
        vm.BulkItems.Add(item);
        vm.NavigateToBulkItemByRefCommand.Execute(item);
        return vm;
    }

    private static ReceiptScanResult OneLineScan(string description, decimal quantity, decimal unitPrice, string? currency = null) => new()
    {
        IsSuccess = true,
        SupplierName = "Acme",
        TransactionDate = new DateTime(2026, 3, 1),
        Subtotal = quantity * unitPrice,
        TaxAmount = 0m,
        TotalAmount = quantity * unitPrice,
        CurrencyCode = currency,
        LineItems = [new ScannedLineItem { Description = description, Quantity = quantity, UnitPrice = unitPrice, TotalPrice = quantity * unitPrice }]
    };

    private static async Task SaveAsExpenseAsync(ReceiptsModalsViewModel vm)
    {
        vm.SelectedSupplier = new SupplierOption { Id = "SUP-001", Name = "Acme" };
        foreach (var line in vm.LineItems)
            line.SelectedProduct = new ProductOption { Id = "PRD-001", Name = line.Description };
        await vm.CreateTransactionCommand.ExecuteAsync(null);
    }

    [Theory]
    [InlineData(1.5, 60, 90)]
    [InlineData(0.5, 40, 20)]
    public async Task SingleScan_FractionalQuantity_SavesTheReceiptLineAmount(decimal quantity, decimal unitPrice, decimal lineTotal)
    {
        Company.Settings.Localization.Currency = "USD";
        var vm = ReviewScan(OneLineScan("Labour", quantity, unitPrice));

        await SaveAsExpenseAsync(vm);

        var line = Company.Expenses.Single().LineItems.Single();
        Assert.Equal(quantity, line.Quantity);
        Assert.Equal(lineTotal, line.Quantity * line.UnitPrice);
    }

    // A CAD company's EUR 120 hotel receipt is EUR 120, not CAD 120. With no exact-date rate it
    // saves pending in EUR and is queued to convert later (Calculations.md Rule 4).
    [Fact]
    public async Task SingleScan_DetectedForeignCurrency_SavesInThatCurrency()
    {
        Company.Settings.Localization.Currency = "CAD";
        UseNoExchangeRates();
        var vm = ReviewScan(OneLineScan("Hotel", 1, 120m, currency: "EUR"));

        await SaveAsExpenseAsync(vm);

        var expense = Company.Expenses.Single();
        Assert.Equal("EUR", expense.OriginalCurrency);
        Assert.Equal(120m, expense.Total);
        Assert.True(expense.IsPendingConversion);
        Assert.Equal("EUR", Assert.Single(Company.PendingConversions).OriginalCurrency);
    }

    [Fact]
    public async Task CreateApprovedReceipts_DetectedForeignCurrency_SavesInThatCurrency()
    {
        Company.Settings.Localization.Currency = "CAD";
        UseNoExchangeRates();
        var vm = new ReceiptsModalsViewModel();
        var item = ApprovedExpenseItem(120m);
        item.ScanResult!.CurrencyCode = "EUR";
        vm.BulkItems.Add(item);

        await vm.CreateAllApprovedTransactionsCommand.ExecuteAsync(null);

        var expense = Company.Expenses.Single();
        Assert.Equal("EUR", expense.OriginalCurrency);
        Assert.True(expense.IsPendingConversion);
        Assert.Equal("EUR", Assert.Single(Company.PendingConversions).OriginalCurrency);
    }

    // "$" is USD, CAD and AUD alike, so a scan that reads a CAD company's receipt as USD can't be
    // told apart from the company's own dollars. It stays in the company currency.
    [Fact]
    public async Task CreateApprovedReceipts_DetectedCurrencySharingTheCompanySymbol_KeepsCompanyCurrency()
    {
        Company.Settings.Localization.Currency = "CAD";
        UseNoExchangeRates();
        var vm = new ReceiptsModalsViewModel();
        var item = ApprovedExpenseItem(50m);
        item.ScanResult!.CurrencyCode = "USD";
        vm.BulkItems.Add(item);

        await vm.CreateAllApprovedTransactionsCommand.ExecuteAsync(null);

        Assert.Equal("CAD", Company.Expenses.Single().OriginalCurrency);
    }

    [Fact]
    public async Task SingleScan_CurrencyChangedInReview_SavesInTheChosenCurrency()
    {
        Company.Settings.Localization.Currency = "CAD";
        UseNoExchangeRates();
        var vm = ReviewScan(OneLineScan("Hotel", 1, 120m, currency: "EUR"));
        Assert.Equal(CurrencyInfo.GetByCode("EUR").DisplayString, vm.SelectedScanCurrency);

        vm.SelectedScanCurrency = CurrencyInfo.GetByCode("USD").DisplayString;
        await SaveAsExpenseAsync(vm);

        Assert.Equal("USD", Company.Expenses.Single().OriginalCurrency);
    }

    // The scan can't tell a CAD company's USD receipt from its own dollars, so the user picking USD
    // must stick while they step through the other receipts.
    [Fact]
    public async Task CreateApprovedReceipts_CurrencyChangedInReview_KeepsTheChoiceAcrossReceipts()
    {
        Company.Settings.Localization.Currency = "CAD";
        UseNoExchangeRates();
        var vm = new ReceiptsModalsViewModel();
        var first = ApprovedExpenseItem(50m);
        var second = ApprovedExpenseItem(60m);
        foreach (var item in new[] { first, second })
        {
            item.Status = BulkScanStatus.Succeeded;
            item.HasAiSuggestionsRun = true;
            vm.BulkItems.Add(item);
        }

        vm.NavigateToBulkItemByRefCommand.Execute(first);
        vm.SelectedScanCurrency = CurrencyInfo.GetByCode("USD").DisplayString;
        vm.NavigateToBulkItemByRefCommand.Execute(second);
        Assert.Equal(CurrencyInfo.GetByCode("CAD").DisplayString, vm.SelectedScanCurrency);
        vm.NavigateToBulkItemByRefCommand.Execute(first);
        Assert.Equal(CurrencyInfo.GetByCode("USD").DisplayString, vm.SelectedScanCurrency);

        await vm.CreateAllApprovedTransactionsCommand.ExecuteAsync(null);

        Assert.Equal(["USD", "CAD"], Company.Expenses.Select(e => e.OriginalCurrency));
    }

    private void UseCanadianCompany(string province)
    {
        Company.Settings.Localization.Currency = "USD";
        Company.Settings.Company.Country = "Canada";
        Company.Settings.Company.ProvinceState = province;
        Company.Settings.Company.SalesTaxRegistrations.Add(new ArgoBooks.Core.Models.SalesTax.TaxRegistration
        {
            Id = "REG-1", Country = "CA", AgencyId = "ca-cra", IsHome = true
        });
    }

    private static readonly ArgoBooks.Core.Services.SalesTax.SalesTaxRulesService CanadaRules =
        ArgoBooks.Tests.Services.SalesTax.SalesTaxTestRules.Service("CA");

    private static ReceiptScanResult TaxedScan(decimal subtotal, params ScannedTaxLine[] taxLines) => new()
    {
        IsSuccess = true,
        SupplierName = "Acme",
        TransactionDate = new DateTime(2027, 3, 15),
        Subtotal = subtotal,
        TaxAmount = taxLines.Sum(t => t.Amount),
        TaxLines = taxLines.ToList(),
        TotalAmount = subtotal + taxLines.Sum(t => t.Amount),
        LineItems = [new ScannedLineItem { Description = "Paper", Quantity = 1, UnitPrice = subtotal, TotalPrice = subtotal }]
    };

    [Fact]
    public async Task SingleScan_WithGstAndPstPrinted_SavesTheExpenseWithEachTax()
    {
        UseCanadianCompany("BC");
        var vm = new ReceiptsModalsViewModel(CanadaRules);
        var item = new BulkScanItem
        {
            Status = BulkScanStatus.Succeeded, HasAiSuggestionsRun = true,
            ScanResult = TaxedScan(100m, new ScannedTaxLine("GST", 5.00m, null), new ScannedTaxLine("PST", 7.00m, null))
        };
        vm.BulkItems.Add(item);
        vm.NavigateToBulkItemByRefCommand.Execute(item);

        await SaveAsExpenseAsync(vm);

        var expense = Company.Expenses.Single();
        Assert.Equal("CA:gst-pst-bc", expense.TaxCodeId);
        Assert.Equal([5.00m, 7.00m], expense.TaxParts.Select(p => p.Amount));
        Assert.Equal(12.00m, expense.TaxAmount);
        Assert.Equal(112.00m, expense.Total);
        Assert.False(expense.PricesIncludeTax);
    }

    [Fact]
    public async Task CreateApprovedReceipts_WithTpsAndTvqPrinted_SavesTheGstPlusQstCode()
    {
        UseCanadianCompany("QC");
        var vm = new ReceiptsModalsViewModel(CanadaRules);
        var item = ApprovedExpenseItem(57.49m, new DateTime(2027, 3, 15));
        item.ScanResult = TaxedScan(50m, new ScannedTaxLine("TPS", 2.50m, 5m), new ScannedTaxLine("TVQ", 4.99m, 9.975m));
        vm.BulkItems.Add(item);

        await vm.CreateAllApprovedTransactionsCommand.ExecuteAsync(null);

        var expense = Company.Expenses.Single();
        Assert.Equal("CA:gst-qst", expense.TaxCodeId);
        Assert.Equal([2.50m, 4.99m], expense.TaxParts.Select(p => p.Amount));
        Assert.Equal(7.49m, expense.TaxAmount);
        Assert.Equal(57.49m, expense.Total);
    }

    [Fact]
    public async Task CreateApprovedReceipts_UndoTakesAwayTheNoTaxCodeTheScanMade_RedoPutsItBack()
    {
        Company.Settings.Localization.Currency = "CAD";
        Company.Settings.Company.Country = "Canada";
        Company.Settings.Company.ProvinceState = "Ontario";
        Company.Settings.Company.SalesTaxRegistrations.Add(new ArgoBooks.Core.Models.SalesTax.TaxRegistration { Id = "REG-1", Country = "CA", AgencyId = "custom:CA", IsHome = true });
        Company.TaxCodes.Add(new ArgoBooks.Core.Models.SalesTax.TaxCode
        {
            Id = "custom:ca-13", Name = "Sales tax 13%", Treatment = ArgoBooks.Core.Models.SalesTax.TaxTreatment.Standard, Country = "CA", IsDefault = true,
            Parts = [new ArgoBooks.Core.Models.SalesTax.TaxCodePart { Id = ArgoBooks.Core.Models.SalesTax.TaxCodePart.NewId(), AgencyId = "custom:CA", Name = "Sales tax", Percent = 13m }]
        });
        var vm = new ReceiptsModalsViewModel(ArgoBooks.Tests.Services.SalesTax.SalesTaxTestRules.Service());
        vm.BulkItems.Add(ApprovedExpenseItem(50m));
        await vm.CreateAllApprovedTransactionsCommand.ExecuteAsync(null);
        string noTax = ArgoBooks.Core.Services.SalesTax.TaxCodeChooser.CustomNoTaxId;
        Assert.Equal(noTax, Company.Expenses.Single().TaxCodeId);

        Undo();
        Assert.DoesNotContain(Company.TaxCodes, c => c.Id == noTax);
        Assert.Contains(Company.TaxCodes, c => c.Id == "custom:ca-13");

        Redo();
        Assert.Equal(noTax, Company.Expenses.Single().TaxCodeId);
        Assert.Contains(Company.TaxCodes, c => c.Id == noTax);
    }
}
