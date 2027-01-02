using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Codes;
using ArgoBooks.Data;
using ArgoBooks.Localization;
using ArgoBooks.Core.Models.Inventory;
using ArgoBooks.Services;
using System.Collections;
using System.Collections.ObjectModel;
using ArgoBooks.Controls;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Services.India;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services;
using ArgoBooks.Shared.Telemetry;

namespace ArgoBooks.ViewModels;

/// <summary>
/// ViewModel for product modals, shared between ProductsPage and AppShell.
/// </summary>
public partial class ProductModalsViewModel : ViewModelBase
{
    #region Modal State

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFormOpen))]
    private bool _isAddModalOpen;

    /// <summary>Title of the Add modal. Reset to the default on each open; callers can override it
    /// (e.g. the bank importer customizing an AI-proposed product) after calling OpenAddModal.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormTitle))]
    private string _addModalTitle = "Add Product/Service";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFormOpen))]
    private bool _isEditModalOpen;

    /// <summary>Add and edit share one form, open while either flag is set.</summary>
    public bool IsFormOpen => IsAddModalOpen || IsEditModalOpen;

    // Set when the form opens and kept on close, so the title doesn't change while it closes.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormTitle), nameof(FormSaveText), nameof(ModalIdPlaceholder))]
    private bool _isEditMode;

    public string FormTitle => IsEditMode ? EditModalTitle : AddModalTitle;
    public string FormSaveText => IsEditMode
        ? "Save Changes".Translate()
        : IsProductSelected ? "Add Product".Translate() : "Add Service".Translate();

    // A blank ID is generated on add but rejected on edit, so only add hints at the format.
    public string ModalIdPlaceholder => IsEditMode ? string.Empty : "PRD-xxx".Translate();

    partial void OnIsAddModalOpenChanged(bool value)
    {
        if (value) IsEditMode = false;
    }

    partial void OnIsEditModalOpenChanged(bool value)
    {
        if (value) IsEditMode = true;
    }

    [RelayCommand]
    private Task RequestCloseFormAsync() => IsEditMode ? RequestCloseEditModalAsync() : RequestCloseAddModalAsync();

    [RelayCommand]
    private void SaveForm()
    {
        if (IsEditMode) SaveEditedProduct();
        else SaveNewProduct();
    }

    [ObservableProperty]
    private bool _isDeleteConfirmOpen;

    [ObservableProperty]
    private bool _isFilterModalOpen;

    #endregion

    #region Modal Form Fields

    [ObservableProperty]
    private string _modalId = string.Empty;

    [ObservableProperty]
    private string _modalProductName = string.Empty;

    [ObservableProperty]
    private string _modalDescription = string.Empty;

    [ObservableProperty]
    private string _modalItemType = "Product";

    /// <summary>
    /// Gets whether a Product is selected (not Service) - used for showing threshold inputs.
    /// </summary>
    public bool IsProductSelected => ModalItemType == "Product";
    public string EditModalTitle => IsProductSelected ? "Edit Product".Translate() : "Edit Service".Translate();

    partial void OnModalItemTypeChanged(string value)
    {
        India.IsService = value == "Service";
        OnPropertyChanged(nameof(IsProductSelected));
        OnPropertyChanged(nameof(ShowTrackInventoryOption));
        OnPropertyChanged(nameof(EditModalTitle));
        OnPropertyChanged(nameof(FormTitle));
        OnPropertyChanged(nameof(FormSaveText));
    }

    /// <summary>What is typed in the Category box, so a name matching nothing becomes a new category on save.</summary>
    [ObservableProperty]
    private string? _modalCategoryText;

    /// <summary>What is typed in the Supplier box, so a name matching nothing becomes a new supplier on save.</summary>
    [ObservableProperty]
    private string? _modalSupplierText;

    [ObservableProperty]
    private CategoryOption? _modalCategory;

    [ObservableProperty]
    private string? _modalCategoryId;

    partial void OnModalCategoryIdChanged(string? value)
    {
        ModalCategory = value != null ? AvailableCategories.FirstOrDefault(c => c.Id == value) : null;
    }

    [ObservableProperty]
    private SupplierOption? _modalSupplier;

    [ObservableProperty]
    private bool _modalTrackInventory;

    /// <summary>
    /// Set when the stock form opens this to create a product it can stock. That form only lists
    /// tracked products, so tracking is forced on and neither the checkbox nor Service is offered.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTrackInventoryOption))]
    private bool _isForInventory;

    public bool ShowTrackInventoryOption => IsProductSelected && !IsForInventory;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CostPriceLabel), nameof(UnitPriceLabel), nameof(StockUnitLabel), nameof(ShowUnitCode))]
    private string _modalUnitOfMeasure = StockUnits.Each;

    // A price for a product counted in grams is per gram, and without saying so people enter what they pay per kilogram.
    private bool IsCountedInUnit => !string.IsNullOrEmpty(ModalUnitOfMeasure) && ModalUnitOfMeasure != StockUnits.Each;

    public string CostPriceLabel => IsCountedInUnit
        ? "Default cost per {0}".TranslateFormat(ModalUnitOfMeasure.Translate())
        : "Default Cost Price".Translate();

    /// <summary>What the reorder and overstock amounts are counted in, beside their boxes.</summary>
    public string StockUnitLabel => IsCountedInUnit ? ModalUnitOfMeasure.Translate() : "units".Translate();

    public string UnitPriceLabel => IsCountedInUnit
        ? "Default price per {0}".TranslateFormat(ModalUnitOfMeasure.Translate())
        : "Default Unit Price".Translate();

    /// <summary>Units a tracked product can be stocked in.</summary>
    public IReadOnlyList<string> UnitOptions => StockUnits.All;

    partial void OnModalUnitOfMeasureChanged(string value) => India.FollowStockUnit(value);

    /// <summary>Whether the company is in an e-invoicing country, where a typed unit needs its e-invoice code.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowUnitCode))]
    private bool _isEInvoicing;

    // Every CFDI line names its unit with a SAT code, and a service sold by the each is E48 there rather than a piece.
    public bool ShowUnitCode => IsEInvoicing && !IsPakistan && (IsMexico || UnitCodes.NeedsPicking(ModalUnitOfMeasure));

    public string UnitCodeLabel => IsMexico ? "SAT unit key (clave de unidad)".Translate() : "Unit code for e-invoices".Translate();

    public string UnitCodeHint => IsMexico
        ? "Every CFDI line names its unit with a SAT key, such as E48 for a service or H87 for a piece.".Translate()
        : "E-invoices name each unit with a standard code. Pick the one closest to this unit.".Translate();

    /// <summary>The unit codes offered, searched by code or name: every SAT unit key for Mexico, the common e-invoice codes elsewhere.</summary>
    public IReadOnlyList<UnitCodeOption> UnitCodeChoices => IsMexico ? _mexicoUnitCodeChoices ??= UnitCodeOptions.Mexico() : _unitCodeChoices ??= UnitCodeOptions.All();

    private IReadOnlyList<UnitCodeOption>? _unitCodeChoices;
    private IReadOnlyList<UnitCodeOption>? _mexicoUnitCodeChoices;

    [ObservableProperty]
    private UnitCodeOption? _modalUnitCode;

    // A saved code the short list does not hold stays as it was, since the list shows nothing for it.
    private string? _savedUnitCode;

    private string? UnitCodeToSave => ModalUnitCode?.Code ?? (UnitCodeChoices.Any(o => o.Code == _savedUnitCode) ? null : _savedUnitCode);

    private void LoadEInvoicing(Product? product)
    {
        IsEInvoicing = EInvoiceCountries.Of(App.CompanyManager?.CompanyData) != null;
        IsMexico = EInvoiceCountries.Of(App.CompanyManager?.CompanyData) == EInvoiceCountry.Mexico;
        _savedUnitCode = product?.UnitCode;
        ModalUnitCode = UnitCodeChoices.FirstOrDefault(o => o.Code == product?.UnitCode);
        IsCroatia = EInvoiceCountries.Of(App.CompanyManager?.CompanyData) == EInvoiceCountry.Croatia;
        _savedKpdCode = product?.KpdCode;
        ModalKpdCode = IsCroatia ? KpdChoices.FirstOrDefault(o => o.Code == product?.KpdCode) : null;
        _savedSatProductKey = product?.SatProductKey;
        ModalSatProductKey = IsMexico ? SatProductKeyOption.For(product?.SatProductKey) : null;
        LoadPakistan(product);
    }

    /// <summary>Whether the company is Mexican, whose CFDI lines carry a SAT product key and unit key.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowUnitCode), nameof(UnitCodeLabel), nameof(UnitCodeHint), nameof(UnitCodeChoices))]
    private bool _isMexico;

    // The full catalogue holds over fifty thousand keys, too many to list, so the picker asks for the matches to what is typed.
    public Func<string, IEnumerable> SatProductKeySearch => _satProductKeySearch ??= text =>
        SatProductKeyOption.Search(text, ModalSatProductKey?.Code ?? _savedSatProductKey,
            App.CompanyManager?.CompanyData?.Products.Select(p => p.SatProductKey) ?? []);

    private Func<string, IEnumerable>? _satProductKeySearch;

    [ObservableProperty]
    private SatProductKeyOption? _modalSatProductKey;

    private string? _savedSatProductKey;

    private string? SatProductKeyToSave => IsMexico ? ModalSatProductKey?.Code ?? _savedSatProductKey : _savedSatProductKey;

    /// <summary>Whether the company is Croatian, whose eRačun lines carry a KPD product code.</summary>
    [ObservableProperty]
    private bool _isCroatia;

    /// <summary>The KPD 2025 codes, searched by code or name.</summary>
    public IReadOnlyList<KpdCodeOption> KpdChoices => _kpdChoices ??= KpdCodeOption.All();

    private IReadOnlyList<KpdCodeOption>? _kpdChoices;

    [ObservableProperty]
    private KpdCodeOption? _modalKpdCode;

    private string? _savedKpdCode;

    private string? KpdCodeToSave => IsCroatia ? ModalKpdCode?.Code ?? _savedKpdCode : _savedKpdCode;

    /// <summary>The GST rows an Indian company's products carry.</summary>
    public IndiaProductFieldsViewModel India { get; } = new();

    /// <summary>Whether the company is in India, so the form shows the GST rows.</summary>
    [ObservableProperty]
    private bool _isIndia;

    // Reads the company's country, turnover and TCS setting afresh each time the form opens.
    private void LoadIndia(Product? product)
    {
        var companyData = App.CompanyManager?.CompanyData;
        IsIndia = IndiaCompany.Is(companyData);
        India.Load(product, companyData);
        India.IsService = ModalItemType == "Service";
        India.FollowStockUnit(ModalUnitOfMeasure);
    }

    [ObservableProperty]
    private string _modalReorderPoint = string.Empty;

    /// <summary>The kinds of product a rules file can give a rate other than the standard one.</summary>
    public IReadOnlyList<TaxKindOption> ProductKindOptions { get; } = TaxKindOption.ProductKinds();

    /// <summary>The product's tax type, or null when none is picked.</summary>
    [ObservableProperty]
    private TaxKindOption? _modalTaxKind;

    [ObservableProperty]
    private string _modalOverstockThreshold = string.Empty;

    [ObservableProperty]
    private string _modalUnitPrice = string.Empty;

    [ObservableProperty]
    private string _modalCostPrice = string.Empty;

    [ObservableProperty]
    private string _modalSku = string.Empty;

    [ObservableProperty]
    private string? _modalError;

    [ObservableProperty]
    private string? _modalIdError;

    [ObservableProperty]
    private string? _modalProductNameError;

    [ObservableProperty]
    private string? _modalCategoryError;

    partial void OnModalIdChanged(string value)
    {
        ModalIdError = null;
    }

    partial void OnModalProductNameChanged(string value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            ModalProductNameError = null;
        }
    }

    partial void OnModalCategoryChanged(CategoryOption? value)
    {
        if (value != null)
        {
            ModalCategoryError = null;
        }
    }

    /// <summary>
    /// The product being edited (null for add).
    /// </summary>
    private Product? _editingProduct;

    /// <summary>
    /// Whether we're in expenses tab (purchase) or revenue tab (sales).
    /// Used to show the relevant price field (Cost Price for expenses, Unit Price for revenue).
    /// </summary>
    [ObservableProperty]
    private bool _isExpensesTab = true;

    private sealed record EditState(
        string Id, string Name, string Description, string ItemType, string? CategoryId, string? SupplierId,
        bool TrackInventory, string UnitOfMeasure, string ReorderPoint, string OverstockThreshold,
        string UnitPrice, string CostPrice, string Sku, string? TaxKind, bool IndiaChanged, string? UnitCode, string? SatProductKey, string? Pakistan);

    // The form as the edit modal opened, for change detection.
    private EditState? _original;

    private EditState Capture() => new(
        ModalId.Trim(), ModalProductName, ModalDescription, ModalItemType, ModalCategory?.Id, ModalSupplier?.Id,
        ModalTrackInventory, ModalUnitOfMeasure, ModalReorderPoint, ModalOverstockThreshold,
        ModalUnitPrice, ModalCostPrice, ModalSku, ModalTaxKind?.Id, IsIndia && India.HasChanges, ModalUnitCode?.Code, ModalSatProductKey?.Code, PakistanState);

    /// <summary>
    /// Returns true if any data has been entered in the Add modal.
    /// </summary>
    public bool HasAddModalEnteredData =>
        !string.IsNullOrWhiteSpace(ModalProductName) ||
        !string.IsNullOrWhiteSpace(ModalDescription) ||
        ModalCategory != null ||
        ModalSupplier != null ||
        !string.IsNullOrWhiteSpace(ModalReorderPoint) ||
        !string.IsNullOrWhiteSpace(ModalOverstockThreshold) ||
        !string.IsNullOrWhiteSpace(ModalUnitPrice) ||
        !string.IsNullOrWhiteSpace(ModalCostPrice) ||
        !string.IsNullOrWhiteSpace(ModalSku) ||
        ModalTaxKind != null ||
        (IsIndia && India.HasChanges) ||
        (IsPakistan && PakistanToSave() != null);

    /// <summary>
    /// Returns true if any changes have been made in the Edit modal.
    /// </summary>
    public bool HasEditModalChanges => Capture() != _original;

    #endregion

    #region Filter Fields

    [ObservableProperty]
    private string _filterItemType = "All";

    // The dropdowns select option objects, so these hold the option itself; null means All.
    [ObservableProperty]
    private CategoryOption? _filterCategory;

    [ObservableProperty]
    private SupplierOption? _filterSupplier;

    private sealed record FilterValues(string ItemType, string? CategoryId, string? SupplierId)
    {
        public static readonly FilterValues Default = new("All", null, null);
    }

    private FilterSnapshot<FilterValues>? _filters;

    private FilterSnapshot<FilterValues> Filters => _filters ??= new(FilterValues.Default,
        () => new(FilterItemType, FilterCategory?.Id, FilterSupplier?.Id),
        v =>
        {
            FilterItemType = v.ItemType;
            FilterCategory = v.CategoryId == null ? null : AvailableCategories.FirstOrDefault(c => c.Id == v.CategoryId);
            FilterSupplier = v.SupplierId == null ? null : AvailableSuppliers.FirstOrDefault(s => s.Id == v.SupplierId);
        });

    #endregion

    #region Dropdown Options

    public ObservableCollection<CategoryOption> AvailableCategories { get; } = [];
    public ObservableCollection<CategoryItem> CategoryItems { get; } = [];
    public ObservableCollection<SupplierOption> AvailableSuppliers { get; } = [];
    public ObservableCollection<string> ItemTypes { get; } = ["Product", "Service"];
    public ObservableCollection<string> ItemTypeOptions { get; } = ["All", "Product", "Service"];

    public bool HasCategories => CategoryItems.Count > 0;

    #endregion

    #region Events

    public event EventHandler? ProductSaved;
    public event EventHandler? ProductDeleted;

    /// <summary>
    /// The Id of the product most recently created via the Add modal. Lets a caller that
    /// opened "create product" from another modal auto-select the new product after save.
    /// </summary>
    public string? LastSavedProductId { get; private set; }
    public event EventHandler? FiltersApplied;
    public event EventHandler? FiltersCleared;

    #endregion

    #region Add Product

    [RelayCommand]
    public void OpenAddModal()
    {
        _editingProduct = null;
        ClearModalFields();
        UpdateDropdownOptions();
        LoadIndia(null);
        LoadEInvoicing(null);
        AddModalTitle = "Add Product/Service".Translate();
        IsAddModalOpen = true;
    }

    public void OpenAddModal(bool isExpensesTab)
    {
        IsExpensesTab = isExpensesTab;
        OpenAddModal();
    }

    /// <summary>Opens the Add modal for a product that goes straight into stock.</summary>
    public void OpenAddInventoryProductModal()
    {
        OpenAddModal();
        IsForInventory = true;
        ModalTrackInventory = true;
        AddModalTitle = "Add Product".Translate();
    }

    [RelayCommand]
    public void CloseAddModal()
    {
        IsAddModalOpen = false;
        ClearModalFields();
    }

    /// <summary>
    /// Requests to close the Add modal, showing confirmation if data was entered.
    /// </summary>
    [RelayCommand]
    public async Task RequestCloseAddModalAsync()
    {
        if (HasAddModalEnteredData)
        {
            if (!await ConfirmDiscardNewAsync())
                return;
        }

        CloseAddModal();
    }

    // One-shot handlers for the "create entity from this modal" flows.
    private EventHandler? _categorySavedHandler;
    private EventHandler? _supplierSavedHandler;

    [RelayCommand]
    public void OpenCategoriesWithAddModal()
    {
        var categoryModals = App.CategoryModalsViewModel;
        if (categoryModals == null) return;

        var isExpense = IsExpensesTab;
        CreateModalSubscription.RearmOnce(ref _categorySavedHandler,
            h => categoryModals.CategorySaved += h,
            h => categoryModals.CategorySaved -= h,
            () =>
            {
                UpdateDropdownOptions();

                // Auto-select the category the user just created.
                var newCategory = AvailableCategories.FirstOrDefault(c => c.Id == categoryModals.LastSavedCategoryId);
                if (newCategory != null)
                {
                    ModalCategory = newCategory;
                    ModalCategoryId = newCategory.Id;
                }
            });
        categoryModals.OpenAddModal(isExpense);
    }

    [RelayCommand]
    public void OpenSuppliersWithAddModal()
    {
        var supplierModals = App.SupplierModalsViewModel;
        if (supplierModals == null) return;

        CreateModalSubscription.RearmOnce(ref _supplierSavedHandler,
            h => supplierModals.SupplierSaved += h,
            h => supplierModals.SupplierSaved -= h,
            () =>
            {
                UpdateDropdownOptions();

                // Auto-select the supplier the user just created.
                var newSupplier = AvailableSuppliers.FirstOrDefault(s => s.Id == supplierModals.LastSavedSupplierId);
                if (newSupplier != null)
                    ModalSupplier = newSupplier;
            });
        supplierModals.OpenAddModal();
    }

    public void SaveNewProduct()
    {
        if (!ValidateModal())
            return;

        var companyData = App.CompanyManager?.CompanyData;
        if (companyData == null)
            return;

        string newId;
        if (!string.IsNullOrWhiteSpace(ModalId))
        {
            newId = ModalId.Trim();
        }
        else
        {
            newId = new IdGenerator(companyData).NextProductId();
        }

        var reorderPoint = decimal.TryParse(ModalReorderPoint, out var rp) ? rp : 0;
        var overstockThreshold = decimal.TryParse(ModalOverstockThreshold, out var ot) ? ot : 0;

        var newProduct = new Product
        {
            Id = newId,
            Name = ModalProductName.Trim(),
            Description = string.IsNullOrWhiteSpace(ModalDescription) ? string.Empty : ModalDescription.Trim(),
            Sku = string.IsNullOrWhiteSpace(ModalSku) ? newId : ModalSku.Trim(),
            ItemType = ModalItemType,
            CategoryId = ModalCategory?.Id,
            SupplierId = ModalSupplier?.Id,
            UnitPrice = decimal.TryParse(ModalUnitPrice, out var unitPrice) ? unitPrice : 0,
            CostPrice = decimal.TryParse(ModalCostPrice, out var costPrice) ? costPrice : 0,
            TrackInventory = ModalTrackInventory,
            UnitOfMeasure = ModalUnitOfMeasure,
            UnitCode = ShowUnitCode ? UnitCodeToSave : null,
            KpdCode = KpdCodeToSave,
            SatProductKey = SatProductKeyToSave,
            TaxKind = ModalTaxKind?.Id,
            India = IsIndia ? India.ToSave() : null,
            Pakistan = IsPakistan ? PakistanToSave() : null,
            ReorderPoint = reorderPoint,
            OverstockThreshold = overstockThreshold,
            Status = EntityStatus.Active,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        companyData.Products.Add(newProduct);
        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.ProductCreated);
        companyData.MarkAsModified();

        var productToUndo = newProduct;
        App.UndoRedoManager.RecordAction(new DelegateAction(
            $"Add product '{newProduct.Name}'",
            () =>
            {
                companyData.Products.RemoveRecord(productToUndo);
                companyData.MarkAsModified();
                ProductSaved?.Invoke(this, EventArgs.Empty);
            },
            () =>
            {
                companyData.Products.RestoreRecord(productToUndo);
                companyData.MarkAsModified();
                ProductSaved?.Invoke(this, EventArgs.Empty);
            }));

        LastSavedProductId = newProduct.Id;
        ProductSaved?.Invoke(this, EventArgs.Empty);

        CloseAddModal();
    }

    #endregion

    #region Edit Product

    public void OpenEditModal(ProductDisplayItem? item)
    {
        if (item == null)
            return;

        var companyData = App.CompanyManager?.CompanyData;
        var product = companyData?.Products.FirstOrDefault(p => p.Id == item.Id);
        if (product == null)
            return;

        _editingProduct = product;
        UpdateDropdownOptions();

        ModalId = product.Id;
        ModalProductName = product.Name;
        ModalDescription = product.Description;
        ModalSku = product.Sku;
        ModalUnitPrice = product.UnitPrice.ToString("0.00");
        ModalCostPrice = product.CostPrice.ToString("0.00");

        // The product's own ItemType is the source of truth (it's what the
        // list displays and what imports write), not the category's.
        ModalItemType = product.ItemType;

        if (companyData != null)
        {
            var category = companyData.Categories.FirstOrDefault(c => c.Id == product.CategoryId);
            if (category != null)
            {
                ModalCategory = AvailableCategories.FirstOrDefault(c => c.Id == category.Id);
                ModalCategoryId = category.Id;
            }

            ModalSupplier = AvailableSuppliers.FirstOrDefault(s => s.Id == product.SupplierId);
        }

        ModalTrackInventory = product.TrackInventory;
        ModalUnitOfMeasure = string.IsNullOrEmpty(product.UnitOfMeasure) ? StockUnits.Each : product.UnitOfMeasure;
        ModalTaxKind = ProductKindOptions.FirstOrDefault(o => o.Id == product.TaxKind);
        ModalReorderPoint = product.ReorderPoint > 0 ? product.ReorderPoint.ToString() : string.Empty;
        ModalOverstockThreshold = product.OverstockThreshold > 0 ? product.OverstockThreshold.ToString() : string.Empty;
        LoadIndia(product);
        LoadEInvoicing(product);

        _original = Capture();

        ModalError = null;
        IsEditModalOpen = true;
    }

    public void OpenEditModal(ProductDisplayItem? item, bool isExpensesTab)
    {
        IsExpensesTab = isExpensesTab;
        OpenEditModal(item);
    }

    public void CloseEditModal()
    {
        IsEditModalOpen = false;
        _editingProduct = null;
        ClearModalFields();
    }

    /// <summary>
    /// Requests to close the Edit modal, showing confirmation if changes were made.
    /// </summary>
    public async Task RequestCloseEditModalAsync()
    {
        if (HasEditModalChanges)
        {
            if (!await ConfirmDiscardEditsAsync())
                return;
        }

        CloseEditModal();
    }

    public void SaveEditedProduct()
    {
        if (!ValidateModal() || _editingProduct == null)
            return;

        var companyData = App.CompanyManager?.CompanyData;
        if (companyData == null)
            return;

        var oldId = _editingProduct.Id;
        var oldName = _editingProduct.Name;
        var oldDescription = _editingProduct.Description;
        var oldSku = _editingProduct.Sku;
        var oldItemType = _editingProduct.ItemType;
        var oldCategoryId = _editingProduct.CategoryId;
        var oldSupplierId = _editingProduct.SupplierId;
        var oldUnitPrice = _editingProduct.UnitPrice;
        var oldCostPrice = _editingProduct.CostPrice;
        var oldTrackInventory = _editingProduct.TrackInventory;
        var oldUnitOfMeasure = _editingProduct.UnitOfMeasure;
        var oldUnitCode = _editingProduct.UnitCode;
        var oldKpdCode = _editingProduct.KpdCode;
        var oldSatProductKey = _editingProduct.SatProductKey;
        var oldTaxKind = _editingProduct.TaxKind;
        var oldReorderPoint = _editingProduct.ReorderPoint;
        var oldOverstockThreshold = _editingProduct.OverstockThreshold;
        var oldIndia = _editingProduct.India;
        var oldPakistan = _editingProduct.Pakistan;

        var newId = ModalId.Trim();
        var newName = ModalProductName.Trim();
        var newDescription = string.IsNullOrWhiteSpace(ModalDescription) ? string.Empty : ModalDescription.Trim();
        // SKU defaults to the product's *new* Id when blank, so the fallback follows a rename.
        var newSku = string.IsNullOrWhiteSpace(ModalSku) ? newId : ModalSku.Trim();
        var newItemType = ModalItemType;
        var newCategoryId = ModalCategory?.Id;
        var newSupplierId = ModalSupplier?.Id;
        var newUnitPrice = decimal.TryParse(ModalUnitPrice, out var unitPrice) ? unitPrice : 0;
        var newCostPrice = decimal.TryParse(ModalCostPrice, out var costPrice) ? costPrice : 0;
        var newReorderPoint = decimal.TryParse(ModalReorderPoint, out var rp) ? rp : 0;
        var newOverstockThreshold = decimal.TryParse(ModalOverstockThreshold, out var ot) ? ot : 0;
        var newTrackInventory = ModalTrackInventory;
        var newUnitOfMeasure = ModalUnitOfMeasure;
        var newUnitCode = ShowUnitCode ? UnitCodeToSave : IsEInvoicing ? null : oldUnitCode;
        var newKpdCode = KpdCodeToSave;
        var newSatProductKey = SatProductKeyToSave;
        // A kind the list doesn't know stays as saved, since the box shows nothing for it.
        var newTaxKind = ModalTaxKind?.Id ?? (ProductKindOptions.Any(o => o.Id == oldTaxKind) ? null : oldTaxKind);
        // GST rows nobody touched keep what was saved, so opening an older product and saving adds no defaults to it.
        var newIndia = IsIndia && India.HasChanges ? India.ToSave() : oldIndia;
        var newPakistan = IsPakistan ? PakistanToSave() : oldPakistan;

        // Check if anything actually changed
        var hasIdChange = oldId != newId;
        var hasChanges = hasIdChange ||
                         oldName != newName ||
                         oldDescription != newDescription ||
                         oldSku != newSku ||
                         oldItemType != newItemType ||
                         oldCategoryId != newCategoryId ||
                         oldSupplierId != newSupplierId ||
                         oldUnitPrice != newUnitPrice ||
                         oldCostPrice != newCostPrice ||
                         oldTrackInventory != newTrackInventory ||
                         oldUnitOfMeasure != newUnitOfMeasure ||
                         oldUnitCode != newUnitCode ||
                         oldKpdCode != newKpdCode ||
                         oldSatProductKey != newSatProductKey ||
                         oldTaxKind != newTaxKind ||
                         oldReorderPoint != newReorderPoint ||
                         oldOverstockThreshold != newOverstockThreshold ||
                         oldIndia != newIndia ||
                         oldPakistan != newPakistan;

        // If nothing changed, just close the modal without recording an action
        if (!hasChanges)
        {
            CloseEditModal();
            return;
        }

        var productToEdit = _editingProduct;
        var changes = new Dictionary<string, FieldChange>();
        if (hasIdChange) changes["ID"] = new FieldChange { OldValue = oldId, NewValue = newId };
        if (oldName != newName) changes["Name"] = new FieldChange { OldValue = oldName, NewValue = newName };
        if (oldDescription != newDescription) changes["Description"] = new FieldChange { OldValue = oldDescription, NewValue = newDescription };
        if (oldSku != newSku) changes["SKU"] = new FieldChange { OldValue = oldSku, NewValue = newSku };
        if (oldItemType != newItemType) changes["Item Type"] = new FieldChange { OldValue = oldItemType, NewValue = newItemType };
        if (oldUnitPrice != newUnitPrice) changes["Unit Price"] = new FieldChange { OldValue = oldUnitPrice.ToString("F2"), NewValue = newUnitPrice.ToString("F2") };
        if (oldCostPrice != newCostPrice) changes["Cost Price"] = new FieldChange { OldValue = oldCostPrice.ToString("F2"), NewValue = newCostPrice.ToString("F2") };
        if (oldTrackInventory != newTrackInventory) changes["Track Inventory"] = new FieldChange { OldValue = oldTrackInventory.ToString(), NewValue = newTrackInventory.ToString() };
        if (oldUnitOfMeasure != newUnitOfMeasure) changes["Unit"] = new FieldChange { OldValue = oldUnitOfMeasure, NewValue = newUnitOfMeasure };
        if (oldUnitCode != newUnitCode) changes["Unit code for e-invoices"] = new FieldChange { OldValue = oldUnitCode ?? "", NewValue = newUnitCode ?? "" };
        if (oldKpdCode != newKpdCode) changes["KPD code"] = new FieldChange { OldValue = oldKpdCode ?? "", NewValue = newKpdCode ?? "" };
        if (oldSatProductKey != newSatProductKey) changes["SAT product key"] = new FieldChange { OldValue = oldSatProductKey ?? "", NewValue = newSatProductKey ?? "" };
        if (oldTaxKind != newTaxKind) changes["Tax Type"] = new FieldChange { OldValue = TaxKindOption.NameOf(ProductKindOptions, oldTaxKind), NewValue = TaxKindOption.NameOf(ProductKindOptions, newTaxKind) };
        if (oldReorderPoint != newReorderPoint) changes["Reorder Point"] = new FieldChange { OldValue = oldReorderPoint.ToString(), NewValue = newReorderPoint.ToString() };
        if (oldOverstockThreshold != newOverstockThreshold) changes["Overstock Threshold"] = new FieldChange { OldValue = oldOverstockThreshold.ToString(), NewValue = newOverstockThreshold.ToString() };
        TrackIndiaChanges(changes, oldIndia, newIndia);
        TrackPakistanChanges(changes, oldPakistan, newPakistan);
        if (changes.Count > 0) App.EventLogService?.SetPendingChanges(changes);

        // Apply the Id rename FIRST so a failure doesn't leave the product with new field values but the old Id. Validation already prevents conflicts; this ordering is defense-in-depth.
        if (hasIdChange)
        {
            try
            {
                App.CompanyManager?.ChangeProductId(productToEdit, newId);
            }
            catch (Exception ex)
            {
                App.ErrorLogger?.LogError(ex, ErrorCategory.Validation, "Product.ChangeId");
                ModalIdError = ex.Message;
                return;
            }
        }

        productToEdit.Name = newName;
        productToEdit.Description = newDescription;
        productToEdit.Sku = newSku;
        productToEdit.ItemType = newItemType;
        productToEdit.CategoryId = newCategoryId;
        productToEdit.SupplierId = newSupplierId;
        productToEdit.UnitPrice = newUnitPrice;
        productToEdit.CostPrice = newCostPrice;
        productToEdit.TrackInventory = newTrackInventory;
        productToEdit.UnitOfMeasure = newUnitOfMeasure;
        productToEdit.UnitCode = newUnitCode;
        productToEdit.KpdCode = newKpdCode;
        productToEdit.SatProductKey = newSatProductKey;
        productToEdit.TaxKind = newTaxKind;
        productToEdit.India = newIndia;
        productToEdit.Pakistan = newPakistan;
        productToEdit.ReorderPoint = newReorderPoint;
        productToEdit.OverstockThreshold = newOverstockThreshold;
        productToEdit.UpdatedAt = DateTime.UtcNow;

        // Each stock record shows its quantity in its product's unit, so the records follow the product.
        var stockUnits = companyData.Inventory
            .Where(i => i.ProductId == productToEdit.Id && i.UnitOfMeasure != newUnitOfMeasure)
            .Select(i => (Item: i, OldUnit: i.UnitOfMeasure))
            .ToList();
        foreach (var (item, _) in stockUnits) item.UnitOfMeasure = newUnitOfMeasure;

        // A change on the product carries over to stock records still at the product's old threshold; one set for its location keeps its own.
        var stockThresholds = companyData.Inventory
            .Where(i => i.ProductId == productToEdit.Id)
            .Select(i => (Item: i, OldReorderPoint: i.ReorderPoint, OldOverstockThreshold: i.OverstockThreshold, OldStatus: i.Status,
                FollowsReorderPoint: oldReorderPoint != newReorderPoint && i.ReorderPoint == oldReorderPoint,
                FollowsOverstock: oldOverstockThreshold != newOverstockThreshold && i.OverstockThreshold == oldOverstockThreshold))
            .Where(t => t.FollowsReorderPoint || t.FollowsOverstock)
            .ToList();
        void ApplyStockThresholds()
        {
            foreach (var (item, _, _, _, followsReorderPoint, followsOverstock) in stockThresholds)
            {
                if (followsReorderPoint) item.ReorderPoint = newReorderPoint;
                if (followsOverstock) item.OverstockThreshold = newOverstockThreshold;
                item.Status = item.CalculateStatus();
            }
        }
        ApplyStockThresholds();

        companyData.MarkAsModified();

        App.UndoRedoManager.RecordAction(new DelegateAction(
            $"Edit product '{newName}'",
            () =>
            {
                if (hasIdChange) App.CompanyManager?.ChangeProductId(productToEdit, oldId);
                productToEdit.Name = oldName;
                productToEdit.Description = oldDescription;
                productToEdit.Sku = oldSku;
                productToEdit.ItemType = oldItemType;
                productToEdit.CategoryId = oldCategoryId;
                productToEdit.SupplierId = oldSupplierId;
                productToEdit.UnitPrice = oldUnitPrice;
                productToEdit.CostPrice = oldCostPrice;
                productToEdit.TrackInventory = oldTrackInventory;
                productToEdit.UnitOfMeasure = oldUnitOfMeasure;
                productToEdit.UnitCode = oldUnitCode;
                productToEdit.KpdCode = oldKpdCode;
                productToEdit.SatProductKey = oldSatProductKey;
                productToEdit.TaxKind = oldTaxKind;
                productToEdit.India = oldIndia is null ? null : oldIndia with { };
                productToEdit.Pakistan = oldPakistan is null ? null : oldPakistan with { };
                productToEdit.ReorderPoint = oldReorderPoint;
                productToEdit.OverstockThreshold = oldOverstockThreshold;
                foreach (var (item, oldUnit) in stockUnits) item.UnitOfMeasure = oldUnit;
                foreach (var (item, oldRp, oldOt, oldStatus, _, _) in stockThresholds)
                {
                    item.ReorderPoint = oldRp;
                    item.OverstockThreshold = oldOt;
                    item.Status = oldStatus;
                }
                companyData.MarkAsModified();
                ProductSaved?.Invoke(this, EventArgs.Empty);
            },
            () =>
            {
                if (hasIdChange) App.CompanyManager?.ChangeProductId(productToEdit, newId);
                productToEdit.Name = newName;
                productToEdit.Description = newDescription;
                productToEdit.Sku = newSku;
                productToEdit.ItemType = newItemType;
                productToEdit.CategoryId = newCategoryId;
                productToEdit.SupplierId = newSupplierId;
                productToEdit.UnitPrice = newUnitPrice;
                productToEdit.CostPrice = newCostPrice;
                productToEdit.TrackInventory = newTrackInventory;
                productToEdit.UnitOfMeasure = newUnitOfMeasure;
                productToEdit.UnitCode = newUnitCode;
                productToEdit.KpdCode = newKpdCode;
                productToEdit.SatProductKey = newSatProductKey;
                productToEdit.TaxKind = newTaxKind;
                productToEdit.India = newIndia is null ? null : newIndia with { };
                productToEdit.Pakistan = newPakistan is null ? null : newPakistan with { };
                productToEdit.ReorderPoint = newReorderPoint;
                productToEdit.OverstockThreshold = newOverstockThreshold;
                foreach (var (item, _) in stockUnits) item.UnitOfMeasure = newUnitOfMeasure;
                ApplyStockThresholds();
                companyData.MarkAsModified();
                ProductSaved?.Invoke(this, EventArgs.Empty);
            }));

        ProductSaved?.Invoke(this, EventArgs.Empty);
        CloseEditModal();
    }

    /// <summary>Adds each changed GST detail to the history's list of changed fields.</summary>
    private static void TrackIndiaChanges(Dictionary<string, FieldChange> changes, ProductIndia? oldIndia, ProductIndia? newIndia)
    {
        void Track(string field, string? oldValue, string? newValue)
        {
            if (!string.Equals(oldValue ?? "", newValue ?? "", StringComparison.Ordinal))
                changes[field] = new FieldChange { OldValue = oldValue ?? "", NewValue = newValue ?? "" };
        }

        static string? Rate(ProductIndia? india) =>
            india == null ? null : india.IsExempt ? "Exempt" : india.GstRate is { } rate ? IndiaFieldText.Percent(rate) : null;

        Track("GST rate", Rate(oldIndia), Rate(newIndia));
        Track("HSN code", oldIndia?.HsnCode, newIndia?.HsnCode);
        Track("GST unit", oldIndia?.GstUnit, newIndia?.GstUnit);
        Track("TCS", oldIndia?.Tcs?.ToString(), newIndia?.Tcs?.ToString());
    }

    #endregion

    #region Delete Product

    /// <summary>Each kind of record that can name a product, and whether one names this product.</summary>
    private static (bool Used, string Label)[] UsageChecks(CompanyData companyData, string productId) =>
    [
        (companyData.Revenues.Any(r => r.LineItems.Any(li => li.ProductId == productId)), "Revenue".Translate()),
        (companyData.Expenses.Any(e => e.LineItems.Any(li => li.ProductId == productId)), "Expense".Translate()),
        (companyData.Invoices.Any(i => i.LineItems.Any(li => li.ProductId == productId)), "Invoice".Translate()),
        (companyData.Quotes.Any(q => q.LineItems.Any(li => li.ProductId == productId)), "Quote".Translate()),
        (companyData.Inventory.Any(i => i.ProductId == productId), "Inventory".Translate()),
        (companyData.PurchaseOrders.Any(po => po.LineItems.Any(li => li.ProductId == productId)), "Purchase Order".Translate()),
        (companyData.Returns.Any(r => r.Items.Any(ri => ri.ProductId == productId)), "Return".Translate()),
        (companyData.LostDamaged.Any(ld => ld.ProductId == productId), "Lost / Damaged".Translate()),
        // Both kinds of schedule clone their template's line items into every occurrence, so a product either of them names is still in use.
        (companyData.RecurringInvoices.Any(ri => ri.Template != null
            && ri.Template.LineItems.Any(li => li.ProductId == productId)), "Recurring Invoice".Translate()),
        (RecurringTransactionService.IsProductInUse(companyData, productId), "Recurring Transaction".Translate())
    ];

    public async void OpenDeleteConfirm(ProductDisplayItem? item)
    {
        try
        {
            if (item == null)
                return;

            var companyData = App.CompanyManager?.CompanyData;
            if (companyData == null)
                return;

            if (await BlockIfInUseAsync(
                    usages => "This product cannot be deleted because it is referenced by one or more: {0}.".TranslateFormat(usages),
                    UsageChecks(companyData, item.Id)))
                return;

            if (!await ConfirmDeleteAsync("Delete Product".Translate(),
                    "Are you sure you want to delete this product?\n\n{0}".TranslateFormat(item.Name)))
                return;

            var product = companyData.Products.FirstOrDefault(p => p.Id == item.Id);
            if (product == null)
            {
                ProductDeleted?.Invoke(this, EventArgs.Empty);
                return;
            }

            RemoveWithUndo(companyData, companyData.Products, product, $"Delete product '{product.Name}'",
                () => ProductDeleted?.Invoke(this, EventArgs.Empty));
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.UI, "Product.OpenDeleteConfirm");
        }
    }

    #endregion

    #region Bulk Edit

    /// <summary>Puts each product in the category, or in none when <paramref name="categoryId"/> is null, as one undo step.</summary>
    public BulkEditResult SetCategory(IReadOnlyCollection<string> ids, string? categoryId)
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null || (categoryId != null && data.GetCategory(categoryId) == null)) return BulkEditResult.Nothing;

        var selected = data.Products.Where(p => ids.Contains(p.Id)).ToList();
        var changed = selected.Where(p => p.CategoryId != categoryId).ToList();
        if (changed.Count == 0)
            return new BulkEditResult(0, selected.Count, 0, 0, 0, null);

        var before = changed.Select(p => p.CategoryId).ToList();

        void Apply(Func<int, string?> categoryOf)
        {
            for (var i = 0; i < changed.Count; i++)
            {
                changed[i].CategoryId = categoryOf(i);
                changed[i].UpdatedAt = DateTime.UtcNow;
            }
            data.MarkAsModified();
        }

        Apply(_ => categoryId);
        HistoryFields.Note(HistoryFields.ForEach(changed.Select((p, i) => (p.Name, new Dictionary<string, FieldChange>
        {
            ["Category"] = new() { OldValue = HistoryFields.Category(before[i]), NewValue = HistoryFields.Category(categoryId) }
        }))));
        var action = new DelegateAction(
            changed.Count == 1 ? "Change the category of 1 product" : $"Change the category of {changed.Count} products",
            () => { Apply(i => before[i]); ProductSaved?.Invoke(this, EventArgs.Empty); },
            () => { Apply(_ => categoryId); ProductSaved?.Invoke(this, EventArgs.Empty); });

        App.UndoRedoManager.RecordAction(action);
        App.CompanyManager?.MarkAsChanged();
        ProductSaved?.Invoke(this, EventArgs.Empty);
        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.BulkEdited, $"product:category:{changed.Count}");
        return new BulkEditResult(changed.Count, selected.Count - changed.Count, 0, 0, 0, action);
    }

    /// <summary>Deletes each product nothing names any more, as one undo step; one still in use is left, as deleting it alone would refuse.</summary>
    public BulkEditResult DeleteMany(IReadOnlyCollection<string> ids)
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null) return BulkEditResult.Nothing;

        var selected = data.Products.Where(p => ids.Contains(p.Id)).ToList();
        var targets = selected.Where(p => !UsageChecks(data, p.Id).Any(c => c.Used)).ToList();
        var inUse = selected.Count - targets.Count;
        if (targets.Count == 0)
            return new BulkEditResult(0, 0, inUse, 0, 0, null);

        void Remove()
        {
            foreach (var product in targets)
                data.Products.RemoveRecord(product);
            data.MarkAsModified();
        }

        void Restore()
        {
            foreach (var product in targets)
                data.Products.RestoreRecord(product);
            data.MarkAsModified();
        }

        Remove();
        var action = new DelegateAction(
            targets.Count == 1 ? "Delete 1 product" : $"Delete {targets.Count} products",
            () => { Restore(); ProductDeleted?.Invoke(this, EventArgs.Empty); },
            () => { Remove(); ProductDeleted?.Invoke(this, EventArgs.Empty); });

        App.UndoRedoManager.RecordAction(action);
        App.CompanyManager?.MarkAsChanged();
        ProductDeleted?.Invoke(this, EventArgs.Empty);
        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.BulkEdited, $"product:delete:{targets.Count}");
        return new BulkEditResult(targets.Count, 0, inUse, 0, 0, action);
    }

    #endregion

    #region Filter Modal

    [RelayCommand]
    public void OpenFilterModal()
    {
        var current = Filters.Current;
        UpdateDropdownOptions();
        // The reload replaced the option objects (and the category list follows the tab), so point
        // the selections at the new ones; a category from the other tab drops back to All.
        Filters.Set(current);
        Filters.Capture();
        IsFilterModalOpen = true;
    }

    public void OpenFilterModal(bool isExpensesTab)
    {
        IsExpensesTab = isExpensesTab;
        OpenFilterModal();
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

    [RelayCommand]
    public void ApplyFilters()
    {
        ActiveFilterCount = Filters.ActiveCount;
        FiltersApplied?.Invoke(this, EventArgs.Empty);
        CloseFilterModal();
    }

    [RelayCommand]
    public void ClearFilters()
    {
        Filters.Reset();
        ActiveFilterCount = 0;
        FiltersCleared?.Invoke(this, EventArgs.Empty);
        CloseFilterModal();
    }

    #endregion

    #region Modal Helpers

    private void UpdateDropdownOptions()
    {
        var companyData = App.CompanyManager?.CompanyData;
        if (companyData == null)
            return;

        var categories = OptionLoader.Categories(companyData, IsExpensesTab ? CategoryType.Expense : CategoryType.Revenue).ToList();
        OptionLoader.Fill(AvailableCategories, categories.AsOptions<CategoryOption>());
        OptionLoader.Fill(CategoryItems, categories.Select(cat => new CategoryItem { Id = cat.Id, Name = cat.Name }));
        OnPropertyChanged(nameof(HasCategories));

        OptionLoader.Fill(AvailableSuppliers, OptionLoader.Suppliers(companyData).AsOptions<SupplierOption>());
    }

    private void ClearModalFields()
    {
        ModalId = string.Empty;
        ModalIdError = null;
        ModalProductName = string.Empty;
        ModalDescription = string.Empty;
        ModalItemType = "Product";
        ModalCategory = null;
        ModalCategoryId = null;
        ModalCategoryText = null;
        ModalSupplierText = null;
        ModalSupplier = null;
        ModalTrackInventory = false;
        IsForInventory = false;
        ModalUnitOfMeasure = StockUnits.Each;
        ModalUnitCode = null;
        _savedUnitCode = null;
        ModalKpdCode = null;
        _savedKpdCode = null;
        ModalSatProductKey = null;
        _savedSatProductKey = null;
        ModalTaxKind = null;
        India.Clear();
        ModalReorderPoint = string.Empty;
        ModalOverstockThreshold = string.Empty;
        ModalUnitPrice = string.Empty;
        ModalCostPrice = string.Empty;
        ModalSku = string.Empty;
        ModalError = null;
        ModalProductNameError = null;
        ModalCategoryError = null;
    }

    private bool ValidateModal()
    {
        ModalError = null;
        ModalIdError = null;
        ModalProductNameError = null;
        ModalCategoryError = null;

        var isValid = true;

        var companyDataForId = App.CompanyManager?.CompanyData;
        if (companyDataForId != null)
        {
            var trimmedId = ModalId.Trim();
            if (_editingProduct != null && string.IsNullOrEmpty(trimmedId))
            {
                ModalIdError = "ID cannot be empty.".Translate();
                isValid = false;
            }
            else if (!string.IsNullOrEmpty(trimmedId))
            {
                var existingWithSameId = companyDataForId.Products.Any(p =>
                    p.Id == trimmedId &&
                    (_editingProduct == null || !ReferenceEquals(p, _editingProduct)));
                if (existingWithSameId)
                {
                    ModalIdError = "A product with this ID already exists.".Translate();
                    isValid = false;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(ModalProductName))
        {
            ModalProductNameError = "Product name is required.".Translate();
            isValid = false;
        }
        else
        {
            var companyData = App.CompanyManager?.CompanyData;
            var existingWithSameName = companyData?.Products.Any(p =>
                p.Name.Equals(ModalProductName.Trim(), StringComparison.OrdinalIgnoreCase) &&
                (_editingProduct == null || p.Id != _editingProduct.Id)) ?? false;

            if (existingWithSameName)
            {
                ModalProductNameError = "A product with this name already exists.".Translate();
                isValid = false;
            }
        }

        ResolveTypedPickers();

        if (string.IsNullOrEmpty(ModalCategoryId))
        {
            ModalCategoryError = HasCategories
                ? "Category is required.".Translate()
                : "Please create a category first.".Translate();
            isValid = false;
        }

        if (!ValidatePakistan())
            isValid = false;

        return isValid;
    }

    /// <summary>
    /// Creates the category or supplier the user typed but never picked from the list, so a name that
    /// isn't on the list yet saves instead of failing validation.
    /// </summary>
    private void ResolveTypedPickers()
    {
        var companyData = App.CompanyManager?.CompanyData;
        if (companyData == null)
            return;

        var type = IsExpensesTab ? CategoryType.Expense : CategoryType.Revenue;
        var category = ModalCategory == null ? QuickCreate.EnsureCategory(companyData, type, ModalCategoryText) : null;
        var supplier = ModalSupplier == null ? QuickCreate.EnsureSupplier(companyData, ModalSupplierText) : null;
        if (category == null && supplier == null)
            return;

        UpdateDropdownOptions();
        if (category != null)
            ModalCategoryId = category.Id;
        if (supplier != null)
            ModalSupplier = AvailableSuppliers.FirstOrDefault(s => s.Id == supplier.Id);
    }

    #endregion
}
