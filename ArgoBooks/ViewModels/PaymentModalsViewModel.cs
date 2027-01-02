using ArgoBooks.Localization;
using ArgoBooks.Services;
using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Shared.Telemetry;

namespace ArgoBooks.ViewModels;

/// <summary>
/// ViewModel for payment modals, shared between PaymentsPage and AppShell.
/// </summary>
public partial class PaymentModalsViewModel : ViewModelBase
{
    #region Modal State

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFormOpen))]
    private bool _isAddModalOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFormOpen))]
    private bool _isEditModalOpen;

    /// <summary>Add and edit share one form, open while either flag is set.</summary>
    public bool IsFormOpen => IsAddModalOpen || IsEditModalOpen;

    // Set when the form opens and kept on close, so the title doesn't change while it closes.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormTitle), nameof(FormSaveText))]
    private bool _isEditMode;

    public string FormTitle => IsEditMode ? "Edit Payment".Translate() : "Record Payment".Translate();
    public string FormSaveText => IsEditMode ? "Save Changes".Translate() : "Record Payment".Translate();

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
    private Task SaveFormAsync() => IsEditMode ? SaveEditedPayment() : SaveNewPayment();

    [ObservableProperty]
    private bool _isDeleteConfirmOpen;

    #endregion

    #region Modal Form Fields

    [ObservableProperty]
    private string? _modalInvoiceId;

    [ObservableProperty]
    private string? _modalCustomerId;

    [ObservableProperty]
    private string _modalAmount = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _modalDate = DateTimeOffset.Now;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUpiPayment))]
    private string _modalPaymentMethod = "Cash";

    [ObservableProperty]
    private string _modalReferenceNumber = string.Empty;

    /// <summary>True when the payment came by UPI, so the form asks for the UTR in place of a general reference.</summary>
    public bool IsUpiPayment => ModalPaymentMethod == PaymentMethod.Upi.GetDisplayName();

    [ObservableProperty]
    private string? _modalReferenceError;

    [ObservableProperty]
    private string _modalNotes = string.Empty;

    /// <summary>
    /// Whether the payment being edited is a portal (online) payment.
    /// When true, all fields except Notes are read-only.
    /// </summary>
    [ObservableProperty]
    private bool _isPortalPayment;

    [ObservableProperty]
    private string? _modalInvoiceError;

    [ObservableProperty]
    private string? _modalAmountError;

    /// <summary>
    /// The payment being edited (null for add).
    /// </summary>
    private Payment? _editingPayment;

    private sealed record EditState(string? InvoiceId, DateTimeOffset? Date, string Amount, string PaymentMethod, string ReferenceNumber, string Notes, string Allocation,
        string? PaymentForm);

    // The form as the edit modal opened, for change detection.
    private EditState? _original;

    private EditState Capture() => new(ModalInvoiceId, ModalDate, ModalAmount, ModalPaymentMethod, ModalReferenceNumber, ModalNotes,
        string.Join(";", AllocationRows.Select(r => $"{r.InvoiceId}:{r.IsTicked}:{r.Applied}")), ComplementPaymentForm?.Value);

    /// <summary>The fields an edit changes on one part of a payment, for undo and redo to put back.</summary>
    private sealed record PartState(
        string InvoiceId, string CustomerId, DateTime Date, decimal Amount, PaymentMethod PaymentMethod, string? ReferenceNumber,
        string Notes, string OriginalCurrency, decimal AmountUSD, bool IsPendingConversion, string? GroupId, string? MexicoPaymentForm)
    {
        public static PartState Of(Payment p) => new(
            p.InvoiceId, p.CustomerId, p.Date, p.Amount, p.PaymentMethod, p.ReferenceNumber,
            p.Notes, p.OriginalCurrency, p.AmountUSD, p.IsPendingConversion, p.GroupId, p.MexicoPaymentForm);

        public void WriteTo(Payment p)
        {
            p.InvoiceId = InvoiceId;
            p.CustomerId = CustomerId;
            p.Date = Date;
            p.Amount = Amount;
            p.PaymentMethod = PaymentMethod;
            p.ReferenceNumber = ReferenceNumber;
            p.Notes = Notes;
            p.OriginalCurrency = OriginalCurrency;
            p.AmountUSD = AmountUSD;
            p.IsPendingConversion = IsPendingConversion;
            p.GroupId = GroupId;
            p.MexicoPaymentForm = MexicoPaymentForm;
        }
    }

    /// <summary>
    /// Returns true if any data has been entered in the Add modal.
    /// </summary>
    public bool HasAddModalEnteredData =>
        !string.IsNullOrEmpty(ModalInvoiceId) ||
        !string.IsNullOrWhiteSpace(ModalAmount) ||
        !string.IsNullOrWhiteSpace(ModalReferenceNumber) ||
        !string.IsNullOrWhiteSpace(ModalNotes);

    /// <summary>
    /// Returns true if any changes have been made in the Edit modal.
    /// </summary>
    public bool HasEditModalChanges => Capture() != _original;

    #endregion

    #region Dropdown Options

    /// <summary>
    /// Payment method options for add/edit modal.
    /// </summary>
    public ObservableCollection<string> ModalPaymentMethodOptions { get; } = new(PaymentMethodExtensions.GetCommonOptions());

    /// <summary>
    /// Invoice options for add/edit modal (populated from company data).
    /// </summary>
    public ObservableCollection<InvoiceOption> InvoiceOptions { get; } = [];

    /// <summary>
    /// Selected invoice option for modal.
    /// </summary>
    [ObservableProperty]
    private InvoiceOption? _selectedInvoice;

    partial void OnSelectedInvoiceChanged(InvoiceOption? value)
    {
        ModalInvoiceId = value?.Id;
        // Clear errors when user selects an invoice
        ModalInvoiceError = null;
        // Auto-fill customer when invoice is selected
        if (value?.Id != null)
        {
            var companyData = App.CompanyManager?.CompanyData;
            var invoice = companyData?.GetInvoice(value.Id);
            if (invoice != null)
            {
                ModalCustomerId = invoice.CustomerId;
                // Auto-fill amount with remaining due if empty
                if (string.IsNullOrEmpty(ModalAmount) || ModalAmount == "0")
                {
                    var remaining = AllocationRows.FirstOrDefault()?.Owes ?? 0;
                    if (remaining > 0)
                    {
                        ModalAmount = AmountText(remaining);
                    }
                }
            }
        }
    }

    #endregion

    #region Invoices This Payment Pays

    /// <summary>The invoice the payment started from, then the customer's other unpaid ones in its currency, oldest first.</summary>
    public ObservableCollection<PaymentAllocationRow> AllocationRows { get; } = [];

    /// <summary>The list shows only when there is more than one invoice the payment could pay.</summary>
    public bool ShowAllocation => AllocationRows.Count > 1 && CanGroup;

    /// <summary>How much of the amount received the ticked invoices take.</summary>
    [ObservableProperty]
    private string _appliedSummary = string.Empty;

    [ObservableProperty]
    private string? _modalAllocationError;

    private string _allocationCurrency = "USD";

    private int _allocationPlaces = 2;

    // An edit may keep what its parts already pay an invoice, since files can hold more than the invoice owes.
    private Dictionary<string, decimal> _paidBefore = new();

    private decimal LimitOf(PaymentAllocationRow row) => Math.Max(row.Owes, _paidBefore.GetValueOrDefault(row.InvoiceId));

    // Set while the rows are filled together, so the summary is worked out once at the end.
    private bool _fillingRows;

    // Refunds, credit notes, write-offs, online payments and money paid out each settle one invoice, so they are never split.
    private static bool IsGroupable(Payment payment) =>
        !payment.IsRefund && !payment.IsCreditNote && !payment.IsBadDebt && payment.Source != PaymentSource.Online && payment.Amount > 0;

    private bool CanGroup => _editingPayment == null || IsGroupable(_editingPayment);

    /// <summary>Every part of the payment being edited, or none while adding.</summary>
    private List<Payment> EditingParts(CompanyData companyData)
    {
        if (_editingPayment == null)
            return [];
        if (!IsGroupable(_editingPayment))
            return [_editingPayment];

        var parts = PaymentGroups.Parts(companyData, PaymentGroups.RecordIdOf(_editingPayment));
        return parts.Count > 0 ? parts : [_editingPayment];
    }

    private static bool SameCurrency(Invoice a, Invoice b) =>
        string.Equals(
            string.IsNullOrEmpty(a.OriginalCurrency) ? "USD" : a.OriginalCurrency,
            string.IsNullOrEmpty(b.OriginalCurrency) ? "USD" : b.OriginalCurrency,
            StringComparison.OrdinalIgnoreCase);

    partial void OnModalInvoiceIdChanged(string? value)
    {
        RebuildAllocationRows();
        RefreshComplement();
    }

    private void RebuildAllocationRows()
    {
        foreach (var row in AllocationRows)
            row.PropertyChanged -= OnAllocationRowChanged;
        AllocationRows.Clear();
        _paidBefore = new();

        var companyData = App.CompanyManager?.CompanyData;
        var start = string.IsNullOrEmpty(ModalInvoiceId) ? null : companyData?.GetInvoice(ModalInvoiceId);
        if (companyData != null && start != null)
        {
            _allocationCurrency = ResolvePaymentCurrency(companyData);
            var parts = EditingParts(companyData);
            _paidBefore = parts.GroupBy(p => p.InvoiceId).ToDictionary(g => g.Key, g => g.Sum(p => p.Amount));
            var leaveOut = parts.Select(p => p.Id).ToHashSet();
            var partInvoiceIds = parts.Select(p => p.InvoiceId).ToHashSet();
            var paymentsByInvoice = companyData.Payments.ToLookup(p => p.InvoiceId);
            var places = CurrencyInfo.GetByCode(start.OriginalCurrency).DecimalPlaces;
            _allocationPlaces = places;
            // A total can carry a fraction of a cent, and money is paid in whole cents, as IsPaidInFull compares it.
            decimal OwesOf(Invoice invoice) =>
                Math.Round(InvoiceTotalsService.Owes(invoice, paymentsByInvoice[invoice.Id], leaveOut), places, MidpointRounding.AwayFromZero);

            AllocationRows.Add(RowFor(start, OwesOf(start), isStart: true));
            if (CanGroup && !string.IsNullOrEmpty(start.CustomerId))
            {
                var others = companyData.Invoices
                    .Where(i => i.Id != start.Id && i.CustomerId == start.CustomerId && SameCurrency(i, start))
                    .Select(i => (Invoice: i, Owes: OwesOf(i)))
                    .Where(x => partInvoiceIds.Contains(x.Invoice.Id)
                                || (x.Invoice.Status is not (InvoiceStatus.Draft or InvoiceStatus.WrittenOff or InvoiceStatus.Cancelled) && x.Owes > 0))
                    .OrderBy(x => x.Invoice.IssueDate)
                    .ThenBy(x => x.Invoice.Id, StringComparer.Ordinal);
                foreach (var (invoice, owes) in others)
                    AllocationRows.Add(RowFor(invoice, owes, isStart: false));
            }
        }

        foreach (var row in AllocationRows)
            row.PropertyChanged += OnAllocationRowChanged;
        OnPropertyChanged(nameof(ShowAllocation));
        FillAllocationRows();
    }

    private PaymentAllocationRow RowFor(Invoice invoice, decimal owes, bool isStart) => new()
    {
        InvoiceId = invoice.Id,
        InvoiceNumber = string.IsNullOrEmpty(invoice.InvoiceNumber) ? invoice.Id : invoice.InvoiceNumber,
        IssueDate = invoice.IssueDate,
        Owes = owes,
        OwesFormatted = CurrencyInfo.FormatAmount(owes, _allocationCurrency),
        ZeroText = AmountText(0),
        IsStartingInvoice = isStart
    };

    /// <summary>Spreads the amount received over the rows in order, each up to what it can take.</summary>
    private void FillAllocationRows()
    {
        var applied = PaymentAllocation.Fill(ParseAmount(ModalAmount), AllocationRows.Select(LimitOf).ToList());
        SetRows(i => applied[i]);
    }

    private void SetRows(Func<int, decimal> amountAt)
    {
        _fillingRows = true;
        try
        {
            for (var i = 0; i < AllocationRows.Count; i++)
            {
                var row = AllocationRows[i];
                var amount = amountAt(i);
                row.IsTicked = amount > 0 || row.IsStartingInvoice;
                row.Applied = AmountText(amount);
            }
        }
        finally
        {
            _fillingRows = false;
        }
        UpdateAppliedSummary();
    }

    private void OnAllocationRowChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_fillingRows || e.PropertyName is not (nameof(PaymentAllocationRow.IsTicked) or nameof(PaymentAllocationRow.Applied)))
            return;

        ModalAllocationError = null;
        // Typing an amount into an unticked row applies the payment to that invoice.
        if (e.PropertyName == nameof(PaymentAllocationRow.Applied) && sender is PaymentAllocationRow { IsTicked: false } row && AppliedOf(row) > 0)
            row.IsTicked = true;
        UpdateAppliedSummary();
    }

    private void UpdateAppliedSummary()
    {
        AppliedSummary = AllocationRows.Count == 0
            ? string.Empty
            : "Applied {0} of {1}".TranslateFormat(
                CurrencyInfo.FormatAmount(AppliedTotal(), _allocationCurrency),
                CurrencyInfo.FormatAmount(ParseAmount(ModalAmount), _allocationCurrency));
    }

    private decimal AppliedTotal() => AllocationRows.Where(r => r.IsTicked).Sum(AppliedOf);

    private static decimal AppliedOf(PaymentAllocationRow row) => Math.Max(0, ParseAmount(row.Applied));

    private static decimal ParseAmount(string? text) => decimal.TryParse(text, out var amount) ? amount : 0m;

    // The currency's places like the amount box, unless more are needed for the rows to add up exactly.
    private string AmountText(decimal amount) =>
        amount == Math.Round(amount, _allocationPlaces, MidpointRounding.AwayFromZero) ? amount.ToString("F" + _allocationPlaces) : amount.ToString();

    private decimal ToPlaces(decimal amount) => Math.Round(amount, _allocationPlaces, MidpointRounding.AwayFromZero);

    // Money paid out keeps the single-invoice form, so only money received is split.
    private bool Allocates(decimal received) => CanGroup && received > 0 && AllocationRows.Count > 0;

    /// <summary>The invoices the payment pays and how much each gets, in list order.</summary>
    private List<(string InvoiceId, decimal Amount)> PlannedParts(decimal received) =>
        Allocates(received)
            ? AllocationRows.Where(r => r.IsTicked && AppliedOf(r) > 0).Select(r => (r.InvoiceId, AppliedOf(r))).ToList()
            : [(ModalInvoiceId ?? string.Empty, received)];

    /// <summary>Refuses money left over, since there is no customer credit to hold it, and more than an invoice owes.</summary>
    private bool ValidateAllocation(decimal received)
    {
        ModalAllocationError = null;
        if (!Allocates(received))
            return true;

        var owed = AllocationRows.Sum(LimitOf);
        var overpaid = AllocationRows.FirstOrDefault(r => r.IsTicked && AppliedOf(r) > LimitOf(r));
        var unapplied = ToPlaces(received) - ToPlaces(AppliedTotal());
        if (received > owed)
            ModalAllocationError = "That's more than these invoices owe ({0}).".TranslateFormat(CurrencyInfo.FormatAmount(owed, _allocationCurrency));
        else if (overpaid != null)
            ModalAllocationError = "{0} owes only {1}.".TranslateFormat(overpaid.InvoiceNumber, CurrencyInfo.FormatAmount(LimitOf(overpaid), _allocationCurrency));
        else if (unapplied > 0)
            ModalAllocationError = "{0} of this payment isn't applied to an invoice.".TranslateFormat(CurrencyInfo.FormatAmount(unapplied, _allocationCurrency));
        else if (unapplied < 0)
            ModalAllocationError = "That's {0} more than the amount received.".TranslateFormat(CurrencyInfo.FormatAmount(-unapplied, _allocationCurrency));

        // With one invoice the list is hidden, so the reason shows under the amount instead.
        if (ModalAllocationError != null && !ShowAllocation)
            ModalAmountError = ModalAllocationError;
        return ModalAllocationError == null;
    }

    private static string IdsOf(IEnumerable<Payment> parts) => string.Join(", ", parts.Select(p => p.Id));

    /// <summary>Hands the version history the fields of payments a step records, shown against blanks.</summary>
    private static void NoteRecorded(IEnumerable<Payment> parts) =>
        HistoryFields.Note(HistoryFields.ForEach(parts.Select(p =>
        {
            var changes = new Dictionary<string, FieldChange>();
            HistoryFields.AddIfDifferent(changes, "Invoice", null, p.InvoiceId);
            HistoryFields.AddIfDifferent(changes, "Date", null, DateFormatService.Format(p.Date));
            HistoryFields.AddIfDifferent(changes, "Amount", null, HistoryFields.Money(p.Amount, p.OriginalCurrency));
            HistoryFields.AddIfDifferent(changes, "Payment Method", null, p.PaymentMethod.GetDisplayName());
            HistoryFields.AddIfDifferent(changes, "Reference", null, p.ReferenceNumber);
            HistoryFields.AddIfDifferent(changes, "Notes", null, p.Notes);
            return (p.Id, changes);
        })));

    private static void RecalcInvoices(CompanyData companyData, IEnumerable<string> invoiceIds)
    {
        foreach (var invoiceId in invoiceIds.Distinct())
            RecalcInvoiceTotals(companyData, invoiceId);
    }

    #endregion

    #region Events

    /// <summary>
    /// Fired when a payment is saved (added or edited).
    /// </summary>
    public event EventHandler? PaymentSaved;

    /// <summary>
    /// Fired when a payment is deleted.
    /// </summary>
    public event EventHandler? PaymentDeleted;

    #endregion

    #region Add Payment

    [RelayCommand]
    public void OpenAddModal()
    {
        _editingPayment = null;
        ClearModalFields();
        LoadInvoiceOptions();
        IsAddModalOpen = true;
    }

    /// <summary>
    /// Opens the add-payment modal with an invoice already chosen, for recording a
    /// payment from the invoices page.
    /// </summary>
    /// <remarks>
    /// Selecting the option (rather than setting ModalInvoiceId) runs
    /// OnSelectedInvoiceChanged, which fills in the customer and the remaining
    /// balance, so this behaves exactly as if the user had picked it by hand.
    /// </remarks>
    public void OpenAddModalForInvoice(string invoiceId)
    {
        OpenAddModal();
        SelectedInvoice = InvoiceOptions.FirstOrDefault(i => i.Id == invoiceId);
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

    /// <summary>
    /// Opens the create invoice modal on top of the current modal.
    /// </summary>
    // One-shot handler for the "create entity from this modal" flow.
    private EventHandler? _invoiceSavedHandler;

    [RelayCommand]
    private void OpenCreateInvoice()
    {
        var invoiceModals = App.InvoiceModalsViewModel;
        if (invoiceModals == null) return;

        CreateModalSubscription.RearmOnce(ref _invoiceSavedHandler,
            h => invoiceModals.InvoiceSaved += h,
            h => invoiceModals.InvoiceSaved -= h,
            () =>
            {
                LoadInvoiceOptions();

                // Auto-select the invoice the user just created.
                var newInvoice = InvoiceOptions.FirstOrDefault(i => i.Id == invoiceModals.LastSavedInvoiceId);
                if (newInvoice != null)
                    SelectedInvoice = newInvoice;
            });
        invoiceModals.OpenCreateModal();
    }

    /// <summary>
    /// The currency a payment must be tagged with. A payment settles the invoice (or revenue) it is
    /// linked to, in THAT record's currency: <see cref="InvoiceTotalsService"/> only counts a payment
    /// toward an invoice when their currencies match (docs/Calculations.md §5), so stamping the
    /// company's display currency instead silently drops payments on any invoice not in that currency.
    /// Unlinked payments fall back to the company display currency.
    /// </summary>
    private string ResolvePaymentCurrency(CompanyData companyData)
    {
        if (!string.IsNullOrEmpty(ModalInvoiceId))
        {
            var invoice = companyData.Invoices.FirstOrDefault(i => i.Id == ModalInvoiceId);
            if (invoice != null && !string.IsNullOrEmpty(invoice.OriginalCurrency))
                return invoice.OriginalCurrency;
        }
        return CurrencyService.CurrentCurrencyCode;
    }

    /// <summary>
    /// Keeps the payment's conversion queue entry in step with it: there while it waits for a
    /// rate, gone once it doesn't. The service drops an entry whose payment is missing, so undo
    /// and redo have to move the entry with the payment or a redone payment waits forever.
    /// </summary>
    private static void QueueConversion(CompanyData companyData, Payment payment) =>
        UsdConversion.Requeue(companyData, payment);

    private static void ForgetConversion(CompanyData companyData, Payment payment) =>
        UsdConversion.Set(companyData, UsdConversion.KeyOf(payment), null);

    public async Task SaveNewPayment()
    {
        if (!ValidateModal())
            return;

        var companyData = App.CompanyManager?.CompanyData;
        if (companyData == null)
            return;

        var received = decimal.Parse(ModalAmount);
        if (!ValidateAllocation(received))
            return;

        var planned = PlannedParts(received);
        if (planned.Count > 1)
        {
            await SaveNewGroup(companyData, planned);
            return;
        }

        var newId = new IdGenerator(companyData).NextPaymentId();

        var paymentMethod = PaymentMethodExtensions.ParseDisplayName(ModalPaymentMethod);

        var parsedAmount = planned[0].Amount;
        // Tag the payment with the linked invoice's/revenue's currency, not the company display
        // currency, so it counts toward that invoice's totals (docs/Calculations.md §5).
        var currentCurrency = ResolvePaymentCurrency(companyData);
        var paymentDate = ModalDate?.DateTime ?? DateTime.Today;

        // At its own date's rate, or pending when there is none (docs/Calculations.md Rule 4).
        var rate = await UsdConversion.FetchRateAsync(currentCurrency, paymentDate);

        var newPayment = new Payment
        {
            Id = newId,
            InvoiceId = planned[0].InvoiceId,
            CustomerId = ModalCustomerId ?? string.Empty,
            Date = paymentDate,
            Amount = parsedAmount,
            PaymentMethod = paymentMethod,
            ReferenceNumber = SavedReference(),
            Notes = ModalNotes.Trim(),
            CreatedAt = DateTime.UtcNow,
            OriginalCurrency = currentCurrency,
            MexicoPaymentForm = ComplementFormToSave
        };

        UsdConversion.Apply(companyData, newPayment, rate);
        companyData.Payments.Add(newPayment);
        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.PaymentRecorded, "single");
        // Recalc the affected invoice's totals + status. Without this the invoice's AmountPaid / Balance / Status drift out of sync with the Payment list. See docs/Calculations.md §5.
        RecalcInvoiceTotals(companyData, newPayment.InvoiceId);
        MexicoComplements.Issue(companyData, newPayment);
        var complement = MexicoComplements.Snapshot(companyData, [newPayment]);
        companyData.MarkAsModified();

        var paymentToUndo = newPayment;
        var invoiceIdForRecalc = newPayment.InvoiceId;
        NoteRecorded([newPayment]);
        App.UndoRedoManager.RecordAction(new GuardedDelegateAction(
            $"Record payment '{newPayment.Id}'",
            () =>
            {
                if (!ComplementAllows([paymentToUndo], undoing: true))
                    return false;
                companyData.Payments.RemoveRecord(paymentToUndo);
                ForgetConversion(companyData, paymentToUndo);
                MexicoComplements.Withdraw(companyData, [paymentToUndo]);
                RecalcInvoiceTotals(companyData, invoiceIdForRecalc);
                companyData.MarkAsModified();
                PaymentSaved?.Invoke(this, EventArgs.Empty);
                return true;
            },
            () =>
            {
                companyData.Payments.RestoreRecord(paymentToUndo);
                QueueConversion(companyData, paymentToUndo);
                complement.Restore(companyData);
                RecalcInvoiceTotals(companyData, invoiceIdForRecalc);
                companyData.MarkAsModified();
                PaymentSaved?.Invoke(this, EventArgs.Empty);
                return true;
            }));

        PaymentSaved?.Invoke(this, EventArgs.Empty);
        CloseAddModal();
    }

    /// <summary>Records one payment per invoice, tied together by the first one's id.</summary>
    private async Task SaveNewGroup(CompanyData companyData, List<(string InvoiceId, decimal Amount)> planned)
    {
        var currency = ResolvePaymentCurrency(companyData);
        var date = ModalDate?.DateTime ?? DateTime.Today;
        var rate = await UsdConversion.FetchRateAsync(currency, date);
        var paymentMethod = PaymentMethodExtensions.ParseDisplayName(ModalPaymentMethod);
        var referenceNumber = SavedReference();
        var notes = ModalNotes.Trim();
        var paymentForm = ComplementFormToSave;
        var ids = new IdGenerator(companyData);

        var parts = planned.Select(plan => new Payment
        {
            Id = ids.NextPaymentId(),
            InvoiceId = plan.InvoiceId,
            CustomerId = ModalCustomerId ?? string.Empty,
            Date = date,
            Amount = plan.Amount,
            PaymentMethod = paymentMethod,
            ReferenceNumber = referenceNumber,
            Notes = notes,
            CreatedAt = DateTime.UtcNow,
            OriginalCurrency = currency,
            MexicoPaymentForm = paymentForm
        }).ToList();

        foreach (var part in parts)
        {
            part.GroupId = parts[0].Id;
            UsdConversion.Apply(companyData, part, rate);
            companyData.Payments.Add(part);
        }
        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.PaymentRecorded, parts.Count > 2 ? "grouped:3+" : "grouped:2");
        var invoiceIds = parts.Select(p => p.InvoiceId).ToList();
        RecalcInvoices(companyData, invoiceIds);
        MexicoComplements.Issue(companyData, parts[0]);
        var complement = MexicoComplements.Snapshot(companyData, parts);
        companyData.MarkAsModified();

        NoteRecorded(parts);
        App.UndoRedoManager.RecordAction(new GuardedDelegateAction(
            $"Record payment '{IdsOf(parts)}'",
            () =>
            {
                if (!ComplementAllows(parts, undoing: true))
                    return false;
                foreach (var part in parts)
                {
                    companyData.Payments.RemoveRecord(part);
                    ForgetConversion(companyData, part);
                }
                MexicoComplements.Withdraw(companyData, parts);
                RecalcInvoices(companyData, invoiceIds);
                companyData.MarkAsModified();
                PaymentSaved?.Invoke(this, EventArgs.Empty);
                return true;
            },
            () =>
            {
                foreach (var part in parts)
                {
                    companyData.Payments.RestoreRecord(part);
                    QueueConversion(companyData, part);
                }
                complement.Restore(companyData);
                RecalcInvoices(companyData, invoiceIds);
                companyData.MarkAsModified();
                PaymentSaved?.Invoke(this, EventArgs.Empty);
                return true;
            }));

        PaymentSaved?.Invoke(this, EventArgs.Empty);
        CloseAddModal();
    }

    #endregion

    #region Edit Payment

    public void OpenEditModal(PaymentDisplayItem? item)
    {
        if (item == null)
            return;

        var companyData = App.CompanyManager?.CompanyData;
        var payment = companyData?.Payments.FirstOrDefault(p => p.Id == item.Id);
        if (payment == null)
            return;

        _editingPayment = payment;
        var parts = EditingParts(companyData!);
        LoadInvoiceOptions();

        ModalInvoiceId = payment.InvoiceId;
        SelectedInvoice = InvoiceOptions.FirstOrDefault(i => i.Id == payment.InvoiceId);
        ModalCustomerId = payment.CustomerId;
        ModalAmount = parts.Sum(p => p.Amount).ToString("F" + CurrencyInfo.GetByCode(ResolvePaymentCurrency(companyData!)).DecimalPlaces);
        ModalDate = new DateTimeOffset(payment.Date);
        IsPortalPayment = payment.Source == PaymentSource.Online;
        var paymentMethod = payment.PaymentMethod.GetDisplayName();
        PaymentMethodExtensions.ListWith(ModalPaymentMethodOptions, paymentMethod, OffersUpi);
        ModalPaymentMethod = paymentMethod;
        ModalReferenceNumber = payment.ReferenceNumber ?? string.Empty;
        ModalNotes = payment.Notes;
        LoadComplement(companyData!, payment);

        // Rebuilt here as well, since reopening on the same invoice leaves ModalInvoiceId unchanged.
        RebuildAllocationRows();
        // The rows show how the payment was split, which can differ from how its amount fills them now.
        if (CanGroup)
            SetRows(i => parts.Where(p => p.InvoiceId == AllocationRows[i].InvoiceId).Sum(p => p.Amount));

        _original = Capture();

        ClearModalErrors();
        IsEditModalOpen = true;
    }

    public void CloseEditModal()
    {
        IsEditModalOpen = false;
        _editingPayment = null;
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

    public async Task SaveEditedPayment()
    {
        if (_editingPayment == null)
            return;

        var companyData = App.CompanyManager?.CompanyData;
        if (companyData == null)
            return;

        // For portal payments and payments whose complement the SAT holds, only notes can be edited
        if (IsNotesOnly)
        {
            var oldNotes = _editingPayment.Notes;
            var newNotes = ModalNotes.Trim();

            if (oldNotes == newNotes)
            {
                CloseEditModal();
                return;
            }

            var paymentToEdit = _editingPayment;
            var changes = new Dictionary<string, FieldChange>
            {
                ["Notes"] = new FieldChange { OldValue = oldNotes, NewValue = newNotes }
            };
            App.EventLogService?.SetPendingChanges(changes);
            paymentToEdit.Notes = newNotes;

            companyData.MarkAsModified();

            App.UndoRedoManager.RecordAction(new DelegateAction(
                $"Edit payment '{paymentToEdit.Id}'",
                () =>
                {
                    paymentToEdit.Notes = oldNotes;
                    companyData.MarkAsModified();
                    PaymentSaved?.Invoke(this, EventArgs.Empty);
                },
                () =>
                {
                    paymentToEdit.Notes = newNotes;
                    companyData.MarkAsModified();
                    PaymentSaved?.Invoke(this, EventArgs.Empty);
                }));

            PaymentSaved?.Invoke(this, EventArgs.Empty);
            CloseEditModal();
            return;
        }

        if (!ValidateModal())
            return;

        var newAmount = decimal.Parse(ModalAmount);
        if (!ValidateAllocation(newAmount))
            return;

        var editedPayment = _editingPayment;
        var existing = EditingParts(companyData);
        var planned = PlannedParts(newAmount);

        var newCustomerId = ModalCustomerId ?? string.Empty;
        var newDate = ModalDate?.DateTime ?? DateTime.Today;
        var newPaymentMethod = PaymentMethodExtensions.ParseDisplayName(ModalPaymentMethod);
        var newReferenceNumber = SavedReference();
        var newNotesVal = ModalNotes.Trim();
        var newPaymentForm = ComplementFormToSave;

        // A part stays the same record when its invoice is still paid, and a lone payment moved to another invoice stays itself.
        List<(Payment Part, string InvoiceId, decimal Amount)> kept = [];
        List<(string InvoiceId, decimal Amount)> addedPlans = [];
        if (existing.Count == 1 && planned.Count == 1)
        {
            kept.Add((existing[0], planned[0].InvoiceId, planned[0].Amount));
        }
        else
        {
            var unmatched = existing.ToList();
            foreach (var plan in planned)
            {
                var match = unmatched.FirstOrDefault(p => p.InvoiceId == plan.InvoiceId);
                if (match == null)
                {
                    addedPlans.Add(plan);
                    continue;
                }
                unmatched.Remove(match);
                kept.Add((match, plan.InvoiceId, plan.Amount));
            }
        }
        var removed = existing.Where(p => kept.All(k => k.Part != p)).ToList();

        var hasChanges = removed.Count > 0 || addedPlans.Count > 0 || kept.Any(k =>
            k.Part.InvoiceId != k.InvoiceId ||
            k.Part.CustomerId != newCustomerId ||
            k.Part.Date != newDate ||
            k.Part.Amount != k.Amount ||
            k.Part.PaymentMethod != newPaymentMethod ||
            k.Part.ReferenceNumber != newReferenceNumber ||
            k.Part.Notes != newNotesVal ||
            k.Part.MexicoPaymentForm != newPaymentForm) || ComplementWaitsForFix(companyData, editedPayment);

        // If nothing changed, just close the modal without recording an action
        if (!hasChanges)
        {
            CloseEditModal();
            return;
        }

        // Convert to USD for consistent reporting. Tag the payment with the linked invoice's/revenue's
        // currency, not the company display currency, so it counts toward that invoice's totals (§5).
        var editCurrentCurrency = ResolvePaymentCurrency(companyData);
        var newRate = await UsdConversion.FetchRateAsync(editCurrentCurrency, newDate);

        var oldAmount = existing.Sum(p => p.Amount);
        var changes2 = new Dictionary<string, FieldChange>();
        if (editedPayment.Date != newDate) changes2["Date"] = new FieldChange { OldValue = editedPayment.Date.ToString("d"), NewValue = newDate.ToString("d") };
        if (oldAmount != newAmount) changes2["Amount"] = new FieldChange { OldValue = oldAmount.ToString("F2"), NewValue = newAmount.ToString("F2") };
        if (editedPayment.PaymentMethod != newPaymentMethod) changes2["Payment Method"] = new FieldChange { OldValue = editedPayment.PaymentMethod.ToString(), NewValue = newPaymentMethod.ToString() };
        if (editedPayment.ReferenceNumber != newReferenceNumber) changes2["Reference"] = new FieldChange { OldValue = editedPayment.ReferenceNumber ?? "", NewValue = newReferenceNumber ?? "" };
        if (editedPayment.Notes != newNotesVal) changes2["Notes"] = new FieldChange { OldValue = editedPayment.Notes, NewValue = newNotesVal };
        if (changes2.Count > 0) App.EventLogService?.SetPendingChanges(changes2);

        var ids = new IdGenerator(companyData);
        // The group's bank match is read from its first part, so a part joining it takes that match.
        var matchedFrom = existing[0];
        var added = addedPlans.Select(plan => new Payment
        {
            Id = ids.NextPaymentId(),
            InvoiceId = plan.InvoiceId,
            Amount = plan.Amount,
            CreatedAt = DateTime.UtcNow,
            BankMatched = matchedFrom.BankMatched,
            BankMatchedDate = matchedFrom.BankMatchedDate,
            BankMatchedLineId = matchedFrom.BankMatchedLineId
        }).ToList();
        var groupId = editedPayment.GroupId ?? editedPayment.Id;
        var isGroup = kept.Count + added.Count > 1;

        var before = existing.ToDictionary(p => p, PartState.Of);
        var complementBefore = MexicoComplements.Snapshot(companyData, existing.Concat(added));
        var queueKeys = existing.Concat(added).Select(UsdConversion.KeyOf).ToList();
        var originalQueued = UsdConversion.Snapshot(companyData, queueKeys);
        var touchedInvoiceIds = existing.Select(p => p.InvoiceId).Concat(planned.Select(p => p.InvoiceId)).Distinct().ToList();

        void Write(Payment part, string invoiceId, decimal amount, bool joinGroup)
        {
            part.InvoiceId = invoiceId;
            part.CustomerId = newCustomerId;
            part.Date = newDate;
            part.Amount = amount;
            part.PaymentMethod = newPaymentMethod;
            part.ReferenceNumber = newReferenceNumber;
            part.Notes = newNotesVal;
            part.MexicoPaymentForm = newPaymentForm;
            part.OriginalCurrency = editCurrentCurrency;
            if (joinGroup)
                part.GroupId = groupId;
            UsdConversion.Apply(companyData, part, newRate);
        }

        foreach (var (part, invoiceId, amount) in kept)
            Write(part, invoiceId, amount, isGroup);
        // A new part always carries the group's id, since the bank line it copies its match from names that id.
        foreach (var part in added)
        {
            Write(part, part.InvoiceId, part.Amount, joinGroup: true);
            companyData.Payments.Add(part);
        }
        foreach (var part in removed)
        {
            companyData.Payments.RemoveRecord(part);
            ForgetConversion(companyData, part);
        }
        var after = kept.Select(k => k.Part).Concat(added).ToDictionary(p => p, PartState.Of);
        var editedQueued = UsdConversion.Snapshot(companyData, queueKeys);

        RecalcInvoices(companyData, touchedInvoiceIds);
        MexicoComplements.Issue(companyData, kept.Count > 0 ? kept[0].Part : added[0]);
        var complementAfter = MexicoComplements.Snapshot(companyData, existing.Concat(added));
        companyData.MarkAsModified();

        var involved = existing.Concat(added).ToList();
        App.UndoRedoManager.RecordAction(new GuardedDelegateAction(
            $"Edit payment '{IdsOf(involved)}'",
            () =>
            {
                if (!ComplementAllows(involved, undoing: true))
                    return false;
                foreach (var part in added)
                    companyData.Payments.RemoveRecord(part);
                foreach (var part in removed)
                    companyData.Payments.RestoreRecord(part);
                foreach (var (part, state) in before)
                    state.WriteTo(part);
                UsdConversion.Restore(companyData, queueKeys, originalQueued);
                complementBefore.Restore(companyData);
                RecalcInvoices(companyData, touchedInvoiceIds);
                companyData.MarkAsModified();
                PaymentSaved?.Invoke(this, EventArgs.Empty);
                return true;
            },
            () =>
            {
                if (!ComplementAllows(involved, undoing: false))
                    return false;
                foreach (var part in removed)
                    companyData.Payments.RemoveRecord(part);
                foreach (var part in added)
                    companyData.Payments.RestoreRecord(part);
                foreach (var (part, state) in after)
                    state.WriteTo(part);
                UsdConversion.Restore(companyData, queueKeys, editedQueued);
                complementAfter.Restore(companyData);
                RecalcInvoices(companyData, touchedInvoiceIds);
                companyData.MarkAsModified();
                PaymentSaved?.Invoke(this, EventArgs.Empty);
                return true;
            }));

        PaymentSaved?.Invoke(this, EventArgs.Empty);
        CloseEditModal();
    }

    #endregion

    #region Delete Payment

    public async void OpenDeleteConfirm(PaymentDisplayItem? item)
    {
        try
        {
            if (item == null)
                return;

            var shownData = App.CompanyManager?.CompanyData;
            var shownPayment = shownData?.Payments.FirstOrDefault(p => p.Id == item.Id);
            var isWriteOff = shownPayment?.IsBadDebt == true;
            var shownParts = shownData != null && shownPayment != null
                ? PaymentGroups.Parts(shownData, PaymentGroups.RecordIdOf(shownPayment))
                : [];
            if (shownData != null && shownPayment != null && await DeletedThroughSatAsync(shownData, shownPayment))
                return;
            var confirmed = shownParts.Count > 1
                ? await ConfirmDeleteAsync("Delete Payment".Translate(),
                    "This payment covers {0} invoices: {1}. Deleting it removes it from all of them.".TranslateFormat(shownParts.Count, InvoiceNumbers(shownData!, shownParts)))
                : isWriteOff
                ? await ConfirmDeleteAsync("Remove Write-off".Translate(),
                    "Remove this write-off? The invoice will count as owed again.".Translate())
                : await ConfirmDeleteAsync("Delete Payment".Translate(),
                    "Are you sure you want to delete this payment?\n\nPayment ID: {0}\nAmount: {1}".TranslateFormat(item.Id, item.AmountFormatted));
            if (!confirmed)
                return;

            var companyData = App.CompanyManager?.CompanyData;
            if (companyData == null)
                return;

            var payment = companyData.Payments.FirstOrDefault(p => p.Id == item.Id);
            if (payment == null)
            {
                PaymentDeleted?.Invoke(this, EventArgs.Empty);
                return;
            }

            var parts = PaymentGroups.Parts(companyData, PaymentGroups.RecordIdOf(payment));
            if (parts.Count > 1)
            {
                DeleteParts(companyData, parts);
                return;
            }

            var invoiceIdForRecalc = payment.InvoiceId;
            var queueKey = UsdConversion.KeyOf(payment);
            List<PendingConversion> queued = [];
            var complement = MexicoComplements.Snapshot(companyData, [payment]);

            // The queued conversion leaves with the payment and comes back as it was, keeping the
            // date whose rate it waits for: a portal payment waits for its invoice's.
            RemoveWithUndo(companyData, companyData.Payments, payment,
                isWriteOff ? $"Remove write-off '{payment.InvoiceId}'" : $"Delete payment '{payment.Id}'",
                () => PaymentDeleted?.Invoke(this, EventArgs.Empty),
                onRemove: () =>
                {
                    queued = UsdConversion.Snapshot(companyData, [queueKey]);
                    UsdConversion.Set(companyData, queueKey, null);
                    MexicoComplements.Withdraw(companyData, [payment]);
                    RecalcInvoiceTotals(companyData, invoiceIdForRecalc);
                },
                onRestore: () =>
                {
                    UsdConversion.Restore(companyData, [queueKey], queued);
                    complement.Restore(companyData);
                    RecalcInvoiceTotals(companyData, invoiceIdForRecalc);
                });
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.UI, "Payment.OpenDeleteConfirm");
        }
    }

    private static string InvoiceNumbers(CompanyData companyData, IEnumerable<Payment> parts) =>
        string.Join(", ", parts.Select(p => companyData.GetInvoice(p.InvoiceId)?.InvoiceNumber is { Length: > 0 } number ? number : p.InvoiceId));

    /// <summary>Removes every part of a payment in one undo step, with their queued conversions.</summary>
    private void DeleteParts(CompanyData companyData, List<Payment> parts)
    {
        var queueKeys = parts.Select(UsdConversion.KeyOf).ToList();
        var invoiceIds = parts.Select(p => p.InvoiceId).ToList();
        List<PendingConversion> queued = [];
        var complement = MexicoComplements.Snapshot(companyData, parts);

        void Remove()
        {
            foreach (var part in parts)
                companyData.Payments.RemoveRecord(part);
            queued = UsdConversion.Snapshot(companyData, queueKeys);
            UsdConversion.Restore(companyData, queueKeys, []);
            MexicoComplements.Withdraw(companyData, parts);
            RecalcInvoices(companyData, invoiceIds);
            companyData.MarkAsModified();
        }

        Remove();
        App.UndoRedoManager.RecordAction(new DelegateAction(
            $"Delete payment '{IdsOf(parts)}'",
            () =>
            {
                foreach (var part in parts)
                    companyData.Payments.RestoreRecord(part);
                UsdConversion.Restore(companyData, queueKeys, queued);
                complement.Restore(companyData);
                RecalcInvoices(companyData, invoiceIds);
                companyData.MarkAsModified();
                PaymentDeleted?.Invoke(this, EventArgs.Empty);
            },
            () =>
            {
                Remove();
                PaymentDeleted?.Invoke(this, EventArgs.Empty);
            }));

        PaymentDeleted?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Re-derives invoice.AmountPaid / AmountRefunded / Balance / BalanceUSD
    /// and the stored Status from the current Payments list, and whether the
    /// invoice's revenue counts as collected. Called after
    /// any add / edit / delete of a Payment row, including undo / redo.
    /// No-op when invoiceId is null/empty or the invoice can't be found
    /// (the payment isn't tied to an invoice).
    /// </summary>
    private static void RecalcInvoiceTotals(CompanyData companyData, string? invoiceId)
    {
        if (string.IsNullOrEmpty(invoiceId)) return;
        var invoice = companyData.GetInvoice(invoiceId);
        if (invoice == null) return;
        InvoiceTotalsService.Recalculate(invoice, companyData.Payments);
        InvoiceTotalsService.SyncLinkedRevenueStatus(invoice, companyData.Revenues);

        // Every add, edit and delete of a payment comes through here, undo and redo included, or the portal keeps believing a cash-paid invoice is unpaid.
        App.PortalBalanceSyncService?.Queue(invoiceId);
    }

    #endregion

    #region Data Loading

    private void LoadInvoiceOptions()
    {
        InvoiceOptions.Clear();
        InvoiceOptions.Add(new InvoiceOption { Id = null, Display = "No Invoice" });

        var companyData = App.CompanyManager?.CompanyData;
        if (companyData?.Invoices == null)
            return;

        // Payments are recorded on sent invoices, as the invoice row offers: a draft has no revenue until it is sent, and a written-off invoice has its write-off deleted first so the payment doesn't count twice.
        foreach (var invoice in companyData.Invoices
                     .Where(i => i.Status is not (InvoiceStatus.Draft or InvoiceStatus.WrittenOff) || i.Id == _editingPayment?.InvoiceId)
                     .OrderByDescending(i => i.IssueDate))
        {
            var customer = companyData.GetCustomer(invoice.CustomerId);
            var customerName = customer?.Name ?? "Unknown";
            var totalPaid = companyData.Payments
                .Where(p => p.InvoiceId == invoice.Id && p.Amount > 0)
                .Sum(p => p.Amount);
            var amountDue = invoice.Total - totalPaid - invoice.AmountCredited - invoice.AmountWrittenOff;
            var currency = string.IsNullOrEmpty(invoice.OriginalCurrency)
                ? CurrencyService.CurrentCurrencyCode
                : invoice.OriginalCurrency;

            InvoiceOptions.Add(new InvoiceOption
            {
                Id = invoice.Id,
                Display = $"{invoice.Id} - {customerName} ({CurrencyInfo.FormatAmount(amountDue, currency)} due)",
                AmountDue = amountDue
            });
        }
    }

    #endregion

    #region Property Changed Handlers

    partial void OnModalAmountChanged(string value)
    {
        if (decimal.TryParse(value, out var amount) && amount != 0)
        {
            ModalAmountError = null;
        }
        ModalAllocationError = null;
        FillAllocationRows();
        RefreshComplement();
    }

    #endregion

    #region Modal Helpers

    private void ClearModalFields()
    {
        ModalInvoiceId = null;
        SelectedInvoice = null;
        ModalCustomerId = null;
        ModalAmount = string.Empty;
        ModalDate = DateTimeOffset.Now;
        ModalPaymentMethod = "Cash";
        PaymentMethodExtensions.ListWith(ModalPaymentMethodOptions, ModalPaymentMethod, OffersUpi);
        ModalReferenceNumber = string.Empty;
        ModalNotes = string.Empty;
        IsPortalPayment = false;
        ClearComplement();
        ClearModalErrors();
    }

    private void ClearModalErrors()
    {
        ModalInvoiceError = null;
        ModalAmountError = null;
        ModalAllocationError = null;
        ModalReferenceError = null;
    }

    private static bool OffersUpi => Core.Services.India.IndiaCompany.Is(App.CompanyManager?.CompanyData);

    private string? SavedReference()
    {
        if (string.IsNullOrWhiteSpace(ModalReferenceNumber)) return null;
        return IsUpiPayment ? Core.Services.India.UpiReferences.Clean(ModalReferenceNumber) : ModalReferenceNumber.Trim();
    }

    private bool ValidateModal()
    {
        ClearModalErrors();
        var isValid = true;

        // Payments belong to an invoice. Money taken without one is recorded as a
        // Revenue instead, which already counts as income on its own.
        if (string.IsNullOrEmpty(ModalInvoiceId))
        {
            ModalInvoiceError = "Choose the invoice this payment is for.".Translate();
            isValid = false;
        }

        // Validate amount (required and must be a valid number)
        if (string.IsNullOrWhiteSpace(ModalAmount))
        {
            ModalAmountError = "Amount is required.".Translate();
            isValid = false;
        }
        else if (!decimal.TryParse(ModalAmount, out var amount) || amount == 0)
        {
            ModalAmountError = "Please enter a valid amount.".Translate();
            isValid = false;
        }

        if (IsUpiPayment && !string.IsNullOrWhiteSpace(ModalReferenceNumber)
            && Core.Services.India.UpiReferences.Clean(ModalReferenceNumber) == null)
        {
            ModalReferenceError = Core.Services.India.UpiReferences.Message.Translate();
            isValid = false;
        }

        return isValid;
    }

    #endregion
}

/// <summary>
/// Display model for payments in the UI.
/// </summary>
public partial class PaymentDisplayItem : ObservableObject
{
    [ObservableProperty]
    private string _id = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInvoiceId))]
    private string _invoiceId = string.Empty;

    /// <summary>
    /// True when this payment has a linked invoice, drives the Invoice
    /// column's hyperlink visibility. Manual payments without an invoice
    /// fall back to a "-" placeholder.
    /// </summary>
    public bool HasInvoiceId => !string.IsNullOrEmpty(InvoiceId);

    [ObservableProperty]
    private string _customerId = string.Empty;

    [ObservableProperty]
    private string _customerName = string.Empty;

    [ObservableProperty]
    private DateTime _date;

    [ObservableProperty]
    private PaymentMethod _paymentMethod;

    [ObservableProperty]
    private decimal _amount;

    [ObservableProperty]
    private decimal _amountUSD;

    [ObservableProperty]
    private string _originalCurrency = "USD";

    [ObservableProperty]
    private string _status = "Completed";

    [ObservableProperty]
    private string? _referenceNumber;

    [ObservableProperty]
    private string _notes = string.Empty;

    [ObservableProperty]
    private bool _isFromPortal;

    public string DateFormatted => Date.ToString(Core.Data.DateFormats.Short);

    public string AmountFormatted => AmountUSD < 0
        ? $"-{CurrencyService.FormatWithOriginal(Math.Abs(Amount), OriginalCurrency, Math.Abs(AmountUSD), Date)}"
        : CurrencyService.FormatWithOriginal(Amount, OriginalCurrency, AmountUSD, Date);

    /// <summary>
    /// True when the amount is showing the pending-conversion marker (its display-currency value
    /// isn't available yet). Drives the info glyph + tooltip next to the "Pending" text.
    /// </summary>
    public bool IsAmountPending => AmountFormatted == CurrencyService.PendingMarker;

    /// <summary>Friendly explanation shown in the info tooltip when <see cref="IsAmountPending"/>.</summary>
    public string PendingConversionHint => CurrencyService.BuildPendingConversionHint(Amount, OriginalCurrency, Date);

    /// <summary>
    /// Gets whether the amount is negative (refund).
    /// </summary>
    public bool IsRefund => Amount < 0;

    [ObservableProperty]
    private bool _isHighlighted;
}

/// <summary>
/// Invoice option for dropdown.
/// </summary>
public class InvoiceOption
{
    public string? Id { get; set; }
    public string Display { get; set; } = string.Empty;
    public decimal AmountDue { get; set; }

    public override string ToString() => Display;
}
