using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Inventory;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// Drives the real RevenueModalsViewModel add/edit/undo/redo flows. The edit round-trip guards the
/// same capture/restore asymmetry class of bug as the expense modal.
/// </summary>
public class RevenueModalsViewModelTests : ModalViewModelTestBase
{
    /// <summary>Stands in for the file picker, which the real Attach/Change button opens.</summary>
    private sealed class ReceiptPickingRevenueVm : RevenueModalsViewModel
    {
        public void PickReceiptFile(string path) =>
            Attachments.Add(new TransactionAttachment(null, Path.GetFileName(path), path));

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

    private ReceiptPickingRevenueVm NewRevenueVmWithProduct()
    {
        Company.Settings.Localization.Currency = "USD";
        Company.Products.Add(new Product { Id = "P1", Name = "Widget", UnitPrice = 100m, CostPrice = 100m });
        var vm = new ReceiptPickingRevenueVm();
        vm.OpenAddModal();
        return vm;
    }

    private void FillLineItem(RevenueModalsViewModel vm, decimal unitPrice)
    {
        var line = vm.LineItems.First();
        line.SelectedProduct = vm.ProductOptions.First(p => p.Id == "P1");
        line.Quantity = 1;
        line.UnitPrice = unitPrice;
    }

    [Fact]
    public async Task AddRevenue_CreatesRevenueWithAmountAndNotes()
    {
        var vm = NewRevenueVmWithProduct();
        FillLineItem(vm, 100m);
        vm.ModalNotes = "first";
        vm.ModalDate = new DateTimeOffset(new DateTime(2026, 3, 1), TimeSpan.Zero);

        await vm.SaveTransactionCommand.ExecuteAsync(null);

        var revenue = Assert.Single(Company.Revenues);
        Assert.Equal(100m, revenue.Total);
        Assert.Equal("first", revenue.Notes);
    }

    [Fact]
    public async Task AddRevenue_UndoThenRedo_RestoresRevenueIntact()
    {
        var vm = NewRevenueVmWithProduct();
        FillLineItem(vm, 100m);
        vm.ModalNotes = "first";
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        Undo();
        Assert.Empty(Company.Revenues);

        Redo();
        var restored = Assert.Single(Company.Revenues);
        Assert.Equal(100m, restored.Total);
        Assert.Equal("first", restored.Notes);
    }

    [Fact]
    public async Task EditRevenue_UndoThenRedo_KeepsEditedAmountAndNotes()
    {
        var vm = NewRevenueVmWithProduct();
        FillLineItem(vm, 100m);
        vm.ModalNotes = "first";
        await vm.SaveTransactionCommand.ExecuteAsync(null);
        var revenueId = Company.Revenues.Single().Id;

        vm.OpenEditModal(new RevenueDisplayItem { Id = revenueId });
        vm.LineItems.First().UnitPrice = 250m;
        vm.ModalNotes = "second";
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        Assert.Equal(250m, Company.Revenues.Single().Total);
        Assert.Equal("second", Company.Revenues.Single().Notes);

        Undo();
        Assert.Equal(100m, Company.Revenues.Single().Total);
        Assert.Equal("first", Company.Revenues.Single().Notes);

        Redo();
        Assert.Equal(250m, Company.Revenues.Single().Total);
        Assert.Equal("second", Company.Revenues.Single().Notes);
    }

    [Fact]
    public async Task DeleteRevenue_RestoresStock_UndoResells_RedoRestoresAgain()
    {
        var vm = NewRevenueVmWithProduct();
        Company.Products.Single(p => p.Id == "P1").TrackInventory = true;
        var stock = new InventoryItem { Id = "INV-1", ProductId = "P1", InStock = 10 };
        Company.Inventory.Add(stock);
        FillLineItem(vm, 100m);
        vm.LineItems.First().Quantity = 5;
        await vm.SaveTransactionCommand.ExecuteAsync(null);
        Assert.Equal(5, stock.InStock);

        decimal LedgerNet() => Company.StockAdjustments.Sum(InventoryValuationService.SignedDelta);

        vm.DeleteRevenue(Company.Revenues.Single().Id);
        Assert.Empty(Company.Revenues);
        Assert.Equal(10, stock.InStock);
        Assert.Equal(0, LedgerNet());

        Undo();
        Assert.Single(Company.Revenues);
        Assert.Equal(5, stock.InStock);
        Assert.Equal(-5, LedgerNet());

        Redo();
        Assert.Empty(Company.Revenues);
        Assert.Equal(10, stock.InStock);
        Assert.Equal(0, LedgerNet());
    }

    // Deleting a revenue still waiting for its rate left its queued conversion behind for a pass to
    // drop, and undo brought the revenue back with nothing queued, so it counted as 0 for good.
    [Fact]
    public void DeleteRevenue_WaitingForItsRate_UndoQueuesItAgainForTheSameDate()
    {
        var rateDate = new DateTime(2026, 2, 1);
        var revenue = new ArgoBooks.Core.Models.Transactions.Revenue
        {
            Id = "REV-2026-00001", Date = new DateTime(2026, 3, 1), OriginalCurrency = "EUR", Total = 100m
        };
        UsdConversion.Apply(Company, revenue, rate: null, rateDate);
        Company.Revenues.Add(revenue);
        var vm = new RevenueModalsViewModel();

        vm.DeleteRevenue(revenue.Id);
        Assert.Empty(Company.PendingConversions);

        Undo();
        var entry = Assert.Single(Company.PendingConversions);
        Assert.Equal((revenue.Id, rateDate, 100m), (entry.TransactionId, entry.TransactionDate, entry.Total));

        Redo();
        Assert.Empty(Company.PendingConversions);
    }

    [Fact]
    public async Task EditRevenue_ChangeReceipt_ReplacesItAndUndoRedoSwapsIt()
    {
        var vm = NewRevenueVmWithProduct();
        FillLineItem(vm, 100m);
        vm.PickReceiptFile(TempReceiptFile("first.png", [1, 2, 3]));
        await vm.SaveTransactionCommand.ExecuteAsync(null);
        var revenue = Company.Revenues.Single();
        var oldReceipt = Company.Receipts.Single();

        vm.OpenEditModal(new RevenueDisplayItem { Id = revenue.Id });
        vm.DropAttachments();
        vm.PickReceiptFile(TempReceiptFile("second.png", [4, 5, 6]));
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        var newReceipt = Assert.Single(Company.Receipts);
        Assert.Equal("second.png", newReceipt.FileName);
        Assert.Equal(newReceipt.Id, revenue.ReceiptId);

        Undo();
        Assert.Same(oldReceipt, Assert.Single(Company.Receipts));
        Assert.Equal(oldReceipt.Id, revenue.ReceiptId);

        Redo();
        Assert.Same(newReceipt, Assert.Single(Company.Receipts));
        Assert.Equal(newReceipt.Id, revenue.ReceiptId);
    }

    [Fact]
    public async Task EditingASaleWithALineDiscount_KeepsItsTotal()
    {
        Company.Settings.Localization.Currency = "USD";
        Company.Revenues.Add(new Revenue
        {
            Id = "SAL-2026-00001", Date = new DateTime(2026, 3, 1), OriginalCurrency = "USD",
            LineItems = [new LineItem { Description = "Work", Quantity = 10, UnitPrice = 100m, Discount = 100m }],
            Subtotal = 900m, Amount = 900m, TaxAmount = 117m, Total = 1017m
        });
        var vm = new RevenueModalsViewModel();

        vm.OpenEditModal(new RevenueDisplayItem { Id = "SAL-2026-00001" });
        Assert.False(vm.HasTotalMismatchWarning);
        vm.SelectedPaymentMethod = vm.PaymentMethodOptions.First(m => m != vm.SelectedPaymentMethod);
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        var revenue = Company.Revenues.Single();
        Assert.Equal(900m, revenue.Subtotal);
        Assert.Equal(1017m, revenue.Total);
        Assert.Equal(100m, revenue.LineItems.Single().Discount);
    }
}

/// <summary>The revenue window's tax code, chosen from the customer and product as on an invoice line.</summary>
public class RevenueModalsTaxCodeTests : ModalViewModelTestBase
{
    private ArgoBooks.Core.Services.SalesTax.SalesTaxRulesService Rules { get; } =
        ArgoBooks.Tests.Services.SalesTax.SalesTaxTestRules.Service("CA");

    private RevenueModalsViewModel Window()
    {
        Company.Settings.Localization.Currency = "USD";
        Company.Settings.Company.Country = "Canada";
        Company.Settings.Company.ProvinceState = "ON";
        Company.Settings.Company.SalesTaxRegistrations.Add(new ArgoBooks.Core.Models.SalesTax.TaxRegistration
        {
            Id = "REG-1", Country = "CA", AgencyId = "ca-cra", IsHome = true,
            Frequency = ArgoBooks.Core.Enums.SalesTaxFrequency.Quarterly
        });
        Company.Customers.Add(new Customer { Id = "CUS-ON", Name = "Toronto Co", Address = new Address { Country = "Canada", State = "ON" } });
        Company.Customers.Add(new Customer { Id = "CUS-AB", Name = "Calgary Co", Address = new Address { Country = "Canada", State = "AB" } });
        Company.Products.Add(new Product { Id = "P1", Name = "Design", UnitPrice = 100m });
        var vm = new RevenueModalsViewModel(Rules);
        vm.OpenAddModal();
        var line = vm.LineItems.First();
        line.SelectedProduct = vm.ProductOptions.First(p => p.Id == "P1");
        line.Quantity = 1;
        line.UnitPrice = 100m;
        return vm;
    }

    [Fact]
    public async Task ASaleToAnAlbertaCustomer_TakesGst_AndSavesItsParts()
    {
        var vm = Window();
        vm.SelectedCustomer = vm.CustomerOptions.First(c => c.Id == "CUS-ON");
        Assert.Equal("CA:hst-on", vm.ModalTaxCodeId);
        Assert.Equal(13.00m, vm.ModalTaxAmount);

        vm.SelectedCustomer = vm.CustomerOptions.First(c => c.Id == "CUS-AB");

        Assert.Equal("CA:gst", vm.ModalTaxCodeId);
        Assert.Equal(5.00m, vm.ModalTaxAmount);
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        var revenue = Assert.Single(Company.Revenues);
        Assert.Equal("CA:gst", revenue.TaxCodeId);
        Assert.Equal(5.00m, Assert.Single(revenue.TaxParts).Amount);
        Assert.Equal(5.00m, revenue.TaxAmount);
        Assert.Equal(105.00m, revenue.Total);
        Assert.Equal("AB", revenue.SupplyPlace?.Region);
    }

    [Fact]
    public async Task ASaleWhosePricesHoldTheTax_SavesItsAmountWithTheTax_AndEveryReaderTakesItOut()
    {
        var vm = Window();
        vm.SelectedCustomer = vm.CustomerOptions.First(c => c.Id == "CUS-ON");
        vm.LineItems.First().UnitPrice = 113m;
        vm.ModalPricesIncludeTax = true;
        await vm.SaveTransactionCommand.ExecuteAsync(null);

        var revenue = Assert.Single(Company.Revenues);
        Assert.Equal("CA:hst-on", revenue.TaxCodeId);
        Assert.Equal((113.00m, 113.00m, 13.00m, 113.00m), (revenue.Amount, revenue.Subtotal, revenue.TaxAmount, revenue.Total));
        Assert.Equal(100.00m, ReturnLossAmounts.LostValue(revenue, 0, revenue.LineItems[0].Quantity));
        Assert.Equal(113.00m, ReturnLossAmounts.RefundFor(revenue, ReturnRefunds.SaleItems(revenue)));
        var page = new RevenuePageViewModel();
        var row = page.Revenue.Single(r => r.Id == revenue.Id);
        Assert.Equal((100.00m, 100.00m), (row.Amount, row.AmountUSD));
        page.Cleanup();

        var whole = ArgoBooks.Core.Services.TransactionReturns.AmountsFor(revenue, new Dictionary<int, decimal> { [0] = 1 }, shipping: false, fee: false);
        Assert.Equal((100.00m, 13.00m, 113.00m), (whole.Items, whole.Tax, whole.Total));
    }
}
