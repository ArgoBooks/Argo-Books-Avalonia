using System.Collections.ObjectModel;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Inventory;
using ArgoBooks.Core.Services.PurchaseOrders;
using ArgoBooks.Core.Utilities;
using ArgoBooks.Core.Validation;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Shared.Telemetry;

namespace ArgoBooks.ViewModels;

/// <summary>
/// ViewModel for Purchase Orders modals (Add, Edit, View, Receive, Delete).
/// </summary>
public partial class PurchaseOrdersModalsViewModel : ViewModelBase
{
    #region Events

    /// <summary>
    /// Raised when a purchase order is saved (added or edited).
    /// </summary>
    public event EventHandler? OrderSaved;

    /// <summary>
    /// Raised when a purchase order is deleted.
    /// </summary>
    public event EventHandler? OrderDeleted;

    /// <summary>
    /// Raised when filters are applied.
    /// </summary>
    public event EventHandler? FiltersApplied;

    /// <summary>
    /// Raised when filters are cleared.
    /// </summary>
    public event EventHandler? FiltersCleared;

    #endregion

    #region Add/Edit Modal State

    [ObservableProperty]
    private bool _isAddModalOpen;

    [ObservableProperty]
    private bool _isEditMode;

    [ObservableProperty]
    private string? _editingOrderId;

    [ObservableProperty]
    private Supplier? _selectedSupplier;

    /// <summary>What is typed in the Supplier box, so a name matching nothing becomes a new supplier on save.</summary>
    [ObservableProperty]
    private string? _selectedSupplierText;

    [ObservableProperty]
    private DateTimeOffset? _orderDate = new DateTimeOffset(DateTime.Today);

    [ObservableProperty]
    private DateTimeOffset? _expectedDeliveryDate = new DateTimeOffset(DateTime.Today.AddDays(7));

    [ObservableProperty]
    private string _shippingCost = "0";

    [ObservableProperty]
    private string _notes = string.Empty;

    [ObservableProperty]
    private string? _addModalError;

    [ObservableProperty]
    private string? _shippingCostError;

    [ObservableProperty]
    private bool _hasSupplierError;

    private sealed record LineState(string ProductId, string Quantity, string UnitCost);

    private sealed record EditState(
        string? SupplierId, DateTimeOffset? OrderDate, DateTimeOffset? ExpectedDeliveryDate,
        string ShippingCost, string Notes, Helpers.EquatableArray<LineState> LineItems);

    // The form as the edit modal opened, for change detection.
    private EditState? _original;

    private EditState Capture() => new(
        SelectedSupplier?.Id, OrderDate, ExpectedDeliveryDate, ShippingCost, Notes,
        new Helpers.EquatableArray<LineState>(LineItems.Select(li => new LineState(li.ProductId, li.Quantity, li.UnitCost))));

    /// <summary>
    /// Returns true if any data has been entered in the Add modal (when not in edit mode).
    /// </summary>
    public bool HasAddModalEnteredData =>
        !IsEditMode && (
            SelectedSupplier != null ||
            ShippingCost != "0" ||
            !string.IsNullOrWhiteSpace(Notes) ||
            LineItems.Any(li => !string.IsNullOrWhiteSpace(li.ProductId)));

    /// <summary>
    /// Returns true if any changes have been made in the Edit modal.
    /// </summary>
    public bool HasEditModalChanges => IsEditMode && Capture() != _original;

    /// <summary>
    /// Line items for the order being created/edited.
    /// </summary>
    public ObservableCollection<OrderLineItemViewModel> LineItems { get; } = [];

    /// <summary>
    /// Available suppliers for selection.
    /// </summary>
    public ObservableCollection<Supplier> AvailableSuppliers { get; } = [];

    /// <summary>
    /// Available products for adding line items.
    /// </summary>
    public ObservableCollection<Product> AvailableProducts { get; } = [];

    /// <summary>
    /// Calculated subtotal.
    /// </summary>
    public decimal CalculatedSubtotal => LineItems.Sum(li => li.Total);

    /// <summary>
    /// Calculated total.
    /// </summary>
    public decimal CalculatedTotal => CalculatedSubtotal + (decimal.TryParse(ShippingCost, out var sc) ? sc : 0);

    /// <summary>
    /// The currency of the order being edited when it isn't the company's, otherwise null. An order
    /// keeps its own currency, so its amounts load and save as recorded.
    /// </summary>
    private string? _orderCurrency;

    /// <summary>
    /// Subtotal display string.
    /// </summary>
    public string SubtotalDisplay => _orderCurrency == null
        ? CurrencyService.Format(CalculatedSubtotal)
        : CurrencyInfo.GetByCode(_orderCurrency).Format(CalculatedSubtotal);

    /// <summary>
    /// Total display string.
    /// </summary>
    public string TotalDisplay => _orderCurrency == null
        ? CurrencyService.Format(CalculatedTotal)
        : CurrencyInfo.GetByCode(_orderCurrency).Format(CalculatedTotal, includeCode: true);

    /// <summary>
    /// Modal title based on mode.
    /// </summary>
    public string AddModalTitle => IsEditMode ? "Edit Purchase Order" : "Create Purchase Order";

    partial void OnShippingCostChanged(string value)
    {
        OnPropertyChanged(nameof(CalculatedTotal));
        OnPropertyChanged(nameof(TotalDisplay));
    }

    partial void OnIsEditModeChanged(bool value) => OnPropertyChanged(nameof(AddModalTitle));

    partial void OnSelectedSupplierChanged(Supplier? value)
    {
        if (value != null)
        {
            HasSupplierError = false;
        }
    }

    private void OnOrderLineItemPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => UpdateCalculatedTotals();

    private void UpdateCalculatedTotals()
    {
        OnPropertyChanged(nameof(CalculatedSubtotal));
        OnPropertyChanged(nameof(CalculatedTotal));
        OnPropertyChanged(nameof(SubtotalDisplay));
        OnPropertyChanged(nameof(TotalDisplay));
    }

    #endregion

    #region View Modal State

    [ObservableProperty]
    private bool _isViewModalOpen;

    [ObservableProperty]
    private PurchaseOrderDisplayItem? _viewingOrder;

    /// <summary>
    /// Line items for the order being viewed.
    /// </summary>
    public ObservableCollection<ViewLineItemDisplay> ViewLineItems { get; } = [];

    #endregion

    #region Receive Modal State

    [ObservableProperty]
    private bool _isReceiveModalOpen;

    [ObservableProperty]
    private PurchaseOrderDisplayItem? _receivingOrder;

    [ObservableProperty]
    private string? _receiveModalError;

    /// <summary>
    /// Line items for receiving.
    /// </summary>
    public ObservableCollection<ReceiveLineItemViewModel> ReceiveLineItems { get; } = [];

    #endregion

    #region Delete Confirmation State

    [ObservableProperty]
    private bool _isDeleteConfirmOpen;

    #endregion

    #region Add/Edit Modal Commands

    /// <summary>
    /// Opens the add purchase order modal.
    /// </summary>
    [RelayCommand]
    public void OpenAddModal()
    {
        LoadSuppliers();
        LoadProducts();
        ClearAddModalFields();
        IsEditMode = false;
        EditingOrderId = null;

        // Add a default empty line item
        AddLineItem();

        IsAddModalOpen = true;
    }

    private const string FullAmountFormat = "0.00########";

    /// <summary>
    /// Opens the edit purchase order modal.
    /// </summary>
    public void OpenEditModal(PurchaseOrderDisplayItem item)
    {
        LoadSuppliers();
        LoadProducts();
        ClearAddModalFields();

        var companyData = App.CompanyManager?.CompanyData;

        var order = companyData?.PurchaseOrders.FirstOrDefault(o => o.Id == item.Id);
        if (order == null) return;

        // Populate fields
        IsEditMode = true;
        EditingOrderId = order.Id;
        var orderCurrency = string.IsNullOrEmpty(order.OriginalCurrency) ? "USD" : order.OriginalCurrency.ToUpperInvariant();
        _orderCurrency = string.Equals(orderCurrency, CurrencyService.CurrentCurrencyCode, StringComparison.OrdinalIgnoreCase) ? null : orderCurrency;
        SelectedSupplier = AvailableSuppliers.FirstOrDefault(s => s.Id == order.SupplierId);
        OrderDate = new DateTimeOffset(order.OrderDate);
        ExpectedDeliveryDate = new DateTimeOffset(order.ExpectedDeliveryDate);
        // Shown in full. Rounded to cents here, an edit that touched nothing else saved the
        // rounded figure back over a unit cost such as 0.125.
        ShippingCost = order.ShippingCost.ToString(FullAmountFormat);
        Notes = order.Notes;

        // Populate line items
        var products = companyData?.Products ?? [];
        foreach (var lineItem in order.LineItems)
        {
            var product = products.FirstOrDefault(p => p.Id == lineItem.ProductId);
            var vm = new OrderLineItemViewModel
            {
                CurrencyCode = _orderCurrency,
                ProductId = lineItem.ProductId,
                ProductName = product?.Name ?? "Unknown Product",
                Quantity = lineItem.Quantity.ToString(),
                UnitCost = lineItem.UnitCost.ToString(FullAmountFormat)
            };
            vm.PropertyChanged += OnOrderLineItemPropertyChanged;
            LineItems.Add(vm);
        }
        UpdateCalculatedTotals();

        _original = Capture();

        IsAddModalOpen = true;
    }

    /// <summary>
    /// Closes the add/edit modal.
    /// </summary>
    [RelayCommand]
    private void CloseAddModal()
    {
        IsAddModalOpen = false;
        ClearAddModalFields();
    }

    /// <summary>
    /// Requests to close the Add/Edit modal, showing confirmation if data was entered or changes were made.
    /// </summary>
    [RelayCommand]
    public async Task RequestCloseAddModalAsync()
    {
        var hasChanges = IsEditMode ? HasEditModalChanges : HasAddModalEnteredData;
        if (hasChanges)
        {
            var confirmed = IsEditMode
                ? await ConfirmDiscardEditsAsync()
                : await ConfirmDiscardNewAsync();
            if (!confirmed)
                return;
        }

        CloseAddModal();
    }

    // One-shot handlers for the "create entity from this modal" flows.
    private EventHandler? _supplierSavedHandler;
    private EventHandler? _productSavedHandler;

    /// <summary>
    /// Opens the create supplier modal on top of the current modal.
    /// </summary>
    [RelayCommand]
    private void OpenCreateSupplier()
    {
        var supplierModals = App.SupplierModalsViewModel;
        if (supplierModals == null) return;

        CreateModalSubscription.RearmOnce(ref _supplierSavedHandler,
            h => supplierModals.SupplierSaved += h,
            h => supplierModals.SupplierSaved -= h,
            () =>
            {
                LoadSuppliers();

                // Auto-select the supplier the user just created.
                var newSupplier = AvailableSuppliers.FirstOrDefault(sup => sup.Id == supplierModals.LastSavedSupplierId);
                if (newSupplier != null)
                    SelectedSupplier = newSupplier;
            });
        supplierModals.OpenAddModal();
    }

    /// <summary>
    /// Opens the create product modal on top of the current modal.
    /// </summary>
    [RelayCommand]
    private void OpenCreateProduct(OrderLineItemViewModel? lineItem)
    {
        var productModals = App.ProductModalsViewModel;
        if (productModals == null) return;

        CreateModalSubscription.RearmOnce(ref _productSavedHandler,
            h => productModals.ProductSaved += h,
            h => productModals.ProductSaved -= h,
            () =>
            {
                LoadProducts();

                // Auto-select the new product into the line item whose dropdown launched the create.
                if (lineItem != null)
                {
                    var newProduct = AvailableProducts.FirstOrDefault(p => p.Id == productModals.LastSavedProductId);
                    if (newProduct != null)
                        lineItem.SelectedProduct = newProduct;
                }
            });
        productModals.OpenAddModal();
    }

    /// <summary>
    /// Adds a new line item to the order.
    /// </summary>
    [RelayCommand]
    private void AddLineItem()
    {
        var vm = new OrderLineItemViewModel { CurrencyCode = _orderCurrency };
        vm.PropertyChanged += OnOrderLineItemPropertyChanged;
        LineItems.Add(vm);
        UpdateCalculatedTotals();
    }

    /// <summary>
    /// Removes a line item from the order.
    /// </summary>
    [RelayCommand]
    private void RemoveLineItem(OrderLineItemViewModel? item)
    {
        if (item == null) return;
        item.PropertyChanged -= OnOrderLineItemPropertyChanged;
        LineItems.Remove(item);
        UpdateCalculatedTotals();
    }

    /// <summary>
    /// Saves the purchase order.
    /// </summary>
    [RelayCommand]
    private async Task SaveOrder()
    {
        var savedOrderId = await TrySaveOrder();
        if (savedOrderId == null) return;

        OrderSaved?.Invoke(this, EventArgs.Empty);
        CloseAddModal();
    }

    /// <summary>
    /// Saves the purchase order and immediately opens the Send modal so the user can preview
    /// the PDF and review the email before actually sending.
    /// </summary>
    [RelayCommand]
    private async Task SaveAndPreviewOrder()
    {
        var savedOrderId = await TrySaveOrder();
        if (savedOrderId == null) return;

        OrderSaved?.Invoke(this, EventArgs.Empty);

        var companyData = App.CompanyManager?.CompanyData;
        var savedOrder = companyData?.PurchaseOrders.FirstOrDefault(o => o.Id == savedOrderId);
        if (savedOrder == null)
        {
            CloseAddModal();
            return;
        }

        CloseAddModal();
        OpenSendModal(savedOrder);
    }

    /// <summary>
    /// Validates the Add/Edit form and persists the order. Returns the saved order ID on success,
    /// or null if validation failed (errors are already surfaced on the form).
    /// </summary>
    private async Task<string?> TrySaveOrder()
    {
        AddModalError = null;
        ShippingCostError = null;
        HasSupplierError = false;

        foreach (var li in LineItems)
        {
            li.HasProductError = false;
        }

        var hasErrors = false;

        if (SelectedSupplier == null && string.IsNullOrWhiteSpace(SelectedSupplierText))
        {
            HasSupplierError = true;
            hasErrors = true;
        }

        if (LineItems.Count == 0)
        {
            AddModalError = "Please add at least one line item.".Translate();
            hasErrors = true;
        }
        else
        {
            foreach (var li in LineItems)
            {
                if (string.IsNullOrWhiteSpace(li.ProductId))
                {
                    li.HasProductError = true;
                    hasErrors = true;
                }
                if (!decimal.TryParse(li.Quantity, out var qty) || qty <= 0)
                {
                    AddModalError = "Please enter valid quantities for all line items.".Translate();
                    hasErrors = true;
                }
                if (!decimal.TryParse(li.UnitCost, out var cost) || cost < 0)
                {
                    AddModalError = "Please enter valid unit costs for all line items.".Translate();
                    hasErrors = true;
                }
            }
        }

        if (!decimal.TryParse(ShippingCost, out var shipping) || shipping < 0)
        {
            ShippingCostError = "Please enter a valid shipping cost.".Translate();
            hasErrors = true;
        }

        if (hasErrors) return null;

        var companyData = App.CompanyManager?.CompanyData;
        if (companyData == null) return null;

        // A supplier typed but never picked is created last, once everything else has passed.
        // Created first, they were added to the company even when the form was then refused.
        if (SelectedSupplier == null)
        {
            if (QuickCreate.EnsureSupplier(companyData, SelectedSupplierText) is { } typedSupplier)
            {
                LoadSuppliers();
                SelectedSupplier = AvailableSuppliers.FirstOrDefault(s => s.Id == typedSupplier.Id);
            }

            if (SelectedSupplier == null)
            {
                HasSupplierError = true;
                return null;
            }
        }

        // Fetch the order-date rate up front (like manual entry) so the saved order shows its amount
        // immediately instead of a momentary "Pending".
        await CurrencyService.WarmRateForDateAsync(OrderDate?.DateTime ?? DateTime.Today, _orderCurrency ?? CurrencyService.CurrentCurrencyCode);

        return IsEditMode && !string.IsNullOrEmpty(EditingOrderId)
            ? SaveEditedOrder(companyData, shipping)
            : SaveNewOrder(companyData, shipping);
    }

    private string SaveNewOrder(CompanyData companyData, decimal shipping)
    {
        var ids = new IdGenerator(companyData);
        var orderId = ids.NextPurchaseOrderId();
        var poNumber = ids.NextPurchaseOrderNumber();

        var lineItems = LineItems.Select(li => new PurchaseOrderLineItem
        {
            ProductId = li.ProductId,
            Quantity = decimal.Parse(li.Quantity),
            UnitCost = decimal.Parse(li.UnitCost),
            QuantityReceived = 0
        }).ToList();

        var subtotal = lineItems.Sum(li => li.Total);
        var total = subtotal + shipping;

        var order = new PurchaseOrder
        {
            Id = orderId,
            PoNumber = poNumber,
            SupplierId = SelectedSupplier!.Id,
            OrderDate = OrderDate?.DateTime ?? DateTime.Today,
            ExpectedDeliveryDate = ExpectedDeliveryDate?.DateTime ?? DateTime.Today.AddDays(7),
            LineItems = lineItems,
            Subtotal = subtotal,
            ShippingCost = shipping,
            Total = total,
            Status = PurchaseOrderStatus.Draft,
            Notes = Notes,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        order.OriginalCurrency = CurrencyService.CurrentCurrencyCode;
        ApplyUsdTotal(companyData, order);

        companyData.PurchaseOrders.Add(order);
        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.PurchaseOrderCreated);
        companyData.MarkAsModified();

        App.UndoRedoManager.RecordAction(new DelegateAction(
            $"Create order '{poNumber}'",
            () =>
            {
                companyData.PurchaseOrders.RemoveRecord(order);
                UsdConversion.Set(companyData, UsdConversion.KeyOf(order), null);
                companyData.MarkAsModified();
                OrderSaved?.Invoke(this, EventArgs.Empty);
            },
            () =>
            {
                companyData.PurchaseOrders.RestoreRecord(order);
                UsdConversion.Requeue(companyData, order);
                companyData.MarkAsModified();
                OrderSaved?.Invoke(this, EventArgs.Empty);
            }));

        return order.Id;
    }

    /// <summary>
    /// Stores the order's USD total at its order date's rate in its own currency, or leaves it
    /// pending and queued until that rate is held.
    /// </summary>
    private static void ApplyUsdTotal(CompanyData companyData, PurchaseOrder order)
    {
        UsdConversion.Apply(companyData, order,
            UsdConversion.CachedRate(order.OriginalCurrency, order.OrderDate));
    }

    private string? SaveEditedOrder(CompanyData companyData, decimal shipping)
    {
        var order = companyData.PurchaseOrders.FirstOrDefault(o => o.Id == EditingOrderId);
        if (order == null) return null;
        if (!HasEditModalChanges) return order.Id;

        var history = HistoryFields.PurchaseOrder.Capture(order);
        // Store old values for undo
        var oldSupplierId = order.SupplierId;
        var oldOrderDate = order.OrderDate;
        var oldExpectedDate = order.ExpectedDeliveryDate;
        var oldLineItems = order.LineItems.ToList();
        var oldSubtotal = order.Subtotal;
        var oldShipping = order.ShippingCost;
        var oldTotal = order.Total;
        var oldNotes = order.Notes;
        // Currency-conversion fields are changed by ApplyUsdTotal below, which also queues or
        // unqueues the order, so undo and redo put them back and queue the order to match.
        var oldOriginalCurrency = order.OriginalCurrency;
        var oldTotalUSD = order.TotalUSD;
        var oldIsPendingConversion = order.IsPendingConversion;

        // Update order
        order.SupplierId = SelectedSupplier!.Id;
        order.OrderDate = OrderDate?.DateTime ?? DateTime.Today;
        order.ExpectedDeliveryDate = ExpectedDeliveryDate?.DateTime ?? DateTime.Today.AddDays(7);
        order.LineItems = LineItems.Select(li => new PurchaseOrderLineItem
        {
            ProductId = li.ProductId,
            Quantity = decimal.Parse(li.Quantity),
            UnitCost = decimal.Parse(li.UnitCost),
            QuantityReceived = 0
        }).ToList();
        order.Subtotal = order.LineItems.Sum(li => li.Total);
        order.ShippingCost = shipping;
        order.Total = order.Subtotal + shipping;
        order.Notes = Notes;
        order.UpdatedAt = DateTime.UtcNow;
        ApplyUsdTotal(companyData, order);
        companyData.MarkAsModified();

        // Record undo action. Capture the NEW values as locals so redo restores the edit itself.
        var editedOrder = order;
        var newLineItems = order.LineItems.ToList();
        var newSupplierId = order.SupplierId;
        var newOrderDate = order.OrderDate;
        var newExpectedDate = order.ExpectedDeliveryDate;
        var newSubtotal = order.Subtotal;
        var newShipping = order.ShippingCost;
        var newTotal = order.Total;
        var newNotes = order.Notes;
        // Post-ApplyUsdTotal currency state, captured so redo restores the edited conversion.
        var newOriginalCurrency = order.OriginalCurrency;
        var newTotalUSD = order.TotalUSD;
        var newIsPendingConversion = order.IsPendingConversion;
        HistoryFields.PurchaseOrder.Note(history, order);
        App.UndoRedoManager.RecordAction(new DelegateAction(
            $"Edit order '{order.PoNumber}'",
            () =>
            {
                editedOrder.SupplierId = oldSupplierId;
                editedOrder.OrderDate = oldOrderDate;
                editedOrder.ExpectedDeliveryDate = oldExpectedDate;
                editedOrder.LineItems = oldLineItems;
                editedOrder.Subtotal = oldSubtotal;
                editedOrder.ShippingCost = oldShipping;
                editedOrder.Total = oldTotal;
                editedOrder.Notes = oldNotes;
                editedOrder.OriginalCurrency = oldOriginalCurrency;
                editedOrder.TotalUSD = oldTotalUSD;
                editedOrder.IsPendingConversion = oldIsPendingConversion;
                UsdConversion.Requeue(companyData, editedOrder);
                companyData.MarkAsModified();
                OrderSaved?.Invoke(this, EventArgs.Empty);
            },
            () =>
            {
                editedOrder.SupplierId = newSupplierId;
                editedOrder.OrderDate = newOrderDate;
                editedOrder.ExpectedDeliveryDate = newExpectedDate;
                editedOrder.LineItems = newLineItems;
                editedOrder.Subtotal = newSubtotal;
                editedOrder.ShippingCost = newShipping;
                editedOrder.Total = newTotal;
                editedOrder.Notes = newNotes;
                editedOrder.OriginalCurrency = newOriginalCurrency;
                editedOrder.TotalUSD = newTotalUSD;
                editedOrder.IsPendingConversion = newIsPendingConversion;
                UsdConversion.Requeue(companyData, editedOrder);
                companyData.MarkAsModified();
                OrderSaved?.Invoke(this, EventArgs.Empty);
            }));

        return order.Id;
    }

    private void LoadSuppliers()
    {
        OptionLoader.Fill(AvailableSuppliers, OptionLoader.Suppliers(App.CompanyManager?.CompanyData));
    }

    private void LoadProducts()
    {
        AvailableProducts.Clear();
        var companyData = App.CompanyManager?.CompanyData;
        if (companyData?.Products == null) return;

        foreach (var product in companyData.Products.OrderBy(p => p.Name))
        {
            AvailableProducts.Add(product);
        }
    }

    private void ClearAddModalFields()
    {
        SelectedSupplier = null;
        SelectedSupplierText = null;
        OrderDate = new DateTimeOffset(DateTime.Today);
        ExpectedDeliveryDate = new DateTimeOffset(DateTime.Today.AddDays(7));
        ShippingCost = "0";
        Notes = string.Empty;
        AddModalError = null;
        ShippingCostError = null;
        HasSupplierError = false;
        _orderCurrency = null;
        foreach (var li in LineItems)
            li.PropertyChanged -= OnOrderLineItemPropertyChanged;
        LineItems.Clear();
        IsEditMode = false;
        EditingOrderId = null;
    }

    #endregion

    #region View Modal Commands

    /// <summary>
    /// Opens the view order modal.
    /// </summary>
    public void OpenViewModal(PurchaseOrderDisplayItem item)
    {
        ViewingOrder = item;
        LoadViewLineItems(item.Id);
        IsViewModalOpen = true;
    }

    /// <summary>
    /// Closes the view modal.
    /// </summary>
    [RelayCommand]
    private void CloseViewModal()
    {
        IsViewModalOpen = false;
        ViewingOrder = null;
        ViewLineItems.Clear();
    }

    private void LoadViewLineItems(string orderId)
    {
        ViewLineItems.Clear();
        var companyData = App.CompanyManager?.CompanyData;

        var order = companyData?.PurchaseOrders.FirstOrDefault(o => o.Id == orderId);
        if (order == null) return;

        var products = companyData?.Products ?? [];
        var currency = string.Equals(order.OriginalCurrency, CurrencyService.CurrentCurrencyCode, StringComparison.OrdinalIgnoreCase)
            ? null
            : string.IsNullOrEmpty(order.OriginalCurrency) ? "USD" : order.OriginalCurrency;
        foreach (var li in order.LineItems)
        {
            var product = products.FirstOrDefault(p => p.Id == li.ProductId);
            ViewLineItems.Add(new ViewLineItemDisplay
            {
                CurrencyCode = currency,
                ProductName = product?.Name ?? "Unknown Product",
                ProductSku = product?.Sku ?? "-",
                Unit = product?.UnitOfMeasure,
                Quantity = li.Quantity,
                QuantityReceived = li.QuantityReceived,
                UnitCost = li.UnitCost,
                Total = li.Total
            });
        }
    }

    #endregion

    #region Receive Modal Commands

    /// <summary>
    /// Opens the receive order modal.
    /// </summary>
    public void OpenReceiveModal(PurchaseOrderDisplayItem item)
    {
        ReceivingOrder = item;
        LoadReceiveLineItems(item.Id);
        ReceiveModalError = null;
        IsReceiveModalOpen = true;
    }

    /// <summary>
    /// Closes the receive modal.
    /// </summary>
    [RelayCommand]
    private void CloseReceiveModal()
    {
        IsReceiveModalOpen = false;
        ReceivingOrder = null;
        ReceiveLineItems.Clear();
        ReceiveModalError = null;
    }

    /// <summary>
    /// Confirms receiving items.
    /// </summary>
    [RelayCommand]
    private void ConfirmReceive()
    {
        ReceiveModalError = null;

        if (ReceivingOrder == null) return;

        // Validate quantities
        foreach (var li in ReceiveLineItems)
        {
            if (!decimal.TryParse(li.ReceivingQuantity, out var qty) || qty < 0)
            {
                ReceiveModalError = "Please enter valid quantities.".Translate();
                return;
            }
            if (qty > li.Remaining)
            {
                ReceiveModalError = $"Cannot receive more than remaining quantity ({li.Remaining}) for {li.ProductName}.";
                return;
            }
        }

        // Nothing to do if no quantities were entered; skip work and undo record.
        if (ReceiveLineItems.All(li => !decimal.TryParse(li.ReceivingQuantity, out var q) || q == 0))
        {
            CloseReceiveModal();
            return;
        }

        var companyData = App.CompanyManager?.CompanyData;

        var order = companyData?.PurchaseOrders.FirstOrDefault(o => o.Id == ReceivingOrder.Id);
        if (companyData == null || order == null) return;

        var history = HistoryFields.PurchaseOrder.Capture(order);
        // Store old values for undo
        var oldLineItemReceived = order.LineItems.Select(li => li.QuantityReceived).ToList();
        var oldStatus = order.Status;

        // Apply received quantities
        var received = new List<(PurchaseOrderLineItem Line, decimal Quantity)>();
        for (var i = 0; i < ReceiveLineItems.Count && i < order.LineItems.Count; i++)
        {
            if (decimal.TryParse(ReceiveLineItems[i].ReceivingQuantity, out var qty) && qty > 0)
            {
                order.LineItems[i].QuantityReceived += qty;
                received.Add((order.LineItems[i], qty));
            }
        }
        var receiptsBefore = order.UnstockedReceipts.Count;
        var stockChanges = InventoryStockService.ReceivePurchaseOrder(companyData, order, received);
        var addedReceipts = order.UnstockedReceipts.Skip(receiptsBefore).ToList();

        // Update order status
        if (order.IsFullyReceived)
        {
            order.Status = PurchaseOrderStatus.Received;
        }
        else if (order.LineItems.Any(li => li.QuantityReceived > 0))
        {
            order.Status = PurchaseOrderStatus.PartiallyReceived;
        }

        order.UpdatedAt = DateTime.UtcNow;
        companyData.MarkAsModified();

        // Record undo action
        var receivedOrder = order;
        var newLineItemReceived = order.LineItems.Select(li => li.QuantityReceived).ToList();
        var newStatus = order.Status;

        HistoryFields.PurchaseOrder.Note(history, order);
        App.UndoRedoManager.RecordAction(new DelegateAction(
            $"Receive items for '{order.PoNumber}'",
            () =>
            {
                for (var i = 0; i < receivedOrder.LineItems.Count; i++)
                    receivedOrder.LineItems[i].QuantityReceived = oldLineItemReceived[i];

                var stockBeforeUndo = stockChanges.Select(c => c.Item.InStock).ToList();
                InventoryStockService.Revert(companyData, stockChanges);
                for (var i = 0; i < stockChanges.Count; i++)
                {
                    if (!stockChanges[i].WasCreated)
                        App.CheckAndNotifyStockStatus(stockChanges[i].Item, stockBeforeUndo[i]);
                }
                receivedOrder.UnstockedReceipts.RemoveAll(addedReceipts.Contains);
                receivedOrder.Status = oldStatus;
                companyData.MarkAsModified();
                OrderSaved?.Invoke(this, EventArgs.Empty);
            },
            () =>
            {
                for (var i = 0; i < receivedOrder.LineItems.Count; i++)
                    receivedOrder.LineItems[i].QuantityReceived = newLineItemReceived[i];

                var redoReceiptsBefore = receivedOrder.UnstockedReceipts.Count;
                stockChanges = InventoryStockService.ReceivePurchaseOrder(companyData, receivedOrder, received);
                addedReceipts = receivedOrder.UnstockedReceipts.Skip(redoReceiptsBefore).ToList();
                receivedOrder.Status = newStatus;
                companyData.MarkAsModified();
                OrderSaved?.Invoke(this, EventArgs.Empty);
            }));

        OrderSaved?.Invoke(this, EventArgs.Empty);
        CloseReceiveModal();
    }

    private void LoadReceiveLineItems(string orderId)
    {
        ReceiveLineItems.Clear();
        var companyData = App.CompanyManager?.CompanyData;

        var order = companyData?.PurchaseOrders.FirstOrDefault(o => o.Id == orderId);
        if (order == null) return;

        var products = companyData?.Products ?? [];
        foreach (var li in order.LineItems)
        {
            var product = products.FirstOrDefault(p => p.Id == li.ProductId);
            ReceiveLineItems.Add(new ReceiveLineItemViewModel
            {
                ProductId = li.ProductId,
                ProductName = product?.Name ?? "Unknown Product",
                Ordered = li.Quantity,
                Received = li.QuantityReceived,
                Remaining = li.Quantity - li.QuantityReceived,
                ReceivingQuantity = "0"
            });
        }
    }

    #endregion

    #region Delete Confirmation Commands

    /// <summary>
    /// Opens the delete confirmation dialog.
    /// </summary>
    public async void OpenDeleteConfirm(PurchaseOrderDisplayItem item)
    {
        try
        {
            if (!await ConfirmDeleteAsync("Delete Purchase Order".Translate(),
                    "Are you sure you want to delete this purchase order?\n\nPO #: {0}\nTotal: {1}".TranslateFormat(item.PoNumber, item.TotalDisplay)))
                return;

            var companyData = App.CompanyManager?.CompanyData;
            var order = companyData?.PurchaseOrders.FirstOrDefault(o => o.Id == item.Id);
            if (companyData == null || order == null) return;

            // The bill counts on the order's receipts for its stock, so it goes first.
            if (await BlockIfInUseAsync(
                    usages => "This purchase order cannot be deleted because it is referenced by one or more: {0}.".TranslateFormat(usages),
                    (companyData.Expenses.Any(e => e.PurchaseOrderId == order.Id), "Expense".Translate())))
                return;

            // The stock the order's receipts added leaves with it and comes back on undo.
            List<StockChange> stockChanges = [];
            RemoveWithUndo(companyData, companyData.PurchaseOrders, order, $"Delete order '{item.PoNumber}'",
                () => OrderDeleted?.Invoke(this, EventArgs.Empty),
                onRemove: () =>
                {
                    UsdConversion.Set(companyData, UsdConversion.KeyOf(order), null);
                    stockChanges = InventoryStockService.TakeBackPurchaseOrder(companyData, order);
                    foreach (var change in stockChanges)
                        App.CheckAndNotifyStockStatus(change.Item, change.OldStock);
                },
                onRestore: () =>
                {
                    UsdConversion.Requeue(companyData, order);
                    InventoryStockService.Revert(companyData, stockChanges);
                });
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.UI, "PurchaseOrder.OpenDeleteConfirm");
        }
    }

    #endregion

    #region Record Bill

    /// <summary>
    /// Opens the supplier's bill for what the order has received: the one already recorded for it,
    /// or a new one filled in from the order.
    /// </summary>
    public void RecordBill(PurchaseOrderDisplayItem item)
    {
        var companyData = App.CompanyManager?.CompanyData;
        var order = companyData?.PurchaseOrders.FirstOrDefault(o => o.Id == item.Id);
        if (companyData == null || order == null || App.ExpenseModalsViewModel is not { } expenses) return;

        var bill = companyData.Expenses.FirstOrDefault(e => e.PurchaseOrderId == order.Id);
        // A return points at the bill's lines and amounts, so the bill stays as it is while it has one.
        if (bill != null && companyData.Returns.Any(r => r.OriginalTransactionId == bill.Id))
            _ = App.ShowInfoDialogAsync("Record Bill".Translate(),
                "The bill for this order, {0}, has a return, so it can't be changed. You can find it on the Expenses page.".TranslateFormat(bill.Id));
        else if (bill != null)
            expenses.OpenEditModal(new ExpenseDisplayItem { Id = bill.Id });
        else
            expenses.OpenRecordBillModal(order);
    }

    #endregion

    #region Send Modal State

    [ObservableProperty]
    private bool _isSendModalOpen;

    [ObservableProperty]
    private bool _isSendFullscreen;

    [ObservableProperty]
    private PurchaseOrder? _sendingOrder;

    /// <summary>
    /// Modal width. The compact post-send / in-flight states drop to a small
    /// "confirmation card" size so the success/spinner content isn't swimming
    /// in a 1080x840 frame. Fullscreen wins (NaN = stretch).
    /// </summary>
    public double SendModalWidth => IsSendFullscreen
        ? double.NaN
        : ((IsSendSuccess || IsSending) ? 420 : 1080);

    public double SendModalHeight => IsSendFullscreen
        ? double.NaN
        : ((IsSendSuccess || IsSending) ? 360 : 840);

    partial void OnIsSendFullscreenChanged(bool value)
    {
        OnPropertyChanged(nameof(SendModalWidth));
        OnPropertyChanged(nameof(SendModalHeight));
    }

    partial void OnIsSendSuccessChanged(bool value)
    {
        if (value) IsSendFullscreen = false;
        OnPropertyChanged(nameof(SendModalWidth));
        OnPropertyChanged(nameof(SendModalHeight));
        OnPropertyChanged(nameof(ShowSendControls));
    }

    partial void OnIsSendingChanged(bool value)
    {
        OnPropertyChanged(nameof(SendModalWidth));
        OnPropertyChanged(nameof(SendModalHeight));
        OnPropertyChanged(nameof(ShowSendControls));
    }

    [ObservableProperty]
    private string _sendRecipientEmail = string.Empty;

    [ObservableProperty]
    private string _sendCcEmail = string.Empty;

    [ObservableProperty]
    private string _sendBccEmail = string.Empty;

    [ObservableProperty]
    private bool _isSendCcBccExpanded;

    [ObservableProperty]
    private string _sendSubject = string.Empty;

    [ObservableProperty]
    private string _sendBody = string.Empty;

    [ObservableProperty]
    private string _sendPdfFilename = string.Empty;

    [ObservableProperty]
    private Bitmap? _sendPdfPreview;

    [ObservableProperty]
    private bool _isSending;

    [ObservableProperty]
    private string? _sendError;

    [ObservableProperty]
    private bool _isSendSuccess;

    /// <summary>
    /// Raw PDF bytes for the order being sent. Held so the Download button and the
    /// actual send call reuse the same render output rather than regenerating.
    /// </summary>
    private byte[]? _sendPdfBytes;

    /// <summary>Counts the send form's openings and closings, so a render that finishes late can't fill in the PDF for a different order.</summary>
    private int _sendRender;

    /// <summary>
    /// Cancellation source for an in-flight send. The Cancel button trips this so the
    /// HTTP request aborts instead of hanging the user behind the sending overlay.
    /// </summary>
    private CancellationTokenSource? _sendCts;

    public bool HasSendError => !string.IsNullOrEmpty(SendError);

    /// <summary>
    /// Visibility helper for the footer controls that only make sense while the user is
    /// composing the email (fullscreen toggle, Download PDF, Send). Hidden while the send
    /// is in flight (replaced by Cancel) and after success (replaced by Close).
    /// </summary>
    public bool ShowSendControls => !IsSendSuccess && !IsSending;

    partial void OnSendErrorChanged(string? value) => OnPropertyChanged(nameof(HasSendError));

    #endregion

    #region Send Modal Commands

    /// <summary>
    /// Opens the Send modal for the given display item.
    /// </summary>
    public void OpenSendModal(PurchaseOrderDisplayItem item)
    {
        var companyData = App.CompanyManager?.CompanyData;
        var order = companyData?.PurchaseOrders.FirstOrDefault(o => o.Id == item.Id);
        if (order == null) return;
        OpenSendModal(order);
    }

    /// <summary>
    /// Opens the Send modal with the given order pre-filled.
    /// </summary>
    public void OpenSendModal(PurchaseOrder order)
    {
        var companyData = App.CompanyManager?.CompanyData;
        if (companyData == null) return;

        SendingOrder = order;
        SendError = null;
        IsSendSuccess = false;
        IsSending = false;
        IsSendCcBccExpanded = false;

        var settings = companyData.Settings.PurchaseOrderEmail;

        var supplier = companyData.GetSupplier(order.SupplierId);
        SendRecipientEmail = supplier?.Email ?? string.Empty;
        SendCcEmail = string.Empty;
        SendBccEmail = settings.BccEmail;
        SendSubject = PurchaseOrderEmailService.FillTemplate(settings.SubjectTemplate, order, companyData);
        SendBody = PurchaseOrderEmailService.FillTemplate(settings.BodyTemplate, order, companyData);
        SendPdfFilename = $"{SafeFileName.Create(order.PoNumber, "PurchaseOrder", replaceSpaces: true)}.pdf";

        SendPdfPreview?.Dispose();
        SendPdfPreview = null;
        _sendPdfBytes = null;

        IsSendModalOpen = true;

        _ = GenerateSendPreviewAsync(order, companyData, ++_sendRender);
    }

    [RelayCommand]
    private void CloseSendModal()
    {
        // If a send is in flight when the modal closes, abort it so we don't leak
        // a hanging HTTP call that flips status to Sent after the user moved on.
        _sendCts?.Cancel();
        _sendCts?.Dispose();
        _sendCts = null;

        IsSendModalOpen = false;
        IsSendFullscreen = false;
        SendingOrder = null;
        SendError = null;
        IsSendSuccess = false;
        IsSending = false;
        SendPdfPreview?.Dispose();
        SendPdfPreview = null;
        _sendPdfBytes = null;
        _sendRender++;
    }

    /// <summary>
    /// Aborts the in-flight send. The footer swaps to a single Cancel button while IsSending
    /// is true, and this is what that button calls.
    /// </summary>
    [RelayCommand]
    private void CancelSend()
    {
        _sendCts?.Cancel();
    }

    [RelayCommand]
    private void ToggleSendFullscreen() => IsSendFullscreen = !IsSendFullscreen;

    [RelayCommand]
    private void ToggleCcBcc() => IsSendCcBccExpanded = !IsSendCcBccExpanded;

    [RelayCommand]
    private void DismissSendError() => SendError = null;

    [RelayCommand]
    private async Task DownloadSendPdfAsync()
    {
        try
        {
            if (SendingOrder == null) return;

            var companyData = App.CompanyManager?.CompanyData;
            if (companyData == null) return;

            _sendPdfBytes ??= PurchaseOrderPdfRenderer.Render(SendingOrder, companyData, preparedInLine: !App.HasPremiumFeatures);

            var topLevel = App.DesktopMainWindow;

            if (topLevel?.StorageProvider == null) return;

            var saved = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save Purchase Order PDF".Translate(),
                SuggestedFileName = SendPdfFilename,
                DefaultExtension = "pdf",
                FileTypeChoices =
                [
                    Utilities.FilePickerTypes.PdfFileType
                ]
            });

            if (saved == null) return;

            await File.WriteAllBytesAsync(saved.Path.LocalPath, _sendPdfBytes);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.Export, "PurchaseOrder.DownloadPdf");
            SendError = "Could not save the PDF: {0}".TranslateFormat(ErrorText.For(ex));
        }
    }

    [RelayCommand]
    private async Task SendOrderAsync()
    {
        SendError = null;

        if (SendingOrder == null) return;

        var companyData = App.CompanyManager?.CompanyData;
        if (companyData == null) return;

        var recipient = SendRecipientEmail?.Trim() ?? string.Empty;
        var storedEmail = companyData.GetSupplier(SendingOrder.SupplierId)?.Email;
        if (recipient.Length == 0 || !DataValidator.IsValidOrUnchangedEmail(recipient, storedEmail))
        {
            SendError = "Please enter a valid recipient email address.".Translate();
            return;
        }

        var subject = SendSubject?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(subject))
        {
            SendError = "Please enter an email subject.".Translate();
            return;
        }

        // If the recipient differs from the supplier's saved email, ask the user whether to update the saved address.
        var supplier = companyData.GetSupplier(SendingOrder.SupplierId);
        var shouldSaveSupplierEmail = false;
        if (supplier != null)
        {
            var savedEmail = supplier.Email?.Trim() ?? string.Empty;
            if (!string.Equals(savedEmail, recipient, StringComparison.OrdinalIgnoreCase))
            {
                var dialog = App.ConfirmationDialog;
                if (dialog != null)
                {
                    var hasSavedEmail = !string.IsNullOrEmpty(savedEmail);
                    var result = await dialog.ShowAsync(new ConfirmationDialogOptions
                    {
                        Title = (hasSavedEmail ? "Update supplier email?" : "Save supplier email?").Translate(),
                        Message = hasSavedEmail
                            ? "You're sending to a different address than {0}'s saved email ({1}). Update the saved address to {2}? The order will be sent either way.".TranslateFormat(supplier.Name, savedEmail, recipient)
                            : "{0} doesn't have a saved email. Save {1} for next time? The order will be sent either way.".TranslateFormat(supplier.Name, recipient),
                        PrimaryButtonText = (hasSavedEmail ? "Update" : "Save").Translate(),
                        SecondaryButtonText = (hasSavedEmail ? "Don't update" : "Don't save").Translate(),
                        CancelButtonText = "Cancel".Translate()
                    });

                    if (result == ConfirmationResult.Cancel || result == ConfirmationResult.None) return;
                    shouldSaveSupplierEmail = result == ConfirmationResult.Primary;
                }
            }
        }

        if (_sendPdfBytes == null)
        {
            try
            {
                _sendPdfBytes = PurchaseOrderPdfRenderer.Render(SendingOrder, companyData, preparedInLine: !App.HasPremiumFeatures);
            }
            catch (Exception ex)
            {
                App.ErrorLogger?.LogError(ex, ErrorCategory.Export, "PurchaseOrder.RenderPdf");
                SendError = "Could not generate the PDF: {0}".TranslateFormat(ErrorText.For(ex));
                return;
            }
        }

        _sendCts?.Dispose();
        _sendCts = new CancellationTokenSource();
        var ct = _sendCts.Token;

        IsSending = true;
        try
        {
            using var service = new PurchaseOrderEmailService();
            var response = await service.SendAsync(
                SendingOrder,
                companyData,
                companyData.Settings.PurchaseOrderEmail,
                recipient,
                subject,
                SendBody ?? string.Empty,
                string.IsNullOrWhiteSpace(SendCcEmail) ? null : SendCcEmail.Trim(),
                string.IsNullOrWhiteSpace(SendBccEmail) ? null : SendBccEmail.Trim(),
                _sendPdfBytes,
                ct);

            // User clicked Cancel while the request was in flight. If the server already
            // accepted the email we still treat that as a successful send (cannot un-send);
            // only swallow the failure path silently.
            if (!response.Success && ct.IsCancellationRequested) return;

            if (!response.Success)
            {
                SendFailure.Report(App.ErrorLogger, response.ErrorCode, response.Message, "PurchaseOrder.Send");
                SendError = response.Message.Translate();
                return;
            }

            var history = HistoryFields.PurchaseOrder.Capture(SendingOrder);
            var oldStatus = SendingOrder.Status;
            SendingOrder.Status = PurchaseOrderStatus.Sent;
            SendingOrder.UpdatedAt = DateTime.UtcNow;
            companyData.MarkAsModified();

            var sentOrder = SendingOrder;
            HistoryFields.PurchaseOrder.Note(history, sentOrder);
            App.UndoRedoManager.RecordAction(new DelegateAction(
                $"Send order '{sentOrder.PoNumber}'",
                () =>
                {
                    sentOrder.Status = oldStatus;
                    companyData.MarkAsModified();
                    OrderSaved?.Invoke(this, EventArgs.Empty);
                },
                () =>
                {
                    sentOrder.Status = PurchaseOrderStatus.Sent;
                    companyData.MarkAsModified();
                    OrderSaved?.Invoke(this, EventArgs.Empty);
                }));

            if (shouldSaveSupplierEmail && supplier != null)
            {
                var supplierToUpdate = supplier;
                var oldEmail = supplierToUpdate.Email ?? string.Empty;
                var newEmail = recipient;
                supplierToUpdate.Email = newEmail;
                supplierToUpdate.UpdatedAt = DateTime.UtcNow;
                companyData.MarkAsModified();

                HistoryFields.Note(new() { ["Email"] = new() { OldValue = oldEmail, NewValue = newEmail } });
                App.UndoRedoManager.RecordAction(new DelegateAction(
                    $"Update supplier '{supplierToUpdate.Name}' email",
                    () =>
                    {
                        supplierToUpdate.Email = oldEmail;
                        companyData.MarkAsModified();
                    },
                    () =>
                    {
                        supplierToUpdate.Email = newEmail;
                        companyData.MarkAsModified();
                    }));
            }

            OrderSaved?.Invoke(this, EventArgs.Empty);
            IsSendSuccess = true;
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.Api, "PurchaseOrder.Send");
            SendError = "Failed to send: {0}".TranslateFormat(ErrorText.For(ex));
        }
        finally
        {
            IsSending = false;
        }
    }

    private async Task GenerateSendPreviewAsync(PurchaseOrder order, CompanyData companyData, int render)
    {
        try
        {
            var preparedInLine = !App.HasPremiumFeatures;
            var bytes = await Task.Run(() => PurchaseOrderPdfRenderer.Render(order, companyData, preparedInLine));
            if (render != _sendRender) return;
            _sendPdfBytes = bytes;

            var rendered = await PdfThumbnailService.Instance.RenderPdfFirstPageAsync(bytes, PdfThumbnailService.FullPageScale);
            if (rendered == null) return;

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (!IsSendModalOpen || render != _sendRender) return;
                try
                {
                    using var ms = new MemoryStream(rendered.Value.Image);
                    SendPdfPreview = new Bitmap(ms);
                }
                catch (Exception ex)
                {
                    App.ErrorLogger?.LogError(ex, ErrorCategory.UI, "PurchaseOrder.SendPreview");
                }
            });
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.Export, "PurchaseOrder.GenerateSendPreview");
        }
    }

    #endregion

    #region Filter Modal

    [ObservableProperty]
    private bool _isFilterModalOpen;

    [ObservableProperty]
    private DateTimeOffset? _filterStartDate;

    [ObservableProperty]
    private DateTimeOffset? _filterEndDate;

    [ObservableProperty]
    private string _filterSupplier = "All";

    [ObservableProperty]
    private string _filterStatus = "All";

    /// <summary>
    /// Supplier options for filter dropdown.
    /// </summary>
    public ObservableCollection<string> FilterSupplierOptions { get; } = ["All"];

    /// <summary>
    /// Status options for filter dropdown.
    /// </summary>
    public ObservableCollection<string> FilterStatusOptions { get; } =
        new(PurchaseOrderStatusExtensions.GetFilterOptions());

    private sealed record FilterValues(DateTimeOffset? StartDate, DateTimeOffset? EndDate, string Supplier, string Status)
    {
        public static readonly FilterValues Default = new(null, null, "All", "All");
    }

    private FilterSnapshot<FilterValues>? _filters;

    private FilterSnapshot<FilterValues> Filters => _filters ??= new(FilterValues.Default,
        () => new(FilterStartDate, FilterEndDate, FilterSupplier, FilterStatus),
        v =>
        {
            FilterStartDate = v.StartDate;
            FilterEndDate = v.EndDate;
            FilterSupplier = v.Supplier;
            FilterStatus = v.Status;
        });

    /// <summary>
    /// Opens the filter modal.
    /// </summary>
    public void OpenFilterModal()
    {
        LoadFilterSupplierOptions();
        Filters.Capture();
        IsFilterModalOpen = true;
    }

    private void CloseFilterModal() => IsFilterModalOpen = false;

    /// <summary>
    /// Closes the filter modal, asking first and putting the filters back if they were changed.
    /// </summary>
    [RelayCommand]
    public async Task RequestCloseFilterModalAsync()
    {
        if (await Filters.ConfirmDiscardAsync(ConfirmDiscardFiltersAsync))
            CloseFilterModal();
    }

    /// <summary>How many filters are applied, for the page's Filter button.</summary>
    public int ActiveFilterCount { get; private set; }

    /// <summary>
    /// Applies the current filters.
    /// </summary>
    [RelayCommand]
    private void ApplyFilters()
    {
        ActiveFilterCount = Filters.ActiveCount;
        FiltersApplied?.Invoke(this, EventArgs.Empty);
        CloseFilterModal();
    }

    /// <summary>
    /// Clears all filters.
    /// </summary>
    [RelayCommand]
    private void ClearFilters()
    {
        Filters.Reset();
        ActiveFilterCount = 0;
        FiltersCleared?.Invoke(this, EventArgs.Empty);
        CloseFilterModal();
    }

    private void LoadFilterSupplierOptions()
    {
        OptionLoader.Fill(FilterSupplierOptions,
            OptionLoader.Suppliers(App.CompanyManager?.CompanyData).Select(s => s.Name), "All");
    }

    #endregion
}

/// <summary>
/// ViewModel for a line item in the add/edit order modal.
/// </summary>
public partial class OrderLineItemViewModel : ObservableObject
{
    [ObservableProperty]
    private string _productId = string.Empty;

    [ObservableProperty]
    private string _productName = string.Empty;

    [ObservableProperty]
    private string _quantity = "1";

    [ObservableProperty]
    private string _unitCost = "0.00";

    [ObservableProperty]
    private bool _hasProductError;

    /// <summary>The order's currency when it isn't the company's, otherwise null.</summary>
    public string? CurrencyCode { get; init; }

    /// <summary>
    /// Available products for the dropdown.
    /// </summary>
    public ObservableCollection<Product> AvailableProducts => App.PurchaseOrdersModalsViewModel?.AvailableProducts ?? [];

    /// <summary>
    /// Selected product.
    /// </summary>
    public Product? SelectedProduct
    {
        get => AvailableProducts.FirstOrDefault(p => p.Id == ProductId);
        set
        {
            if (value != null)
            {
                ProductId = value.Id;
                ProductName = value.Name;
                if (string.IsNullOrEmpty(UnitCost) || UnitCost == "0.00")
                    UnitCost = value.CostPrice.ToString("0.00########");
                HasProductError = false;
                OnPropertyChanged();
            }
            // The box drops its pick when it is typed over or emptied. Keeping the id would
            // order a product the line no longer shows.
            else if (ProductId.Length > 0)
            {
                ProductId = string.Empty;
                ProductName = string.Empty;
                OnPropertyChanged();
            }
        }
    }

    /// <summary>
    /// Calculated line total.
    /// </summary>
    public decimal Total
    {
        get
        {
            if (decimal.TryParse(Quantity, out var qty) && decimal.TryParse(UnitCost, out var cost))
                return qty * cost;
            return 0;
        }
    }

    /// <summary>
    /// Total display string.
    /// </summary>
    public string TotalDisplay => CurrencyCode == null
        ? CurrencyService.Format(Total)
        : CurrencyInfo.GetByCode(CurrencyCode).Format(Total);

    partial void OnQuantityChanged(string value)
    {
        OnPropertyChanged(nameof(Total));
        OnPropertyChanged(nameof(TotalDisplay));
    }

    partial void OnUnitCostChanged(string value)
    {
        OnPropertyChanged(nameof(Total));
        OnPropertyChanged(nameof(TotalDisplay));
    }
}

/// <summary>
/// Display model for view modal line items.
/// </summary>
public class ViewLineItemDisplay
{
    public string ProductName { get; set; } = string.Empty;
    public string ProductSku { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
    public decimal QuantityReceived { get; set; }
    public decimal UnitCost { get; set; }
    public decimal Total { get; set; }
    public string? Unit { get; set; }
    /// <summary>The order's currency when it isn't the company's, otherwise null.</summary>
    public string? CurrencyCode { get; set; }
    public string UnitCostDisplay => CurrencyCode == null ? CurrencyService.Format(UnitCost) : CurrencyInfo.GetByCode(CurrencyCode).Format(UnitCost);
    public string TotalDisplay => CurrencyCode == null ? CurrencyService.Format(Total) : CurrencyInfo.GetByCode(CurrencyCode).Format(Total);
    public string QuantityDisplay => $"{StockUnits.Format(QuantityReceived)}/{StockUnits.Format(Quantity, Unit)}";
}

/// <summary>
/// ViewModel for a line item in the receive modal.
/// </summary>
public partial class ReceiveLineItemViewModel : ObservableObject
{
    [ObservableProperty]
    private string _productId = string.Empty;

    [ObservableProperty]
    private string _productName = string.Empty;

    [ObservableProperty]
    private decimal _ordered;

    [ObservableProperty]
    private decimal _received;

    [ObservableProperty]
    private decimal _remaining;

    [ObservableProperty]
    private string _receivingQuantity = "0";
}
