using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Assets;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Inventory;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
using ArgoBooks.Utilities;
using Avalonia;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>
/// Base class for transaction modals (Expense and Revenue).
/// Provides common modal state, form fields, and operations.
/// </summary>
/// <typeparam name="TDisplayItem">The display item type (ExpenseDisplayItem or RevenueDisplayItem)</typeparam>
/// <typeparam name="TLineItem">The line item type (ExpenseLineItem or RevenueLineItem)</typeparam>
public abstract partial class TransactionModalsViewModelBase<TDisplayItem, TLineItem> : ViewModelBase, ITransactionModalsViewModel
    where TDisplayItem : class
    where TLineItem : TransactionLineItemBase, new()
{
    #region Abstract Properties

    /// <summary>
    /// The transaction type name (e.g., "Expense" or "Revenue").
    /// </summary>
    protected abstract string TransactionTypeName { get; }

    /// <summary>The shape of a generated id, shown in the box on the add form: "PUR-xxx", "REV-xxx".</summary>
    protected abstract string IdPlaceholderText { get; }

    /// <summary>Whether another record of this kind already holds the id.</summary>
    protected abstract bool IsIdTaken(CompanyData companyData, string id);

    /// <summary>
    /// The record's own id. Filled in on the edit form and editable, so a business can number its
    /// records the way it already does. Left blank on the add form, where one is generated on save.
    /// </summary>
    [ObservableProperty]
    private string _modalId = string.Empty;

    [ObservableProperty]
    private string? _modalIdError;

    public string ModalIdPlaceholder => IdPlaceholderText;

    /// <summary>What was typed in the id box, or null to leave the id to the generator.</summary>
    protected string? RequestedId => string.IsNullOrWhiteSpace(ModalId) ? null : ModalId.Trim();

    /// <summary>
    /// The entity name for the counterparty (e.g., "Supplier" or "Customer").
    /// </summary>
    protected abstract string CounterpartyName { get; }

    /// <summary>
    /// The category type to filter by.
    /// </summary>
    protected abstract CategoryType CategoryTypeFilter { get; }

    /// <summary>
    /// Whether to use cost price (expenses) or selling price (revenue) for products.
    /// </summary>
    protected abstract bool UseCostPrice { get; }

    /// <summary>
    /// Whether lines take a typed item name and category, creating the product and category on
    /// save when they don't exist yet, and letting a line move its product to another category.
    /// </summary>
    protected virtual bool AllowsTypedItems => false;

    #endregion

    #region Events

    public event EventHandler? TransactionSaved;
    public event EventHandler? TransactionDeleted;
    public event EventHandler? FiltersApplied;
    public event EventHandler? FiltersCleared;
    public event EventHandler? ScrollToLineItemsRequested;

    protected void RaiseTransactionSaved() => TransactionSaved?.Invoke(this, EventArgs.Empty);
    protected void RaiseTransactionDeleted() => TransactionDeleted?.Invoke(this, EventArgs.Empty);

    #endregion

    #region Modal State

    [ObservableProperty]
    private bool _isAddEditModalOpen;

    [ObservableProperty]
    private bool _isDeleteConfirmOpen;

    [ObservableProperty]
    private bool _isFilterModalOpen;

    [ObservableProperty]
    private bool _isItemStatusModalOpen;

    [ObservableProperty]
    private bool _isEditMode;

    [ObservableProperty]
    private string _modalTitle = string.Empty;

    [ObservableProperty]
    private string _saveButtonText = string.Empty;

    /// <summary>True on the revenue form, which adds a customer and a paid flag and shows money coming in.</summary>
    public bool IsRevenue => CategoryTypeFilter == CategoryType.Revenue;

    /// <summary>The TDS card, which only the expense form has.</summary>
    public virtual SupplierTdsCardViewModel? TdsCard => null;

    /// <summary>The expanded withholding card, which only the expense form has.</summary>
    public virtual BirWithholdingCardViewModel? BirEwtCard => null;

    /// <summary>Whether the sale is paid. Only the revenue form offers it.</summary>
    [ObservableProperty]
    private bool _modalPaid = true;

    /// <summary>Whether the purchase is kept for years and becomes an asset. Only the expense form offers it.</summary>
    [ObservableProperty]
    private bool _modalIsAsset;

    /// <summary>Whether the expense is paid, or a bill still to pay by <see cref="ModalBillDueDate"/>. Only the expense form offers it.</summary>
    [ObservableProperty]
    private bool _modalBillPaid = true;

    [ObservableProperty]
    private DateTimeOffset? _modalBillDueDate;

    /// <summary>When a bill being edited was paid.</summary>
    [ObservableProperty]
    private DateTimeOffset? _modalBillPaidDate;

    /// <summary>Whether the expense being edited is a bill, which asks for the day it was paid rather than becoming an ordinary expense.</summary>
    [ObservableProperty]
    private bool _isEditingBill;

    public bool ShowBillPaidDate => ModalBillPaid && IsEditingBill;

    /// <summary>The due date of a paid bill, shown beside the day it was paid.</summary>
    public string BillWasDueText => ModalBillDueDate is { } due
        ? "It was due {0}.".TranslateFormat(DateFormatService.Format(due.DateTime))
        : string.Empty;

    /// <summary>When the bill is due relative to today, shown under the due date.</summary>
    public string BillDueHint => ModalBillDueDate is not { } due
        ? string.Empty
        : (due.Date - DateTime.Today).Days switch
        {
            < 0 and var d => "Overdue by {0} days".TranslateFormat(-d),
            0 => "Due today".Translate(),
            1 => "Due tomorrow".Translate(),
            var d => "Due in {0} days".TranslateFormat(d)
        };

    public bool IsBillOverdue => ModalBillDueDate is { } due && due.Date < DateTime.Today;

    partial void OnModalBillPaidChanged(bool value)
    {
        // Bills are usually due a month after they arrive.
        if (!value && ModalBillDueDate == null)
            ModalBillDueDate = (ModalDate ?? DateTimeOffset.Now).AddDays(30);
        if (value && IsEditingBill && ModalBillPaidDate == null)
            ModalBillPaidDate = DateTimeOffset.Now;
        OnPropertyChanged(nameof(ShowBillPaidDate));
    }

    partial void OnIsEditingBillChanged(bool value) => OnPropertyChanged(nameof(ShowBillPaidDate));

    partial void OnModalBillDueDateChanged(DateTimeOffset? value)
    {
        OnPropertyChanged(nameof(BillDueHint));
        OnPropertyChanged(nameof(IsBillOverdue));
        OnPropertyChanged(nameof(BillWasDueText));
    }

    [ObservableProperty]
    private IReadOnlyList<AssetTypeOption> _assetTypeOptions = [];

    /// <summary>The asset's type, which for a Canadian company also names its CRA class.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ModalAssetIsLand), nameof(ShowAssetUsefulLife), nameof(ShowAssetUsesRateHint), nameof(AssetClassHint))]
    private AssetTypeOption? _modalAssetType;

    /// <summary>Whether the asset bought with this expense is depreciated by a yearly rate, set on the Assets page, rather than over a number of years.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAssetUsefulLife), nameof(ShowAssetUsesRateHint))]
    private bool _modalAssetUsesRate;

    private bool HasAssetClass => !ModalAssetIsLand && ModalAssetType?.CcaClass != null;

    public bool ShowAssetUsefulLife => !ModalAssetIsLand && !HasAssetClass && !ModalAssetUsesRate;

    public bool ShowAssetUsesRateHint => !ModalAssetIsLand && !HasAssetClass && ModalAssetUsesRate;

    public string? AssetClassHint => AssetCcaChoice((ModalDate ?? DateTimeOffset.Now).Date) is { } choice ? CanadianAssetRates.Describe(choice) : null;

    partial void OnModalDateChanged(DateTimeOffset? value)
    {
        OnPropertyChanged(nameof(AssetClassHint));
        RefreshModalDateError();
        // A rate can change on a date, so the codes are listed and the tax worked out again for the new one.
        TaxPicker.Refresh();
        UpdateTotals();
    }

    /// <summary>The red label under the date when it falls in a filed sales tax period, or null.</summary>
    [ObservableProperty]
    private string? _modalDateError;

    /// <summary>Recomputes the label from the current date, so it also shows when a modal opens on a date that did not change.</summary>
    protected void RefreshModalDateError() => ModalDateError = FiledPeriodText.FormError(App.CompanyManager?.CompanyData, ModalDate);

    /// <summary>Lists the asset types, each with its CRA class when the open company is in Canada.</summary>
    protected void PrepareAssetTypes()
    {
        var data = App.CompanyManager?.CompanyData;
        AssetTypeOptions = CanadianAssetRates.TypeOptions(data);
        if (CanadianAssetRates.AppliesTo(data))
            CanadianAssetRates.CheckForUpdateOnce();
    }

    protected AssetTypeOption? DefaultAssetType() => AssetTypeOptions.FirstOrDefault(o => o.Type == AssetType.Equipment);

    /// <summary>The CRA class picked, with the rate and first-year share it has for an asset bought on <paramref name="date"/>.</summary>
    protected ExpenseAssetLink.CcaChoice? AssetCcaChoice(DateTime date) =>
        HasAssetClass ? CanadianAssetRates.Choice(ModalAssetType!.CcaClass, date) : null;

    [ObservableProperty]
    private decimal? _modalAssetUsefulLife;

    [ObservableProperty]
    private string? _modalAssetUsefulLifeError;

    public bool ModalAssetIsLand => ModalAssetType?.Type == AssetType.Land;

    #endregion

    #region Item Status Modal Fields

    protected TDisplayItem? ItemStatusItem;

    [ObservableProperty]
    private string _itemStatusModalTitle = "Update Item Status";

    [ObservableProperty]
    private string _itemStatusAction = string.Empty;

    [ObservableProperty]
    private string _itemStatusItemDescription = string.Empty;

    [ObservableProperty]
    private string? _selectedItemStatusReason;

    [ObservableProperty]
    private string _itemStatusNotes = string.Empty;

    [ObservableProperty]
    private bool _isUndoAction;

    [ObservableProperty]
    private string _itemStatusSaveButtonText = "Confirm";

    [ObservableProperty]
    private bool _hasItemStatusReasonError;

    [ObservableProperty]
    private string _itemStatusReasonErrorMessage = string.Empty;

    public abstract ObservableCollection<string> LostDamagedReasonOptions { get; }
    public abstract ObservableCollection<string> ReturnReasonOptions { get; }
    public abstract ObservableCollection<string> UndoReasonOptions { get; }

    [ObservableProperty]
    private ObservableCollection<string> _currentReasonOptions = [];

    /// <summary>The lines of the sale or purchase being marked lost or damaged, each with how much of it is left.</summary>
    public ObservableCollection<ReturnLineRow> LostLines { get; } = [];

    /// <summary>The red label under the lines when none of them has a quantity, or null.</summary>
    [ObservableProperty]
    private string? _lostQuantityError;

    private Transaction? _losing;

    #endregion

    #region Add/Edit Modal Fields

    protected string EditingTransactionId = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _modalDate = DateTimeOffset.Now;

    [ObservableProperty]
    private CounterpartyOption? _selectedCounterparty;

    /// <summary>What is typed into the counterparty box, picked from the list or not.</summary>
    [ObservableProperty]
    private string? _counterpartyText;

    /// <summary>Shown on the sale form when the chosen customer has a red tag.</summary>
    [ObservableProperty]
    private string? _customerTagWarning;

    // Called when SelectedCounterparty changes - allows derived classes to notify alias properties
    partial void OnSelectedCounterpartyChanged(CounterpartyOption? value)
    {
        // A box made after the pick, as on the window's first opening, takes its text from here, so it carries the picked name.
        if (value != null && CounterpartyText != value.Name)
            CounterpartyText = value.Name;
        CustomerTagWarning = IsRevenue ? RedTagWarning.For(App.CompanyManager?.CompanyData, value?.Id) : null;
        OnCounterpartyChanged(value);
        if (_pricesIncludeTaxFollowsCounterparty && IsRevenue)
        {
            var before = ModalPricesIncludeTax;
            SetDefaultPricesIncludeTax();
            if (ModalPricesIncludeTax != before && Subtotal > 0)
                PricesIncludeTaxNotice = ModalPricesIncludeTax
                    ? "Prices now include tax, since this customer is not a business. Check the total.".Translate()
                    : "Prices now leave tax out, since this customer is a business. Check the total.".Translate();
        }
        ChooseTaxCode();
    }

    /// <summary>
    /// Virtual method called when SelectedCounterparty changes.
    /// Override in derived classes to notify alias property changes (e.g., SelectedCustomer, SelectedSupplier).
    /// </summary>
    protected virtual void OnCounterpartyChanged(CounterpartyOption? value) { }

    [ObservableProperty]
    private bool _hasCounterpartyError;

    [ObservableProperty]
    private CategoryOption? _selectedCategory;

    [ObservableProperty]
    private bool _hasCategoryError;

    [ObservableProperty]
    private string _modalDescription = string.Empty;

    [ObservableProperty]
    private bool _hasDescriptionError;

    [ObservableProperty]
    private decimal _modalQuantity = 1;

    [ObservableProperty]
    private decimal _modalUnitPrice;

    [ObservableProperty]
    private bool _hasUnitPriceError;

    [ObservableProperty]
    private decimal _modalTaxAmount;

    [ObservableProperty]
    private decimal _modalShipping;

    [ObservableProperty]
    private decimal _modalDiscount;

    [ObservableProperty]
    private decimal _modalFee;

    [ObservableProperty]
    private string _selectedPaymentMethod = "Cash";

    [ObservableProperty]
    private string _modalNotes = string.Empty;

    [ObservableProperty]
    private string _validationMessage = string.Empty;

    [ObservableProperty]
    private bool _hasValidationMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReceipt))]
    private string _receiptFileName = "No receipt attached";

    /// <summary>
    /// Every document on this transaction. One record often has more than one behind it: a booking
    /// report saying what was owed and the bank advice saying it arrived.
    /// </summary>
    public ObservableCollection<TransactionAttachment> Attachments { get; } = [];

    public bool HasReceipt => Attachments.Count > 0;

    [ObservableProperty]
    private bool _hasTotalMismatchWarning;

    [ObservableProperty]
    private string _totalMismatchWarningMessage = string.Empty;

    protected string? ReceiptFilePath;

    // Save error state for offline USD conversion failures
    [ObservableProperty]
    private bool _isSavingTransaction;

    [ObservableProperty]
    private bool _hasSaveError;

    [ObservableProperty]
    private string _saveErrorMessage = string.Empty;

    [RelayCommand]
    private void DismissSaveError()
    {
        HasSaveError = false;
        SaveErrorMessage = string.Empty;
    }

    /// <summary>The currency the form's amounts are in, set when saving.</summary>
    protected string SaveCurrency = "USD";

    /// <summary>
    /// USD per unit of <see cref="SaveCurrency"/> at the transaction's date, or null when the rate
    /// can't be had, in which case the transaction is saved pending (docs/Calculations.md Rule 4).
    /// </summary>
    protected decimal? SaveRate = 1m;

    protected bool IsPendingConversion => SaveRate == null;

    /// <summary>The purchase order the bill being added is for, or null.</summary>
    protected PurchaseOrder? BillForPurchaseOrder;

    public ObservableCollection<CounterpartyOption> CounterpartyOptions { get; } = [];
    public ObservableCollection<CategoryOption> CategoryOptions { get; } = [];
    public ObservableCollection<ProductOption> ProductOptions { get; } = [];
    public ObservableCollection<string> PaymentMethodOptions { get; } = new(PaymentMethodExtensions.GetCommonOptions());
    public ObservableCollection<TLineItem> LineItems { get; } = [];

    System.Collections.ICollection ITransactionModalsViewModel.LineItems => LineItems;
    System.Windows.Input.ICommand ITransactionModalsViewModel.RemoveLineItemCommand => RemoveLineItemCommand;
    System.Windows.Input.ICommand ITransactionModalsViewModel.OpenCreateProductCommand => OpenCreateProductCommand;
    System.Windows.Input.ICommand ITransactionModalsViewModel.OpenCreateCategoryCommand => OpenCreateCategoryCommand;

    /// <summary>
    /// Typed text counts as a change even though it moves no selection: typing over a picked
    /// product changes only the box's text, and that text is what the save acts on. It is
    /// compared trimmed.
    /// </summary>
    // These two records are only ever compared, so their properties are read through Equals.
    // ReSharper disable NotAccessedPositionalProperty.Local
    private sealed record LineState(
        string? ProductId, string? CategoryId, string Description, decimal? Quantity, decimal? UnitPrice,
        string ItemText, string CategoryText, string? LocationId);

    private sealed record EditState(
        string Id, DateTimeOffset? Date, string? CounterpartyId, string NewCounterpartyName, string? CategoryId, decimal TaxAmount, decimal Shipping,
        decimal Discount, decimal Fee, string PaymentMethod, string Notes, string Attachments,
        Helpers.EquatableArray<LineState> LineItems, bool IsAsset, string AssetType, decimal? AssetUsefulLife, string? AssetClass,
        bool AssetUsesRate, bool Paid, bool BillPaid, DateTime? BillDueDate, DateTime? BillPaidDate, string? TaxCodeId, bool PricesIncludeTax);
    // ReSharper restore NotAccessedPositionalProperty.Local

    // The form as it opened filled in from a record, for change detection. Null on a blank form.
    private EditState? _original;

    // The box's text counts only with nothing picked. Picked, it is that record's own name, which
    // the box fills in for itself some time after the form has loaded.
    private EditState Capture() => new(
        ModalId.Trim(), ModalDate, SelectedCounterparty?.Id,
        SelectedCounterparty == null ? CounterpartyText?.Trim() ?? string.Empty : string.Empty,
        SelectedCategory?.Id, ModalTaxAmount, ModalShipping,
        ModalDiscount, ModalFee, SelectedPaymentMethod, ModalNotes, AttachmentSignature,
        new Helpers.EquatableArray<LineState>(LineItems.Select(li => new LineState(
            li.SelectedProduct?.Id, li.SelectedCategory?.Id, li.Description, li.Quantity, li.UnitPrice,
            li.ItemText?.Trim() ?? string.Empty, li.CategoryText?.Trim() ?? string.Empty,
            li.SelectedLocation?.Id))),
        ModalIsAsset, ModalAssetType?.Label ?? string.Empty, ModalAssetUsefulLife, ModalAssetType?.CcaClass,
        // A bill's dates are saved as whole days, so only the day counts.
        ModalAssetUsesRate, ModalPaid, ModalBillPaid, ModalBillDueDate?.Date, ModalBillPaidDate?.Date, ModalTaxCodeId, ModalPricesIncludeTax);

    /// <summary>
    /// Returns true if any data has been entered in the Add modal.
    /// </summary>
    public bool HasEnteredData =>
        SelectedCounterparty != null ||
        !string.IsNullOrWhiteSpace(CounterpartyText) ||
        SelectedCategory != null ||
        !string.IsNullOrWhiteSpace(ModalNotes) ||
        ModalTaxAmount > 0 ||
        ModalShipping > 0 ||
        ModalDiscount > 0 ||
        ModalFee > 0 ||
        Attachments.Count > 0 ||
        ModalIsAsset ||
        LineItems.Any(li => li.SelectedProduct != null || li.SelectedCategory != null || !string.IsNullOrWhiteSpace(li.Description) || (li.UnitPrice ?? 0) > 0 ||
                            !string.IsNullOrWhiteSpace(li.ItemText) || !string.IsNullOrWhiteSpace(li.CategoryText)) ||
        Nonprofit.IsChanged ||
        HasOwnChanges;

    /// <summary>
    /// Returns true if any changes have been made in the Edit modal compared to original values.
    /// </summary>
    public bool HasEditModalChanges => Capture() != _original || Nonprofit.IsChanged || HasOwnChanges;

    /// <summary>Whether fields only one kind of record has differ from how the form opened.</summary>
    protected virtual bool HasOwnChanges => false;

    /// <summary>The India fields of the expense form: the supplier's invoice number and the reverse-charge card. Null on the revenue form.</summary>
    public virtual IndiaExpenseViewModel? IndiaExpense => null;

    /// <summary>The Italian self-invoice card of the expense form. Null on the revenue form.</summary>
    public virtual ItalySelfInvoiceViewModel? ItalySelfInvoice => null;

    /// <summary>The Colombian documento soporte card of the expense form. Null on the revenue form.</summary>
    public virtual ColombiaSupportDocumentViewModel? ColombiaSupportDocument => null;
    /// <summary>The fund, grant and gift fields a nonprofit's form shows.</summary>
    public NonprofitFormViewModel Nonprofit { get; }

    /// <summary>
    /// Captures the current form state as original values for change detection.
    /// </summary>
    protected void CaptureOriginalValues() => _original = Capture();

    /// <summary>
    /// Whether closing would throw work away. A blank form has work in it once anything is
    /// entered. A form opened already filled in, to edit or to copy a record, has work in it
    /// only once it differs from how it opened.
    /// </summary>
    private bool HasUnsavedWork => _original == null ? HasEnteredData : HasEditModalChanges;

    // Computed totals
    public decimal Subtotal => LineItems.Count > 0
        ? LineItems.Sum(li => li.Amount)
        : ModalQuantity * ModalUnitPrice;
    public decimal TaxAmount => ModalTaxAmount;
    public decimal DiscountAmount => ModalDiscount;
    public decimal ShippingAmount => ModalShipping;
    public decimal FeeAmount => ModalFee;
    public decimal Total => Subtotal + (ModalPricesIncludeTax ? 0m : TaxAmount) + ShippingAmount + FeeAmount - DiscountAmount;

    /// <summary>Money coming in is shown in green, which is the wrong colour for a total below zero.</summary>
    public bool IsTotalNegative => Total < 0;

    /// <summary>
    /// The currency of the entry being edited when it isn't the company's, otherwise null. An entry
    /// keeps its own currency, so its amounts load and save as recorded.
    /// </summary>
    private string? _entryCurrency;

    /// <summary>The currency the form's amounts are in.</summary>
    protected string FormCurrencyCode => _entryCurrency ?? CurrencyService.CurrentCurrencyCode;

    /// <summary>
    /// Follows the tax label. Another currency is named by its code, since several share a symbol.
    /// </summary>
    public string TaxCurrencyLabel => $" ({_entryCurrency ?? CurrencyService.CurrentSymbol})";

    private void SetEntryCurrency(string? currency)
    {
        _entryCurrency = currency;
        OnPropertyChanged(nameof(TaxCurrencyLabel));
    }

    private string FormatAmount(decimal amount) =>
        _entryCurrency == null ? CurrencyService.Format(amount) : CurrencyInfo.GetByCode(_entryCurrency).Format(amount);

    public string SubtotalFormatted => FormatAmount(Subtotal);
    public string TaxAmountFormatted => FormatAmount(TaxAmount);
    // Only show the leading "-" (and the green "savings" colour, via HasDiscount) when there's an
    // actual discount; a zero discount reads as a plain neutral amount like the other lines.
    public string DiscountAmountFormatted => DiscountAmount > 0
        ? $"-{FormatAmount(DiscountAmount)}"
        : FormatAmount(DiscountAmount);

    /// <summary>True when a discount is applied, used to colour the discount amount green.</summary>
    public bool HasDiscount => DiscountAmount > 0;
    public string ShippingAmountFormatted => FormatAmount(ShippingAmount);
    public string FeeAmountFormatted => FormatAmount(FeeAmount);
    public string TotalFormatted => _entryCurrency == null
        ? CurrencyService.Format(Total)
        : CurrencyInfo.GetByCode(_entryCurrency).Format(Total, includeCode: true);

    partial void OnModalQuantityChanged(decimal value) => UpdateTotals();
    partial void OnModalUnitPriceChanged(decimal value) => UpdateTotals();
    partial void OnModalTaxAmountChanged(decimal value)
    {
        if (_settingTax) return;
        NoteTypedTax(value);
        UpdateTotals();
    }
    partial void OnModalShippingChanged(decimal value) => UpdateTotals();
    partial void OnModalDiscountChanged(decimal value) => UpdateTotals();
    partial void OnModalFeeChanged(decimal value) => UpdateTotals();

    private void OnLineItemPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // A picked product brings its category into the line's category box.
        if (e.PropertyName == nameof(TransactionLineItemBase.SelectedProduct) &&
            sender is TLineItem { SelectedProduct: { } product } lineItem)
        {
            lineItem.SelectedCategory = CategoryOptionFor(product);
            DefaultCounterpartyFromProduct(product);
        }

        if (e.PropertyName == nameof(TransactionLineItemBase.SelectedProduct) && sender is TLineItem changedLine)
        {
            RefreshLocationOptions(changedLine);
            RefreshPickedCategoryName(changedLine);
        }

        if (e.PropertyName is nameof(TransactionLineItemBase.SelectedProduct) or nameof(TransactionLineItemBase.SelectedCategory))
            ChooseTaxCode();

        UpdateTotals();
    }

    /// <summary>
    /// Fills an empty supplier box from the product just picked, the way the category box is
    /// filled. Only when it is still empty, so it never overwrites a choice, and only on an
    /// expense: a product's supplier is who we usually buy from, which says nothing about who a
    /// sale went to. It stays editable, because the usual supplier and the one actually paid are
    /// not always the same.
    /// </summary>
    private void DefaultCounterpartyFromProduct(ProductOption product)
    {
        if (CounterpartyName != "Supplier" || SelectedCounterparty != null) return;
        if (string.IsNullOrEmpty(product.SupplierId)) return;

        SelectedCounterparty = CounterpartyOptions.FirstOrDefault(c => c.Id == product.SupplierId);
    }

    protected void UpdateTotals()
    {
        RefreshCodedTax();
        OnPropertyChanged(nameof(Subtotal));
        OnPropertyChanged(nameof(TaxAmount));
        OnPropertyChanged(nameof(DiscountAmount));
        OnPropertyChanged(nameof(ShippingAmount));
        OnPropertyChanged(nameof(FeeAmount));
        OnPropertyChanged(nameof(Total));
        OnPropertyChanged(nameof(SubtotalFormatted));
        OnPropertyChanged(nameof(TaxAmountFormatted));
        OnPropertyChanged(nameof(DiscountAmountFormatted));
        OnPropertyChanged(nameof(HasDiscount));
        OnPropertyChanged(nameof(ShippingAmountFormatted));
        OnPropertyChanged(nameof(FeeAmountFormatted));
        OnPropertyChanged(nameof(TotalFormatted));
        OnPropertyChanged(nameof(IsTotalNegative));

        // The stored-total mismatch is a load-time integrity check for scanned or imported transactions, so it has no place once the user is editing.
        HasTotalMismatchWarning = false;
        TotalMismatchWarningMessage = string.Empty;
    }

    /// <summary>
    /// Compares the recomputed total against the stored transaction total
    /// and shows a warning if they don't match (e.g. from AI receipt scan data).
    /// </summary>
    protected void ValidateTotalMismatch(decimal storedTotal)
    {
        HasTotalMismatchWarning = false;
        TotalMismatchWarningMessage = string.Empty;

        if (storedTotal == 0) return;

        var diff = Math.Abs(Total - storedTotal);
        if (diff > 0.02m)
        {
            HasTotalMismatchWarning = true;
            TotalMismatchWarningMessage = string.Format(
                "Line items ({0}) + tax ({1}) + shipping ({2}) + fee ({3}) - discount ({4}) = {5}, but the stored total is {6}. Some values may be incorrect.".Translate(),
                FormatAmount(Subtotal),
                FormatAmount(TaxAmount),
                FormatAmount(ShippingAmount),
                FormatAmount(FeeAmount),
                FormatAmount(DiscountAmount),
                FormatAmount(Total),
                FormatAmount(storedTotal));
        }
    }

    #endregion

    #region Tax codes

    private readonly SalesTaxRulesService? _taxRules;

    // Nothing is chosen or worked out while the form fills from a record or is cleared, so a saved record keeps its amounts.
    private bool _taxPaused;

    // Set while the form writes the tax box itself, so the change is not taken as a typed tax.
    private bool _settingTax;

    // A typed tax, which the parts are scaled to until the code or the prices-include-tax box changes.
    private decimal? _taxOverride;

    // What a saved record was opened with: its parts, tax and rate, and the figures they were worked out from.
    private List<RecordedTaxPart>? _savedTaxParts;
    private decimal _savedTax;
    private decimal _savedTaxRate;
    private string? _savedTaxInputs;

    // True for a record a bank statement brought in with no tax, whose total is the money that moved and so already holds any tax.
    private bool _totalHoldsTax;

    private SupplyPlace? _supplyPlace;

    protected SalesTaxRulesService TaxRules => _taxRules ?? SalesTaxRulesService.Shared;

    /// <summary>The searchable list of codes beside the tax amount: purchase codes on an expense, sales codes on revenue.</summary>
    public TaxCodePickerViewModel TaxPicker { get; }

    /// <summary>The code the tax is worked out with, or null for a tax entered by hand.</summary>
    [ObservableProperty]
    private string? _modalTaxCodeId;

    /// <summary>True when the line prices already hold the tax, so it is worked out from inside them and not added to the total.</summary>
    [ObservableProperty]
    private bool _modalPricesIncludeTax;

    /// <summary>Shown when the record's code no longer exists, so its saved tax is kept.</summary>
    [ObservableProperty]
    private string? _taxCodeWarning;

    private DateTime TaxDate => (ModalDate ?? DateTimeOffset.Now).Date;

    /// <summary>The tax per part, each rounded once for the record.</summary>
    public IReadOnlyList<RecordedTaxPart> TaxParts => CodedTax()?.Parts ?? [];

    /// <summary>Each part with its amount, listed under the tax when the code has more than one.</summary>
    public IReadOnlyList<TaxPartLine> TaxPartLines =>
        TaxParts.Count > 1 ? TaxParts.Select(p => new TaxPartLine(InvoiceHtmlRenderer.PartLabel(p.Name, p.Percent), FormatAmount(p.Amount))).ToList() : [];

    partial void OnModalTaxCodeIdChanged(string? value)
    {
        if (_totalHoldsTax && value != null)
        {
            _totalHoldsTax = false;
            ModalPricesIncludeTax = true;
        }

        _taxOverride = null;
        TaxPicker.ShowCommon(value);
        UpdateTotals();
    }

    partial void OnModalPricesIncludeTaxChanged(bool value)
    {
        if (!_settingDefaultPricesIncludeTax)
        {
            _pricesIncludeTaxFollowsCounterparty = false;
            PricesIncludeTaxNotice = null;
        }
        _taxOverride = null;
        UpdateTotals();
    }

    // True on a new record until the owner sets the prices-include-tax box, so picking a business customer can still switch it off.
    private bool _pricesIncludeTaxFollowsCounterparty;
    private bool _settingDefaultPricesIncludeTax;

    /// <summary>Tells the owner that picking the customer switched the prices-include-tax box, which changes the total of an amount already typed.</summary>
    [ObservableProperty]
    private string? _pricesIncludeTaxNotice;

    private void SetDefaultPricesIncludeTax()
    {
        _settingDefaultPricesIncludeTax = true;
        try
        {
            var customerId = IsRevenue && !string.IsNullOrEmpty(SelectedCounterparty?.Id) ? SelectedCounterparty.Id : null;
            ModalPricesIncludeTax = App.CompanyManager?.CompanyData is { } data
                                    && new TaxCodeChooser(data, new TaxCodeCatalog(data, TaxRules), TaxRules).PricesIncludeTaxByDefault(customerId);
        }
        finally
        {
            _settingDefaultPricesIncludeTax = false;
        }
    }

    /// <summary>Gives the record a code picked by hand, whose parts are worked out afresh from the amount before tax.</summary>
    public void SelectTaxCode(string codeId)
    {
        _supplyPlace = TaxCodePickerViewModel.PlaceOfPickedCode(ChoiceForRecord(), codeId, Catalog()?.Resolve(codeId, TaxDate));
        ModalTaxCodeId = codeId;
    }

    private void OnTaxCodeRemoved(string codeId)
    {
        if (ModalTaxCodeId != codeId) return;
        ModalTaxCodeId = null;
        ChooseTaxCode();
    }

    /// <summary>Opens the add-a-code form, giving the record the new code.</summary>
    [RelayCommand]
    private void AddTaxCode() => TaxPicker.OpenAddForm(code => SelectTaxCode(code.Id));

    private TaxCodeCatalog? Catalog() =>
        App.CompanyManager?.CompanyData is { } data ? new TaxCodeCatalog(data, TaxRules) : null;

    /// <summary>The code the record starts with, from the customer or supplier and the first line's product and category.</summary>
    private TaxChoice? ChoiceForRecord()
    {
        if (App.CompanyManager?.CompanyData is not { } data) return null;
        var line = LineItems.FirstOrDefault(l => l.SelectedProduct != null || l.SelectedCategory != null);
        var product = line?.SelectedProduct?.Id is { Length: > 0 } productId ? data.GetProduct(productId) : null;
        var counterpartyId = string.IsNullOrEmpty(SelectedCounterparty?.Id) ? null : SelectedCounterparty!.Id;
        var isService = product?.ItemType == "Service";
        var chooser = new TaxCodeChooser(data, new TaxCodeCatalog(data, TaxRules), TaxRules);
        return IsRevenue
            ? chooser.ForSale(new SaleContext(TaxDate, counterpartyId, product?.Id, isService, IsEditMode ? null : NewSaleBeforeTax(data)))
            : chooser.ForPurchase(new PurchaseContext(TaxDate, counterpartyId, product?.Id, line?.SelectedCategory?.Id ?? product?.CategoryId, isService));
    }

    /// <summary>The new sale's amount before tax in the company's currency, which a distance-sales threshold counts as it counts the saved sales.</summary>
    private decimal NewSaleBeforeTax(CompanyData data)
    {
        var beforeTax = ModalPricesIncludeTax ? TaxBase - TaxAmount : TaxBase;
        return DisplayCurrency.FromNative(beforeTax, FormCurrencyCode, data.Settings.Localization.Currency, TaxDate) ?? beforeTax;
    }

    /// <summary>Chooses the code again after the customer, supplier, product or category changes; a typed tax stays while the code does.</summary>
    private void ChooseTaxCode()
    {
        if (_taxPaused || ChoiceForRecord() is not { } choice) return;
        _supplyPlace = choice.Place;
        ModalTaxCodeId = choice.CodeId;
    }

    /// <summary>Starts a new record's tax: nothing saved, prices holding the tax where the country prices that way, and the code its sale or purchase starts with.</summary>
    protected void StartNewTax()
    {
        _taxPaused = false;
        ClearSavedTax();
        _totalHoldsTax = false;
        _supplyPlace = null;
        SetDefaultPricesIncludeTax();
        _pricesIncludeTaxFollowsCounterparty = true;
        PricesIncludeTaxNotice = null;
        TaxPicker.Refresh();
        ChooseTaxCode();
        UpdateTotals();
    }

    /// <summary>Keeps a saved record's code, parts and tax until something they were worked out from changes, so opening and saving it changes no amount.</summary>
    private void LoadSavedTax(Transaction transaction)
    {
        ModalPricesIncludeTax = transaction.PricesIncludeTax;
        _pricesIncludeTaxFollowsCounterparty = false;
        PricesIncludeTaxNotice = null;
        _totalHoldsTax = ImportTracking.IsFromBankStatement(transaction) && string.IsNullOrEmpty(transaction.TaxCodeId)
                         && transaction.TaxAmount == 0 && !transaction.PricesIncludeTax;
        ModalTaxCodeId = string.IsNullOrEmpty(transaction.TaxCodeId) ? null : transaction.TaxCodeId;
        _supplyPlace = transaction.SupplyPlace is { } place ? new SupplyPlace { Country = place.Country, Region = place.Region } : null;
        _taxOverride = null;
        _savedTaxParts = transaction.TaxParts.Select(p => p.Clone()).ToList();
        _savedTax = transaction.TaxAmount;
        _savedTaxRate = transaction.TaxRate;
        _savedTaxInputs = TaxInputs();
        TaxPicker.Refresh();
        TaxPicker.ShowCommon(ModalTaxCodeId);
    }

    /// <summary>Makes the record a new one whose tax is worked out from its code, or stays at <paramref name="typed"/> as if typed.</summary>
    protected void StartFromTax(decimal? typed)
    {
        ClearSavedTax();
        if (typed is { } tax) NoteTypedTax(tax);
        UpdateTotals();
    }

    /// <summary>What the code gives on the form's date, worked out afresh rather than taken as saved, or null when there is no code to work it out.</summary>
    private decimal? TaxTheCodeGives() =>
        ModalTaxCodeId is { } codeId && Catalog()?.Resolve(codeId, TaxDate) is { } code
            ? TaxPartMath.Tax(TaxPartMath.Compute(code, TaxedBase(code), ModalPricesIncludeTax))
            : null;

    // The amount the tax is worked out on, as on an invoice with one line.
    private decimal TaxBase => Subtotal + ShippingAmount + FeeAmount - DiscountAmount;

    private decimal TaxedBase(ResolvedTaxCode code) =>
        TaxPartMath.Taxed(code, TaxBase, LineItems.Count > 0
            ? LineItems.Select(li => (li.Quantity ?? 0m, li.UnitPrice ?? 0m)).ToList()
            : [(ModalQuantity, ModalUnitPrice)]);

    private void ClearSavedTax()
    {
        _savedTaxParts = null;
        _savedTaxInputs = null;
        _taxOverride = null;
    }

    private string TaxInputs() =>
        string.Join(";", new[] { Subtotal, ShippingAmount, FeeAmount, DiscountAmount }.Select(v => v.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Append(ModalPricesIncludeTax ? "in" : "on")
            .Append(TaxDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))
            .Append(ModalTaxCodeId ?? string.Empty));

    /// <summary>The parts and tax: as saved while nothing they came from has changed or while the code can't be worked out, otherwise from the code, then scaled to any typed tax.</summary>
    private (List<RecordedTaxPart> Parts, decimal Tax)? CodedTax(bool applyOverride = true)
    {
        var code = ModalTaxCodeId is { } codeId ? Catalog()?.Resolve(codeId, TaxDate) : null;
        if (code == null && _savedTaxParts is not { Count: > 0 }) return null;

        List<RecordedTaxPart> parts;
        decimal tax;
        if (_savedTaxParts != null && (code == null || TaxInputs() == _savedTaxInputs))
        {
            parts = _savedTaxParts.Select(p => p.Clone()).ToList();
            tax = _savedTax;
        }
        else
        {
            parts = TaxPartMath.Compute(code!, TaxedBase(code!), ModalPricesIncludeTax);
            tax = TaxPartMath.Tax(parts);
        }

        if (applyOverride && _taxOverride is { } typed)
        {
            parts = TaxPartMath.ScaleChargedTo(parts, typed);
            tax = TaxPartMath.Tax(parts);
        }

        return (parts, tax);
    }

    /// <summary>Takes a tax typed into the box as the record's tax, unless it is the one the code already gives.</summary>
    private void NoteTypedTax(decimal value)
    {
        if (_taxPaused || CodedTax(applyOverride: false) is not { } worked) return;
        // A code with no part that charges tax has nothing to carry a typed tax, so the box goes back to what the code gives.
        _taxOverride = value == worked.Tax || worked.Parts.All(p => p.ReverseCharge) ? null : value;
    }

    /// <summary>Fills the tax box from the code, so the tax always matches its parts.</summary>
    private void RefreshCodedTax()
    {
        if (_taxPaused) return;
        TaxCodeWarning = ModalTaxCodeId != null && Catalog()?.Resolve(ModalTaxCodeId, TaxDate) == null && _savedTaxParts is { Count: > 0 }
            ? "This record's tax code is no longer available, so its saved tax is kept. Choose a code to work the tax out again.".Translate()
            : null;
        if (CodedTax() is { } coded && ModalTaxAmount != coded.Tax)
        {
            _settingTax = true;
            try { ModalTaxAmount = coded.Tax; }
            finally { _settingTax = false; }
        }

        OnPropertyChanged(nameof(TaxParts));
        OnPropertyChanged(nameof(TaxPartLines));
    }

    private bool TaxIsAsSaved => _savedTaxParts != null && _taxOverride == null && TaxInputs() == _savedTaxInputs && ModalTaxAmount == _savedTax;

    /// <summary>The rate stored for the places that read one figure: as saved while the tax is, otherwise the tax over the amount before it, to three places.</summary>
    protected decimal TaxRateToSave()
    {
        if (TaxIsAsSaved) return _savedTaxRate;
        var beforeTax = ModalPricesIncludeTax ? TaxBase - TaxAmount : TaxBase;
        return beforeTax > 0 ? Math.Round(TaxAmount / beforeTax * 100m, 3, MidpointRounding.AwayFromZero) : 0m;
    }


    /// <summary>The parts to save, each a copy the record owns.</summary>
    protected List<RecordedTaxPart> TaxPartsToSave() => [.. TaxParts.Select(p => p.Clone())];

    /// <summary>Where the record is taxed, for a record with a code or one opened with its own place.</summary>
    protected SupplyPlace? SupplyPlaceToSave() =>
        (ModalTaxCodeId != null || _savedTaxParts != null) && _supplyPlace is { } place
            ? new SupplyPlace { Country = place.Country, Region = place.Region }
            : null;

    #endregion

    #region Delete Confirmation

    [ObservableProperty]
    private string _deleteTransactionId = string.Empty;

    [ObservableProperty]
    private string _deleteTransactionDescription = string.Empty;

    [ObservableProperty]
    private string _deleteTransactionAmount = string.Empty;

    #endregion

    #region Filter Modal Fields

    [ObservableProperty]
    private string _filterStatus = "All";

    [ObservableProperty]
    private CounterpartyOption? _filterSelectedCounterparty;

    [ObservableProperty]
    private string? _filterCounterpartyId;

    [ObservableProperty]
    private CategoryOption? _filterSelectedCategory;

    [ObservableProperty]
    private string? _filterCategoryId;

    [ObservableProperty]
    private ProductOption? _filterSelectedProduct;

    [ObservableProperty]
    private string? _filterProductId;

    [ObservableProperty]
    private string? _filterAmountMin;

    [ObservableProperty]
    private string? _filterAmountMax;

    [ObservableProperty]
    private DateTimeOffset? _filterDateFrom;

    [ObservableProperty]
    private DateTimeOffset? _filterDateTo;

    private sealed record FilterValues(
        string Status, string? CounterpartyId, string? CategoryId, string? ProductId, string? AmountMin, string? AmountMax,
        DateTimeOffset? DateFrom, DateTimeOffset? DateTo, string ReceiptStatus)
    {
        public static readonly FilterValues Default = new("All", null, null, null, null, null, null, null, "All");
    }

    private FilterSnapshot<FilterValues>? _filters;

    private FilterSnapshot<FilterValues> Filters => _filters ??= new(FilterValues.Default,
        () => new(FilterStatus, FilterSelectedCounterparty?.Id, FilterSelectedCategory?.Id, FilterSelectedProduct?.Id,
            FilterAmountMin, FilterAmountMax, FilterDateFrom, FilterDateTo, FilterReceiptStatus),
        v =>
        {
            FilterStatus = v.Status;
            FilterSelectedCounterparty = v.CounterpartyId == null ? null : CounterpartyOptions.FirstOrDefault(c => c.Id == v.CounterpartyId);
            FilterSelectedCategory = v.CategoryId == null ? null : CategoryOptions.FirstOrDefault(c => c.Id == v.CategoryId);
            FilterSelectedProduct = v.ProductId == null ? null : ProductOptions.FirstOrDefault(p => p.Id == v.ProductId);
            FilterAmountMin = v.AmountMin;
            FilterAmountMax = v.AmountMax;
            FilterDateFrom = v.DateFrom;
            FilterDateTo = v.DateTo;
            FilterReceiptStatus = v.ReceiptStatus;
        });

    /// <summary>
    /// The receipt filter only the expense form shows. It rides in the shared snapshot so discard
    /// and clear cover it too.
    /// </summary>
    [ObservableProperty]
    private string _filterReceiptStatus = "All";

    public ObservableCollection<string> ReceiptFilterOptions { get; } = ["All", "With Receipt", "No Receipt"];

    /// <summary>The statuses a row can show on both pages. Each form adds its own after Completed.</summary>
    public ObservableCollection<string> StatusFilterOptions { get; } = ["All", "Completed", "Pending", "Partial Return", "Returned", "Lost / Damaged"];

    #endregion

    #region Constructor

    protected TransactionModalsViewModelBase() : this(null)
    {
    }

    protected TransactionModalsViewModelBase(SalesTaxRulesService? rules)
    {
        _taxRules = rules;
        TaxPicker = new TaxCodePickerViewModel(() => TaxRules, () => TaxDate) { ForPurchases = !IsRevenue };
        TaxPicker.CodeChosen += SelectTaxCode;
        TaxPicker.CodeRemoved += OnTaxCodeRemoved;
        Nonprofit = new NonprofitFormViewModel(IsRevenue, () => Total - TaxAmount, () => LineItems.FirstOrDefault()?.SelectedCategory?.Id);
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Total))
                Nonprofit.Refresh();
        };
        LoadCounterpartyOptions();
        LoadCategoryOptions();
        LoadProductOptions();
    }

    #endregion

    #region Data Loading

    /// <summary>The suppliers or customers the counterparty box offers.</summary>
    protected abstract IEnumerable<CounterpartyOption> GetCounterpartyOptions();

    protected void LoadCounterpartyOptions() => OptionLoader.Fill(CounterpartyOptions, GetCounterpartyOptions());

    protected void LoadCategoryOptions() =>
        OptionLoader.Fill(CategoryOptions,
            OptionLoader.Categories(App.CompanyManager?.CompanyData, CategoryTypeFilter).AsOptions<CategoryOption>());

    protected void LoadProductOptions()
    {
        ProductOptions.Clear();

        var companyData = App.CompanyManager?.CompanyData;
        if (companyData?.Products == null)
            return;

        // Filter products based on category type
        foreach (var product in companyData.Products.OrderBy(p => p.Name))
        {
            var category = companyData.Categories?.FirstOrDefault(c => c.Id == product.CategoryId);

            // Skip products of the other type, except ones tracking inventory: those are bought and
            // sold as one item with one stock count, so both forms offer them.
            if (CategoryTypeFilter == CategoryType.Expense && category?.Type == CategoryType.Revenue && !product.TrackInventory)
                continue;
            if (CategoryTypeFilter == CategoryType.Revenue && category?.Type == CategoryType.Expense && !product.TrackInventory)
                continue;

            ProductOptions.Add(new ProductOption
            {
                Id = product.Id,
                Name = product.Name,
                Description = product.Description,
                UnitPrice = UseCostPrice ? product.CostPrice : product.UnitPrice,
                Unit = product.UnitOfMeasure,
                UnitCode = product.UnitCode,
                CategoryId = product.CategoryId,
                SupplierId = product.SupplierId
            });
        }
    }

    protected void LoadCounterpartyOptionsForFilter() =>
        OptionLoader.Fill(CounterpartyOptions, GetCounterpartyOptions(),
            new CounterpartyOption { Name = CounterpartyName == "Supplier" ? "All suppliers".Translate() : "All customers".Translate() });

    protected void LoadCategoryOptionsForFilter() =>
        OptionLoader.Fill(CategoryOptions,
            OptionLoader.Categories(App.CompanyManager?.CompanyData, CategoryTypeFilter).AsOptions<CategoryOption>(),
            new CategoryOption { Name = "All Categories" });

    #endregion

    #region Add Modal

    [RelayCommand]
    public void OpenAddModal()
    {
        TrackCreateOpened();

        LoadCounterpartyOptions();
        LoadCategoryOptions();
        LoadProductOptions();
        ResetForm();
        IsEditMode = false;
        ModalTitle = $"Add {TransactionTypeName}";
        SaveButtonText = $"Add {TransactionTypeName}";
        RefreshModalDateError();
        IsAddEditModalOpen = true;
    }

    private void TrackCreateOpened() =>
        _ = App.TelemetryManager?.TrackFeatureAsync(
            CategoryTypeFilter == CategoryType.Expense
                ? FeatureName.ExpenseCreateOpened
                : FeatureName.RevenueCreateOpened);

    /// <summary>
    /// Opens the add form filled from an existing record, loaded exactly as the edit form loads it.
    /// The copy is dated today and carries no receipt; saving it adds a new record and leaves the
    /// original alone. Links to invoices, rentals and the portal are not form fields, so the add
    /// path never writes them.
    /// </summary>
    public void OpenDuplicateModal(TDisplayItem? item)
    {
        if (item == null || LoadIntoForm(item) is not { } original) return;

        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.RecordDuplicated, TransactionTypeName.ToLowerInvariant());
        TrackCreateOpened();

        EditingTransactionId = string.Empty;
        IsEditMode = false;
        // Named after the record being copied, as the edit form is named after the one being edited.
        ModalTitle = $"Duplicate {TransactionTypeName} {original.Id}";
        SaveButtonText = $"Add {TransactionTypeName}";
        var billTermDays = ModalBillDueDate is { } due && ModalDate is { } date ? Math.Max(0, (due.Date - date.Date).Days) : 0;
        // A copy follows its code on its own date, unless the tax was typed over what the code gave.
        decimal? typedTax = TaxTheCodeGives() == ModalTaxAmount ? null : ModalTaxAmount;
        ModalDate = DateTimeOffset.Now;
        StartFromTax(typedTax);
        RefreshModalDateError();
        // A copy of a bill is a new bill, still to pay and due as long after its date as the original was.
        if (IsEditingBill)
        {
            IsEditingBill = false;
            ModalBillPaidDate = null;
            ModalBillDueDate = ModalDate.Value.AddDays(billTermDays);
            ModalBillPaid = false;
        }
        ReceiptFilePath = null;
        ReceiptFileName = "No receipt attached";
        Attachments.Clear();
        _listedReceiptIds.Clear();
        OnPropertyChanged(nameof(HasReceipt));
        // A copy is a new purchase, so it becomes an asset only when ticked for itself.
        ModalIsAsset = false;
        ModalAssetUsesRate = false;
        ModalAssetType = DefaultAssetType();
        // The mismatch warning stays. The copy is saved at what its lines add up to, so when the
        // original's total was something else, this is the only sign the two will differ.
        IsAddEditModalOpen = true;
        // Taken once the form is open, since opening a new sale ticks Paid, so closing an untouched copy does not ask first.
        CaptureOriginalValues();
    }

    #endregion

    #region Edit Modal

    public abstract void OpenEditModal(TDisplayItem? item);

    /// <summary>
    /// Fills the form from the stored record behind <paramref name="item"/>, as the edit form shows
    /// it. Returns the record, or null when it no longer exists.
    /// </summary>
    protected abstract Transaction? LoadIntoForm(TDisplayItem item);

    protected void PopulateFormFromTransaction(Transaction transaction)
    {
        _taxPaused = true;
        IsEditingBill = false;
        ModalBillPaid = true;
        ModalBillDueDate = null;
        ModalBillPaidDate = null;
        ModalDate = new DateTimeOffset(transaction.Date);
        RefreshModalDateError();
        var productId = transaction.LineItems.FirstOrDefault()?.ProductId;
        var product = productId != null ? App.CompanyManager?.CompanyData?.GetProduct(productId) : null;
        SelectedCategory = CategoryOptions.FirstOrDefault(c => c.Id == product?.CategoryId);

        // Amounts load as recorded, in the entry's own currency. Converting them into the company
        // currency made saving an untouched EUR 100 entry relabel it as a company-currency 125.
        var txCurrency = string.IsNullOrEmpty(transaction.OriginalCurrency) ? "USD" : transaction.OriginalCurrency.ToUpperInvariant();
        SetEntryCurrency(string.Equals(txCurrency, CurrencyService.CurrentCurrencyCode, StringComparison.OrdinalIgnoreCase) ? null : txCurrency);

        ModalTaxAmount = transaction.TaxAmount;
        ModalShipping = transaction.ShippingCost;
        ModalDiscount = transaction.Discount;
        ModalFee = transaction.Fee;

        // GetDisplayName, not ToString: the dropdown holds display names, and only a value
        // that is in that list can be selected.
        var paymentMethod = transaction.PaymentMethod.GetDisplayName();
        PaymentMethodExtensions.ListWith(PaymentMethodOptions, paymentMethod, Core.Services.India.IndiaCompany.Is(App.CompanyManager?.CompanyData));
        SelectedPaymentMethod = paymentMethod;
        ModalNotes = transaction.Notes;

        LineItems.Clear();
        if (transaction.LineItems.Count > 0)
        {
            foreach (var li in transaction.LineItems)
            {
                var selectedProduct = ProductOptions.FirstOrDefault(p => p.Id == li.ProductId) ?? StoredProductOption(li.ProductId);
                var lineItem = new TLineItem
                {
                    CurrencyCode = _entryCurrency,
                    SelectedProduct = selectedProduct,
                    SelectedCategory = CategoryOptionFor(selectedProduct),
                    Description = li.Description,
                    Quantity = li.Quantity,
                    UnitPrice = li.UnitPrice,
                    Discount = li.Discount
                };
                // Fill each box's text along with its selection, so what the box shows never depends
                // on which of its two bindings the dropdown applies first.
                lineItem.ItemText = selectedProduct?.Name ?? li.Description;
                lineItem.CategoryText = lineItem.SelectedCategory?.Name;
                RefreshLocationOptions(lineItem, li.LocationId);
                RefreshPickedCategoryName(lineItem);
                lineItem.PropertyChanged += OnLineItemPropertyChanged;
                LineItems.Add(lineItem);
            }
        }
        else
        {
            // Fallback for old data without line items
            var lineItem = new TLineItem
            {
                CurrencyCode = _entryCurrency,
                Description = transaction.Description,
                ItemText = transaction.Description,
                Quantity = transaction.Quantity,
                UnitPrice = transaction.UnitPrice
            };
            lineItem.PropertyChanged += OnLineItemPropertyChanged;
            LineItems.Add(lineItem);
        }
        UpdateTotals();

        // Load receipt info from the Receipt record (not ReferenceNumber, which stores general references like PO numbers)
        LoadAttachments(transaction);

        if (!string.IsNullOrEmpty(transaction.ReceiptId))
        {
            var receipt = App.CompanyManager?.CompanyData?.Receipts.FirstOrDefault(r => r.Id == transaction.ReceiptId);
            if (receipt != null)
            {
                ReceiptFilePath = receipt.OriginalFilePath;
                ReceiptFileName = receipt.FileName;
            }
            else
            {
                ReceiptFilePath = null;
                ReceiptFileName = "No receipt attached";
            }
        }
        else
        {
            ReceiptFilePath = null;
            ReceiptFileName = "No receipt attached";
        }

        ClearValidationErrors();

        LoadSavedTax(transaction);
        _taxPaused = false;
        UpdateTotals();

        // Check if stored total matches recomputed total (catches AI receipt scan mismatches)
        ValidateTotalMismatch(transaction.Total);
        Nonprofit.Load(transaction);
    }

    #endregion

    #region Delete Confirmation

    [RelayCommand]
    protected void CloseDeleteConfirm()
    {
        IsDeleteConfirmOpen = false;
        DeleteTransactionId = string.Empty;
        DeleteTransactionDescription = string.Empty;
        DeleteTransactionAmount = string.Empty;
    }

    #endregion

    #region Filter Modal

    public void OpenFilterModal()
    {
        var current = Filters.Current;
        LoadCounterpartyOptionsForFilter();
        LoadCategoryOptionsForFilter();
        LoadProductOptions();
        // The reload replaced the option objects, so point the selections at the new ones.
        Filters.Set(current);
        Filters.Capture();
        IsFilterModalOpen = true;
    }

    protected void CloseFilterModal() => IsFilterModalOpen = false;

    /// <summary>
    /// Closes the filter modal, asking first and putting the filters back if they were changed.
    /// </summary>
    [RelayCommand]
    protected async Task RequestCloseFilterModalAsync()
    {
        if (await Filters.ConfirmDiscardAsync(ConfirmDiscardFiltersAsync))
            CloseFilterModal();
    }

    /// <summary>How many filters are applied, for the page's Filter button.</summary>
    public int ActiveFilterCount { get; private set; }

    [RelayCommand]
    protected void ApplyFilters()
    {
        FilterCounterpartyId = FilterSelectedCounterparty?.Id;
        FilterCategoryId = FilterSelectedCategory?.Id;
        FilterProductId = FilterSelectedProduct?.Id;
        ActiveFilterCount = Filters.ActiveCount;
        FiltersApplied?.Invoke(this, EventArgs.Empty);
        CloseFilterModal();
    }

    [RelayCommand]
    protected void ClearFilters()
    {
        Filters.Reset();
        FilterCounterpartyId = null;
        FilterCategoryId = null;
        FilterProductId = null;
        ActiveFilterCount = 0;
        FiltersCleared?.Invoke(this, EventArgs.Empty);
        CloseFilterModal();
    }

    #endregion

    #region Item Status Modal

    protected void OpenItemStatusModal(TDisplayItem? item, string action, string title, string buttonText, bool isUndo, ObservableCollection<string> reasonOptions)
    {
        if (item == null) return;

        ItemStatusItem = item;
        ItemStatusAction = action;
        ItemStatusModalTitle = title;
        ItemStatusItemDescription = GetItemStatusDescription(item);
        ItemStatusSaveButtonText = buttonText;
        IsUndoAction = isUndo;
        CurrentReasonOptions = new ObservableCollection<string>(reasonOptions);
        SelectedItemStatusReason = null;
        ItemStatusNotes = string.Empty;
        HasItemStatusReasonError = false;
        ItemStatusReasonErrorMessage = string.Empty;
        FillLostLines(isUndo ? null : (item as ISelectableRow)?.Id);
        IsItemStatusModalOpen = true;
    }

    protected abstract string GetItemStatusDescription(TDisplayItem item);

    [RelayCommand]
    protected void CloseItemStatusModal()
    {
        IsItemStatusModalOpen = false;
        ItemStatusItem = null;
        ItemStatusAction = string.Empty;
        SelectedItemStatusReason = null;
        ItemStatusNotes = string.Empty;
        HasItemStatusReasonError = false;
        ItemStatusReasonErrorMessage = string.Empty;
        FillLostLines(null);
    }

    private void FillLostLines(string? transactionId)
    {
        foreach (var row in LostLines)
            row.PropertyChanged -= OnLostLineChanged;
        LostLines.Clear();
        LostQuantityError = null;
        _losing = null;

        var data = App.CompanyManager?.CompanyData;
        if (data == null || transactionId == null || BulkRecords(data).FirstOrDefault(t => t.Id == transactionId) is not { } transaction)
            return;

        _losing = transaction;
        foreach (var line in TransactionReturns.LinesOf(data, transaction))
        {
            var row = new ReturnLineRow(line, transaction.OriginalCurrency, transaction is Expense,
                left => "Only {0} left to mark as lost or damaged.".TranslateFormat(left));
            row.SetAmount(ReturnLossAmounts.LostValue(transaction, line.Index, row.ChosenQuantity));
            row.PropertyChanged += OnLostLineChanged;
            LostLines.Add(row);
        }
    }

    private void OnLostLineChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ReturnLineRow.Quantity) || sender is not ReturnLineRow row || _losing == null)
            return;
        row.SetAmount(ReturnLossAmounts.LostValue(_losing, row.Line.Index, row.ChosenQuantity));
        LostQuantityError = null;
    }

    /// <summary>Marks the chosen part of the row lost or damaged, or takes back all its losses, with the stock and purchase tax they move (Calculations.md §10).</summary>
    [RelayCommand]
    protected void ConfirmItemStatus()
    {
        if (ItemStatusItem == null)
        {
            CloseItemStatusModal();
            return;
        }

        var reasonMissing = string.IsNullOrEmpty(SelectedItemStatusReason);
        HasItemStatusReasonError = reasonMissing;
        ItemStatusReasonErrorMessage = reasonMissing ? "Please select a reason".Translate() : string.Empty;

        var quantities = LostLines.Where(r => r.ChosenQuantity > 0).ToDictionary(r => r.Line.Index, r => r.ChosenQuantity);
        var overLimit = LostLines.Any(r => r.HasQuantityError);
        LostQuantityError = LostLines.Count > 0 && quantities.Count == 0 && !overLimit
            ? "Enter a quantity above zero.".Translate()
            : null;
        if (reasonMissing || overLimit || LostQuantityError != null)
            return;

        var companyData = App.CompanyManager?.CompanyData;
        var transaction = companyData == null ? null : BulkRecords(companyData).FirstOrDefault(t => t.Id == (ItemStatusItem as ISelectableRow)?.Id);
        if (companyData == null || transaction == null
            || !Enum.TryParse<ArgoBooks.Core.Enums.ItemStatusAction>(ItemStatusAction, out var action))
        {
            CloseItemStatusModal();
            return;
        }

        var noun = TransactionTypeName.ToLowerInvariant();
        List<LostDamaged> records;
        if (action == ArgoBooks.Core.Enums.ItemStatusAction.LostDamaged)
        {
            var source = transaction is Expense ? "purchase" : "revenue";
            records = TransactionLosses.Record(companyData, transaction, quantities, MapToLostDamagedReason(SelectedItemStatusReason!),
                $"From {source} {transaction.Id}. {ItemStatusNotes}".Trim(), DateTime.Now);
            if (records.Count > 0)
            {
                _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.LostDamagedRecorded);
                var change = new TransactionLosses.Change(records);
                HistoryFields.Note(HistoryFields.Losses(records, added: true));
                App.UndoRedoManager.RecordAction(new DelegateAction(
                    $"Mark {noun} '{transaction.Id}' as lost/damaged",
                    () => SwapLosses(companyData, change, putBack: false),
                    () => SwapLosses(companyData, change, putBack: true)));
            }
        }
        else
        {
            records = action == ArgoBooks.Core.Enums.ItemStatusAction.UndoLostDamaged
                ? companyData.LostDamagedFor(transaction.Id, IsExpenseForm)
                : [];
            if (records.Count > 0)
            {
                var change = TransactionLosses.Remove(companyData, records);
                HistoryFields.Note(HistoryFields.Losses(records, added: false));
                RecordStatusUndo(new DelegateAction(
                    $"Undo lost/damaged status for {noun} '{transaction.Id}'",
                    () => SwapLosses(companyData, change, putBack: true),
                    () => SwapLosses(companyData, change, putBack: false)));
            }
        }

        if (records.Count > 0)
            App.CompanyManager?.MarkAsChanged();
        CloseItemStatusModal();
        RaiseTransactionSaved();
    }

    private void SwapLosses(CompanyData data, TransactionLosses.Change change, bool putBack)
    {
        if (putBack)
            change.PutBack(data);
        else
            change.TakeOut(data);
        data.MarkAsModified();
        RaiseTransactionSaved();
    }

    /// <summary>
    /// Records the step that takes back a returned or lost status, with the reason and note from
    /// the status dialog on its history entry. Taking the status back deletes the record they
    /// would otherwise be kept on, so the history is the only place left for why it was done.
    /// They are stored as typed, in English like the entry's own description.
    /// </summary>
    protected void RecordStatusUndo(IUndoableAction action)
    {
        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(SelectedItemStatusReason))
            lines.Add($"Reason: {SelectedItemStatusReason}");
        if (!string.IsNullOrWhiteSpace(ItemStatusNotes))
            lines.Add($"Note: {ItemStatusNotes.Trim()}");

        var history = App.EventLogService;
        history?.SetPendingNote(string.Join("\n", lines));
        App.UndoRedoManager.RecordAction(action);
        // Nothing was recorded if recording is switched off. The note must not wait for the next change.
        history?.SetPendingNote(null);
    }

    protected static LostDamagedReason MapToLostDamagedReason(string reason)
    {
        return reason.ToLowerInvariant() switch
        {
            "damaged in transit" or "damaged during storage" or "defective product" or "customer damaged" => LostDamagedReason.Damaged,
            "lost in warehouse" => LostDamagedReason.Lost,
            "stolen" => LostDamagedReason.Stolen,
            "expired" => LostDamagedReason.Expired,
            _ => LostDamagedReason.Other
        };
    }

    #endregion

    #region Save Transaction

    [RelayCommand]
    protected void CloseAddEditModal()
    {
        IsAddEditModalOpen = false;
        ResetForm();
    }

    /// <summary>
    /// Requests to close the Add/Edit modal, showing confirmation if data was entered (Add mode) or changed (Edit mode).
    /// </summary>
    [RelayCommand]
    protected async Task RequestCloseAddEditModalAsync()
    {
        if (HasUnsavedWork)
        {
            var confirmed = IsEditMode
                ? await ConfirmDiscardEditsAsync()
                : await ConfirmDiscardNewAsync();

            if (!confirmed) return;
        }

        CloseAddEditModal();
    }

    [RelayCommand]
    protected async Task SaveTransactionAsync()
    {
        // Saving an edit that changes nothing would put a step in the undo history that does nothing.
        if (IsEditMode && !HasEditModalChanges)
        {
            CloseAddEditModal();
            return;
        }

        RefreshModalDateError();
        if (ModalDateError != null) return;

        ClearValidationErrors();
        HasSaveError = false;
        SaveErrorMessage = string.Empty;

        if (LineItems.Count == 0)
        {
            ValidationMessage = "Please add at least one line item.".Translate();
            HasValidationMessage = true;
            return;
        }

        // Every line needs a product. Where lines take typed items, a name that matches no product is
        // created as one on save (ResolveTypedItems), so here it only needs a category to go in.
        var hasProductErrors = false;
        var hasCategoryErrors = false;
        foreach (var lineItem in LineItems)
        {
            if (!AllowsTypedItems)
            {
                if (lineItem.SelectedProduct == null)
                {
                    lineItem.HasProductError = true;
                    hasProductErrors = true;
                }
                continue;
            }

            if (FindExistingProduct(lineItem) != null) continue;

            if (string.IsNullOrWhiteSpace(lineItem.ItemText))
            {
                lineItem.HasProductError = true;
                hasProductErrors = true;
            }
            if (lineItem.SelectedCategory == null && string.IsNullOrWhiteSpace(lineItem.CategoryText))
            {
                lineItem.HasCategoryError = true;
                hasCategoryErrors = true;
            }
        }

        if (hasProductErrors || hasCategoryErrors)
        {
            ValidationMessage = AllowsTypedItems
                ? "Each line needs an item and a category".Translate()
                : "Please select a product for all line items".Translate();
            HasValidationMessage = true;
            ScrollToLineItemsRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        // A discount bigger than everything else is a refund, which has its own flow, and a line that
        // adds up to less than nothing is not something to file against a month's takings.
        if (Total < 0)
        {
            ValidationMessage = "The discount is more than the rest of this adds up to. Lower it, or add to the line items.".Translate();
            HasValidationMessage = true;
            return;
        }

        if (Nonprofit.Problem() is { } giftProblem)
        {
            ValidationMessage = giftProblem;
            HasValidationMessage = true;
            return;
        }

        if (!IsRevenue && ModalIsAsset && ShowAssetUsefulLife && ModalAssetUsefulLife is not > 0)
        {
            ModalAssetUsefulLifeError = "Enter how many years the asset will be used for.".Translate();
            return;
        }

        var companyData = App.CompanyManager?.CompanyData;
        if (companyData == null) return;

        ModalIdError = null;
        if (IsEditMode && RequestedId == null)
        {
            ModalIdError = "ID cannot be empty.".Translate();
            return;
        }

        if (RequestedId is { } requested && requested != EditingTransactionId && IsIdTaken(companyData, requested))
        {
            ModalIdError = $"Another {TransactionTypeName.ToLowerInvariant()} already uses this ID.".Translate();
            return;
        }

        List<TypedLine>? typedLines = null;
        if (AllowsTypedItems)
        {
            typedLines = PlanTypedItems(companyData, out var typedProblem);
            if (typedLines == null)
            {
                ValidationMessage = typedProblem;
                HasValidationMessage = true;
                ScrollToLineItemsRequested?.Invoke(this, EventArgs.Empty);
                return;
            }
        }

        var currentCurrency = FormCurrencyCode;
        var transactionDate = ModalDate?.DateTime ?? DateTime.Now;

        // The saving screen covers the wait for an exchange rate, which is the only thing a save waits on.
        var waitsOnRate = UsdConversion.CachedRate(currentCurrency, transactionDate) == null;

        IsSavingTransaction = waitsOnRate;
        try
        {
            // Yield to let the UI render the loading indicator
            if (waitsOnRate)
                await Task.Delay(1);

            if (!UsdConversion.IsUsd(currentCurrency) && ExchangeRateService.Instance == null)
            {
                HasSaveError = true;
                ReportValidationBlock("no-exchange-rate-service");
                SaveErrorMessage = "Exchange rate service is not available. Please restart the application.".Translate();
                return;
            }

            // Fetched if it isn't held. Without it the transaction saves pending and converts later.
            SaveCurrency = currentCurrency;
            SaveRate = await UsdConversion.FetchRateAsync(currentCurrency, transactionDate);

            // Only now that the save is going ahead. Created before validation, a typed supplier or
            // customer was added to the company even when the save was refused or then cancelled.
            EnsureTypedCounterparty();

            if (typedLines != null)
                ResolveTypedItems(companyData, typedLines);

            if (IsEditMode)
            {
                var editing = BulkRecords(companyData).FirstOrDefault(r => r.Id == EditingTransactionId);
                var before = editing == null ? null : ImportTracking.Capture(editing, CounterpartyIdOf(editing));
                if (!SaveEditedTransaction(companyData))
                    return;
                if (editing != null && before != null)
                    TrackImportCorrection(editing, ImportTracking.ChangedFields(before, ImportTracking.Capture(editing, CounterpartyIdOf(editing)), CounterpartyField));
            }
            else
            {
                SaveNewTransaction(companyData);
            }

            // Capture pending state before CloseAddEditModal resets it via ResetForm
            var wasPendingConversion = IsPendingConversion;

            CloseAddEditModal();

            // Show pending conversion warning after modal closes
            if (wasPendingConversion)
            {
                string message;
                if (transactionDate.Date > DateTime.Today)
                {
                    message = "The transaction date is in the future, so the exchange rate is not yet available. Your transaction has been saved and the converted amount will be updated automatically when the rate becomes available.".Translate();
                }
                else if (!await new ConnectivityService().IsInternetAvailableAsync())
                {
                    message = "You are currently offline. Your transaction has been saved and the converted amount will be updated automatically when you reconnect.".Translate();
                }
                else
                {
                    message = "Your transaction has been saved. The converted amount will be updated automatically when the exchange rate becomes available.".Translate();
                }
                _ = App.ShowWarningDialogAsync(
                    "Pending Conversion".Translate(),
                    message);
            }
        }
        catch (Exception)
        {
            HasSaveError = true;
            SaveErrorMessage = "An unexpected error occurred while saving. Please try again.".Translate();
        }
        finally
        {
            IsSavingTransaction = false;
        }
    }

    [RelayCommand]
    protected async Task RetrySaveAsync()
    {
        await SaveTransactionAsync();
    }

    protected abstract void SaveNewTransaction(CompanyData companyData);
    /// <summary>Returns false when the save was refused, which leaves the form open on its message.</summary>
    protected abstract bool SaveEditedTransaction(CompanyData companyData);

    protected List<LineItem> CreateModelLineItems()
    {
        return LineItems.Select(li => new LineItem
        {
            ProductId = li.SelectedProduct?.Id,
            LocationId = li.SelectedLocation?.Id,
            Description = li.Description,
            Quantity = li.Quantity ?? 0,
            UnitPrice = li.UnitPrice ?? 0,
            TaxRate = 0,
            Discount = li.Discount
        }).ToList();
    }

    private CategoryOption? FindCategoryOption(string? name) =>
        string.IsNullOrWhiteSpace(name)
            ? null
            : CategoryOptions.FirstOrDefault(c => string.Equals(c.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

    private ProductOption? FindProductOption(string? name) =>
        string.IsNullOrWhiteSpace(name)
            ? null
            : ProductOptions.FirstOrDefault(p => string.Equals(p.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

    private CategoryOption? CategoryOptionFor(ProductOption? product) =>
        product?.CategoryId == null ? null : CategoryOptions.FirstOrDefault(c => c.Id == product.CategoryId);

    /// <summary>
    /// A product a saved line points at that this form does not list: a phone capture matches
    /// products by name on either side, so an expense line can hold a revenue product. Kept as the
    /// line's product, or its name reads as a new item clashing with that same product.
    /// </summary>
    private ProductOption? StoredProductOption(string? productId)
    {
        if (string.IsNullOrEmpty(productId) || App.CompanyManager?.CompanyData?.GetProduct(productId) is not { } product)
            return null;

        return new ProductOption
        {
            Id = product.Id,
            Name = product.Name,
            Description = product.Description,
            UnitPrice = UseCostPrice ? product.CostPrice : product.UnitPrice,
            Unit = product.UnitOfMeasure,
            UnitCode = product.UnitCode,
            CategoryId = product.CategoryId
        };
    }

    /// <summary>
    /// The existing product a line refers to: the picked one while the item box still shows its
    /// name, otherwise the product whose name was typed, if there is one.
    /// </summary>
    private ProductOption? FindExistingProduct(TLineItem lineItem)
    {
        var text = lineItem.ItemText?.Trim();
        if (lineItem.SelectedProduct != null &&
            (string.IsNullOrEmpty(text) || string.Equals(text, lineItem.SelectedProduct.Name, StringComparison.OrdinalIgnoreCase)))
            return lineItem.SelectedProduct;
        return FindProductOption(text);
    }

    /// <summary>What one line's boxes name, worked out before anything is created or moved.</summary>
    private sealed class TypedLine
    {
        public required TLineItem Line { get; init; }

        /// <summary>The existing product, or null when <see cref="NewProductName"/> is to be created.</summary>
        public ProductOption? Product { get; init; }

        public string? NewProductName { get; init; }

        /// <summary>The existing category, or null when <see cref="NewCategoryName"/> is to be created or the box is empty.</summary>
        public CategoryOption? Category { get; init; }

        public string? NewCategoryName { get; init; }

        /// <summary>Whether the existing <see cref="Product"/> moves into the line's category.</summary>
        public bool MovesProduct { get; init; }
    }

    /// <summary>
    /// Works out what each line's item and category boxes name, and refuses a save that would
    /// contradict itself, before anything is created or moved. The boxes' text decides, not their
    /// selections, because typing over a pick changes only the text. Clearing a selection is no
    /// way round that: the dropdown empties its text when its selection is cleared.
    /// </summary>
    /// <returns>The plan, or null with <paramref name="problem"/> saying what to fix.</returns>
    private List<TypedLine>? PlanTypedItems(CompanyData companyData, out string problem)
    {
        problem = string.Empty;
        var plan = new List<TypedLine>();

        // Where each product starts the save. Every line is compared with this rather than with a
        // move an earlier line asked for.
        string? StartingCategory(ProductOption option) =>
            companyData.GetProduct(option.Id ?? string.Empty)?.CategoryId ?? option.CategoryId;

        foreach (var lineItem in LineItems)
        {
            var categoryText = lineItem.CategoryText?.Trim();
            var category = lineItem.SelectedCategory;
            string? newCategoryName = null;
            if (!string.IsNullOrEmpty(categoryText) &&
                !string.Equals(categoryText, lineItem.SelectedCategory?.Name, StringComparison.OrdinalIgnoreCase))
            {
                category = FindCategoryOption(categoryText);
                if (category == null)
                    newCategoryName = categoryText;
            }

            var product = FindExistingProduct(lineItem);
            if (product == null)
            {
                var name = lineItem.ItemText?.Trim();
                if (string.IsNullOrEmpty(name)) continue;

                // Product names are unique across expenses and revenue, and this form lists only
                // its own side, so a name from the other side matched nothing above.
                if (companyData.Products.Any(p => string.Equals(p.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)))
                {
                    lineItem.HasProductError = true;
                    problem = "There is already a product called {0}. Give this item a different name.".TranslateFormat(name);
                    return null;
                }

                plan.Add(new TypedLine { Line = lineItem, NewProductName = name, Category = category, NewCategoryName = newCategoryName });
                continue;
            }

            // Typing an existing product's name over a picked one leaves the category box showing
            // the pick's category. That was never a choice about the typed product, so it stays put.
            var boxShowsPick = lineItem.SelectedProduct != null && lineItem.SelectedProduct != product &&
                               newCategoryName == null && category?.Id == StartingCategory(lineItem.SelectedProduct);

            var moves = !boxShowsPick &&
                        (newCategoryName != null || (category?.Id != null && category.Id != StartingCategory(product)));

            plan.Add(new TypedLine { Line = lineItem, Product = product, Category = category, NewCategoryName = newCategoryName, MovesProduct = moves });
        }

        // A product is in one category, so two lines sending it to different ones, or one new name
        // typed into two categories, cannot both be done. Refused rather than letting a line win.
        foreach (var group in plan.GroupBy(t => t.Product != null ? "id:" + t.Product.Id : "new:" + t.NewProductName!.ToUpperInvariant()))
        {
            var destinations = group
                .Where(t => t.Product == null || t.MovesProduct)
                .Select(t => t.NewCategoryName != null ? "new:" + t.NewCategoryName.ToUpperInvariant() : t.Category?.Id)
                .Distinct()
                .Count();
            if (destinations <= 1) continue;

            foreach (var typed in group)
                typed.Line.HasCategoryError = true;
            problem = "{0} has a different category on another line. An item can only be in one category."
                .TranslateFormat(group.First().Product?.Name ?? group.First().NewProductName ?? string.Empty);
            return null;
        }

        return plan;
    }

    private CategoryOption CreateCategory(CompanyData companyData, string name, List<Category> created)
    {
        var category = new Category
        {
            Id = new IdGenerator(companyData).NextCategoryId(CategoryTypeFilter),
            Name = name,
            Type = CategoryTypeFilter
        };
        companyData.Categories.Add(category);
        created.Add(category);
        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.CategoryCreated);

        var option = new CategoryOption { Id = category.Id, Name = category.Name };
        CategoryOptions.Add(option);
        return option;
    }

    private ProductOption CreateProduct(CompanyData companyData, string name, decimal price, CategoryOption? category, List<Product> created)
    {
        var id = new IdGenerator(companyData).NextProductId();
        var product = new Product
        {
            Id = id,
            Name = name,
            Sku = id,
            CategoryId = category?.Id,
            Type = CategoryTypeFilter,
            CostPrice = UseCostPrice ? price : 0,
            UnitPrice = UseCostPrice ? 0 : price
        };
        companyData.Products.Add(product);
        created.Add(product);
        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.ProductCreated);

        var option = new ProductOption { Id = id, Name = name, UnitPrice = price, Unit = product.UnitOfMeasure, UnitCode = product.UnitCode, CategoryId = category?.Id };
        ProductOptions.Add(option);
        return option;
    }

    /// <summary>
    /// Carries out a plan from <see cref="PlanTypedItems"/>: the new categories and products, and
    /// the moves. Everything created or changed here is one undo step, ahead of the transaction's.
    /// </summary>
    private void ResolveTypedItems(CompanyData companyData, List<TypedLine> plan)
    {
        var createdCategories = new List<Category>();
        var createdProducts = new List<Product>();
        var moved = new List<(Product Product, string? OldCategoryId, string NewCategoryId)>();

        foreach (var typed in plan)
        {
            var category = typed.NewCategoryName == null
                ? typed.Category
                : FindCategoryOption(typed.NewCategoryName) ?? CreateCategory(companyData, typed.NewCategoryName, createdCategories);

            var product = typed.Product
                          ?? FindProductOption(typed.NewProductName)
                          ?? CreateProduct(companyData, typed.NewProductName!, typed.Line.UnitPrice ?? 0, category, createdProducts);

            // Categories belong to products, so a move takes every transaction using the product
            // along. Recorded once, from where the product started, so undo puts it back there.
            if (typed.MovesProduct && category?.Id != null && product.CategoryId != category.Id &&
                companyData.GetProduct(product.Id ?? string.Empty) is { } record)
            {
                moved.Add((record, record.CategoryId, category.Id));
                record.CategoryId = category.Id;
                product.CategoryId = category.Id;
            }

            if (typed.Line.SelectedProduct != product)
            {
                // Setting the product fills an empty price from it. The total was converted from
                // the line as it stood, so the line keeps the price it was saved with.
                var price = typed.Line.UnitPrice;
                typed.Line.SelectedProduct = product;
                typed.Line.UnitPrice = price;
            }
        }

        if (createdCategories.Count == 0 && createdProducts.Count == 0 && moved.Count == 0) return;

        HistoryFields.Note(HistoryFields.ForEach(moved.Select(m => (m.Product.Name, new Dictionary<string, Core.Models.FieldChange>
        {
            ["Category"] = new() { OldValue = HistoryFields.Category(m.OldCategoryId), NewValue = HistoryFields.Category(m.NewCategoryId) }
        }))));
        App.UndoRedoManager.RecordAction(new DelegateAction(
            $"Update products and categories from {TransactionTypeName.ToLowerInvariant()}",
            () =>
            {
                foreach (var m in moved) m.Product.CategoryId = m.OldCategoryId;
                foreach (var p in createdProducts) companyData.Products.RemoveRecord(p);
                foreach (var c in createdCategories) companyData.Categories.RemoveRecord(c);
                companyData.MarkAsModified();
            },
            () =>
            {
                foreach (var c in createdCategories) companyData.Categories.RestoreRecord(c);
                foreach (var p in createdProducts) companyData.Products.RestoreRecord(p);
                foreach (var m in moved) m.Product.CategoryId = m.NewCategoryId;
                companyData.MarkAsModified();
            }));
    }

    protected (string description, decimal totalQuantity, decimal averageUnitPrice) GetLineItemSummary()
    {
        var description = LineItems.Count == 1
            ? LineItems[0].Description
            : string.Join(", ", LineItems.Select(li => li.Description).Where(d => !string.IsNullOrEmpty(d)));
        var totalQuantity = LineItems.Sum(li => li.Quantity ?? 0);
        var averageUnitPrice = LineItems.Count > 0 ? LineItems.Average(li => li.UnitPrice ?? 0) : 0;
        return (description, totalQuantity, averageUnitPrice);
    }

    protected void ResetForm()
    {
        _taxPaused = true;
        ModalId = string.Empty;
        ModalIdError = null;
        EditingTransactionId = string.Empty;
        _original = null;
        SetEntryCurrency(null);
        IsEditingBill = false;
        ModalBillPaid = true;
        ModalBillDueDate = null;
        ModalBillPaidDate = null;
        ModalDate = DateTimeOffset.Now;
        SelectedCounterparty = null;
        CounterpartyText = null;
        SelectedCategory = null;
        ModalDescription = string.Empty;
        ModalQuantity = 1;
        ModalUnitPrice = 0;
        ModalTaxAmount = 0;
        ModalShipping = 0;
        ModalDiscount = 0;
        ModalFee = 0;
        SelectedPaymentMethod = "Cash";
        PaymentMethodExtensions.ListWith(PaymentMethodOptions, SelectedPaymentMethod, Core.Services.India.IndiaCompany.Is(App.CompanyManager?.CompanyData));
        ModalNotes = string.Empty;
        PrepareAssetTypes();
        ModalIsAsset = false;
        ModalAssetType = DefaultAssetType();
        ModalAssetUsefulLife = null;
        ModalAssetUsesRate = false;
        foreach (var li in LineItems)
            li.PropertyChanged -= OnLineItemPropertyChanged;
        LineItems.Clear();
        AddLineItem();
        ReceiptFileName = "No receipt attached";
        ReceiptFilePath = null;
        Attachments.Clear();
        _listedReceiptIds.Clear();
        OnPropertyChanged(nameof(HasReceipt));
        SaveCurrency = "USD";
        SaveRate = 1m;
        BillForPurchaseOrder = null;
        ClearValidationErrors();
        StartNewTax();
        Nonprofit.Load(null);
    }

    /// <summary>
    /// Records a save the app refused for a reason the user cannot correct. The ordinary
    /// validation rules are not reported: a blank line is someone filling in a form, not a fault.
    /// Warning rather than Error because the server drops an error's message.
    /// </summary>
    private void ReportValidationBlock(string reason)
    {
        App.ErrorLogger?.LogWarning(
            $"Save refused on the {TransactionTypeName} form: {reason}",
            $"{TransactionTypeName}Modal.SaveTransactionAsync",
            ErrorCategory.Validation,
            reason);
    }

    protected void ClearValidationErrors()
    {
        HasCounterpartyError = false;
        HasCategoryError = false;
        HasDescriptionError = false;
        HasUnitPriceError = false;
        ModalAssetUsefulLifeError = null;
        ValidationMessage = string.Empty;
        HasValidationMessage = false;
        HasSaveError = false;
        SaveErrorMessage = string.Empty;
        IsSavingTransaction = false;
        HasTotalMismatchWarning = false;
        TotalMismatchWarningMessage = string.Empty;
    }

    #endregion

    #region Navigation Commands

    // One-shot handlers for the "create entity from this modal" flows.
    private EventHandler? _supplierSavedHandler;
    private EventHandler? _customerSavedHandler;
    private EventHandler? _categorySavedHandler;
    private EventHandler? _productSavedHandler;

    [RelayCommand]
    protected void OpenCreateCounterparty()
    {
        if (CounterpartyName == "Supplier")
        {
            var supplierModals = App.SupplierModalsViewModel;
            if (supplierModals == null) return;

            CreateModalSubscription.RearmOnce(ref _supplierSavedHandler,
                h => supplierModals.SupplierSaved += h,
                h => supplierModals.SupplierSaved -= h,
                () =>
                {
                    LoadCounterpartyOptions();
                    SelectCounterparty(supplierModals.LastSavedSupplierId);
                });
            supplierModals.OpenAddModal();
        }
        else
        {
            var customerModals = App.CustomerModalsViewModel;
            if (customerModals == null) return;

            CreateModalSubscription.RearmOnce(ref _customerSavedHandler,
                h => customerModals.CustomerSaved += h,
                h => customerModals.CustomerSaved -= h,
                () =>
                {
                    LoadCounterpartyOptions();
                    SelectCounterparty(customerModals.LastSavedCustomerId);
                });
            customerModals.OpenAddModal();
        }
    }

    /// <summary>
    /// Selects the counterparty option with the given id, if present, after the options reload.
    /// </summary>
    /// <summary>
    /// Creates the counterparty the user typed but never picked, and selects it. QuickCreate reuses
    /// an existing record of the same name, so typing one that already exists selects that one.
    /// </summary>
    private void EnsureTypedCounterparty()
    {
        if (SelectedCounterparty != null || string.IsNullOrWhiteSpace(CounterpartyText)) return;

        var data = App.CompanyManager?.CompanyData;
        var id = CounterpartyName == "Supplier"
            ? QuickCreate.EnsureSupplier(data, CounterpartyText)?.Id
            : QuickCreate.EnsureCustomer(data, CounterpartyText)?.Id;
        if (id == null) return;

        LoadCounterpartyOptions();
        SelectCounterparty(id);
    }

    private void SelectCounterparty(string? counterpartyId)
    {
        if (string.IsNullOrEmpty(counterpartyId)) return;
        var option = CounterpartyOptions.FirstOrDefault(c => c.Id == counterpartyId);
        if (option != null)
            SelectedCounterparty = option;
    }

    [RelayCommand]
    protected void OpenCreateCategory(TLineItem? lineItem)
    {
        var categoryModals = App.CategoryModalsViewModel;
        if (categoryModals == null) return;

        var isExpense = CategoryTypeFilter == CategoryType.Expense;
        CreateModalSubscription.RearmOnce(ref _categorySavedHandler,
            h => categoryModals.CategorySaved += h,
            h => categoryModals.CategorySaved -= h,
            () =>
            {
                LoadCategoryOptions();

                // Auto-select the category the user just created, into the line that asked for it.
                var newCategory = CategoryOptions.FirstOrDefault(c => c.Id == categoryModals.LastSavedCategoryId);
                if (newCategory == null) return;
                if (lineItem != null)
                    lineItem.SelectedCategory = newCategory;
                else
                    SelectedCategory = newCategory;
            });
        categoryModals.OpenAddModal(isExpense);
    }

    [RelayCommand]
    protected void OpenCreateProduct(TLineItem? lineItem)
    {
        var productModals = App.ProductModalsViewModel;
        if (productModals == null) return;

        var isExpense = CategoryTypeFilter == CategoryType.Expense;
        CreateModalSubscription.RearmOnce(ref _productSavedHandler,
            h => productModals.ProductSaved += h,
            h => productModals.ProductSaved -= h,
            () =>
            {
                LoadProductOptions();

                // Auto-select the new product into the line item whose dropdown launched the create.
                if (lineItem != null)
                {
                    var newProduct = ProductOptions.FirstOrDefault(p => p.Id == productModals.LastSavedProductId);
                    if (newProduct != null)
                        lineItem.SelectedProduct = newProduct;
                }
            });
        productModals.OpenAddModal(isExpense);
    }

    #endregion

    #region Line Items

    [RelayCommand]
    protected void AddLineItem()
    {
        var lineItem = new TLineItem { CurrencyCode = _entryCurrency };
        lineItem.PropertyChanged += OnLineItemPropertyChanged;
        LineItems.Add(lineItem);
        UpdateTotals();
    }

    [RelayCommand]
    protected void RemoveLineItem(TLineItem? item)
    {
        if (item != null && LineItems.Count > 1)
        {
            item.PropertyChanged -= OnLineItemPropertyChanged;
            LineItems.Remove(item);
            ChooseTaxCode();
            UpdateTotals();
        }
    }

    #endregion

    #region Receipt

    /// <summary>The documents as they stand, so closing a form that gained or lost one asks first.</summary>
    private string AttachmentSignature =>
        string.Join("|", Attachments.Select(a => a.Id ?? a.FilePath ?? a.FileName));

    [RelayCommand]
    private void RemoveAttachment(TransactionAttachment? attachment)
    {
        if (attachment == null) return;
        Attachments.Remove(attachment);
        OnPropertyChanged(nameof(HasReceipt));
    }

    /// <summary>The receipts the form listed when it opened, which are the only ones a save may take off the record.</summary>
    private readonly HashSet<string> _listedReceiptIds = [];

    /// <summary>Fills the list from the receipts already filed against this transaction.</summary>
    protected void LoadAttachments(Transaction transaction)
    {
        Attachments.Clear();
        _listedReceiptIds.Clear();
        var receipts = App.CompanyManager?.CompanyData?.ReceiptsFor(transaction, TransactionTypeName) ?? [];
        foreach (var receipt in receipts)
        {
            Attachments.Add(new TransactionAttachment(receipt.Id, receipt.FileName, receipt.OriginalFilePath));
            _listedReceiptIds.Add(receipt.Id);
        }
        OnPropertyChanged(nameof(HasReceipt));
    }

    /// <summary>Waits for the receipts a company loads after it opens, so a form or a delete sees every receipt a record has.</summary>
    public async Task WaitForReceiptsAsync()
    {
        if (App.CompanyManager is not { } manager)
            return;
        try
        {
            await manager.EnsureReceiptsLoadedAsync();
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "Transaction.WaitForReceipts");
        }
    }

    /// <summary>
    /// Writes the list onto the transaction: a receipt for each file newly picked, and the removal of
    /// any that was taken off the list. ReceiptId follows the first one, which is what the rest of the
    /// app reads when it wants a single document.
    /// </summary>
    protected (List<Receipt> Added, List<Receipt> Removed) ApplyAttachments(
        CompanyData companyData, Transaction transaction, string transactionType, string counterpartyName)
    {
        var added = new List<Receipt>();
        var removed = new List<Receipt>();

        var kept = Attachments.Where(a => a.Id != null).Select(a => a.Id).ToHashSet();
        foreach (var receipt in companyData.ReceiptsFor(transaction, transactionType)
                     .Where(r => _listedReceiptIds.Contains(r.Id) && !kept.Contains(r.Id)))
            if (companyData.Receipts.RemoveRecord(receipt))
                removed.Add(receipt);

        foreach (var pending in Attachments.Where(a => a.Id == null && a.FilePath != null).ToList())
        {
            var receipt = CreateReceipt(companyData, pending.FilePath!, pending.Content, transaction.Id, transactionType, counterpartyName);
            if (receipt == null) continue;
            companyData.Receipts.Add(receipt);
            added.Add(receipt);
            pending.Id = receipt.Id;
        }

        var documents = companyData.ReceiptsFor(transaction, transactionType);
        // A receipt still loading when the form opened was never listed, so the form leaves it on the record.
        transaction.ReceiptId = documents.FirstOrDefault()?.Id
            ?? (transaction.ReceiptId is { } unlisted && !_listedReceiptIds.Contains(unlisted) ? unlisted : null);

        SyncDocumentsToRecord(companyData, transaction, transactionType);

        return (added, removed);
    }

    /// <summary>The name the documents on a record carry: its supplier, or its customer.</summary>
    protected abstract string CounterpartyNameOf(CompanyData companyData, Transaction transaction);

    /// <summary>
    /// Writes the record's figures onto its documents. The receipts page lists a document by them and
    /// filters and sorts on them, so a save, an undo and a redo all have to reach the documents.
    /// </summary>
    protected void SyncDocumentsToRecord(CompanyData companyData, Transaction transaction, string transactionType)
    {
        var counterparty = CounterpartyNameOf(companyData, transaction);
        foreach (var document in companyData.ReceiptsFor(transaction, transactionType))
        {
            document.Amount = transaction.Total;
            document.Supplier = counterparty;
            document.Date = transaction.Date;
        }
    }

    /// <summary>Makes a receipt record from a picked file, or from what was read of it when it was picked. Null when the file cannot be read.</summary>
    protected Receipt? CreateReceipt(
        CompanyData companyData, string filePath, byte[]? content, string transactionId, string transactionType, string supplier)
    {
        var fileType = Core.Services.MimeTypes.For(filePath);

        // A receipt is only worth keeping with its file in it.
        byte[] bytes;
        try
        {
            bytes = content ?? ReadReceiptFile(filePath);
        }
        catch (Exception ex)
        {
            ReportUnreadableReceipt(ex);
            return null;
        }

        return new Receipt
        {
            Id = new IdGenerator(companyData).NextReceiptId(),
            TransactionId = transactionId,
            TransactionType = transactionType,
            FileName = Path.GetFileName(filePath),
            FileType = fileType,
            FileSize = bytes.Length,
            FileData = Convert.ToBase64String(bytes),
            OriginalFilePath = filePath,
            Amount = Total,
            Date = ModalDate?.DateTime ?? DateTime.Now,
            Supplier = supplier,
            Source = "Manual",
            CreatedAt = DateTime.UtcNow
        };
    }

    /// <summary>Lists a picked file, read now so it still goes on the record if it is moved or deleted before the form is saved. False when it cannot be read.</summary>
    protected async Task<bool> AddPickedFileAsync(string path)
    {
        byte[] content;
        try
        {
            content = await Task.Run(() => ReadReceiptFile(path));
        }
        catch (Exception ex)
        {
            ReportUnreadableReceipt(ex);
            return false;
        }

        Attachments.Add(new TransactionAttachment(null, Path.GetFileName(path), path, content));
        return true;
    }

    private static byte[] ReadReceiptFile(string path) =>
        File.Exists(path)
            ? SharedFileReader.ReadAllBytes(path)
            : throw new FileNotFoundException("The file could not be found.".Translate(), path);

    private static void ReportUnreadableReceipt(Exception ex)
    {
        UserFileFailure.Report(App.ErrorLogger, ex, "Failed to read receipt file", ErrorCategory.FileSystem, "ReceiptFileUnreadable");
        App.AddNotification("Warning".Translate(), "Could not attach receipt file: {0}".TranslateFormat(ErrorText.For(ex)), NotificationType.Warning);
    }

    [RelayCommand]
    protected async Task AttachReceipt()
    {
        var topLevel = App.DesktopMainWindow;

        if (topLevel == null) return;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select Receipt",
            AllowMultiple = true,
            FileTypeFilter =
            [
                FilePickerTypes.AllSupportedTypes,
                new FilePickerFileType("All Files") { Patterns = ["*.*"] }
            ]
        });

        var attached = new List<string>();
        foreach (var file in files)
        {
            // A TIFF that cannot be read is attached as it is, as any other file the picker allows would be.
            var path = await FilePickerTypes.ReadableReceiptPathAsync(file.Path.LocalPath) ?? file.Path.LocalPath;
            if (await AddPickedFileAsync(path))
                attached.Add(path);
        }

        if (attached.Count > 0)
        {
            ReceiptFilePath = attached[0];
            ReceiptFileName = Path.GetFileName(attached[0]);
            OnPropertyChanged(nameof(HasReceipt));
        }
    }


    #endregion

    #region Inventory Helpers

    /// <summary>
    /// Fills a line's location picker with the locations its product is stocked at, selecting
    /// <paramref name="selectedLocationId"/> when it is one of them.
    /// </summary>
    private static void RefreshLocationOptions(TransactionLineItemBase lineItem, string? selectedLocationId = null)
    {
        lineItem.LocationOptions.Clear();
        var companyData = App.CompanyManager?.CompanyData;
        var productId = lineItem.SelectedProduct?.Id;
        if (companyData != null && !string.IsNullOrEmpty(productId) && companyData.GetProduct(productId) is { TrackInventory: true })
        {
            foreach (var item in InventoryStockService.StockItemsFor(companyData, productId))
            {
                lineItem.LocationOptions.Add(new LocationOption
                {
                    Id = item.LocationId,
                    Name = companyData.GetLocation(item.LocationId)?.Name ?? "Unknown".Translate(),
                    StockText = StockUnits.Format(item.InStock, item.UnitOfMeasure)
                });
            }
        }

        lineItem.ShowLocationPicker = lineItem.LocationOptions.Count > 1;
        lineItem.SelectedLocation = lineItem.LocationOptions.FirstOrDefault(o => o.Id == selectedLocationId)
                                    ?? lineItem.LocationOptions.FirstOrDefault();
    }

    /// <summary>
    /// Sets the category a picked product shows in place of the category box, whichever side of the
    /// books that category is on.
    /// </summary>
    private static void RefreshPickedCategoryName(TransactionLineItemBase lineItem)
    {
        var companyData = App.CompanyManager?.CompanyData;
        var productId = lineItem.SelectedProduct?.Id;
        var categoryId = string.IsNullOrEmpty(productId) ? null : companyData?.GetProduct(productId)?.CategoryId;
        var categoryName = string.IsNullOrEmpty(categoryId) ? null : companyData?.GetCategory(categoryId)?.Name;
        lineItem.PickedCategoryName = categoryName ?? "No category".Translate();
    }

    /// <summary>
    /// Applies a newly saved transaction's lines to stock and alerts on any that ran low.
    /// </summary>
    protected static List<StockChange> AdjustInventoryForLineItems(
        CompanyData companyData, Transaction transaction, List<LineItem> lineItems, bool isExpense)
    {
        var changes = InventoryStockService.Apply(companyData, lineItems, transaction, isExpense);
        NotifyStockStatus(changes);
        return changes;
    }

    /// <summary>
    /// Replaces what a transaction's old lines did to stock with what its new lines do. Pass no new
    /// lines when the transaction is deleted.
    /// </summary>
    protected static List<StockChange> AdjustInventoryForEdit(
        CompanyData companyData, Transaction transaction, List<LineItem> oldLineItems, List<LineItem> newLineItems,
        bool isExpense, string? reason = null, DateTime? previousDate = null)
    {
        var changes = InventoryStockService.ApplyEdit(
            companyData, oldLineItems, newLineItems, transaction, isExpense,
            reason ?? (isExpense ? "Expense edited" : "Revenue edited"), previousDate);
        NotifyStockStatus(changes);
        return changes;
    }

    /// <summary>
    /// Puts stock back as it was before the changes, for undo.
    /// </summary>
    protected static void RevertInventoryAdjustments(CompanyData companyData, List<StockChange> changes)
    {
        var stockBefore = changes.Select(c => c.Item.InStock).ToList();
        InventoryStockService.Revert(companyData, changes);
        for (var i = 0; i < changes.Count; i++)
        {
            if (!changes[i].WasCreated)
                App.CheckAndNotifyStockStatus(changes[i].Item, stockBefore[i]);
        }
    }

    #region Bulk Edit

    /// <summary>"expense" or "expenses", "sale" or "sales", for the undo step's description.</summary>
    protected abstract string BulkNoun(int count);

    protected abstract IEnumerable<Transaction> BulkRecords(CompanyData data);

    protected abstract void BulkRemove(CompanyData data, Transaction record);

    protected abstract void BulkRestore(CompanyData data, Transaction record);

    protected abstract string? CounterpartyIdOf(Transaction record);

    protected abstract void SetCounterpartyId(Transaction record, string? id);

    /// <summary>Brings what other records worked out from <paramref name="record"/> up to date after it is deleted or moved from that counterparty and date, and returns how to put them back.</summary>
    protected virtual Action? FollowMove(CompanyData data, Transaction record, string? fromCounterpartyId, DateTime fromDate) => null;

    /// <summary>Which records another one made and keeps in step, such as payroll wages or an invoice's sale, so bulk changes leave them alone.</summary>
    protected abstract Func<Transaction, bool> MadeElsewhere(CompanyData data);

    private string DocumentType => CategoryTypeFilter == CategoryType.Expense ? "Expense" : "Revenue";

    private bool IsExpenseForm => CategoryTypeFilter == CategoryType.Expense;

    private string CounterpartyField => IsExpenseForm ? "supplier" : "customer";

    /// <summary>Reports which fields of a recently imported record the user changed, the clearest sign of how well it was read.</summary>
    private static void TrackImportCorrection(Transaction record, string changedFields)
    {
        if (changedFields.Length > 0 && ImportTracking.SourceOf(record, DateTime.UtcNow) is { } source)
            _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.ImportedRecordCorrected, $"{source}:{changedFields}");
    }

    private static void TrackImportedRecordDeleted(Transaction record)
    {
        if (ImportTracking.SourceOf(record, DateTime.UtcNow) is { } source)
            _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.ImportedRecordDeleted, source);
    }

    private static HistoryValues CaptureHistory(Transaction record) => record is Expense expense
        ? HistoryFields.Expense.Capture(expense)
        : HistoryFields.Revenue.Capture((Revenue)record);

    private static Dictionary<string, Core.Models.FieldChange> HistoryChanges(HistoryValues before, Transaction after) => after is Expense expense
        ? HistoryFields.Expense.Changes(before, expense)
        : HistoryFields.Revenue.Changes(before, (Revenue)after);

    /// <summary>Whether a line moves stock, so swapping its product would move stock between products.</summary>
    private static bool MovesStock(CompanyData data, LineItem line) =>
        line.IsStockPurchase || (line.ProductId != null && data.GetProduct(line.ProductId)?.TrackInventory == true);

    private (List<Transaction> Targets, int MadeElsewhere, int Locked) BulkTargets(CompanyData data, IReadOnlyCollection<string> ids, bool deleting = false)
    {
        var madeElsewhere = MadeElsewhere(data);
        var selected = BulkRecords(data).Where(r => ids.Contains(r.Id)).ToList();
        var editable = selected.Where(r => !madeElsewhere(r)).ToList();
        // Deleting also removes the sale's returns with their refunds, so a filed refund locks it too.
        var targets = editable.Where(r => !FiledPeriodLock.IsLocked(data, r.Date)
            && !(deleting && FiledPeriodLock.TransactionReturnsLockingFiling(data, r.Id) != null)).ToList();
        return (targets, selected.Count - editable.Count, editable.Count - targets.Count);
    }

    // A return and its refund point at the record's lines and its customer or supplier, so those stay as they were while it has one.
    private static int RemoveReturned(CompanyData data, List<Transaction> targets)
    {
        var returned = data.Returns.Select(r => r.OriginalTransactionId).ToHashSet();
        return targets.RemoveAll(t => returned.Contains(t.Id));
    }

    /// <summary>Gives each one-line record the product, as editing its line in the form would; a line that moves stock keeps its product.</summary>
    public BulkEditResult SetProduct(IReadOnlyCollection<string> ids, string productId)
    {
        var data = App.CompanyManager?.CompanyData;
        var product = data?.GetProduct(productId);
        if (data == null || product == null || product.TrackInventory) return BulkEditResult.Nothing;

        var (targets, madeElsewhere, locked) = BulkTargets(data, ids);
        var withReturn = RemoveReturned(data, targets);
        var notOneLine = 0;
        var movesStock = 0;
        var unchanged = 0;
        var edits = new List<(Transaction Record, List<LineItem> OldLines, string OldDescription, List<LineItem> NewLines, string NewDescription)>();

        foreach (var record in targets)
        {
            if (record.LineItems.Count != 1) { notOneLine++; continue; }
            var line = record.LineItems[0];
            if (MovesStock(data, line)) { movesStock++; continue; }
            if (line.ProductId == productId) { unchanged++; continue; }

            var oldProductName = line.ProductId != null ? data.GetProduct(line.ProductId)?.Name : null;
            var newLine = line.Clone();
            newLine.ProductId = productId;
            if (string.IsNullOrWhiteSpace(line.Description) || line.Description == oldProductName)
                newLine.Description = product.Name;
            var newDescription = record.Description == line.Description ? newLine.Description : record.Description;
            edits.Add((record, record.LineItems, record.Description, [newLine], newDescription));
        }

        if (edits.Count == 0)
            return new BulkEditResult(0, unchanged, madeElsewhere, notOneLine, movesStock, null, withReturn, locked);

        void Apply(bool toNew)
        {
            foreach (var edit in edits)
            {
                edit.Record.LineItems = toNew ? edit.NewLines : edit.OldLines;
                edit.Record.Description = toNew ? edit.NewDescription : edit.OldDescription;
                edit.Record.UpdatedAt = DateTime.UtcNow;
            }
        }

        var history = edits.Select(e => CaptureHistory(e.Record)).ToList();
        Apply(toNew: true);
        foreach (var edit in edits)
            TrackImportCorrection(edit.Record, "product");
        HistoryFields.Note(HistoryFields.ForEach(edits.Select((e, i) => (e.Record.Id, HistoryChanges(history[i], e.Record)))));
        var action = new DelegateAction(
            $"Change the product of {edits.Count} {BulkNoun(edits.Count)}",
            () => { Apply(toNew: false); RaiseTransactionSaved(); },
            () => { Apply(toNew: true); RaiseTransactionSaved(); });

        App.UndoRedoManager.RecordAction(action);
        App.CompanyManager?.MarkAsChanged();
        RaiseTransactionSaved();
        TrackBulkEdit("product", edits.Count);
        return new BulkEditResult(edits.Count, unchanged, madeElsewhere, notOneLine, movesStock, action, withReturn, locked);
    }

    /// <summary>Gives each record the supplier or customer, or none when <paramref name="counterpartyId"/> is null, and its receipts follow.</summary>
    public BulkEditResult SetCounterparty(IReadOnlyCollection<string> ids, string? counterpartyId)
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null) return BulkEditResult.Nothing;

        var (targets, madeElsewhere, locked) = BulkTargets(data, ids);
        var withReturn = RemoveReturned(data, targets);
        var changed = targets.Where(r => CounterpartyIdOf(r) != counterpartyId).ToList();
        var unchanged = targets.Count - changed.Count;
        if (changed.Count == 0)
            return new BulkEditResult(0, unchanged, madeElsewhere, 0, 0, null, withReturn, locked);

        var before = changed.Select(CounterpartyIdOf).ToList();
        var followed = new Action?[changed.Count];

        void Move()
        {
            for (var i = 0; i < changed.Count; i++)
            {
                SetCounterpartyId(changed[i], counterpartyId);
                changed[i].UpdatedAt = DateTime.UtcNow;
                SyncDocumentsToRecord(data, changed[i], DocumentType);
                followed[i] = FollowMove(data, changed[i], before[i], changed[i].Date);
            }
        }

        void MoveBack()
        {
            for (var i = changed.Count - 1; i >= 0; i--)
            {
                followed[i]?.Invoke();
                SetCounterpartyId(changed[i], before[i]);
                changed[i].UpdatedAt = DateTime.UtcNow;
                SyncDocumentsToRecord(data, changed[i], DocumentType);
            }
        }

        var history = changed.Select(CaptureHistory).ToList();
        Move();
        foreach (var record in changed)
            TrackImportCorrection(record, CounterpartyField);
        HistoryFields.Note(HistoryFields.ForEach(changed.Select((r, i) => (r.Id, HistoryChanges(history[i], r)))));
        var action = new DelegateAction(
            $"Change the {CounterpartyName.ToLowerInvariant()} of {changed.Count} {BulkNoun(changed.Count)}",
            () => { MoveBack(); RaiseTransactionSaved(); },
            () => { Move(); RaiseTransactionSaved(); });

        App.UndoRedoManager.RecordAction(action);
        App.CompanyManager?.MarkAsChanged();
        RaiseTransactionSaved();
        TrackBulkEdit(IsExpenseForm ? "supplier" : "customer", changed.Count);
        return new BulkEditResult(changed.Count, unchanged, madeElsewhere, 0, 0, action, withReturn, locked);
    }

    /// <summary>Deletes each record the way deleting it alone would, as one undo step.</summary>
    public BulkEditResult DeleteMany(IReadOnlyCollection<string> ids)
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null) return BulkEditResult.Nothing;

        var (targets, madeElsewhere, locked) = BulkTargets(data, ids, deleting: true);
        if (targets.Count == 0)
            return new BulkEditResult(0, 0, madeElsewhere, 0, 0, null, 0, locked);

        var receipts = targets.Select(r => data.Receipts.Where(x => x.TransactionId == r.Id).ToList()).ToList();
        var lost = targets.Select(r => new TransactionLosses.Change(data.LostDamagedFor(r.Id, IsExpenseForm))).ToList();
        var keys = targets.Select(UsdConversion.KeyOf).ToList();
        var queued = new List<PendingConversion>[targets.Count];
        var stockChanges = new List<StockChange>[targets.Count];
        var returns = new List<TransactionReturns.Change>[targets.Count];
        var assets = new List<FixedAsset>[targets.Count];
        var followed = new Action?[targets.Count];
        var reason = IsExpenseForm ? "Expense deleted" : "Revenue deleted";

        void Remove()
        {
            for (var i = 0; i < targets.Count; i++)
            {
                BulkRemove(data, targets[i]);
                foreach (var receipt in receipts[i])
                    data.Receipts.RemoveRecord(receipt);
                lost[i].TakeOut(data);
                queued[i] = UsdConversion.Snapshot(data, [keys[i]]);
                UsdConversion.Set(data, keys[i], null);
                returns[i] = TransactionReturns.RemoveAll(data, targets[i].Id);
                assets[i] = IsExpenseForm ? ExpenseAssetLink.RemoveFor(data, targets[i].Id) : [];
                stockChanges[i] = AdjustInventoryForEdit(data, targets[i], targets[i].LineItems, [], IsExpenseForm, reason);
                followed[i] = FollowMove(data, targets[i], CounterpartyIdOf(targets[i]), targets[i].Date);
            }
            data.MarkAsModified();
        }

        void Restore()
        {
            for (var i = targets.Count - 1; i >= 0; i--)
            {
                followed[i]?.Invoke();
                BulkRestore(data, targets[i]);
                foreach (var receipt in receipts[i])
                    data.Receipts.RestoreRecord(receipt);
                UsdConversion.Restore(data, [keys[i]], queued[i]);
                RevertInventoryAdjustments(data, stockChanges[i]);
                TransactionReturns.PutBackAll(data, returns[i]);
                lost[i].PutBack(data);
                ExpenseAssetLink.PutBack(data, assets[i]);
            }
            data.MarkAsModified();
        }

        Remove();
        foreach (var record in targets)
            TrackImportedRecordDeleted(record);
        var action = new DelegateAction(
            $"Delete {targets.Count} {BulkNoun(targets.Count)}",
            () => { Restore(); RaiseTransactionDeleted(); },
            () => { Remove(); RaiseTransactionDeleted(); });

        App.UndoRedoManager.RecordAction(action);
        App.CompanyManager?.MarkAsChanged();
        RaiseTransactionDeleted();
        TrackBulkEdit("delete", targets.Count);
        return new BulkEditResult(targets.Count, 0, madeElsewhere, 0, 0, action, 0, locked);
    }

    private void TrackBulkEdit(string change, int count) =>
        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.BulkEdited, $"{(IsExpenseForm ? "expense" : "revenue")}:{change}:{count}");

    #endregion

    /// <summary>
    /// Deletes an expense or revenue with its receipt, taking back the stock it moved the way
    /// editing its lines down to nothing would, and records the undo.
    /// </summary>
    protected void DeleteTransactionWithUndo<T>(CompanyData companyData, List<T> list, T transaction, bool isExpense,
        string? description = null, Action? alsoRemove = null, Action? alsoRestore = null, bool keepReceipts = false)
        where T : Transaction
    {
        TrackImportedRecordDeleted(transaction);
        var receipts = companyData.Receipts.Where(r => !keepReceipts && r.TransactionId == transaction.Id).ToList();
        // A loss recorded against the purchase or sale goes with it, or the loss reports keep counting it.
        var lost = new TransactionLosses.Change(companyData.LostDamagedFor(transaction.Id, isExpense));
        var reason = isExpense ? "Expense deleted" : "Revenue deleted";
        var queueKey = UsdConversion.KeyOf(transaction);
        List<StockChange> stockChanges = [];
        List<PendingConversion> queued = [];
        List<TransactionReturns.Change> returns = [];
        List<FixedAsset> assets = [];
        Action? followed = null;

        // The queued conversion leaves with the row and comes back with it as it was, keeping the
        // date whose rate it waits for.
        RemoveWithUndo(companyData, list, transaction,
            description ?? $"Delete {(isExpense ? "expense" : "revenue")} {transaction.Id}",
            () => RaiseTransactionDeleted(),
            onRemove: () =>
            {
                foreach (var receipt in receipts)
                    companyData.Receipts.RemoveRecord(receipt);
                lost.TakeOut(companyData);
                queued = UsdConversion.Snapshot(companyData, [queueKey]);
                UsdConversion.Set(companyData, queueKey, null);
                returns = TransactionReturns.RemoveAll(companyData, transaction.Id);
                if (isExpense)
                    assets = ExpenseAssetLink.RemoveFor(companyData, transaction.Id);
                stockChanges = AdjustInventoryForEdit(companyData, transaction, transaction.LineItems, [], isExpense, reason);
                followed = FollowMove(companyData, transaction, CounterpartyIdOf(transaction), transaction.Date);
                alsoRemove?.Invoke();
            },
            onRestore: () =>
            {
                alsoRestore?.Invoke();
                followed?.Invoke();
                foreach (var receipt in receipts)
                    companyData.Receipts.RestoreRecord(receipt);
                UsdConversion.Restore(companyData, [queueKey], queued);
                RevertInventoryAdjustments(companyData, stockChanges);
                TransactionReturns.PutBackAll(companyData, returns);
                lost.PutBack(companyData);
                ExpenseAssetLink.PutBack(companyData, assets);
            });

        App.CompanyManager?.MarkAsChanged();
    }

    private static void NotifyStockStatus(List<StockChange> changes)
    {
        foreach (var change in changes)
            App.CheckAndNotifyStockStatus(change.Item, change.OldStock);
    }

    /// <summary>
    /// Shows notifications for inventory adjustments (auto-created items, low stock warnings).
    /// </summary>
    protected static void ShowInventoryNotifications(List<StockChange> results, bool isExpense)
    {
        var created = results.Where(r => r.WasCreated).ToList();
        if (created.Count > 0)
        {
            var names = string.Join(", ", created.Select(r => r.ProductName));
            App.AddNotification(
                "Inventory Created".Translate(),
                string.Format("Inventory item created for {0}.".Translate(), names),
                NotificationType.Info);
        }

        if (!isExpense)
        {
            var lowStock = results.Where(r => r.NewStock < 0).ToList();
            if (lowStock.Count > 0)
            {
                var warnings = string.Join("; ", lowStock.Select(r =>
                    $"{r.ProductName} ({StockUnits.Format(r.OldStock, UnitOf(r))} available, sold {StockUnits.Format(r.OldStock - r.NewStock, UnitOf(r))})"));
                App.AddNotification(
                    "Insufficient Stock".Translate(),
                    string.Format("Insufficient stock: {0}".Translate(), warnings),
                    NotificationType.Warning);
            }
        }
    }

    private static string? UnitOf(StockChange change) =>
        App.CompanyManager?.CompanyData?.GetProduct(change.Item.ProductId)?.UnitOfMeasure;

    /// <summary>
    /// Shows notifications for inventory changes from editing a transaction.
    /// </summary>
    protected static void ShowEditInventoryNotifications(List<StockChange> results)
    {
        var moved = results.Where(r => r.OldStock != r.NewStock).ToList();
        if (moved.Count == 0) return;

        var changes = string.Join("; ", moved.Select(r =>
            $"{r.ProductName}: {StockUnits.Format(r.OldStock, UnitOf(r))} → {StockUnits.Format(r.NewStock, UnitOf(r))}"));
        App.AddNotification(
            "Inventory Updated".Translate(),
            string.Format("Inventory updated: {0}".Translate(), changes),
            NotificationType.Info);
    }

    #endregion
}

/// <summary>
/// Base class for transaction line items.
/// </summary>
public abstract partial class TransactionLineItemBase : ObservableObject
{
    [ObservableProperty]
    private ProductOption? _selectedProduct;

    [ObservableProperty]
    private string _description = string.Empty;

    [ObservableProperty]
    private decimal? _quantity = 1;

    [ObservableProperty]
    private decimal? _unitPrice;

    [ObservableProperty]
    private bool _hasProductError;

    /// <summary>
    /// The line's category box, on forms that take typed items: the category a new product goes
    /// in, or the one a picked product is moved to.
    /// </summary>
    [ObservableProperty]
    private CategoryOption? _selectedCategory;

    [ObservableProperty]
    private bool _hasCategoryError;

    /// <summary>
    /// Text in the category box. A name matching no existing category is created on save.
    /// </summary>
    [ObservableProperty]
    private string? _categoryText;

    /// <summary>
    /// Text in the item box. A name that matches no product becomes a new product on save; until
    /// then it stands as the line's description. Once a product is picked the box shows its name
    /// and the description follows the product instead.
    /// </summary>
    [ObservableProperty]
    private string? _itemText;

    /// <summary>The currency of an entry being edited in another currency than the company's, otherwise null.</summary>
    public string? CurrencyCode { get; init; }

    /// <summary>
    /// Locations this line's product is stocked at. The picker only shows when there are two or more;
    /// with one, the line uses it without asking.
    /// </summary>
    public ObservableCollection<LocationOption> LocationOptions { get; } = [];

    [ObservableProperty]
    private LocationOption? _selectedLocation;

    [ObservableProperty]
    private bool _showLocationPicker;

    /// <summary>
    /// True while the line holds a product picked from the list. Its category then shows as text
    /// rather than a box, because changing a product's category from a sale or purchase would quietly
    /// move it for every other transaction too. Typing over the name makes the line a new item again.
    /// </summary>
    public bool IsExistingProductLine =>
        SelectedProduct != null &&
        (string.IsNullOrWhiteSpace(ItemText) ||
         string.Equals(ItemText.Trim(), SelectedProduct.Name, StringComparison.OrdinalIgnoreCase));

    [ObservableProperty]
    private string _pickedCategoryName = string.Empty;

    /// <summary>"per g" inside the price box of a product counted in a unit, since its price is per that unit and a price per kilogram entered against grams comes out a thousand times too high.</summary>
    public string PriceUnitHint =>
        IsExistingProductLine && SelectedProduct!.Unit is { Length: > 0 } unit && unit != StockUnits.Each
            ? "per {0}".TranslateFormat(unit.Translate())
            : string.Empty;

    public bool HasPriceUnitHint => PriceUnitHint.Length > 0;

    /// <summary>
    /// The line's own discount, which only a sale made from an invoice carries. The form has no box
    /// for it, so it is kept as loaded and taken off the line as the invoice took it.
    /// </summary>
    public decimal Discount { get; init; }

    public decimal Amount => Discount == 0
        ? (Quantity ?? 0) * (UnitPrice ?? 0)
        : LineItem.SubtotalOf(Quantity ?? 0, UnitPrice ?? 0, Discount);
    public string AmountFormatted => CurrencyCode == null
        ? CurrencyService.Format(Amount)
        : CurrencyInfo.GetByCode(CurrencyCode).Format(Amount);

    partial void OnSelectedProductChanged(ProductOption? value)
    {
        OnPropertyChanged(nameof(IsExistingProductLine));
        OnPropertyChanged(nameof(PriceUnitHint));
        OnPropertyChanged(nameof(HasPriceUnitHint));
        if (value != null)
        {
            Description = value.Name;
            if (UnitPrice is null or 0)
                UnitPrice = value.UnitPrice;
            HasProductError = false;
            HasCategoryError = false;
        }
    }

    partial void OnSelectedCategoryChanged(CategoryOption? value)
    {
        if (value != null)
            HasCategoryError = false;
    }

    partial void OnCategoryTextChanged(string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
            HasCategoryError = false;
    }

    partial void OnItemTextChanged(string? value)
    {
        OnPropertyChanged(nameof(IsExistingProductLine));
        OnPropertyChanged(nameof(PriceUnitHint));
        OnPropertyChanged(nameof(HasPriceUnitHint));
        if (SelectedProduct != null) return;
        Description = value?.Trim() ?? string.Empty;
        if (Description.Length > 0)
            HasProductError = false;
    }

    // A text box takes any number its length allows, so the ceiling on a line item lives here.
    private const decimal MaxQuantity = 999999m;
    private const decimal MaxUnitPrice = 999999999m;

    partial void OnQuantityChanged(decimal? value)
    {
        if (value > MaxQuantity)
        {
            Quantity = MaxQuantity;
            return;
        }

        OnPropertyChanged(nameof(Amount));
        OnPropertyChanged(nameof(AmountFormatted));
    }

    partial void OnUnitPriceChanged(decimal? value)
    {
        if (value > MaxUnitPrice)
        {
            UnitPrice = MaxUnitPrice;
            return;
        }

        OnPropertyChanged(nameof(Amount));
        OnPropertyChanged(nameof(AmountFormatted));
    }
}

/// <summary>One tax part of a record, named with its rate, and its amount.</summary>
public sealed record TaxPartLine(string Label, string Amount);

/// <summary>
/// Generic option class for counterparty (Supplier or Customer) selection.
/// </summary>
public class CounterpartyOption : NamedOption
{
}

/// <summary>
/// Option class for product selection in line items.
/// </summary>
/// <summary>
/// A document on the form: one already filed, which carries its receipt Id, or one just picked,
/// which carries the path it will be read from when the transaction is saved.
/// </summary>
public partial class TransactionAttachment(string? id, string fileName, string? filePath, byte[]? content = null) : ObservableObject
{
    public string? Id { get; set; } = id;
    public string FileName { get; } = fileName;
    public string? FilePath { get; } = filePath;

    /// <summary>The file as it was when picked, for one not yet saved as a receipt.</summary>
    public byte[]? Content { get; } = content;
}

public class ProductOption
{
    public string? Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public decimal UnitPrice { get; set; }
    public string Unit { get; set; } = string.Empty;

    /// <summary>The e-invoice code picked for a unit the owner typed, which a line copies with the unit.</summary>
    public string? UnitCode { get; set; }
    public string? SupplierId { get; set; }
    public string? CategoryId { get; set; }

    /// <summary>An Indian product's HSN or SAC code, GST unit and GST rate, which an invoice line copies.</summary>
    public string? Hsn { get; set; }
    public string? GstUnit { get; set; }
    public decimal? GstRate { get; set; }

    public override string ToString() => Name;
}

/// <summary>
/// A location a line's product is stocked at, with how much is there.
/// </summary>
public class LocationOption
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string StockText { get; set; } = string.Empty;
    public string DisplayText => $"{Name} ({StockText})";
    public override string ToString() => DisplayText;
}
