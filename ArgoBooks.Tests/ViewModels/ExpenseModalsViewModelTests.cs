using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Inventory;
using ArgoBooks.Core.Services;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// Drives the real ExpenseModalsViewModel add/edit/undo/redo flows. The edit round-trip specifically
/// guards the regression where redo re-read live (reset) ViewModel fields and wrote a $0 amount with
/// blank notes; capture/restore must round-trip the edited values exactly.
/// </summary>
public class ExpenseModalsViewModelTests : ModalViewModelTestBase
{
    /// <summary>Stands in for the file picker, which the real Attach/Change button opens.</summary>
    private sealed class ReceiptPickingExpenseVm : ExpenseModalsViewModel
    {
        public void PickReceiptFile(string path) =>
            Attachments.Add(new TransactionAttachment(null, Path.GetFileName(path), path));

        /// <summary>What the real Attach button does with the file the picker returns.</summary>
        public Task<bool> AttachPickedFile(string path) => AddPickedFileAsync(path);

        /// <summary>Taking a document off the list, which the real form does with the X beside it.</summary>
        public void DropAttachments() => Attachments.Clear();
    }

    private static string TempReceiptFile(string name, byte[] bytes)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ArgoBooksTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private ReceiptPickingExpenseVm NewExpenseVmWithProduct()
    {
        Company.Settings.Localization.Currency = "USD";
        Company.Products.Add(new Product { Id = "P1", Name = "Widget", UnitPrice = 100m, CostPrice = 100m });
        var vm = new ReceiptPickingExpenseVm();
        vm.OpenAddModal(); // loads product options and seeds one empty line item
        return vm;
    }

    private void FillLineItem(ExpenseModalsViewModel vm, decimal unitPrice)
    {
        var line = vm.LineItems.First();
        line.SelectedProduct = vm.ProductOptions.First(p => p.Id == "P1");
        line.Quantity = 1;
        line.UnitPrice = unitPrice;
    }

    // An online-only cloud file, or a phone or network drive that dropped, is gone by the time
    // the expense is saved. Attaching it anyway left a receipt with nothing in it.
    [Fact]
    public async Task AddExpense_WithAReceiptFileThatHasGone_AttachesNoReceipt()
    {
        var vm = NewExpenseVmWithProduct();
        FillLineItem(vm, 100m);
        vm.PickReceiptFile(Path.Combine(Path.GetTempPath(), "ArgoBooksTests", Guid.NewGuid().ToString("N"), "gone.pdf"));

        await vm.SaveTransactionCommand.ExecuteAsync(null);

        Assert.Null(Assert.Single(Company.Expenses).ReceiptId);
        Assert.Empty(Company.Receipts);
    }

    [Fact]
    public void PickingAProduct_FillsAnEmptySupplierBoxWithItsSupplier()
    {
        Company.Suppliers.Add(new Supplier { Id = "S1", Name = "Mill & Co" });
        Company.Products.Add(new Product { Id = "P2", Name = "Flour", CostPrice = 20m, SupplierId = "S1" });
        var vm = new ExpenseModalsViewModel();
        vm.OpenAddModal();

        vm.LineItems.First().SelectedProduct = vm.ProductOptions.First(p => p.Id == "P2");

        Assert.Equal("S1", vm.SelectedSupplier?.Id);
    }

    [Fact]
    public async Task AddExpense_CreatesExpenseWithAmountAndNotes()
    {
        var vm = NewExpenseVmWithProduct();
        FillLineItem(vm, 100m);
        vm.ModalNotes = "first";
        vm.ModalDate = new DateTimeOffset(new DateTime(2026, 3, 1), TimeSpan.Zero);

        await vm.SaveTransactionCommand.ExecuteAsync(null);

        var expense = Assert.Single(Company.Expenses);
        Assert.Equal(100m, expense.Total);
        Assert.Equal("first", expense.Notes);
    }

    [Fact]
    public async Task AddExpense_UndoThenRedo_RestoresExpenseIntact()
    {
        var vm = NewExpenseVmWithProduct();
        FillLineItem(vm, 100m);
        vm.ModalNotes = "first";
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        Undo();
        Assert.Empty(Company.Expenses);

        Redo();
        var restored = Assert.Single(Company.Expenses);
        Assert.Equal(100m, restored.Total);
        Assert.Equal("first", restored.Notes);
    }

    [Fact]
    public async Task EditExpense_UndoThenRedo_KeepsEditedAmountAndNotes()
    {
        // Add a $100 expense noted "first".
        var vm = NewExpenseVmWithProduct();
        FillLineItem(vm, 100m);
        vm.ModalNotes = "first";
        await vm.SaveTransactionCommand.ExecuteAsync(null);
        var expenseId = Company.Expenses.Single().Id;

        // Edit it to $250 noted "second".
        vm.OpenEditModal(new ExpenseDisplayItem { Id = expenseId });
        vm.LineItems.First().UnitPrice = 250m;
        vm.ModalNotes = "second";
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        var edited = Company.Expenses.Single();
        Assert.Equal(250m, edited.Total);
        Assert.Equal("second", edited.Notes);

        // Undo returns to the original values.
        Undo();
        var reverted = Company.Expenses.Single();
        Assert.Equal(100m, reverted.Total);
        Assert.Equal("first", reverted.Notes);

        // Redo must restore the EDITED values, not zero them out (the regression this guards).
        Redo();
        var redone = Company.Expenses.Single();
        Assert.Equal(250m, redone.Total);
        Assert.Equal("second", redone.Notes);
    }

    private InventoryItem TrackStock(int inStock)
    {
        Company.Products.Single(p => p.Id == "P1").TrackInventory = true;
        var item = new InventoryItem { Id = "INV-1", ProductId = "P1", InStock = inStock };
        Company.Inventory.Add(item);
        return item;
    }

    private decimal LedgerNet() => Company.StockAdjustments.Sum(InventoryValuationService.SignedDelta);

    [Fact]
    public async Task DeleteExpense_ReversesStock_UndoReappliesIt_RedoReversesAgain()
    {
        var vm = NewExpenseVmWithProduct();
        var stock = TrackStock(10);
        FillLineItem(vm, 100m);
        vm.LineItems.First().Quantity = 5;
        await vm.SaveTransactionCommand.ExecuteAsync(null);
        Assert.Equal(15, stock.InStock);

        vm.DeleteExpense(Company.Expenses.Single().Id);
        Assert.Empty(Company.Expenses);
        Assert.Equal(10, stock.InStock);
        Assert.Equal(0, LedgerNet());

        Undo();
        Assert.Single(Company.Expenses);
        Assert.Equal(15, stock.InStock);
        Assert.Equal(5, LedgerNet());

        Redo();
        Assert.Empty(Company.Expenses);
        Assert.Equal(10, stock.InStock);
        Assert.Equal(0, LedgerNet());
    }

    [Fact]
    public async Task AddExpense_SameProductOnTwoLines_UndoRestoresOriginalStock()
    {
        var vm = NewExpenseVmWithProduct();
        var stock = TrackStock(10);
        FillLineItem(vm, 100m);
        vm.LineItems.First().Quantity = 5;
        vm.AddLineItemCommand.Execute(null);
        var second = vm.LineItems.Last();
        second.SelectedProduct = vm.ProductOptions.First(p => p.Id == "P1");
        second.Quantity = 5;
        second.UnitPrice = 100m;
        await vm.SaveTransactionCommand.ExecuteAsync(null);
        Assert.Equal(20, stock.InStock);

        Undo();
        Assert.Equal(10, stock.InStock);
        Assert.Empty(Company.StockAdjustments);
    }

    [Fact]
    public async Task EditExpense_ChangeReceipt_ReplacesItAndUndoRedoSwapsIt()
    {
        var vm = NewExpenseVmWithProduct();
        FillLineItem(vm, 100m);
        vm.PickReceiptFile(TempReceiptFile("first.png", [1, 2, 3]));
        await vm.SaveTransactionCommand.ExecuteAsync(null);
        var expense = Company.Expenses.Single();
        var oldReceipt = Company.Receipts.Single();

        vm.OpenEditModal(new ExpenseDisplayItem { Id = expense.Id });
        vm.DropAttachments();
        vm.PickReceiptFile(TempReceiptFile("second.png", [4, 5, 6]));
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        var newReceipt = Assert.Single(Company.Receipts);
        Assert.Equal("second.png", newReceipt.FileName);
        Assert.Equal(newReceipt.Id, expense.ReceiptId);

        Undo();
        Assert.Same(oldReceipt, Assert.Single(Company.Receipts));
        Assert.Equal(oldReceipt.Id, expense.ReceiptId);

        Redo();
        Assert.Same(newReceipt, Assert.Single(Company.Receipts));
        Assert.Equal(newReceipt.Id, expense.ReceiptId);
    }

    /// <summary>A file moved or deleted after it was picked is still the receipt the record is saved with.</summary>
    [Fact]
    public async Task AReceiptMovedAfterItWasPicked_IsStillSavedWithTheExpense()
    {
        var vm = NewExpenseVmWithProduct();
        FillLineItem(vm, 100m);
        var path = TempReceiptFile("receipt.png", [7, 8, 9]);
        Assert.True(await vm.AttachPickedFile(path));
        File.Delete(path);

        await vm.SaveTransactionCommand.ExecuteAsync(null);

        var receipt = Assert.Single(Company.Receipts);
        Assert.Equal(Convert.ToBase64String([7, 8, 9]), receipt.FileData);
        Assert.Equal(3, receipt.FileSize);
        Assert.Equal(receipt.Id, Company.Expenses.Single().ReceiptId);
    }

    /// <summary>
    /// Discarding closes the form through the same reset the save does, and a document picked but
    /// never saved has to go with everything else rather than turn up on the next one.
    /// </summary>
    [Fact]
    public void ClosingTheForm_DropsDocumentsThatWereNeverSaved()
    {
        var vm = NewExpenseVmWithProduct();
        FillLineItem(vm, 100m);
        vm.PickReceiptFile(TempReceiptFile("picked.png", [1, 2, 3]));

        vm.CloseAddEditModalCommand.Execute(null);

        Assert.Empty(vm.Attachments);
        Assert.False(vm.HasReceipt);
        Assert.Empty(Company.Receipts);
    }

    /// <summary>
    /// A discount larger than the lines would file a negative amount against the month, which the
    /// table then had to show as something. Saving stops instead and says why.
    /// </summary>
    [Fact]
    public async Task ADiscountLargerThanTheLines_IsRefused()
    {
        var vm = NewExpenseVmWithProduct();
        FillLineItem(vm, 100m);
        vm.ModalDiscount = 500m;

        await vm.SaveTransactionCommand.ExecuteAsync(null);

        Assert.Empty(Company.Expenses);
        Assert.True(vm.HasValidationMessage);
        Assert.True(vm.IsAddEditModalOpen);
    }

    [Fact]
    public async Task ADiscountEqualToTheLines_IsAllowed()
    {
        var vm = NewExpenseVmWithProduct();
        FillLineItem(vm, 100m);
        vm.ModalDiscount = 100m;

        await vm.SaveTransactionCommand.ExecuteAsync(null);

        var expense = Assert.Single(Company.Expenses);
        Assert.Equal(0m, expense.Total);
    }

    [Fact]
    public async Task AddExpense_WithTwoDocuments_KeepsBoth()
    {
        var vm = NewExpenseVmWithProduct();
        FillLineItem(vm, 100m);
        vm.PickReceiptFile(TempReceiptFile("booking-report.pdf", [1, 2, 3]));
        vm.PickReceiptFile(TempReceiptFile("bank-advice.pdf", [4, 5, 6]));

        await vm.SaveTransactionCommand.ExecuteAsync(null);

        var expense = Company.Expenses.Single();
        Assert.Equal(2, Company.Receipts.Count);
        Assert.All(Company.Receipts, r => Assert.Equal(expense.Id, r.TransactionId));

        // What the rest of the app reads when it wants one document.
        Assert.Equal(Company.Receipts[0].Id, expense.ReceiptId);
    }

    /// <summary>
    /// The receipts page lists a document by its record's amount, supplier and date, and filters and
    /// sorts on them. A document attached before an edit would otherwise keep the old figures and
    /// show the wrong amount beside the record it belongs to.
    /// </summary>
    [Fact]
    public async Task EditingAnExpenseAmount_CarriesItOntoDocumentsAlreadyAttached()
    {
        var vm = NewExpenseVmWithProduct();
        FillLineItem(vm, 100m);
        vm.PickReceiptFile(TempReceiptFile("booking-report.pdf", [1, 2, 3]));
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        var expense = Company.Expenses.Single();
        Assert.Equal(100m, Company.Receipts.Single().Amount);

        vm.OpenEditModal(new ExpenseDisplayItem { Id = expense.Id });
        FillLineItem(vm, 250m);
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        Assert.Equal(expense.Total, Company.Receipts.Single().Amount);
        Assert.Equal(250m, Company.Receipts.Single().Amount);
    }

    /// <summary>
    /// Undo puts the record's old amount back, so the documents on it have to come back too, or the
    /// receipts page keeps showing the amount of an edit that no longer exists.
    /// </summary>
    [Fact]
    public async Task UndoingAnAmountEdit_TakesTheDocumentsBackWithIt()
    {
        var vm = NewExpenseVmWithProduct();
        FillLineItem(vm, 100m);
        vm.PickReceiptFile(TempReceiptFile("booking-report.pdf", [1, 2, 3]));
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        var expense = Company.Expenses.Single();
        vm.OpenEditModal(new ExpenseDisplayItem { Id = expense.Id });
        FillLineItem(vm, 250m);
        await vm.SaveTransactionCommand.ExecuteAsync(null);
        Assert.Equal(250m, Company.Receipts.Single().Amount);

        App.UndoRedoManager.Undo();
        Assert.Equal(100m, Company.Receipts.Single().Amount);

        App.UndoRedoManager.Redo();
        Assert.Equal(250m, Company.Receipts.Single().Amount);
    }

    [Fact]
    public async Task EditExpense_AddingASecondDocument_LeavesTheFirstAlone()
    {
        var vm = NewExpenseVmWithProduct();
        FillLineItem(vm, 100m);
        vm.PickReceiptFile(TempReceiptFile("first.png", [1, 2, 3]));
        await vm.SaveTransactionCommand.ExecuteAsync(null);
        var expense = Company.Expenses.Single();
        var first = Company.Receipts.Single();

        vm.OpenEditModal(new ExpenseDisplayItem { Id = expense.Id });
        vm.PickReceiptFile(TempReceiptFile("second.png", [4, 5, 6]));
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        Assert.Equal(2, Company.Receipts.Count);
        Assert.Same(first, Company.Receipts[0]);
        Assert.Equal(first.Id, expense.ReceiptId);

        Undo();
        Assert.Same(first, Assert.Single(Company.Receipts));
    }

    [Fact]
    public async Task DeletingAnExpense_TakesEveryDocumentWithIt()
    {
        var vm = NewExpenseVmWithProduct();
        FillLineItem(vm, 100m);
        vm.PickReceiptFile(TempReceiptFile("one.png", [1]));
        vm.PickReceiptFile(TempReceiptFile("two.png", [2]));
        await vm.SaveTransactionCommand.ExecuteAsync(null);
        var expense = Company.Expenses.Single();

        vm.DeleteExpense(expense.Id);

        Assert.Empty(Company.Receipts);

        Undo();
        Assert.Equal(2, Company.Receipts.Count);
    }

    [Fact]
    public async Task EditExpense_ReceiptLeftAlone_KeepsTheSameReceipt()
    {
        var vm = NewExpenseVmWithProduct();
        FillLineItem(vm, 100m);
        vm.PickReceiptFile(TempReceiptFile("first.png", [1, 2, 3]));
        await vm.SaveTransactionCommand.ExecuteAsync(null);
        var expense = Company.Expenses.Single();
        var receipt = Company.Receipts.Single();

        vm.OpenEditModal(new ExpenseDisplayItem { Id = expense.Id });
        vm.ModalNotes = "second";
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        Assert.Same(receipt, Assert.Single(Company.Receipts));
        Assert.Equal(receipt.Id, expense.ReceiptId);
    }

    [Fact]
    public async Task EditingTheYearsOfAnAssetExpense_KeepsOneAsset()
    {
        var vm = NewExpenseVmWithProduct();
        FillLineItem(vm, 1000m);
        vm.ModalIsAsset = true;
        vm.ModalAssetUsefulLife = 5;
        await vm.SaveTransactionCommand.ExecuteAsync(null);
        var expenseId = Company.Expenses.Single().Id;
        Assert.Single(Company.Assets);

        vm.OpenEditModal(new ExpenseDisplayItem { Id = expenseId });
        vm.ModalAssetUsefulLife = 7;
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        Assert.Equal(7, Assert.Single(Company.Assets).UsefulLifeYears);
    }

    [Fact]
    public async Task DeletingAnAssetExpense_RemovesItsAsset()
    {
        var vm = NewExpenseVmWithProduct();
        FillLineItem(vm, 1000m);
        vm.ModalIsAsset = true;
        vm.ModalAssetUsefulLife = 5;
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        vm.DeleteExpense(Company.Expenses.Single().Id);

        Assert.Empty(Company.Expenses);
        Assert.Empty(Company.Assets);

        Undo();
        Assert.Equal(Company.Expenses.Single().Id, Assert.Single(Company.Assets).ExpenseId);

        Redo();
        Assert.Empty(Company.Assets);
    }

    [Fact]
    public async Task DeletingAssetExpensesTogether_RemovesTheirAssets()
    {
        var vm = NewExpenseVmWithProduct();
        FillLineItem(vm, 1000m);
        vm.ModalIsAsset = true;
        vm.ModalAssetUsefulLife = 5;
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        vm.DeleteMany([Company.Expenses.Single().Id]);
        Assert.Empty(Company.Assets);

        Undo();
        Assert.Single(Company.Assets);
    }
}

/// <summary>The expense window's tax code: chosen from the supplier, product and category, kept when the tax is typed, and worked out again when it changes.</summary>
public class ExpenseModalsTaxCodeTests : ModalViewModelTestBase
{
    private ArgoBooks.Core.Services.SalesTax.SalesTaxRulesService Rules { get; } =
        ArgoBooks.Tests.Services.SalesTax.SalesTaxTestRules.Service("CA");

    private ExpenseModalsViewModel Window(string province)
    {
        Company.Settings.Localization.Currency = "USD";
        Company.Settings.Company.Country = "Canada";
        Company.Settings.Company.ProvinceState = province;
        Company.Settings.Company.SalesTaxRegistrations.Add(new ArgoBooks.Core.Models.SalesTax.TaxRegistration
        {
            Id = "REG-1", Country = "CA", AgencyId = "ca-cra", IsHome = true,
            Frequency = ArgoBooks.Core.Enums.SalesTaxFrequency.Quarterly
        });
        Company.Suppliers.Add(new Supplier
        {
            Id = "SUP-ON", Name = "Toronto Diner", Address = new ArgoBooks.Core.Models.Common.Address { Country = "Canada", State = "ON" }
        });
        Company.Categories.Add(new Category { Id = "CAT-MEALS", Name = "Meals", Type = ArgoBooks.Core.Enums.CategoryType.Expense });
        Company.Categories.Add(new Category { Id = "CAT-OFFICE", Name = "Office", Type = ArgoBooks.Core.Enums.CategoryType.Expense });
        Company.Products.Add(new Product { Id = "P-PAPER", Name = "Printer paper", CostPrice = 200m, CategoryId = "CAT-OFFICE" });
        var vm = new ExpenseModalsViewModel(Rules);
        vm.OpenAddModal();
        return vm;
    }

    private static void BuyPaper(ExpenseModalsViewModel vm, decimal price)
    {
        vm.SelectedSupplier = vm.SupplierOptions.First(s => s.Id == "SUP-ON");
        var line = vm.LineItems.First();
        line.SelectedProduct = vm.ProductOptions.First(p => p.Id == "P-PAPER");
        line.Quantity = 1;
        line.UnitPrice = price;
    }

    [Fact]
    public void RemovingTheOpenPurchasesOwnCode_ChoosesItsCodeAgain()
    {
        var vm = Window("ON");
        BuyPaper(vm, 200m);
        Company.TaxCodes.Add(new ArgoBooks.Core.Models.SalesTax.TaxCode
        {
            Id = "custom:shop", Name = "Shop 10%", Treatment = ArgoBooks.Core.Models.SalesTax.TaxTreatment.Standard, Country = "CA",
            Parts = [new ArgoBooks.Core.Models.SalesTax.TaxCodePart { Id = "p1", AgencyId = "ca-cra", Name = "Tax", Percent = 10m }]
        });
        vm.TaxPicker.Refresh();
        vm.TaxPicker.SelectedOption = vm.TaxPicker.Options.First(o => o.Id == "custom:shop");
        Assert.Equal("custom:shop", vm.ModalTaxCodeId);

        vm.TaxPicker.RemoveCodeCommand.Execute(null);

        Assert.Equal("CA:hst-on", vm.ModalTaxCodeId);
        Assert.Equal(26.00m, vm.ModalTaxAmount);
    }

    [Fact]
    public void AnOntarioMealFromAnOntarioSupplier_FillsTheMealsCode()
    {
        var vm = Window("ON");
        vm.SelectedSupplier = vm.SupplierOptions.First(s => s.Id == "SUP-ON");
        var line = vm.LineItems.First();
        line.SelectedCategory = vm.CategoryOptions.First(c => c.Id == "CAT-MEALS");
        line.Quantity = 1;
        line.UnitPrice = 200m;

        Assert.Equal("CA:meals-hst-on", vm.ModalTaxCodeId);
        var part = Assert.Single(vm.TaxParts);
        Assert.Equal(26.00m, part.Amount);
        Assert.Equal(0.5m, part.ClaimableShare);
        Assert.Equal(26.00m, vm.ModalTaxAmount);
    }

    [Fact]
    public async Task TypingTheTaxOnA200HstExpense_KeepsTheCodeWithOnePart()
    {
        var vm = Window("ON");
        BuyPaper(vm, 200m);

        vm.ModalTaxAmount = 26.00m;

        Assert.Equal("CA:hst-on", vm.ModalTaxCodeId);
        Assert.Equal(26.00m, Assert.Single(vm.TaxParts).Amount);

        await vm.SaveTransactionCommand.ExecuteAsync(null);

        var expense = Assert.Single(Company.Expenses);
        Assert.Equal("CA:hst-on", expense.TaxCodeId);
        var saved = Assert.Single(expense.TaxParts);
        Assert.Equal("ca-hst-on", saved.PartId);
        Assert.Equal(26.00m, saved.Amount);
        Assert.Equal(26.00m, expense.TaxAmount);
        Assert.Equal(226.00m, expense.Total);
        Assert.Equal("CA", expense.SupplyPlace?.Country);
        Assert.Equal("ON", expense.SupplyPlace?.Region);
    }

    [Fact]
    public void ATypedTax_ScalesThePart_AndChangingTheCodeWorksItOutAgain()
    {
        var vm = Window("ON");
        BuyPaper(vm, 200m);

        vm.ModalTaxAmount = 25.00m;

        Assert.Equal("CA:hst-on", vm.ModalTaxCodeId);
        Assert.Equal(25.00m, Assert.Single(vm.TaxParts).Amount);
        Assert.Equal(225.00m, vm.Total);

        vm.SelectTaxCode("CA:gst");

        Assert.Equal(10.00m, vm.ModalTaxAmount);
        Assert.Equal(10.00m, Assert.Single(vm.TaxParts).Amount);
        Assert.Equal(210.00m, vm.Total);
    }

    [Fact]
    public async Task APurchaseABankStatementBroughtInWithNoTax_TakesAPickedCodesTaxFromInsideItsTotal()
    {
        var vm = Window("ON");
        Company.Expenses.Add(new ArgoBooks.Core.Models.Transactions.Expense
        {
            Id = "PUR-1", Date = new DateTime(2026, 3, 2), SupplierId = "SUP-ON", OriginalCurrency = "USD", Description = "STAPLES 1234",
            Quantity = 1, UnitPrice = 113m, Amount = 113m, Total = 113m, TotalUSD = 113m,
            Notes = ImportTracking.BankNote, ImportSource = ImportTracking.BankFile,
            LineItems = [new() { ProductId = "P-PAPER", Description = "STAPLES 1234", Quantity = 1, UnitPrice = 113m }]
        });

        vm.OpenEditModal(new ExpenseDisplayItem { Id = "PUR-1" });
        Assert.Null(vm.ModalTaxCodeId);
        vm.SelectTaxCode("CA:hst-on");

        Assert.True(vm.ModalPricesIncludeTax);
        Assert.Equal(13.00m, vm.ModalTaxAmount);
        Assert.Equal(113.00m, vm.Total);

        await vm.SaveTransactionCommand.ExecuteAsync(null);

        var expense = Company.Expenses.Single();
        Assert.Equal("CA:hst-on", expense.TaxCodeId);
        Assert.Equal(13.00m, expense.TaxAmount);
        Assert.Equal(113.00m, expense.Total);
    }

    [Fact]
    public void PricesIncludingTax_WorkTheTaxOutFromInside_AndAddNothing()
    {
        var vm = Window("ON");
        BuyPaper(vm, 226m);

        vm.ModalPricesIncludeTax = true;

        Assert.Equal(26.00m, vm.ModalTaxAmount);
        Assert.Equal(200.00m, Assert.Single(vm.TaxParts).Taxable);
        Assert.Equal(226.00m, vm.Total);
    }

    [Fact]
    public async Task ASavedQuebecPurchase_OpensAndSavesWithItsAmountsAsSaved()
    {
        var vm = Window("QC");
        Company.Expenses.Add(new ArgoBooks.Core.Models.Transactions.Expense
        {
            Id = "PUR-1", Date = new DateTime(2026, 3, 2), SupplierId = "SUP-ON", OriginalCurrency = "USD",
            Description = "Printer paper", Quantity = 1, UnitPrice = 100m, Amount = 100m,
            TaxRate = 15m, TaxAmount = 15.00m, Total = 115.00m, TotalUSD = 115.00m,
            TaxCodeId = "CA:gst-qst",
            TaxParts =
            [
                new() { AgencyId = "ca-cra", PartId = "ca-gst", Name = "GST", Percent = 5m, Taxable = 100m, Amount = 5.01m },
                new() { AgencyId = "ca-rq", PartId = "ca-qst", Name = "QST", Percent = 9.975m, Taxable = 100m, Amount = 9.99m }
            ],
            LineItems = [new() { ProductId = "P-PAPER", Description = "Printer paper", Quantity = 1, UnitPrice = 100m }]
        });

        vm.OpenEditModal(new ExpenseDisplayItem { Id = "PUR-1" });
        Assert.Equal(15.00m, vm.ModalTaxAmount);
        vm.ModalNotes = "Checked";
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        var expense = Company.Expenses.Single();
        Assert.Equal("CA:gst-qst", expense.TaxCodeId);
        Assert.Equal([5.01m, 9.99m], expense.TaxParts.Select(p => p.Amount));
        Assert.Equal(15.00m, expense.TaxAmount);
        Assert.Equal(115.00m, expense.Total);
        Assert.Equal(15m, expense.TaxRate);

        vm.OpenEditModal(new ExpenseDisplayItem { Id = "PUR-1" });
        vm.LineItems.First().UnitPrice = 200m;

        Assert.Equal([10.00m, 19.95m], vm.TaxParts.Select(p => p.Amount));
        Assert.Equal(29.95m, vm.ModalTaxAmount);
    }

    [Fact]
    public async Task ATypedTaxOnAnExemptCode_GoesBackToWhatTheCodeGives()
    {
        var vm = Window("ON");
        BuyPaper(vm, 200m);
        vm.SelectTaxCode("CA:exempt");

        vm.ModalTaxAmount = 12.00m;

        Assert.Equal(0m, vm.ModalTaxAmount);
        Assert.Empty(vm.TaxParts);
        Assert.Equal(200.00m, vm.Total);
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        var expense = Assert.Single(Company.Expenses);
        Assert.Equal(0m, expense.TaxAmount);
        Assert.Empty(expense.TaxParts);
        Assert.Equal(200.00m, expense.Total);
    }

    [Fact]
    public async Task ABillFromAPurchaseOrder_KeepsTheOrdersAmounts()
    {
        var vm = Window("ON");
        var order = new PurchaseOrder
        {
            Id = "PO-1", PoNumber = "PO-1", SupplierId = "SUP-ON", OrderDate = new DateTime(2026, 3, 1), OriginalCurrency = "USD",
            LineItems = [new PurchaseOrderLineItem { ProductId = "P-PAPER", Quantity = 2, QuantityReceived = 2, UnitCost = 50m }],
            Subtotal = 100m, ShippingCost = 10m, Total = 110m
        };

        vm.OpenRecordBillModal(order);

        Assert.Equal(0m, vm.ModalTaxAmount);
        Assert.Equal(110.00m, vm.Total);
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        var bill = Assert.Single(Company.Expenses);
        Assert.Equal(0m, bill.TaxAmount);
        Assert.Equal(0m, bill.TaxParts.Sum(p => p.Amount));
        Assert.Equal(110.00m, bill.Total);
    }

    [Fact]
    public void ACopy_FollowsItsCodeOnItsOwnDate_UnlessTheTaxWasTyped()
    {
        var vm = Window("ON");
        ArgoBooks.Core.Models.Transactions.Expense Purchase(string id, decimal tax) => new()
        {
            Id = id, Date = new DateTime(2025, 1, 15), SupplierId = "SUP-ON", OriginalCurrency = "USD",
            Description = "Printer paper", Quantity = 1, UnitPrice = 100m, Amount = 100m,
            TaxRate = 15m, TaxAmount = tax, Total = 100m + tax, TotalUSD = 100m + tax, TaxCodeId = "CA:hst-ns",
            TaxParts = [new() { AgencyId = "ca-cra", PartId = "ca-hst-ns", Name = "HST", Percent = 15m, Taxable = 100m, Amount = tax }],
            LineItems = [new() { ProductId = "P-PAPER", Description = "Printer paper", Quantity = 1, UnitPrice = 100m }]
        };
        Company.Expenses.Add(Purchase("PUR-1", 15.00m));
        Company.Expenses.Add(Purchase("PUR-2", 12.00m));

        vm.OpenDuplicateModal(new ExpenseDisplayItem { Id = "PUR-1" });
        Assert.Equal(14.00m, vm.ModalTaxAmount);
        Assert.Equal(14m, Assert.Single(vm.TaxParts).Percent);

        vm.OpenDuplicateModal(new ExpenseDisplayItem { Id = "PUR-2" });
        Assert.Equal(12.00m, vm.ModalTaxAmount);
        Assert.Equal(12.00m, Assert.Single(vm.TaxParts).Amount);
    }

    [Fact]
    public async Task TheSavedRate_IsTheTaxOverEverythingItIsWorkedOutOn()
    {
        var vm = Window("ON");
        BuyPaper(vm, 200m);
        vm.ModalShipping = 20m;

        Assert.Equal(28.60m, vm.ModalTaxAmount);
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        Assert.Equal(13m, Company.Expenses.Single().TaxRate);
    }

    [Fact]
    public async Task APurchaseWhosePricesHoldTheTax_KeepsTheTaxInItsAmount_AndOutOfItsValueStockCostAndReturn()
    {
        var vm = Window("ON");
        BuyPaper(vm, 226m);
        vm.ModalPricesIncludeTax = true;
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        var expense = Assert.Single(Company.Expenses);
        Assert.Equal((226.00m, 26.00m, 226.00m), (expense.Amount, expense.TaxAmount, expense.Total));
        Assert.Equal(200.00m, ReturnLossAmounts.LostValue(expense, 0, expense.LineItems[0].Quantity));
        Assert.Equal(200.00m, CostOfGoodsAggregator.LineCost(expense, expense.LineItems, expense.LineItems[0]));
        var page = new ExpensesPageViewModel();
        var row = page.Expenses.Single(e => e.Id == expense.Id);
        Assert.Equal((200.00m, 200.00m), (row.Amount, row.AmountUSD));
        page.Cleanup();

        var whole = TransactionReturns.AmountsFor(expense, new Dictionary<int, decimal> { [0] = 1 }, shipping: false, fee: false);
        Assert.Equal((200.00m, 26.00m, 226.00m), (whole.Items, whole.Tax, whole.Total));
    }

    [Fact]
    public async Task UndoingAnEdit_PutsTheCodeAndPartsBack()
    {
        var vm = Window("ON");
        BuyPaper(vm, 200m);
        await vm.SaveTransactionCommand.ExecuteAsync(null);
        var expense = Company.Expenses.Single();

        vm.OpenEditModal(new ExpenseDisplayItem { Id = expense.Id });
        vm.SelectTaxCode("CA:gst");
        await vm.SaveTransactionCommand.ExecuteAsync(null);
        Assert.Equal("CA:gst", expense.TaxCodeId);
        Assert.Equal(10.00m, Assert.Single(expense.TaxParts).Amount);

        Undo();

        Assert.Equal("CA:hst-on", expense.TaxCodeId);
        Assert.Equal(26.00m, Assert.Single(expense.TaxParts).Amount);
        Assert.Equal(226.00m, expense.Total);
    }
}
