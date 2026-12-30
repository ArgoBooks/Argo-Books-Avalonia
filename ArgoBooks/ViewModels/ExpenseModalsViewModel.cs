using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Assets;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Inventory;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Models.SalesTax;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Shared.Telemetry;

namespace ArgoBooks.ViewModels;

/// <summary>
/// ViewModel for expense modals (Add, Edit, Delete, Filter).
/// </summary>
public partial class ExpenseModalsViewModel : TransactionModalsViewModelBase<ExpenseDisplayItem, ExpenseLineItem>
{
    #region Abstract Property Implementations

    protected override string TransactionTypeName => "Expense";

    protected override string IdPlaceholderText => "PUR-xxx";

    protected override bool IsIdTaken(CompanyData companyData, string id) =>
        companyData.Expenses.Any(e => e.Id == id);
    protected override string CounterpartyName => "Supplier";
    protected override CategoryType CategoryTypeFilter => CategoryType.Expense;
    protected override bool UseCostPrice => true;
    protected override bool AllowsTypedItems => true;

    #endregion

    #region Events (Expense-specific aliases)

    public event EventHandler? ExpenseSaved
    {
        add => TransactionSaved += value;
        remove => TransactionSaved -= value;
    }

    public event EventHandler? ExpenseDeleted
    {
        add => TransactionDeleted += value;
        remove => TransactionDeleted -= value;
    }

    #endregion

    public ExpenseModalsViewModel() : this(null)
    {
    }

    public ExpenseModalsViewModel(SalesTaxRulesService? rules) : base(rules)
    {
        // Bills are the expense form's own statuses, after Completed.
        StatusFilterOptions.Insert(2, "Unpaid");
        StatusFilterOptions.Insert(3, "Overdue");
        IndiaExpense = new IndiaExpenseViewModel(FormExpense);
        PropertyChanged += OnIndiaFieldsChanged;
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(Total) or nameof(TaxAmount) or nameof(ModalDate) or nameof(SelectedCounterparty)
                or nameof(IsAddEditModalOpen) or nameof(IsEditMode))
                RefreshTds();
        };
    }

    #region India

    public override IndiaExpenseViewModel IndiaExpense { get; }

    protected override bool HasOwnChanges => IndiaExpense.HasChanges;

    private Expense? EditingExpense => EditingTransactionId.Length > 0
        ? App.CompanyManager?.CompanyData?.Expenses.FirstOrDefault(e => e.Id == EditingTransactionId)
        : null;

    // The reverse-charge card follows the supplier, tax, date and payment as they change.
    private void OnIndiaFieldsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (!IsAddEditModalOpen)
            return;
        if (e.PropertyName == nameof(IsAddEditModalOpen))
            IndiaExpense.Load(EditingExpense);
        else if (e.PropertyName is nameof(TaxParts) or nameof(ModalDate) or nameof(SelectedCounterparty) or nameof(ModalBillPaid)
                 or nameof(ModalBillPaidDate) or nameof(IsEditingBill))
            IndiaExpense.Refresh();
    }

    /// <summary>The purchase as the form now stands, with the GST documents it was saved with. Nothing is saved.</summary>
    private Expense FormExpense()
    {
        var lines = CreateModelLineItems();
        for (var i = 0; i < lines.Count && i < LineItems.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i].Description))
                lines[i].Description = LineItems[i].ItemText?.Trim() ?? string.Empty;
        }
        var saved = EditingExpense;
        var expense = new Expense
        {
            Id = saved?.Id ?? string.Empty,
            Date = ModalDate?.DateTime ?? DateTime.Now,
            SupplierId = SelectedSupplier?.Id,
            Description = string.Join(", ", lines.Select(l => l.Description).Where(d => d.Length > 0)),
            LineItems = lines,
            TaxParts = TaxPartsToSave(),
            SupplyPlace = SupplyPlaceToSave(),
            PaymentMethod = PaymentMethodExtensions.ParseDisplayName(SelectedPaymentMethod),
            OriginalCurrency = FormCurrencyCode,
            PaidDate = saved?.PaidDate,
            Gst = IndiaExpense.GstToSave(saved?.Gst)
        };
        ApplyBillChoice(expense);
        return expense;
    }

    #endregion

    #region TDS

    public override SupplierTdsCardViewModel TdsCard { get; } = new();

    /// <summary>Works the TDS card out again from the supplier, date and amounts on the form.</summary>
    private void RefreshTds()
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null || !IsAddEditModalOpen)
        {
            TdsCard.Working = null;
            return;
        }

        var editing = IsEditMode ? data.Expenses.FirstOrDefault(e => e.Id == EditingTransactionId) : null;
        var date = (ModalDate ?? DateTimeOffset.Now).DateTime;
        var bill = new TdsBill(editing?.Id, date, editing?.CreatedAt ?? DateTime.UtcNow, Total - TaxAmount, Total);
        TdsCard.Working = SupplierTds.Work(data, SelectedSupplier?.Id, bill, FormCurrencyCode);
    }

    #endregion

    #region Expense-Specific Properties

    // Supplier alias for counterparty
    public CounterpartyOption? SelectedSupplier
    {
        get => SelectedCounterparty;
        set => SelectedCounterparty = value;
    }

    public bool HasSupplierError
    {
        get => HasCounterpartyError;
        set => HasCounterpartyError = value;
    }

    // Notify SelectedSupplier when SelectedCounterparty changes so UI bindings update
    protected override void OnCounterpartyChanged(CounterpartyOption? value)
    {
        OnPropertyChanged(nameof(SelectedSupplier));
    }

    public ObservableCollection<CounterpartyOption> SupplierOptions => CounterpartyOptions;

    public string? FilterSupplierId
    {
        get => FilterCounterpartyId;
        set => FilterCounterpartyId = value;
    }

    #endregion

    #region Reason Options

    public override ObservableCollection<string> LostDamagedReasonOptions { get; } =
    [
        "Damaged in transit",
        "Defective product",
        "Lost in warehouse",
        "Damaged during storage",
        "Expired",
        "Other"
    ];

    public override ObservableCollection<string> ReturnReasonOptions { get; } =
    [
        "Wrong item received",
        "Quality issues",
        "Not as Described",
        "Duplicate order",
        "Changed Mind",
        "Better price elsewhere",
        "Other"
    ];

    public override ObservableCollection<string> UndoReasonOptions { get; } =
    [
        "Item found",
        "Damage was repairable",
        "Incorrect status",
        "Administrative error",
        "Other"
    ];

    #endregion

    #region Data Loading

    protected override IEnumerable<CounterpartyOption> GetCounterpartyOptions() =>
        OptionLoader.Suppliers(App.CompanyManager?.CompanyData).AsOptions<CounterpartyOption>();

    #endregion

    #region Edit Modal

    public override async void OpenEditModal(ExpenseDisplayItem? item)
    {
        try
        {
            if (item == null) return;
            if (IsLoanInterest(item.Id))
            {
                await ShowLoanInterestNoticeAsync();
                return;
            }
            await WaitForReceiptsAsync();
            if (LoadIntoForm(item) is not { } expense) return;

            EditingTransactionId = expense.Id;
            ModalId = expense.Id;
            IsEditMode = true;
            ModalTitle = $"Edit Expense {expense.Id}";
            SaveButtonText = "Save Changes";
            CaptureOriginalValues();

            IsAddEditModalOpen = true;
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.UI, "Expense.OpenEditModal");
        }
    }

    /// <summary>Ticks "this is an asset" and fills in its type and life when the expense bought one.</summary>
    private void LoadAssetChoice(string expenseId)
    {
        var asset = App.CompanyManager?.CompanyData is { } data ? ExpenseAssetLink.AssetFor(data, expenseId) : null;
        PrepareAssetTypes();
        ModalIsAsset = asset != null;
        ModalAssetUsefulLife = asset?.UsefulLifeYears;
        ModalAssetUsesRate = asset?.Method == DepreciationMethod.DecliningBalance && string.IsNullOrEmpty(asset.CcaClass);
        if (asset == null)
        {
            ModalAssetType = DefaultAssetType();
            return;
        }

        var options = AssetTypeOptions.ToList();
        var type = CanadianAssetRates.Find(options, asset.Type, asset.CcaClass);
        AssetTypeOptions = options;
        ModalAssetType = type;
    }

    private ExpenseAssetLink.Change? ApplyAssetChoice(CompanyData companyData, Expense expense, decimal? costBeforeEdit, string? currencyBeforeEdit)
    {
        var hadAsset = companyData.Assets.Any(a => a.ExpenseId == expense.Id);
        var change = ExpenseAssetLink.Apply(companyData, expense, costBeforeEdit, currencyBeforeEdit,
            ModalIsAsset, ModalAssetType?.Type ?? AssetType.Other, ModalAssetUsefulLife, AssetCcaChoice(expense.Date));
        if (change != null && ModalIsAsset && !hadAsset)
            _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.AssetCreated, $"expense-form:{ModalAssetType?.Type ?? AssetType.Other}");
        return change;
    }

    protected override Transaction? LoadIntoForm(ExpenseDisplayItem item)
    {
        var companyData = App.CompanyManager?.CompanyData;
        var expense = companyData?.Expenses.FirstOrDefault(p => p.Id == item.Id);
        if (expense == null) return null;

        // A return points at the purchase's lines and amounts, so they stay as they were while it has one.
        if (ReturnRefunds.ReturnForCredit(companyData!, expense.Id) != null
            || companyData!.Returns.Any(r => r.OriginalTransactionId == expense.Id))
            return null;

        LoadCounterpartyOptions();
        LoadCategoryOptions();
        LoadProductOptions();

        SelectedSupplier = SupplierOptions.FirstOrDefault(s => s.Id == expense.SupplierId);
        LoadAssetChoice(expense.Id);
        PopulateFormFromTransaction(expense);
        IsEditingBill = expense.IsBill;
        ModalBillDueDate = expense.DueDate is { } due ? new DateTimeOffset(due) : null;
        ModalBillPaidDate = expense.PaidDate is { } paid ? new DateTimeOffset(paid) : null;
        ModalBillPaid = expense.IsPaid;
        return expense;
    }

    /// <summary>Opens the add form as the supplier's bill for what a purchase order has received, linked to the order so it adds no stock again.</summary>
    public void OpenRecordBillModal(PurchaseOrder order)
    {
        var companyData = App.CompanyManager?.CompanyData;
        if (companyData == null) return;

        LoadCounterpartyOptions();
        LoadCategoryOptions();
        LoadProductOptions();
        ResetForm();

        var receipts = InventoryStockService.ReceiptAdjustments(companyData, order).ToList();
        var receivedInto = receipts
            .Select(a => companyData.Inventory.FirstOrDefault(i => i.Id == a.InventoryItemId))
            .OfType<InventoryItem>()
            .ToList();
        // A supplier bills once the goods arrive, so the bill starts on the day the last of them was received.
        var lastReceived = receipts
            .Select(a => a.Timestamp)
            .Concat(order.UnstockedReceipts.Select(r => r.Date))
            .Select(stamp => (stamp.Kind == DateTimeKind.Utc ? stamp.ToLocalTime() : stamp).Date)
            .DefaultIfEmpty(DateTime.Today)
            .Max();
        var lines = order.LineItems
            .Where(l => l.QuantityReceived > 0)
            .Select(l => new LineItem
            {
                ProductId = l.ProductId,
                Description = companyData.GetProduct(l.ProductId)?.Name ?? string.Empty,
                Quantity = l.QuantityReceived,
                UnitPrice = l.UnitCost,
                LocationId = (receivedInto.FirstOrDefault(i => i.ProductId == l.ProductId)
                    ?? InventoryStockService.FindStockItem(companyData, l.ProductId, null))?.LocationId
            })
            .ToList();
        var bill = new Expense
        {
            Date = lastReceived,
            SupplierId = order.SupplierId,
            OriginalCurrency = order.OriginalCurrency,
            LineItems = lines,
            ShippingCost = order.ShippingCost,
            Total = lines.Sum(l => l.Quantity * l.UnitPrice) + order.ShippingCost
        };

        SelectedSupplier = SupplierOptions.FirstOrDefault(s => s.Id == order.SupplierId);
        PopulateFormFromTransaction(bill);
        StartNewTax();
        // A purchase order's costs hold no tax, so the bill keeps the order's amounts whatever code it gets.
        ModalPricesIncludeTax = false;
        StartFromTax(bill.TaxAmount);
        ModalBillPaid = false;
        BillForPurchaseOrder = order;
        IsEditMode = false;
        ModalTitle = "Record Bill for {0}".TranslateFormat(order.PoNumber);
        SaveButtonText = $"Add {TransactionTypeName}";
        IsAddEditModalOpen = true;
        CaptureOriginalValues();
    }

    #endregion

    #region Delete

    public async void OpenDeleteConfirm(ExpenseDisplayItem? item)
    {
        try
        {
            if (item == null) return;
            if (IsLoanInterest(item.Id))
            {
                await ShowLoanInterestNoticeAsync();
                return;
            }

            var message = "Are you sure you want to delete this expense?\n\nID: {0}\nProduct: {1}\nAmount: {2}".TranslateFormat(item.Id, item.ProductDescription, item.TotalFormatted);
            var gst = App.CompanyManager?.CompanyData?.Expenses.FirstOrDefault(e => e.Id == item.Id)?.Gst;
            var documents = new[] { gst?.SelfInvoice?.Number, gst?.PaymentVoucher?.Number }.OfType<string>().ToList();
            if (documents.Count > 0)
                message += "\n\n" + "Its GST documents {0} will count as cancelled in your GSTR-1.".TranslateFormat(string.Join(", ", documents));
            if (!await ConfirmDeleteAsync("Delete Expense".Translate(), message))
                return;

            await WaitForReceiptsAsync();
            DeleteExpense(item.Id);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.UI, "Expense.OpenDeleteConfirm");
        }
    }

    internal void DeleteExpense(string expenseId)
    {
        var companyData = App.CompanyManager?.CompanyData;

        var expense = companyData?.Expenses.FirstOrDefault(p => p.Id == expenseId);
        if (companyData == null || expense == null || IsLoanInterest(expenseId)) return;

        DeleteTransactionWithUndo(companyData, companyData.Expenses, expense, isExpense: true);
    }

    internal static Task ShowLoanInterestNoticeAsync() =>
        App.ShowWarningDialogAsync("Loan Interest".Translate(), "Loan interest is changed on the Loans page.".Translate());

    internal static bool IsLoanInterest(string expenseId) =>
        App.CompanyManager?.CompanyData is { } data && LoanBook.InterestExpenseIds(data).Contains(expenseId);

    #endregion

    #region Bulk Edit

    protected override string BulkNoun(int count) => count == 1 ? "expense" : "expenses";

    protected override IEnumerable<Transaction> BulkRecords(CompanyData data) => data.Expenses;

    protected override void BulkRemove(CompanyData data, Transaction record) => data.Expenses.RemoveRecord((Expense)record);

    protected override void BulkRestore(CompanyData data, Transaction record) => data.Expenses.RestoreRecord((Expense)record);

    protected override string? CounterpartyIdOf(Transaction record) => ((Expense)record).SupplierId;

    protected override void SetCounterpartyId(Transaction record, string? id) => ((Expense)record).SupplierId = id;

    // Payroll wages, remittances and loan interest are changed where they were made, so bulk edits skip them.
    protected override Func<Transaction, bool> MadeElsewhere(CompanyData data)
    {
        // Wages come from pay runs, supplier credits from returns and interest from loan payments.
        var payrollIds = PayrollBooks.ExpenseIds(data);
        var creditIds = ReturnRefunds.SupplierCreditIds(data);
        var interestIds = LoanBook.InterestExpenseIds(data);
        return record => payrollIds.Contains(record.Id) || creditIds.Contains(record.Id) || interestIds.Contains(record.Id);
    }

    #endregion

    #region Item Status Modal

    public void OpenMarkAsLostDamagedModal(ExpenseDisplayItem? item)
    {
        OpenItemStatusModal(item, nameof(ArgoBooks.Core.Enums.ItemStatusAction.LostDamaged), "Mark as Lost / Damaged", "Mark as Lost / Damaged", false, LostDamagedReasonOptions);
    }

    /// <summary>Opens the return form for the row, where some or all of it can be returned.</summary>
    public void OpenMarkAsReturnedModal(ExpenseDisplayItem? item)
    {
        var transaction = item == null ? null : App.CompanyManager?.CompanyData?.Expenses.FirstOrDefault(t => t.Id == item.Id);
        if (transaction != null)
            App.ReturnsModalsViewModel?.OpenRecordReturnModal(transaction, ReturnReasonOptions);
    }

    public void OpenUndoLostDamagedModal(ExpenseDisplayItem? item)
    {
        OpenItemStatusModal(item, nameof(ArgoBooks.Core.Enums.ItemStatusAction.UndoLostDamaged), "Undo Lost / Damaged Status", "Undo Status", true, UndoReasonOptions);
    }

    protected override string GetItemStatusDescription(ExpenseDisplayItem item)
    {
        return $"{item.Id} - {item.ProductDescription}";
    }

    protected override void ConfirmItemStatus()
    {
        if (ItemStatusItem == null)
        {
            CloseItemStatusModal();
            return;
        }

        if (string.IsNullOrEmpty(SelectedItemStatusReason))
        {
            HasItemStatusReasonError = true;
            ItemStatusReasonErrorMessage = "Please select a reason".Translate();
            return;
        }

        HasItemStatusReasonError = false;
        ItemStatusReasonErrorMessage = string.Empty;

        var companyData = App.CompanyManager?.CompanyData;
        if (companyData == null)
        {
            CloseItemStatusModal();
            return;
        }

        var purchase = companyData.Expenses.FirstOrDefault(p => p.Id == ItemStatusItem.Id);
        if (purchase == null)
        {
            CloseItemStatusModal();
            return;
        }

        if (!Enum.TryParse<ItemStatusAction>(ItemStatusAction, out var parsedAction))
        {
            CloseItemStatusModal();
            return;
        }

        switch (parsedAction)
        {
            case ArgoBooks.Core.Enums.ItemStatusAction.LostDamaged:
            {
                var record = CreateLostDamagedRecord(companyData, purchase);
                App.UndoRedoManager.RecordAction(new DelegateAction(
                    $"Mark expense '{purchase.Id}' as lost/damaged",
                    () =>
                    {
                        companyData.LostDamaged.RemoveRecord(record);
                        companyData.MarkAsModified();
                        RaiseTransactionSaved();
                    },
                    () =>
                    {
                        companyData.LostDamaged.RestoreRecord(record);
                        companyData.MarkAsModified();
                        RaiseTransactionSaved();
                    }));
                break;
            }
            case ArgoBooks.Core.Enums.ItemStatusAction.UndoLostDamaged:
            {
                var record = companyData.LostDamaged.FirstOrDefault(ld => ld.InventoryItemId == purchase.Id);
                if (record != null)
                {
                    companyData.LostDamaged.RemoveRecord(record);
                    RecordStatusUndo(new DelegateAction(
                        $"Undo lost/damaged status for expense '{purchase.Id}'",
                        () =>
                        {
                            companyData.LostDamaged.RestoreRecord(record);
                            companyData.MarkAsModified();
                            RaiseTransactionSaved();
                        },
                        () =>
                        {
                            companyData.LostDamaged.RemoveRecord(record);
                            companyData.MarkAsModified();
                            RaiseTransactionSaved();
                        }));
                }
                break;
            }
        }

        App.CompanyManager?.MarkAsChanged();
        CloseItemStatusModal();
        RaiseTransactionSaved();
    }

    private LostDamaged CreateLostDamagedRecord(CompanyData companyData, Expense purchase)
    {
        var reason = MapToLostDamagedReason(SelectedItemStatusReason ?? "Other");
        var productId = purchase.LineItems.FirstOrDefault()?.ProductId ?? "";
        var valueLost = ReturnLossAmounts.LostValue(purchase);

        var lostDamaged = new LostDamaged
        {
            Id = new IdGenerator(companyData).NextLostDamagedId(),
            ProductId = productId,
            InventoryItemId = purchase.Id,
            Quantity = purchase.Quantity,
            Reason = reason,
            DateDiscovered = DateTime.Now,
            ValueLost = valueLost,
            Notes = $"From purchase {purchase.Id}. {ItemStatusNotes}".Trim(),
            InsuranceClaim = false,
            CreatedAt = DateTime.UtcNow
        };

        companyData.LostDamaged.Add(lostDamaged);
        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.LostDamagedRecorded);
        return lostDamaged;
    }

    #endregion

    #region Save Implementation

    protected override void SaveNewTransaction(CompanyData companyData)
    {
        var date = ModalDate?.DateTime ?? DateTime.Now;
        var expenseId = RequestedId ?? new IdGenerator(companyData).NextExpenseId(date);

        var (description, totalQuantity, averageUnitPrice) = GetLineItemSummary();
        var modelLineItems = CreateModelLineItems();

        var expense = new Expense
        {
            Id = expenseId,
            Date = date,
            SupplierId = SelectedSupplier?.Id,
            Description = description,
            LineItems = modelLineItems,
            Quantity = totalQuantity,
            UnitPrice = averageUnitPrice,
            Amount = Subtotal,
            TaxRate = TaxRateToSave(),
            TaxAmount = TaxAmount,
            TaxCodeId = ModalTaxCodeId,
            TaxParts = TaxPartsToSave(),
            PricesIncludeTax = ModalPricesIncludeTax,
            SupplyPlace = SupplyPlaceToSave(),
            ShippingCost = ModalShipping,
            Discount = ModalDiscount,
            Fee = ModalFee,
            Total = Total,
            PaymentMethod = PaymentMethodExtensions.ParseDisplayName(SelectedPaymentMethod),
            Notes = ModalNotes,
            ReferenceNumber = BillForPurchaseOrder?.PoNumber ?? string.Empty,
            PurchaseOrderId = BillForPurchaseOrder?.Id,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
            OriginalCurrency = SaveCurrency
        };
        UsdConversion.Apply(companyData, expense, SaveRate);
        ApplyBillChoice(expense);
        expense.Gst = IndiaExpense.GstToSave(null);
        ReverseChargePurchases.Issue(companyData, expense);
        expense.Tds = SupplierTds.DeductionFor(companyData, expense);

        var (addedReceipts, _) = ApplyAttachments(companyData, expense, "Expense", SelectedSupplier?.Name ?? "");

        companyData.Expenses.Add(expense);
        var laterTds = SupplierTds.RedoLaterBills(companyData, expense);
        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.ExpenseCreated);

        // Adjust inventory for tracked products
        var inventoryResults = AdjustInventoryForLineItems(companyData, expense, modelLineItems, isExpense: true);

        var assetChange = ApplyAssetChoice(companyData, expense, null, null);

        var capturedReceipts = addedReceipts;
        var action = new DelegateAction(
            $"Add expense {expenseId}",
            () =>
            {
                companyData.Expenses.RemoveRecord(expense);
                foreach (var later in laterTds)
                    later.Undo();
                UsdConversion.Set(companyData, UsdConversion.KeyOf(expense), null);
                foreach (var r in capturedReceipts)
                    companyData.Receipts.RemoveRecord(r);
                RevertInventoryAdjustments(companyData, inventoryResults);
                assetChange?.Undo();
                RaiseTransactionSaved();
            },
            () =>
            {
                companyData.Expenses.RestoreRecord(expense);
                foreach (var later in laterTds)
                    later.Redo();
                UsdConversion.Requeue(companyData, expense);
                foreach (var r in capturedReceipts)
                    companyData.Receipts.RestoreRecord(r);
                inventoryResults = AdjustInventoryForLineItems(companyData, expense, modelLineItems, isExpense: true);
                assetChange?.Redo();
                RaiseTransactionSaved();
            });

        App.UndoRedoManager.RecordAction(action);
        App.CompanyManager?.MarkAsChanged();
        RaiseTransactionSaved();

        ShowInventoryNotifications(inventoryResults, isExpense: true);

        // Mark the setup checklist item as complete
        TutorialService.Instance.CompleteChecklistItem(TutorialService.ChecklistItems.RecordExpense);
    }

    protected override bool SaveEditedTransaction(CompanyData companyData)
    {
        var expense = companyData.Expenses.FirstOrDefault(p => p.Id == EditingTransactionId);
        if (expense == null) return false;

        var oldId = expense.Id;
        var renamedId = RequestedId ?? oldId;
        if (renamedId != oldId)
        {
            try { App.CompanyManager?.ChangeExpenseId(expense, renamedId); }
            catch (Exception ex) { ModalIdError = ex.Message; return false; }
        }

        // Store original values for undo
        var original = CaptureTransactionState(expense);
        var costBeforeEdit = PurchaseTax.Cost(expense, PurchaseTax.RuleFor(companyData));
        var currencyBeforeEdit = expense.OriginalCurrency;
        var queueKey = UsdConversion.KeyOf(expense);
        var originalQueued = UsdConversion.Snapshot(companyData, [queueKey]);

        var (description, totalQuantity, averageUnitPrice) = GetLineItemSummary();
        var modelLineItems = CreateModelLineItems();

        // Apply changes
        expense.Date = ModalDate?.DateTime ?? DateTime.Now;
        expense.SupplierId = SelectedSupplier?.Id;
        expense.Description = description;
        expense.LineItems = modelLineItems;
        expense.Quantity = totalQuantity;
        expense.UnitPrice = averageUnitPrice;
        expense.Amount = Subtotal;
        expense.TaxRate = TaxRateToSave();
        expense.TaxAmount = TaxAmount;
        expense.TaxCodeId = ModalTaxCodeId;
        expense.TaxParts = TaxPartsToSave();
        expense.PricesIncludeTax = ModalPricesIncludeTax;
        expense.SupplyPlace = SupplyPlaceToSave();
        expense.ShippingCost = ModalShipping;
        expense.Discount = ModalDiscount;
        expense.Fee = ModalFee;
        expense.Total = Total;
        expense.PaymentMethod = PaymentMethodExtensions.ParseDisplayName(SelectedPaymentMethod);
        expense.Notes = ModalNotes;
        expense.UpdatedAt = DateTime.UtcNow;
        expense.OriginalCurrency = SaveCurrency;
        ApplyBillChoice(expense);
        expense.Gst = IndiaExpense.GstToSave(expense.Gst);
        ReverseChargePurchases.Issue(companyData, expense);
        expense.Tds = SupplierTds.DeductionFor(companyData, expense);
        var laterTds = SupplierTds.RedoLaterBills(companyData, expense);
        UsdConversion.Apply(companyData, expense, SaveRate);
        var editedQueued = UsdConversion.Snapshot(companyData, [queueKey]);

        // Handle receipt. The form loads an existing receipt's OriginalFilePath, so only a different
        // path means Change picked a new file.
        var (addedReceipts, removedReceipts) = ApplyAttachments(companyData, expense, "Expense", SelectedSupplier?.Name ?? "");

        // Adjust inventory with net diff (single adjustment per product)
        var editResults = AdjustInventoryForEdit(companyData, expense, original.LineItems, modelLineItems, isExpense: true, previousDate: original.Date);

        var assetChange = ApplyAssetChoice(companyData, expense, costBeforeEdit, currencyBeforeEdit);

        var capturedAdded = addedReceipts;
        var capturedRemoved = removedReceipts;
        // Snapshot the NEW state so redo restores the edit itself.
        var edited = CaptureTransactionState(expense);
        var action = new DelegateAction(
            $"Edit expense {EditingTransactionId}",
            () =>
            {
                RestoreTransactionState(expense, original);
                foreach (var later in laterTds)
                    later.Undo();
                SyncDocumentsToRecord(companyData, expense, "Expense");
                UsdConversion.Restore(companyData, [queueKey], originalQueued);
                foreach (var r in capturedAdded)
                    companyData.Receipts.RemoveRecord(r);
                foreach (var r in capturedRemoved)
                    companyData.Receipts.RestoreRecord(r);
                RevertInventoryAdjustments(companyData, editResults);
                assetChange?.Undo();
                // Everything above was saved while the record had its new id, so it takes its old id back last and the rename carries all of it along.
                if (renamedId != oldId) App.CompanyManager?.ChangeExpenseId(expense, oldId);
                RaiseTransactionSaved();
            },
            () =>
            {
                if (renamedId != oldId) App.CompanyManager?.ChangeExpenseId(expense, renamedId);
                RestoreTransactionState(expense, edited);
                foreach (var later in laterTds)
                    later.Redo();
                SyncDocumentsToRecord(companyData, expense, "Expense");
                UsdConversion.Restore(companyData, [queueKey], editedQueued);
                foreach (var r in capturedRemoved)
                    companyData.Receipts.RemoveRecord(r);
                foreach (var r in capturedAdded)
                    companyData.Receipts.RestoreRecord(r);
                editResults = AdjustInventoryForEdit(companyData, expense, original.LineItems, modelLineItems, isExpense: true, previousDate: original.Date);
                assetChange?.Redo();
                RaiseTransactionSaved();
            });

        App.UndoRedoManager.RecordAction(action);
        App.CompanyManager?.MarkAsChanged();
        RaiseTransactionSaved();

        ShowEditInventoryNotifications(editResults);
        return true;
    }

    /// <summary>
    /// Makes the expense a bill when Paid is unticked, keeping its due date and the day it was paid.
    /// A bill stays a bill once paid, so its history is kept; an expense paid on the day has neither date.
    /// </summary>
    private void ApplyBillChoice(Expense expense)
    {
        var isBill = !ModalBillPaid || IsEditingBill;
        var paidBefore = expense.PaidDate;
        expense.DueDate = isBill ? (ModalBillDueDate?.Date ?? expense.Date.Date.AddDays(30)) : null;
        expense.PaidDate = isBill && ModalBillPaid ? (ModalBillPaidDate?.Date ?? DateTime.Today) : null;
        // A payment changed by hand is no longer the bank match's to take back.
        if (expense.PaidDate != paidBefore)
            expense.PaidByBankLineId = null;
    }

    /// <summary>Records a bill as paid today, with undo. Editing it sets another day.</summary>
    public void MarkBillPaid(ExpenseDisplayItem? item)
    {
        var companyData = App.CompanyManager?.CompanyData;
        var expense = companyData?.Expenses.FirstOrDefault(e => e.Id == item?.Id);
        if (expense == null || expense.IsPaid) return;

        var paidOn = DateTime.Today;
        void SetPaid(DateTime? date, ExpenseGst? gst)
        {
            expense.PaidDate = date;
            expense.Gst = gst;
            ReturnRefunds.FollowBill(companyData!, expense);
        }

        var unpaidGst = expense.Gst;
        expense.PaidDate = paidOn;
        ReverseChargePurchases.Issue(companyData!, expense);
        var paidGst = expense.Gst;
        SetPaid(paidOn, paidGst);
        App.UndoRedoManager.RecordAction(new DelegateAction(
            $"Mark bill {expense.Id} as paid",
            () => { SetPaid(null, unpaidGst); RaiseTransactionSaved(); },
            () => { SetPaid(paidOn, paidGst); RaiseTransactionSaved(); }));
        App.CompanyManager?.MarkAsChanged();
        RaiseTransactionSaved();
    }

    protected override string CounterpartyNameOf(CompanyData companyData, Transaction transaction) =>
        transaction is Expense expense && !string.IsNullOrEmpty(expense.SupplierId)
            ? companyData.GetSupplier(expense.SupplierId)?.Name ?? string.Empty
            : string.Empty;

    private Receipt? CreateReceipt(CompanyData companyData, string transactionId, string transactionType, string supplier)
    {
        if (string.IsNullOrEmpty(ReceiptFilePath)) return null;

        var fileInfo = new FileInfo(ReceiptFilePath);
        var fileType = Core.Services.MimeTypes.For(ReceiptFilePath);

        // A receipt is only worth keeping with its file in it.
        string fileData;
        try
        {
            if (!fileInfo.Exists)
                throw new FileNotFoundException("The file could not be found.".Translate(), ReceiptFilePath);
            fileData = Convert.ToBase64String(SharedFileReader.ReadAllBytes(ReceiptFilePath));
        }
        catch (Exception ex)
        {
            UserFileFailure.Report(App.ErrorLogger, ex, "Failed to read receipt file", ErrorCategory.FileSystem, "ReceiptFileUnreadable");
            App.AddNotification("Warning".Translate(), "Could not attach receipt file: {0}".TranslateFormat(ErrorText.For(ex)), NotificationType.Warning);
            return null;
        }

        var receiptId = new IdGenerator(companyData).NextReceiptId();

        return new Receipt
        {
            Id = receiptId,
            TransactionId = transactionId,
            TransactionType = transactionType,
            FileName = fileInfo.Name,
            FileType = fileType,
            FileSize = fileInfo.Length,
            FileData = fileData,
            OriginalFilePath = ReceiptFilePath,
            Amount = Total,
            Date = ModalDate?.DateTime ?? DateTime.Now,
            Supplier = supplier,
            Source = "Manual",
            CreatedAt = DateTime.UtcNow
        };
    }

    private static TransactionState CaptureTransactionState(Expense expense)
    {
        var state = TransactionState.Capture(expense, expense.SupplierId);
        state.DueDate = expense.DueDate;
        state.PaidDate = expense.PaidDate;
        state.PaidByBankLineId = expense.PaidByBankLineId;
        state.StockCostAfterDiscount = expense.StockCostAfterDiscount;
        state.Gst = expense.Gst;
        state.Tds = expense.Tds?.Copy();
        return state;
    }

    private static void RestoreTransactionState(Expense expense, TransactionState state)
    {
        state.RestoreTo(expense);
        expense.SupplierId = state.CounterpartyId;
        expense.DueDate = state.DueDate;
        expense.PaidDate = state.PaidDate;
        expense.PaidByBankLineId = state.PaidByBankLineId;
        expense.StockCostAfterDiscount = state.StockCostAfterDiscount;
        expense.Gst = state.Gst;
        expense.Tds = state.Tds?.Copy();
    }

    #endregion

    #region Navigation Aliases

    [RelayCommand]
    private void OpenCreateSupplier() => OpenCreateCounterparty();

    #endregion

}

/// <summary>
/// Line item for expense form.
/// </summary>
public class ExpenseLineItem : TransactionLineItemBase
{
}

/// <summary>
/// Helper class for capturing transaction state for undo/redo.
/// </summary>
internal class TransactionState
{
    public DateTime Date { get; set; }
    public string? CounterpartyId { get; set; }
    public string Description { get; set; } = string.Empty;
    public List<LineItem> LineItems { get; set; } = [];
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal Amount { get; set; }
    public decimal Subtotal { get; set; }
    public decimal TaxRate { get; set; }
    public decimal TaxAmount { get; set; }
    public string? TaxCodeId { get; set; }
    public List<RecordedTaxPart> TaxParts { get; set; } = [];
    public bool PricesIncludeTax { get; set; }
    public SupplyPlace? SupplyPlace { get; set; }
    public decimal ShippingCost { get; set; }
    public decimal Discount { get; set; }
    public decimal Fee { get; set; }
    public decimal Total { get; set; }
    public PaymentMethod PaymentMethod { get; set; }
    public RevenuePaymentStatus PaymentStatus { get; set; } = RevenuePaymentStatus.Paid;
    public string Notes { get; set; } = string.Empty;
    public string ReferenceNumber { get; set; } = string.Empty;
    public string? ReceiptId { get; set; }
    public bool IsPendingConversion { get; set; }
    // The USD and currency fields are captured too, because dashboard totals read EffectiveTotalUSD and undo would leave them stale.
    public string OriginalCurrency { get; set; } = "USD";
    public decimal TotalUSD { get; set; }
    public decimal UnitPriceUSD { get; set; }
    public decimal ShippingCostUSD { get; set; }
    public decimal TaxAmountUSD { get; set; }
    public decimal DiscountUSD { get; set; }
    public decimal FeeUSD { get; set; }
    // A bill's dates, which only an expense has.
    public DateTime? DueDate { get; set; }
    public DateTime? PaidDate { get; set; }
    public string? PaidByBankLineId { get; set; }
    public bool StockCostAfterDiscount { get; set; }
    public ExpenseGst? Gst { get; set; }
    public SupplierTdsDeduction? Tds { get; set; }

    /// <summary>The fields an edit can change that every transaction has. The caller adds anything of its own.</summary>
    public static TransactionState Capture(Transaction transaction, string? counterpartyId) => new()
    {
        Date = transaction.Date,
        CounterpartyId = counterpartyId,
        Description = transaction.Description,
        LineItems = transaction.LineItems.ToList(),
        Quantity = transaction.Quantity,
        UnitPrice = transaction.UnitPrice,
        Amount = transaction.Amount,
        TaxRate = transaction.TaxRate,
        TaxAmount = transaction.TaxAmount,
        TaxCodeId = transaction.TaxCodeId,
        TaxParts = [.. transaction.TaxParts.Select(p => p.Clone())],
        PricesIncludeTax = transaction.PricesIncludeTax,
        SupplyPlace = CopyOf(transaction.SupplyPlace),
        ShippingCost = transaction.ShippingCost,
        Discount = transaction.Discount,
        Fee = transaction.Fee,
        Total = transaction.Total,
        PaymentMethod = transaction.PaymentMethod,
        Notes = transaction.Notes,
        ReferenceNumber = transaction.ReferenceNumber,
        ReceiptId = transaction.ReceiptId,
        IsPendingConversion = transaction.IsPendingConversion,
        OriginalCurrency = transaction.OriginalCurrency,
        TotalUSD = transaction.TotalUSD,
        UnitPriceUSD = transaction.UnitPriceUSD,
        ShippingCostUSD = transaction.ShippingCostUSD,
        TaxAmountUSD = transaction.TaxAmountUSD,
        DiscountUSD = transaction.DiscountUSD,
        FeeUSD = transaction.FeeUSD
    };

    private static SupplyPlace? CopyOf(SupplyPlace? place) =>
        place == null ? null : new SupplyPlace { Country = place.Country, Region = place.Region };

    /// <summary>Puts the shared fields back. The caller restores its counterparty and anything of its own.</summary>
    public void RestoreTo(Transaction transaction)
    {
        transaction.Date = Date;
        transaction.Description = Description;
        transaction.LineItems = LineItems;
        transaction.Quantity = Quantity;
        transaction.UnitPrice = UnitPrice;
        transaction.Amount = Amount;
        transaction.TaxRate = TaxRate;
        transaction.TaxAmount = TaxAmount;
        transaction.TaxCodeId = TaxCodeId;
        transaction.TaxParts = [.. TaxParts.Select(p => p.Clone())];
        transaction.PricesIncludeTax = PricesIncludeTax;
        transaction.SupplyPlace = CopyOf(SupplyPlace);
        transaction.ShippingCost = ShippingCost;
        transaction.Discount = Discount;
        transaction.Fee = Fee;
        transaction.Total = Total;
        transaction.PaymentMethod = PaymentMethod;
        transaction.Notes = Notes;
        transaction.ReferenceNumber = ReferenceNumber;
        transaction.ReceiptId = ReceiptId;
        transaction.IsPendingConversion = IsPendingConversion;
        transaction.OriginalCurrency = OriginalCurrency;
        transaction.TotalUSD = TotalUSD;
        transaction.UnitPriceUSD = UnitPriceUSD;
        transaction.ShippingCostUSD = ShippingCostUSD;
        transaction.TaxAmountUSD = TaxAmountUSD;
        transaction.DiscountUSD = DiscountUSD;
        transaction.FeeUSD = FeeUSD;
    }
}
