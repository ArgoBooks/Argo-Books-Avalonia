using System.Collections;
using System.Collections.ObjectModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>
/// What the shared expense and revenue modals bind to. The view models' base class is generic,
/// which compiled XAML bindings cannot name.
/// </summary>
public interface ITransactionModalsViewModel
{
    event EventHandler? ScrollToLineItemsRequested;

    bool IsRevenue { get; }

    bool IsAddEditModalOpen { get; set; }
    string ModalTitle { get; }

    /// <summary>The record's own id, editable so a business can keep its own numbering.</summary>
    string ModalId { get; set; }
    string ModalIdPlaceholder { get; }
    string? ModalIdError { get; }
    string? ModalDateError { get; }
    string SaveButtonText { get; }
    IAsyncRelayCommand RequestCloseAddEditModalCommand { get; }
    IRelayCommand CloseAddEditModalCommand { get; }
    IAsyncRelayCommand SaveTransactionCommand { get; }
    bool IsSavingTransaction { get; }
    bool HasValidationMessage { get; }
    bool IsTotalNegative { get; }
    string ValidationMessage { get; }

    DateTimeOffset? ModalDate { get; set; }
    ObservableCollection<string> PaymentMethodOptions { get; }
    string SelectedPaymentMethod { get; set; }

    /// <summary>Inherited from ViewModelBase; declared here because the layout binds it.</summary>
    string AmountPlaceholder { get; }

    ObservableCollection<CounterpartyOption> CounterpartyOptions { get; }
    CounterpartyOption? SelectedCounterparty { get; set; }
    string? CounterpartyText { get; set; }
    bool HasCounterpartyError { get; }
    string? CustomerTagWarning { get; }
    IRelayCommand OpenCreateCounterpartyCommand { get; }

    ICollection LineItems { get; }
    ObservableCollection<ProductOption> ProductOptions { get; }
    ObservableCollection<CategoryOption> CategoryOptions { get; }
    IRelayCommand AddLineItemCommand { get; }
    ICommand RemoveLineItemCommand { get; }
    ICommand OpenCreateProductCommand { get; }
    ICommand OpenCreateCategoryCommand { get; }

    decimal ModalTaxAmount { get; set; }
    TaxCodePickerViewModel TaxPicker { get; }
    bool ModalPricesIncludeTax { get; set; }
    string? PricesIncludeTaxNotice { get; }
    string? TaxCodeWarning { get; }
    IReadOnlyList<TaxPartLine> TaxPartLines { get; }
    IRelayCommand AddTaxCodeCommand { get; }
    decimal ModalShipping { get; set; }
    decimal ModalDiscount { get; set; }
    decimal ModalFee { get; set; }
    string TaxCurrencyLabel { get; }

    string ReceiptFileName { get; }
    bool HasReceipt { get; }
    ObservableCollection<TransactionAttachment> Attachments { get; }
    IAsyncRelayCommand AttachReceiptCommand { get; }
    IRelayCommand<TransactionAttachment?> RemoveAttachmentCommand { get; }

    /// <summary>The TDS card of an Indian company's expense, or null on a sale.</summary>
    SupplierTdsCardViewModel? TdsCard { get; }

    /// <summary>The expanded withholding card of a Philippine company's expense, or null on a sale.</summary>
    BirWithholdingCardViewModel? BirEwtCard { get; }

    bool ModalPaid { get; set; }
    bool ModalIsAsset { get; set; }
    bool ModalBillPaid { get; set; }
    DateTimeOffset? ModalBillDueDate { get; set; }
    DateTimeOffset? ModalBillPaidDate { get; set; }
    bool ShowBillPaidDate { get; }
    string BillWasDueText { get; }
    string BillDueHint { get; }
    bool IsBillOverdue { get; }
    Services.AssetTypeOption? ModalAssetType { get; set; }
    decimal? ModalAssetUsefulLife { get; set; }
    string? ModalAssetUsefulLifeError { get; }
    bool ModalAssetIsLand { get; }
    bool ShowAssetUsefulLife { get; }
    bool ShowAssetUsesRateHint { get; }
    string? AssetClassHint { get; }
    IReadOnlyList<Services.AssetTypeOption> AssetTypeOptions { get; }
    string ModalNotes { get; set; }

    /// <summary>The supplier's invoice number and reverse-charge card of an Indian company's expense, or null.</summary>
    IndiaExpenseViewModel? IndiaExpense { get; }
    ItalySelfInvoiceViewModel? ItalySelfInvoice { get; }
    ColombiaSupportDocumentViewModel? ColombiaSupportDocument { get; }

    /// <summary>The fund, grant and gift fields, shown only for a nonprofit.</summary>
    NonprofitFormViewModel Nonprofit { get; }

    string SubtotalFormatted { get; }
    string TaxAmountFormatted { get; }
    string ShippingAmountFormatted { get; }
    string DiscountAmountFormatted { get; }
    bool HasDiscount { get; }
    string FeeAmountFormatted { get; }
    string TotalFormatted { get; }
    bool HasTotalMismatchWarning { get; }
    string TotalMismatchWarningMessage { get; }

    bool HasSaveError { get; set; }
    string SaveErrorMessage { get; }
    IRelayCommand DismissSaveErrorCommand { get; }
    IAsyncRelayCommand RetrySaveCommand { get; }

    bool IsFilterModalOpen { get; set; }
    IAsyncRelayCommand RequestCloseFilterModalCommand { get; }
    IRelayCommand ApplyFiltersCommand { get; }
    IRelayCommand ClearFiltersCommand { get; }
    ObservableCollection<string> StatusFilterOptions { get; }
    string FilterStatus { get; set; }
    CounterpartyOption? FilterSelectedCounterparty { get; set; }
    CategoryOption? FilterSelectedCategory { get; set; }
    ProductOption? FilterSelectedProduct { get; set; }
    DateTimeOffset? FilterDateFrom { get; set; }
    DateTimeOffset? FilterDateTo { get; set; }
    string? FilterAmountMin { get; set; }
    string? FilterAmountMax { get; set; }
    ObservableCollection<string> ReceiptFilterOptions { get; }
    string FilterReceiptStatus { get; set; }

    bool IsItemStatusModalOpen { get; set; }
    string ItemStatusModalTitle { get; }
    string ItemStatusItemDescription { get; }
    ObservableCollection<string> CurrentReasonOptions { get; }
    string? SelectedItemStatusReason { get; set; }
    bool HasItemStatusReasonError { get; }
    string ItemStatusReasonErrorMessage { get; }
    string ItemStatusNotes { get; set; }
    bool IsUndoAction { get; }
    ObservableCollection<ReturnLineRow> LostLines { get; }
    string? LostQuantityError { get; }
    string ItemStatusSaveButtonText { get; }
    IRelayCommand CloseItemStatusModalCommand { get; }
    IRelayCommand ConfirmItemStatusCommand { get; }
}
