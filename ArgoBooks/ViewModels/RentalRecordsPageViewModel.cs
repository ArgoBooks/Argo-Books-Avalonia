using System.Collections.ObjectModel;
using ArgoBooks.Controls;
using ArgoBooks.Controls.ColumnWidths;
using ArgoBooks.Core.Enums;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.Core.Models.Rentals;
using ArgoBooks.Core.Services;
using ArgoBooks.Services;
using ArgoBooks.Utilities;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>
/// ViewModel for the Rental Records page.
/// </summary>
public partial class RentalRecordsPageViewModel : SortablePageViewModelBase
{
    #region Statistics

    [ObservableProperty]
    private int _totalRentals;

    [ObservableProperty]
    private int _activeRentals;

    [ObservableProperty]
    private int _overdueRentals;

    // What returned rentals charged, extra charges included, whether or not they were paid or invoiced.
    [ObservableProperty]
    private decimal _totalCharged;

    public string TotalChargedFormatted => CurrencyService.Format(TotalCharged);

    #endregion

    #region Search and Filter

    [ObservableProperty]
    private string? _searchQuery;

    partial void OnSearchQueryChanged(string? value)
        => DebounceSearch(() =>
        {
            CurrentPage = 1;
            FilterRecords();
        });

    [ObservableProperty]
    private string _filterStatus = "All";

    [ObservableProperty]
    private string? _filterCustomerId;

    [ObservableProperty]
    private string? _filterItemId;

    [ObservableProperty]
    private DateTime? _filterStartDateFrom;

    [ObservableProperty]
    private DateTime? _filterStartDateTo;

    [ObservableProperty]
    private DateTime? _filterDueDateFrom;

    [ObservableProperty]
    private DateTime? _filterDueDateTo;

    #endregion

    #region Column Visibility and Widths

    [ObservableProperty]
    private double _columnMenuX;

    [ObservableProperty]
    private double _columnMenuY;

    /// <summary>
    /// Column widths manager for the table (shared across page navigations).
    /// </summary>
    public RentalRecordsTableColumnWidths ColumnWidths => App.RentalRecordsColumnWidths;

    private static readonly ColumnVisibilityDefaults ColumnDefaults = new("RentalRecords", new Dictionary<string, bool>
    {
        ["Id"] = true,
        ["Item"] = true,
        ["Customer"] = true,
        ["Quantity"] = true,
        ["StartDate"] = true,
        ["DueDate"] = true,
        ["Status"] = true,
        ["Total"] = true,
        ["Deposit"] = true,
        ["Paid"] = true,
        ["Invoice"] = true,
    });

    protected override ColumnVisibilityDefaults ColumnVisibility => ColumnDefaults;

    [ObservableProperty]
    private bool _showIdColumn = ColumnDefaults.Load("Id");

    [ObservableProperty]
    private bool _showItemColumn = ColumnDefaults.Load("Item");

    [ObservableProperty]
    private bool _showCustomerColumn = ColumnDefaults.Load("Customer");

    [ObservableProperty]
    private bool _showQuantityColumn = ColumnDefaults.Load("Quantity");

    [ObservableProperty]
    private bool _showStartDateColumn = ColumnDefaults.Load("StartDate");

    [ObservableProperty]
    private bool _showDueDateColumn = ColumnDefaults.Load("DueDate");

    [ObservableProperty]
    private bool _showStatusColumn = ColumnDefaults.Load("Status");

    [ObservableProperty]
    private bool _showTotalColumn = ColumnDefaults.Load("Total");

    [ObservableProperty]
    private bool _showDepositColumn = ColumnDefaults.Load("Deposit");

    [ObservableProperty]
    private bool _showPaidColumn = ColumnDefaults.Load("Paid");

    [ObservableProperty]
    private bool _showInvoiceColumn = ColumnDefaults.Load("Invoice");

    #endregion

    #region Records Collection

    private readonly List<RentalRecord> _allRecords = [];

    public BatchObservableCollection<RentalRecordDisplayItem> Records { get; } = [];

    public ObservableCollection<string> StatusOptions { get; } = new(RentalStatusExtensions.GetFilterOptions());

    #endregion

    #region Pagination

    /// <inheritdoc />
    protected override void OnSortOrPageChanged() => FilterRecords();

    #endregion

    #region Constructor

    public RentalRecordsPageViewModel()
    {
        // Set default sort values for rental records
        SortColumn = "StartDate";
        SortDirection = SortDirection.Descending;

        LoadRecords();

        EnableDeferredUndoRefresh(p => p == PageNames.RentalRecords, LoadRecords);

        if (App.RentalRecordsModalsViewModel != null)
        {
            App.RentalRecordsModalsViewModel.RecordSaved += OnRecordSaved;
            App.RentalRecordsModalsViewModel.RecordDeleted += OnRecordDeleted;
            App.RentalRecordsModalsViewModel.FiltersApplied += OnFiltersApplied;
            App.RentalRecordsModalsViewModel.FiltersCleared += OnFiltersCleared;
            App.RentalRecordsModalsViewModel.RecordReturned += OnRecordReturned;
        }

        if (App.RentalInventoryModalsViewModel != null)
        {
            App.RentalInventoryModalsViewModel.RentalCreated += OnRentalCreated;
        }

        if (App.InvoiceModalsViewModel != null)
        {
            App.InvoiceModalsViewModel.InvoiceSaved += OnInvoiceSaved;
        }
    }

    /// <summary>
    /// Unsubscribes from the events wired up in the constructor so the VM isn't kept alive (and
    /// reacting) after a company switch.
    /// </summary>
    public override void Cleanup()
    {
        base.Cleanup();
        if (App.RentalRecordsModalsViewModel != null)
        {
            App.RentalRecordsModalsViewModel.RecordSaved -= OnRecordSaved;
            App.RentalRecordsModalsViewModel.RecordDeleted -= OnRecordDeleted;
            App.RentalRecordsModalsViewModel.FiltersApplied -= OnFiltersApplied;
            App.RentalRecordsModalsViewModel.FiltersCleared -= OnFiltersCleared;
            App.RentalRecordsModalsViewModel.RecordReturned -= OnRecordReturned;
        }
        if (App.RentalInventoryModalsViewModel != null)
            App.RentalInventoryModalsViewModel.RentalCreated -= OnRentalCreated;
        if (App.InvoiceModalsViewModel != null)
            App.InvoiceModalsViewModel.InvoiceSaved -= OnInvoiceSaved;
    }

    private void OnRecordSaved(object? sender, EventArgs e)
    {
        LoadRecords();
    }

    private void OnRecordDeleted(object? sender, EventArgs e)
    {
        LoadRecords();
    }

    private void OnRecordReturned(object? sender, EventArgs e)
    {
        LoadRecords();
    }

    private void OnRentalCreated(object? sender, EventArgs e)
    {
        LoadRecords();
    }

    private void OnInvoiceSaved(object? sender, EventArgs e)
    {
        LoadRecords();
    }

    private void OnFiltersApplied(object? sender, EventArgs e)
    {
        var modals = App.RentalRecordsModalsViewModel;
        if (modals != null)
        {
            FilterStatus = modals.FilterStatus;
            FilterCustomerId = modals.FilterCustomer?.Id;
            FilterItemId = modals.FilterItem?.Id;
            FilterStartDateFrom = modals.FilterStartDateFrom?.DateTime;
            FilterStartDateTo = modals.FilterStartDateTo?.DateTime;
            FilterDueDateFrom = modals.FilterDueDateFrom?.DateTime;
            FilterDueDateTo = modals.FilterDueDateTo?.DateTime;
            ActiveFilterCount = modals.ActiveFilterCount;
        }
        CurrentPage = 1;
        RefreshShowingLoading();
    }

    protected override void ClearTableFilters() => App.RentalRecordsModalsViewModel?.ClearFiltersCommand.Execute(null);

    private void OnFiltersCleared(object? sender, EventArgs e)
    {
        ActiveFilterCount = 0;
        FilterStatus = "All";
        FilterCustomerId = null;
        FilterItemId = null;
        FilterStartDateFrom = null;
        FilterStartDateTo = null;
        FilterDueDateFrom = null;
        FilterDueDateTo = null;
        SearchQuery = null;
        CurrentPage = 1;
        RefreshShowingLoading();
    }

    #endregion

    #region Data Loading

    private void LoadRecords()
    {
        _allRecords.Clear();
        Records.Clear();

        var companyData = App.CompanyManager?.CompanyData;
        if (companyData?.Rentals == null)
            return;

        // Update overdue status for active rentals
        foreach (var rental in companyData.Rentals.Where(r => r.Status == RentalStatus.Active))
        {
            if (rental.IsOverdue)
            {
                rental.Status = RentalStatus.Overdue;
            }
        }

        // Reset incorrectly marked overdue rentals back to active if due date is in the future
        foreach (var rental in companyData.Rentals.Where(r => r.Status == RentalStatus.Overdue))
        {
            if (DateTime.Today <= rental.DueDate.Date)
            {
                rental.Status = RentalStatus.Active;
            }
        }

        _allRecords.AddRange(companyData.Rentals);
        UpdateStatistics();
        FilterRecords();
    }

    private void UpdateStatistics()
    {
        TotalRentals = _allRecords.Count;
        ActiveRentals = _allRecords.Count(r => r.Status == RentalStatus.Active);
        OverdueRentals = _allRecords.Count(r => r.Status == RentalStatus.Overdue);
        TotalCharged = _allRecords.Where(r => r.Status == RentalStatus.Returned).Sum(r => r.TotalCost ?? 0);
        OnPropertyChanged(nameof(TotalChargedFormatted));
    }

    [RelayCommand]
    private void RefreshRecords()
    {
        LoadRecords();
    }

    private void FilterRecords()
    {
        IEnumerable<RentalRecord> filtered = _allRecords;
        var companyData = App.CompanyManager?.CompanyData;

        // Apply search filter
        if (!string.IsNullOrWhiteSpace(SearchQuery))
        {
            filtered = filtered
                .RankBySearch(SearchQuery, r =>
                {
                    var itemName = RentalBookings.ItemNames(companyData, r);
                    var customer = companyData?.GetCustomer(r.CustomerId);
                    return [r.Id, itemName, customer?.Name];
                })
                .ToList();
        }

        if (Enum.TryParse<RentalStatus>(FilterStatus, out var status))
            filtered = filtered.Where(r => r.Status == status);

        if (!string.IsNullOrEmpty(FilterCustomerId))
            filtered = filtered.Where(r => r.CustomerId == FilterCustomerId);

        if (!string.IsNullOrEmpty(FilterItemId))
            filtered = filtered.Where(r => r.EffectiveLineItems().Any(li => li.RentalItemId == FilterItemId));

        // Apply date filters
        if (FilterStartDateFrom.HasValue)
        {
            filtered = filtered.Where(r => r.StartDate.Date >= FilterStartDateFrom.Value.Date);
        }
        if (FilterStartDateTo.HasValue)
        {
            filtered = filtered.Where(r => r.StartDate.Date <= FilterStartDateTo.Value.Date);
        }
        if (FilterDueDateFrom.HasValue)
        {
            filtered = filtered.Where(r => r.DueDate.Date >= FilterDueDateFrom.Value.Date);
        }
        if (FilterDueDateTo.HasValue)
        {
            filtered = filtered.Where(r => r.DueDate.Date <= FilterDueDateTo.Value.Date);
        }

        var displayItems = filtered.Select(record =>
        {
            var customer = companyData?.GetCustomer(record.CustomerId);
            var accountant = !string.IsNullOrEmpty(record.AccountantId)
                ? companyData?.GetAccountant(record.AccountantId)
                : null;
            var settledByInvoice = companyData != null
                && RentalBookings.SettledByInvoice(companyData, record);
            var depositRefundPending = RentalBookings.DepositRefundPending(companyData, record);
            var rentalRevenue = companyData?.Revenues.FirstOrDefault(r => r.Id == record.RevenueId);

            return new RentalRecordDisplayItem
            {
                Id = record.Id,
                LockedTooltip = rentalRevenue != null ? FiledPeriodText.Tooltip(companyData, rentalRevenue.Date) : null,
                AccountantName = accountant?.Name ?? "System",
                ItemName = RentalBookings.ItemNames(companyData, record),
                ItemCount = record.EffectiveLineItems().Count,
                ItemId = record.RentalItemId,
                CustomerName = customer?.Name ?? "Unknown Customer",
                CustomerId = record.CustomerId,
                Quantity = record.Quantity,
                RateType = record.RateType.ToString(),
                RateAmount = record.RateAmount,
                SecurityDeposit = record.SecurityDeposit,
                StartDate = record.StartDate,
                DueDate = record.DueDate,
                ReturnDate = record.ReturnDate,
                Status = record.Status.ToString(),
                TotalCost = record.TotalCost ?? 0,
                DaysOverdue = record.EffectiveDaysOverdue,
                IsActive = RentalBookings.HoldsStock(record),
                IsReserved = record.Status == RentalStatus.Reserved,
                Paid = record.Paid || settledByInvoice,
                SettledByInvoice = settledByInvoice,
                DepositRefundPending = depositRefundPending,
                HasInvoices = record.HasInvoices,
                HasUnbilledCharges = companyData != null && RentalBookings.Unbilled(companyData, record) > 0,
                InvoiceId = record.InvoiceIds.FirstOrDefault() ?? string.Empty,
                IsHighlighted = record.Id == HighlightTransactionId
            };
        }).ToList();

        // Apply sorting (only if not searching, since search has its own relevance sorting)
        if (string.IsNullOrWhiteSpace(SearchQuery) || SortDirection != SortDirection.None)
        {
            displayItems = displayItems.ApplySort(
                SortColumn,
                SortDirection,
                new Dictionary<string, Func<RentalRecordDisplayItem, object?>>
                {
                    ["Id"] = r => r.Id,
                    ["Item"] = r => r.ItemName,
                    ["Customer"] = r => r.CustomerName,
                    ["Quantity"] = r => r.Quantity,
                    ["Rate"] = r => r.RateAmount,
                    ["StartDate"] = r => r.StartDate,
                    ["DueDate"] = r => r.DueDate,
                    ["Status"] = r => r.Status,
                    ["Total"] = r => r.TotalCost,
                    ["Deposit"] = r => r.SecurityDeposit,
                    ["Paid"] = r => r.Paid,
                    ["Invoice"] = r => r.InvoiceId
                },
                r => r.StartDate);
        }

        // Navigate to highlighted item if set (from dashboard click)
        NavigateToHighlightedItem(displayItems, x => x.Id);

        var pagedRecords = Paginate(displayItems, "record");

        Records.ReplaceAll(pagedRecords);
    }

    #endregion

    #region Modal Commands

    [RelayCommand]
    private void OpenAddModal()
    {
        App.RentalRecordsModalsViewModel?.OpenAddModal();
    }

    [RelayCommand]
    private void OpenEditModal(RentalRecordDisplayItem? record)
    {
        App.RentalRecordsModalsViewModel?.OpenEditModal(record);
    }

    [RelayCommand]
    private void OpenDeleteConfirm(RentalRecordDisplayItem? record)
    {
        App.RentalRecordsModalsViewModel?.OpenDeleteConfirm(record);
    }

    [RelayCommand]
    private void OpenFilterModal()
    {
        App.RentalRecordsModalsViewModel?.OpenFilterModal();
    }

    [RelayCommand]
    private void OpenReturnModal(RentalRecordDisplayItem? record)
    {
        App.RentalRecordsModalsViewModel?.OpenReturnModal(record);
    }

    [RelayCommand]
    private void OpenViewModal(RentalRecordDisplayItem? record)
    {
        App.RentalRecordsModalsViewModel?.OpenViewModal(record);
    }

    [RelayCommand]
    private void ViewInvoice(string? invoiceId)
    {
        if (string.IsNullOrEmpty(invoiceId)) return;
        App.InvoiceModalsViewModel?.OpenViewInvoice(invoiceId);
    }

    [RelayCommand]
    private void GenerateInvoice(RentalRecordDisplayItem? record)
    {
        if (record == null) return;
        App.InvoiceModalsViewModel?.OpenCreateFromRental(record.Id);
    }

    [RelayCommand]
    private void RefundDeposit(RentalRecordDisplayItem? record)
    {
        App.RentalRecordsModalsViewModel?.RefundDeposit(record);
    }

    [RelayCommand]
    private void MarkAsPaid(RentalRecordDisplayItem? record)
    {
        App.RentalRecordsModalsViewModel?.MarkAsPaid(record);
    }

    [RelayCommand]
    private void MarkAsUnpaid(RentalRecordDisplayItem? record)
    {
        App.RentalRecordsModalsViewModel?.MarkAsUnpaid(record);
    }

    [RelayCommand]
    private void CheckOut(RentalRecordDisplayItem? record)
    {
        App.RentalRecordsModalsViewModel?.CheckOut(record);
    }

    [RelayCommand]
    private void CancelReservation(RentalRecordDisplayItem? record)
    {
        App.RentalRecordsModalsViewModel?.CancelReservation(record);
    }

    #endregion
}

/// <summary>
/// Display model for rental records in the UI.
/// </summary>
public partial class RentalRecordDisplayItem : ObservableObject
{
    [ObservableProperty]
    private string _id = string.Empty;

    [ObservableProperty]
    private string _accountantName = string.Empty;

    [ObservableProperty]
    private string _itemName = string.Empty;

    [ObservableProperty]
    private string _itemId = string.Empty;

    [ObservableProperty]
    private int _itemCount = 1;

    [ObservableProperty]
    private string _customerName = string.Empty;

    [ObservableProperty]
    private string _customerId = string.Empty;

    [ObservableProperty]
    private int _quantity;

    [ObservableProperty]
    private string _rateType = "Daily";

    [ObservableProperty]
    private decimal _rateAmount;

    [ObservableProperty]
    private decimal _securityDeposit;

    [ObservableProperty]
    private DateTime _startDate;

    [ObservableProperty]
    private DateTime _dueDate;

    [ObservableProperty]
    private DateTime? _returnDate;

    [ObservableProperty]
    private string _status = "Active";

    [ObservableProperty]
    private decimal _totalCost;

    [ObservableProperty]
    private int _daysOverdue;

    [ObservableProperty]
    private bool _isActive;

    [ObservableProperty]
    private bool _isReserved;

    [ObservableProperty]
    private bool _paid;

    [ObservableProperty]
    private bool _hasInvoices;

    [ObservableProperty]
    private string _invoiceId = string.Empty;

    [ObservableProperty]
    private bool _isHighlighted;

    /// <summary>Paid because every invoice raised for it is paid, rather than by hand.</summary>
    public bool SettledByInvoice { get; init; }

    /// <summary>The return recorded a deposit refund that has not reached the payments ledger.</summary>
    public bool DepositRefundPending { get; init; }

    /// <summary>Returned with charges its invoices don't bill yet, such as late days or extra charges.</summary>
    public bool HasUnbilledCharges { get; init; }

    public bool HasInvoiceId => !string.IsNullOrEmpty(InvoiceId);

    public string StartDateFormatted => StartDate.ToString(Core.Data.DateFormats.Short);
    public string DueDateFormatted => DueDate.ToString(Core.Data.DateFormats.Short);
    public string RateFormatted => ItemCount > 1 ? "{0} items".TranslateFormat(ItemCount) : $"{CurrencyService.Format(RateAmount)}/{RateType}";
    public string TotalCostFormatted => CurrencyService.Format(TotalCost);
    public string DepositFormatted => CurrencyService.Format(SecurityDeposit);
    public string DaysOverdueText => DaysOverdue > 0 ? $"{DaysOverdue} days" : "-";
    public bool CanGenerateInvoice => Status != nameof(RentalStatus.Cancelled) && (HasInvoices ? HasUnbilledCharges : !Paid);
    public bool CanMarkAsPaid => !Paid && !HasInvoices && !IsActive && !IsReserved && Status != nameof(RentalStatus.Cancelled);
    public bool CanRefundDeposit => DepositRefundPending;
    public bool CanEdit => IsActive || IsReserved;
    // Marking it unpaid by hand would do nothing when an invoice is what paid it: the
    // rental's own flag is already false. Unpay the invoice instead.
    public bool CanMarkAsUnpaid => Paid && !SettledByInvoice;

    /// <summary>Why a filed return keeps this rental's revenue from being removed, or null when it isn't in one.</summary>
    public string? LockedTooltip { get; init; }

    public bool IsLocked => LockedTooltip != null;

    public string DeleteTip => LockedTooltip ?? "Delete".Translate();
    public string UnpaidTip => LockedTooltip ?? "Mark as Unpaid".Translate();
}
