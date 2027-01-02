using System.Collections.ObjectModel;
using ArgoBooks.Controls;
using ArgoBooks.Controls.ColumnWidths;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Utilities;
using ArgoBooks.ViewModels.Dashboard;
using ArgoBooks.Helpers;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>
/// ViewModel for the Revenue page displaying revenue transactions.
/// </summary>
public partial class RevenuePageViewModel : SortablePageViewModelBase
{
    [ObservableProperty]
    private bool _hasPremium;

    #region Statistics

    [ObservableProperty]
    private string _totalMonthlyRevenue = "$0.00";

    [ObservableProperty]
    private int _salesCount;

    [ObservableProperty]
    private int _uniqueCustomers;

    [ObservableProperty]
    private int _returnsCount;

    #endregion

    #region Search and Filter

    [ObservableProperty]
    private string? _searchQuery;

    partial void OnSearchQueryChanged(string? value)
        => DebounceSearch(() =>
        {
            CurrentPage = 1;
            FilterRevenue();
        });

    [ObservableProperty]
    private string _filterStatus = "All";

    [ObservableProperty]
    private string? _filterCustomerId;

    [ObservableProperty]
    private string? _filterCategoryId;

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

    #endregion

    #region Column Visibility

    /// <summary>
    /// Column widths manager for the table (shared across page navigations).
    /// </summary>
    public RevenueTableColumnWidths ColumnWidths => App.RevenueColumnWidths;

    [ObservableProperty]
    private double _columnMenuX;

    [ObservableProperty]
    private double _columnMenuY;

    private static readonly ColumnVisibilityDefaults ColumnDefaults = new("Revenue", new Dictionary<string, bool>
    {
        ["Id"] = true,
        ["Accountant"] = false,
        ["Customer"] = true,
        ["Product"] = true,
        ["Date"] = true,
        ["Quantity"] = false,
        ["Amount"] = false,
        ["Tax"] = false,
        ["Shipping"] = false,
        ["Discount"] = false,
        ["Total"] = true,
        ["Status"] = true,
        ["Receipt"] = true,
        ["Invoice"] = true,
    });

    protected override ColumnVisibilityDefaults ColumnVisibility => ColumnDefaults;

    [ObservableProperty]
    private bool _showIdColumn = ColumnDefaults.Load("Id");

    [ObservableProperty]
    private bool _showAccountantColumn = ColumnDefaults.Load("Accountant");

    [ObservableProperty]
    private bool _showCustomerColumn = ColumnDefaults.Load("Customer");

    [ObservableProperty]
    private bool _showProductColumn = ColumnDefaults.Load("Product");

    [ObservableProperty]
    private bool _showDateColumn = ColumnDefaults.Load("Date");

    [ObservableProperty]
    private bool _showQuantityColumn = ColumnDefaults.Load("Quantity");

    [ObservableProperty]
    private bool _showAmountColumn = ColumnDefaults.Load("Amount");

    [ObservableProperty]
    private bool _showTaxColumn = ColumnDefaults.Load("Tax");

    [ObservableProperty]
    private bool _showShippingColumn = ColumnDefaults.Load("Shipping");

    [ObservableProperty]
    private bool _showDiscountColumn = ColumnDefaults.Load("Discount");

    [ObservableProperty]
    private bool _showTotalColumn = ColumnDefaults.Load("Total");

    [ObservableProperty]
    private bool _showStatusColumn = ColumnDefaults.Load("Status");

    [ObservableProperty]
    private bool _showReceiptColumn = ColumnDefaults.Load("Receipt");

    [ObservableProperty]
    private bool _showInvoiceColumn = ColumnDefaults.Load("Invoice");

    #endregion

    #region Revenue Collection

    private readonly List<Revenue> _allRevenue = [];

    public BatchObservableCollection<RevenueDisplayItem> Revenue { get; } = [];

    #endregion

    #region Pagination

    /// <inheritdoc />
    protected override void OnSortOrPageChanged() => FilterRevenue();

    #endregion

    #region Constructor

        [ObservableProperty]
    private int _selectedTabIndex;

    public bool IsRecurringTab => SelectedTabIndex == 1;

    partial void OnSelectedTabIndexChanged(int value) => OnPropertyChanged(nameof(IsRecurringTab));

    /// <summary>Schedules for this side only, shown on the Recurring tab.</summary>
    public RecurringSchedulesViewModel RecurringSchedules { get; } = new(CategoryType.Revenue);

    [ObservableProperty]
    private int _generatedBannerCount;

    [ObservableProperty]
    private bool _hasGeneratedBanner;

    /// <summary>StringFormat cannot pluralise, so the whole sentence is built here.</summary>
    public string GeneratedBannerText => GeneratedBannerCount == 1
        ? "1 entry was generated from your recurring schedules and needs review.".Translate()
        : "{0} entries were generated from your recurring schedules and need review.".TranslateFormat(GeneratedBannerCount);

    partial void OnGeneratedBannerCountChanged(int value) => OnPropertyChanged(nameof(GeneratedBannerText));

    /// <summary>
    /// Subscribes for the live case and reads any pending count for the common case where
    /// generation ran on company open, before this page existed.
    /// </summary>
    /// <summary>
    /// The banner is derived from the data rather than tracked alongside it, so an undo of an
    /// accept brings it back without every caller having to remember to.
    /// </summary>
    private void RefreshReviewBanner()
    {
        var data = App.CompanyManager?.CompanyData;
        GeneratedBannerCount = data?.Revenues.Count(e => e.NeedsReview) ?? 0;
        HasGeneratedBanner = GeneratedBannerCount > 0;
    }

    private void WireRecurringBanner()
    {
        RecurringTransactionService.RevenuesGenerated += OnRecurringGenerated;
        RefreshReviewBanner();
    }

    private void OnRecurringGenerated(int count)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            RefreshReviewBanner();
            LoadRevenue();
        });
    }

    [RelayCommand]
    private void AcceptGenerated(RevenueDisplayItem? item)
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null || item == null) return;

        var entry = data.Revenues.FirstOrDefault(e => e.Id == item.Id);
        if (entry == null || !entry.NeedsReview) return;

        entry.NeedsReview = false;
        item.NeedsReview = false;

        HistoryFields.Note(HistoryFields.OneChange("Needs review", "Yes", "No"));
        App.UndoRedoManager.RecordAction(new DelegateAction(
            $"Accept {entry.Id}",
            () => { entry.NeedsReview = true; item.NeedsReview = true; },
            () => { entry.NeedsReview = false; item.NeedsReview = false; }));

        RefreshReviewBanner();
        App.CompanyManager?.MarkAsChanged();
    }

    [RelayCommand]
    private void MarkReviewed()
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null) return;

        var accepted = data.Revenues.Where(e => e.NeedsReview).ToList();
        if (accepted.Count == 0) return;

        foreach (var entry in accepted)
            entry.NeedsReview = false;

        HistoryFields.Note(HistoryFields.ForEach(accepted.Select(e => (e.Id, HistoryFields.OneChange("Needs review", "Yes", "No")))));
        App.UndoRedoManager.RecordAction(new DelegateAction(
            $"Accept {accepted.Count} generated entries",
            () => { foreach (var entry in accepted) entry.NeedsReview = true; },
            () => { foreach (var entry in accepted) entry.NeedsReview = false; }));

        RecurringTransactionService.ClearPendingRevenues();
        RefreshReviewBanner();
        App.CompanyManager?.MarkAsChanged();
        LoadRevenue();
    }

public RevenuePageViewModel()
    {
        WireRecurringBanner();

        // The column widths outlive the page, so a page left in select mode must not leave room for checkboxes.
        ColumnWidths.SetColumnVisibility("Select", false);
        Selection = new TableSelection(() => Revenue);
        Selection.ActiveChanged += OnSelectionActiveChanged;

        // Set default sort values for revenue
        SortColumn = "Date";
        SortDirection = SortDirection.Descending;

        LoadRevenue();

        EnableDeferredUndoRefresh(
            p => p == PageNames.Revenue,
            LoadRevenue,
            beforeCheck: RefreshReviewBanner,
            onNavigatedHere: () =>
            {
                _ = CheckStripePendingAsync();
                _ = CheckShopifyPendingAsync();
                _ = CheckSallaPendingAsync();
                _ = CheckSteamPendingAsync();
                _ = CheckArgoApiPendingAsync();
                _ = SquareFeedSchedule.RefreshBannerAsync();
            });

        // Subscribe to revenue modal events to refresh data
        if (App.RevenueModalsViewModel != null)
        {
            App.RevenueModalsViewModel.RevenueSaved += OnRevenueSaved;
            App.RevenueModalsViewModel.RevenueDeleted += OnRevenueDeleted;
            App.RevenueModalsViewModel.FiltersApplied += OnFiltersApplied;
            App.RevenueModalsViewModel.FiltersCleared += OnFiltersCleared;
        }
        if (App.ReturnsModalsViewModel != null)
        {
            App.ReturnsModalsViewModel.ReturnUndone += OnRevenueDeleted;
            App.ReturnsModalsViewModel.ReturnRecorded += OnRevenueDeleted;
        }

        // Subscribe to invoice events to refresh when invoices are generated from revenue
        if (App.InvoiceModalsViewModel != null)
        {
            App.InvoiceModalsViewModel.InvoiceSaved += OnInvoiceSaved;
        }

        // Subscribe to date format changes to refresh date display
        DateFormatService.DateFormatChanged += OnDateFormatChanged;

        // Subscribe to currency changes to refresh currency display
        CurrencyService.CurrencyChanged += OnCurrencyChanged;
    }

    private void OnDateFormatChanged(object? sender, EventArgs e) => FilterRevenue();
    private void OnCurrencyChanged(object? sender, EventArgs e)
    {
        UpdateStatistics();
        FilterRevenue();
    }

    public override void Cleanup()
    {
        base.Cleanup();
        ColumnWidths.SetColumnVisibility("Select", false);
        Selection.Detach();
        RecurringTransactionService.RevenuesGenerated -= OnRecurringGenerated;
        RecurringSchedules.Cleanup();
        if (App.RevenueModalsViewModel != null)
        {
            App.RevenueModalsViewModel.RevenueSaved -= OnRevenueSaved;
            App.RevenueModalsViewModel.RevenueDeleted -= OnRevenueDeleted;
            App.RevenueModalsViewModel.FiltersApplied -= OnFiltersApplied;
            App.RevenueModalsViewModel.FiltersCleared -= OnFiltersCleared;
        }
        if (App.ReturnsModalsViewModel != null)
        {
            App.ReturnsModalsViewModel.ReturnUndone -= OnRevenueDeleted;
            App.ReturnsModalsViewModel.ReturnRecorded -= OnRevenueDeleted;
        }
        if (App.InvoiceModalsViewModel != null)
            App.InvoiceModalsViewModel.InvoiceSaved -= OnInvoiceSaved;
        DateFormatService.DateFormatChanged -= OnDateFormatChanged;
        CurrencyService.CurrencyChanged -= OnCurrencyChanged;
    }

    private void OnRevenueSaved(object? sender, EventArgs e)
    {
        LoadRevenue();
    }

    private void OnInvoiceSaved(object? sender, EventArgs e)
    {
        LoadRevenue();
    }

    private void OnRevenueDeleted(object? sender, EventArgs e)
    {
        LoadRevenue();
    }

    private void OnFiltersApplied(object? sender, EventArgs e)
    {
        var modals = App.RevenueModalsViewModel;
        if (modals != null)
        {
            FilterStatus = modals.FilterStatus;
            FilterCustomerId = modals.FilterCustomerId;
            FilterCategoryId = modals.FilterCategoryId;
            FilterProductId = modals.FilterProductId;
            FilterAmountMin = modals.FilterAmountMin;
            FilterAmountMax = modals.FilterAmountMax;
            FilterDateFrom = modals.FilterDateFrom;
            FilterDateTo = modals.FilterDateTo;
            ActiveFilterCount = modals.ActiveFilterCount;
        }
        CurrentPage = 1;
        RefreshShowingLoading();
    }

    protected override void ClearTableFilters() => App.RevenueModalsViewModel?.ClearFiltersCommand.Execute(null);

    private void OnFiltersCleared(object? sender, EventArgs e)
    {
        ActiveFilterCount = 0;
        FilterStatus = "All";
        FilterCustomerId = null;
        FilterCategoryId = null;
        FilterProductId = null;
        FilterAmountMin = null;
        FilterAmountMax = null;
        FilterDateFrom = null;
        FilterDateTo = null;
        SearchQuery = null;
        CurrentPage = 1;
        RefreshShowingLoading();
    }

    #endregion

    #region Data Loading

    private void LoadRevenue()
    {
        _allRevenue.Clear();
        Revenue.Clear();

        var companyData = App.CompanyManager?.CompanyData;
        if (companyData?.Revenues == null)
            return;

        _allRevenue.AddRange(companyData.Revenues);
        UpdateStatistics();
        FilterRevenue();
    }

    private void UpdateStatistics()
    {
        var companyData = App.CompanyManager?.CompanyData;

        // The dashboard's Total Revenue card for This Month, so the two always match.
        var (monthStart, monthEnd) = DashboardCalculations.ThisMonth();
        TotalMonthlyRevenue = companyData != null
            ? DashboardCalculations.FormatRevenue(companyData, monthStart, monthEnd)
            : CurrencyService.Format(0m);

        SalesCount = _allRevenue.Count;

        UniqueCustomers = _allRevenue
            .Where(s => !string.IsNullOrEmpty(s.CustomerId))
            .Select(s => s.CustomerId)
            .Distinct()
            .Count();

        if (companyData?.Returns.Count > 0)
        {
            var revenueIds = new HashSet<string>(_allRevenue.Select(s => s.Id));
            ReturnsCount = companyData.Returns.Count(r => revenueIds.Contains(r.OriginalTransactionId));
        }
        else
        {
            ReturnsCount = 0;
        }
    }

    [RelayCommand]
    private void RefreshRevenue()
    {
        LoadRevenue();
    }

    private void FilterRevenue()
    {
        var companyData = App.CompanyManager?.CompanyData;

        var lostDamagedIds = new HashSet<string>(
            companyData?.LostDamaged.Select(ld => ld.InventoryItemId ?? "") ?? []);
        var returned = companyData == null ? [] : TransactionReturns.ReturnedById(companyData, _allRevenue);

        IEnumerable<Revenue> filtered = _allRevenue;

        // Apply search filter
        if (!string.IsNullOrWhiteSpace(SearchQuery))
        {
            filtered = filtered
                .RankBySearch(SearchQuery, s => [s.Id, s.Description, s.Notes, companyData?.GetCustomer(s.CustomerId ?? "")?.Name])
                .ToList();
        }

        // Refund totals and online-payment invoice ids, computed once.
        var paymentsForRefunds = companyData?.Payments ?? new List<Payment>();
        var refundedByInvoiceId = paymentsForRefunds
            .Where(p => p.IsRefund && !p.IsBadDebt && !string.IsNullOrEmpty(p.InvoiceId))
            .GroupBy(p => p.InvoiceId)
            .ToDictionary(g => g.Key, g => g.Sum(p => Math.Abs(p.Amount) * p.RevenueShare));
        var onlinePaymentInvoiceIds = paymentsForRefunds
            .Where(p => p.Source == PaymentSource.Online && !string.IsNullOrEmpty(p.InvoiceId))
            .Select(p => p.InvoiceId)
            .ToHashSet();

        // An invoice's refunds belong to the revenue created from it, not to a deposit kept on it later.
        decimal RefundedForRevenue(Revenue r) =>
            !r.IsKeptDeposit && !string.IsNullOrEmpty(r.InvoiceId) && refundedByInvoiceId.TryGetValue(r.InvoiceId, out var amt) ? amt : 0m;

        // The row shows what is left after refunds, so the amount filter compares that.
        decimal NetTotal(Revenue r) => Math.Max(0, r.Total - RefundedForRevenue(r));

        string StatusOf(Revenue r) => r.IsPendingConversion ? "Pending" : GetStatusDisplay(r, lostDamagedIds, returned, RefundedForRevenue(r));

        if (FilterStatus != "All")
        {
            filtered = filtered.Where(s => StatusOf(s) == FilterStatus);
        }

        if (!string.IsNullOrEmpty(FilterCustomerId))
        {
            filtered = filtered.Where(s => s.CustomerId == FilterCustomerId);
        }

        // Any line with the product counts, so an expense or sale of several items is found by each of them.
        if (!string.IsNullOrEmpty(FilterProductId))
        {
            filtered = filtered.Where(s => s.LineItems.Any(li => li.ProductId == FilterProductId));
        }

        // Any line whose product is in the category counts, as for the product filter above.
        if (!string.IsNullOrEmpty(FilterCategoryId))
        {
            filtered = filtered.Where(s => s.LineItems.Any(li =>
                li.ProductId != null && companyData?.GetProduct(li.ProductId)?.CategoryId == FilterCategoryId));
        }

        if (decimal.TryParse(FilterAmountMin, out var minAmount))
        {
            filtered = filtered.Where(s => NetTotal(s) >= minAmount);
        }
        if (decimal.TryParse(FilterAmountMax, out var maxAmount))
        {
            filtered = filtered.Where(s => NetTotal(s) <= maxAmount);
        }

        if (FilterDateFrom.HasValue)
        {
            filtered = filtered.Where(s => s.Date.Date >= FilterDateFrom.Value.Date);
        }
        if (FilterDateTo.HasValue)
        {
            filtered = filtered.Where(s => s.Date.Date <= FilterDateTo.Value.Date);
        }

        // Materialize filtered results
        var filteredList = filtered.ToList();

        var displayItems = filteredList.Select(revenue =>
        {
            var customer = companyData?.GetCustomer(revenue.CustomerId ?? "");
            var productId = revenue.LineItems.FirstOrDefault()?.ProductId;
            var product = productId != null ? companyData?.GetProduct(productId) : null;
            var categoryId = product?.CategoryId;
            var category = categoryId != null ? companyData?.GetCategory(categoryId) : null;
            var accountant = companyData?.GetAccountant(revenue.AccountantId ?? "");
            var netTotal = NetTotal(revenue);
            var statusDisplay = StatusOf(revenue);
            var isFromPortal = !string.IsNullOrEmpty(revenue.InvoiceId) &&
                onlinePaymentInvoiceIds.Contains(revenue.InvoiceId);
            var (productName, productMoreText) = Utilities.TransactionDisplay.ProductSummary(revenue);

            var hasReceipt = !string.IsNullOrEmpty(revenue.ReceiptId);
            var receipt = hasReceipt ? companyData?.GetReceipt(revenue.ReceiptId!) : null;
            var receiptFilePath = receipt?.OriginalFilePath ?? string.Empty;

            return new RevenueDisplayItem
            {
                Id = revenue.Id,
                NeedsReview = revenue.NeedsReview,
                IsRecurring = !string.IsNullOrEmpty(revenue.RecurringScheduleId),
                AccountantName = accountant?.Name ?? "System",
                CustomerName = customer?.Name ?? "-",
                ProductDescription = productName,
                ProductMoreText = productMoreText,
                CategoryName = category?.Name ?? "-",
                Date = revenue.Date,
                LockedTooltip = FiledPeriodText.Tooltip(companyData, revenue.Date),
                DeleteLockedTooltip = FiledPeriodText.DeleteTooltip(companyData, revenue.Id, revenue.Date),
                UndoReturnLockedTooltip = FiledPeriodText.UndoReturnTooltip(companyData, revenue.Id),
                Total = netTotal,
                TotalUSD = revenue.Total != 0 ? revenue.EffectiveTotalUSD * (netTotal / revenue.Total) : revenue.EffectiveTotalUSD,
                AmountUSD = revenue.Amount > 0 && revenue.Total > 0 ? revenue.EffectiveTotalUSD * revenue.BeforeTax(revenue.Amount) / revenue.Total : 0,
                TaxAmountUSD = revenue.TaxAmountUSD > 0 ? revenue.TaxAmountUSD : revenue.TaxAmount,
                ShippingCostUSD = revenue.EffectiveShippingCostUSD,
                DiscountUSD = revenue.DiscountUSD > 0 ? revenue.DiscountUSD : revenue.Discount,
                UnitPriceUSD = revenue.EffectiveUnitPriceUSD,
                StatusDisplay = statusDisplay,
                HasReturn = returned.ContainsKey(revenue.Id),
                HasLeft = companyData == null || (!returned.ContainsKey(revenue.Id) && !lostDamagedIds.Contains(revenue.Id))
                          || TransactionReturns.HasLeft(companyData, revenue),
                Paid = RevenueAggregator.IsCollected(revenue),
                Notes = revenue.Notes,
                CustomerId = revenue.CustomerId,
                CategoryId = categoryId,
                Amount = revenue.BeforeTax(revenue.Amount),
                TaxAmount = revenue.TaxAmount,
                TaxRate = revenue.TaxRate,
                ShippingCost = revenue.ShippingCost,
                Discount = revenue.Discount,
                Quantity = (int)revenue.Quantity,
                UnitPrice = revenue.UnitPrice,
                PaymentMethod = revenue.PaymentMethod,
                HasReceipt = hasReceipt,
                ReceiptFilePath = receiptFilePath,
                IsHighlighted = revenue.Id == HighlightTransactionId,
                InvoiceId = revenue.InvoiceId ?? string.Empty,
                IsPendingConversion = revenue.IsPendingConversion,
                OriginalCurrency = revenue.OriginalCurrency,
                IsFromPortal = isFromPortal
            };
        }).ToList();

        // Apply sorting (only if not searching, since search has its own relevance sorting)
        if (string.IsNullOrWhiteSpace(SearchQuery) || SortDirection != SortDirection.None)
        {
            displayItems = displayItems.ApplySort(
                SortColumn,
                SortDirection,
                new Dictionary<string, Func<RevenueDisplayItem, object?>>
                {
                    ["Id"] = r => r.Id,
                    ["Accountant"] = r => r.AccountantName,
                    ["Customer"] = r => r.CustomerName,
                    ["Product"] = r => r.ProductDescription,
                    ["Category"] = r => r.CategoryName,
                    ["Date"] = r => r.Date,
                    ["Total"] = r => r.Total,
                    ["Status"] = r => r.StatusDisplay,
                    ["Invoice"] = r => r.InvoiceId
                },
                r => r.Date);
        }

        // Navigate to highlighted item if set (from dashboard click)
        NavigateToHighlightedItem(displayItems, x => x.Id);

        Selection.UpdateShown(displayItems.Select(d => d.Id), _allRevenue.Select(r => r.Id));

        var pagedRevenue = Paginate(displayItems, "revenue");

        // Avatars are read from disk, so only the rows on this page load theirs.
        foreach (var item in pagedRevenue)
        {
            var avatar = AvatarBitmapLoader.LoadCustomer(companyData?.GetCustomer(item.CustomerId ?? ""));
            item.CustomerAvatarBitmap = avatar;
            item.HasCustomerAvatar = avatar != null;
        }

        Revenue.ReplaceAll(pagedRevenue);
        Selection.MarkRows();
    }

    private static string GetStatusDisplay(Revenue revenue, HashSet<string> lostDamagedIds, Dictionary<string, bool> returned, decimal refundedAmount)
    {
        if (lostDamagedIds.Contains(revenue.Id)) return "Lost / Damaged";
        if (returned.TryGetValue(revenue.Id, out var all)) return all ? "Returned" : "Partial Return";
        if (refundedAmount > 0)
        {
            // Treat the revenue as fully refunded once the refund covers Total
            // (within a cent, float drift safety). Otherwise it's partial.
            return refundedAmount + 0.01m >= revenue.Total ? "Refunded" : "Partially Refunded";
        }
        if (!RevenueAggregator.IsCollected(revenue)) return "Unpaid";
        return "Completed";
    }

    #endregion

    #region Bulk Edit

    public TableSelection Selection { get; }

    public ObservableCollection<NamedOption> BulkProductOptions { get; } = [];

    public ObservableCollection<NamedOption> BulkCounterpartyOptions { get; } = [];

    [ObservableProperty]
    private NamedOption? _bulkProduct;

    [ObservableProperty]
    private NamedOption? _bulkCounterparty;

    private void OnSelectionActiveChanged(bool active)
    {
        ColumnWidths.SetColumnVisibility("Select", active);
        if (active)
            LoadBulkOptions();
    }

    private void LoadBulkOptions()
    {
        var data = App.CompanyManager?.CompanyData;
        OptionLoader.Fill(BulkCounterpartyOptions,
            OptionLoader.Customers(data).AsOptions<NamedOption>(),
            new NamedOption { Id = string.Empty, Name = "(No customer)".Translate() });

        // A product that tracks stock is left out: swapping it would move stock between products.
        BulkProductOptions.Clear();
        if (data == null) return;
        foreach (var product in data.Products.Where(p => !p.TrackInventory).OrderBy(p => p.Name))
        {
            var category = product.CategoryId != null ? data.GetCategory(product.CategoryId) : null;
            if (category?.Type == CategoryType.Expense)
                continue;
            BulkProductOptions.Add(new NamedOption { Id = product.Id, Name = product.Name });
        }
    }

    partial void OnBulkProductChanged(NamedOption? value)
    {
        if (value?.Id is not { Length: > 0 } productId || App.RevenueModalsViewModel is not { } modals) return;
        var result = modals.SetProduct(Selection.SelectedIds.ToList(), productId);
        Selection.ShowResult(result,
            result.Changed == 1
                ? "Changed the product of 1 sale to {0}.".TranslateFormat(value.Name)
                : "Changed the product of {0} sales to {1}.".TranslateFormat(result.Changed, value.Name),
            "The selected sales already had that.".Translate(), MadeElsewhereText);
        Avalonia.Threading.Dispatcher.UIThread.Post(() => BulkProduct = null);
    }

    partial void OnBulkCounterpartyChanged(NamedOption? value)
    {
        if (value == null || App.RevenueModalsViewModel is not { } modals) return;
        var counterpartyId = string.IsNullOrEmpty(value.Id) ? null : value.Id;
        var result = modals.SetCounterparty(Selection.SelectedIds.ToList(), counterpartyId);
        var text = counterpartyId == null
            ? result.Changed == 1
                ? "Removed the customer from 1 sale.".Translate()
                : "Removed the customer from {0} sales.".TranslateFormat(result.Changed)
            : result.Changed == 1
                ? "Changed the customer of 1 sale to {0}.".TranslateFormat(value.Name)
                : "Changed the customer of {0} sales to {1}.".TranslateFormat(result.Changed, value.Name);
        Selection.ShowResult(result, text, "The selected sales already had that.".Translate(), MadeElsewhereText);
        Avalonia.Threading.Dispatcher.UIThread.Post(() => BulkCounterparty = null);
    }

    [RelayCommand]
    private async Task DeleteSelected()
    {
        var count = Selection.SelectedIds.Count;
        if (count == 0 || App.RevenueModalsViewModel is not { } modals) return;

        if (!await ConfirmDeleteAsync(
                count == 1 ? "Delete Sale".Translate() : "Delete Sales".Translate(),
                count == 1
                    ? "Delete the selected sale? You can undo this.".Translate()
                    : "Delete the {0} selected sales? You can undo this.".TranslateFormat(count)))
            return;

        await modals.WaitForReceiptsAsync();
        var result = modals.DeleteMany(Selection.SelectedIds.ToList());
        Selection.ShowResult(result,
            result.Changed == 1 ? "Deleted 1 sale.".Translate() : "Deleted {0} sales.".TranslateFormat(result.Changed),
            string.Empty, MadeElsewhereText);
    }

    private static string MadeElsewhereText(int count) => "{0} made by an invoice or rental".TranslateFormat(count);

    #endregion

    #region Modal Commands

    [RelayCommand]
    private void OpenAddModal()
    {
        App.RevenueModalsViewModel?.OpenAddModal();
    }

    [RelayCommand]
    private void OpenEditModal(RevenueDisplayItem? item)
    {
        App.RevenueModalsViewModel?.OpenEditModal(item);
    }

    [RelayCommand]
    private void Duplicate(RevenueDisplayItem? item)
    {
        App.RevenueModalsViewModel?.OpenDuplicateModal(item);
    }

    [RelayCommand]
    private void OpenDeleteConfirm(RevenueDisplayItem? item)
    {
        App.RevenueModalsViewModel?.OpenDeleteConfirm(item);
    }

    [RelayCommand]
    private void MarkAsLostDamaged(RevenueDisplayItem? item)
    {
        App.RevenueModalsViewModel?.OpenMarkAsLostDamagedModal(item);
    }

    [RelayCommand]
    private void MarkSalePaid(RevenueDisplayItem? item) => App.RevenueModalsViewModel?.MarkSalePaid(item);

    [RelayCommand]
    private void MarkAsReturned(RevenueDisplayItem? item)
    {
        App.RevenueModalsViewModel?.OpenMarkAsReturnedModal(item);
    }

    [RelayCommand]
    private void UndoLostDamaged(RevenueDisplayItem? item)
    {
        App.RevenueModalsViewModel?.OpenUndoLostDamagedModal(item);
    }

    [RelayCommand]
    private void UndoReturn(RevenueDisplayItem? item)
    {
        if (item != null)
            App.ReturnsModalsViewModel?.OpenUndoLatestReturn(item.Id);
    }

    [RelayCommand]
    private void ViewInvoice(string? invoiceId)
    {
        if (string.IsNullOrEmpty(invoiceId)) return;
        App.InvoiceModalsViewModel?.OpenViewInvoice(invoiceId);
    }

    [RelayCommand]
    private void GenerateInvoice(RevenueDisplayItem? item)
    {
        if (item == null) return;
        App.InvoiceModalsViewModel?.OpenCreateFromRevenue(item.Id);
    }

    [RelayCommand]
    private void OpenFilterModal()
    {
        App.RevenueModalsViewModel?.OpenFilterModal();
    }

    #endregion

    #region Receipt Preview

    [RelayCommand]
    private void ViewReceipt(RevenueDisplayItem? item)
    {
        if (item == null || !item.HasReceipt)
            return;

        var companyData = App.CompanyManager?.CompanyData;
        var revenue = companyData?.Revenues.FirstOrDefault(s => s.Id == item.Id);
        if (revenue == null)
            return;

        var receipts = companyData!.ReceiptsFor(revenue, "Revenue");
        if (receipts.Count == 0)
            return;

        // The viewer pages between them, and renders only the one on screen.
        App.ReceiptViewerModal?.ShowReceiptSet(
            receipts.Count == 1 ? $"Receipt for {item.Id}" : $"Documents for {item.Id}", receipts);
    }

    #endregion

    #region Stripe sync banner

    [ObservableProperty]
    private bool _stripeBannerVisible;

    [ObservableProperty]
    private int _stripePendingCount;

    public string StripeBannerText => "Stripe: new revenue is ready to sync.".Translate();

    partial void OnStripePendingCountChanged(int value) => OnPropertyChanged(nameof(StripeBannerText));

    private int _lastNotifiedStripePending;

    /// <summary>
    /// Checks whether new Stripe activity is waiting to be imported and shows the Revenue-page
    /// banner if so. Called each time the user navigates to this page.
    /// Network errors are swallowed: a Stripe outage must never break loading the Revenue page.
    /// </summary>
    private async Task CheckStripePendingAsync()
    {
        var data = App.CompanyManager?.CompanyData;
        var stripe = data?.Settings.Integrations.Stripe;
        if (data == null || stripe == null || !stripe.Connected || App.SharedHttpClient == null)
            return;

        try
        {
            var svc = new StripeSyncService(new StripeApiClient(App.SharedHttpClient));
            var preview = await svc.PreviewAsync(data);
            var count = preview.Charges.Count;

            StripePendingCount = count;
            StripeBannerVisible = count > 0;

            if (count > 0 && count != _lastNotifiedStripePending)
            {
                _lastNotifiedStripePending = count;
                App.AddNotification(
                    "Stripe".Translate(),
                    "New Stripe revenue is ready to sync.".Translate(),
                    NotificationType.Info,
                    () => _ = App.OpenRevenueImportAsync(revenue => revenue.SyncFromBannerCommand));
            }
            else if (count == 0)
            {
                _lastNotifiedStripePending = 0;
            }
        }
        catch
        {
            // Stripe unreachable or key invalid: leave the banner hidden rather than
            // surface an error on a page that isn't about Stripe connectivity.
        }
    }

    /// <summary>
    /// True while a sync is running, so the banner can say so.
    ///
    /// A disabled button was the only sign anything was happening, and on a busy
    /// account the import spends fifteen seconds fetching exchange rates before it
    /// writes a single row. That reads as the app having hung.
    /// </summary>
    [ObservableProperty]
    private bool _isSyncingStripe;

    [ObservableProperty]
    private string _stripeSyncStatus = string.Empty;

    [RelayCommand]
    private async Task SyncFromBannerAsync()
    {
        var data = App.CompanyManager?.CompanyData;
        var stripe = data?.Settings.Integrations.Stripe;
        if (data == null || stripe == null || !stripe.Connected || App.SharedHttpClient == null) return;

        IsSyncingStripe = true;
        try
        {
            await IntegrationImportFlow.RunStripeAsync(data, App.SharedHttpClient, new IntegrationImportFlow.Host
            {
                SetStatus = v => StripeSyncStatus = v,
                SetBusy = busy => IsSyncingStripe = busy,
                Inform = Notify,
                AfterChange = LoadRevenue,
                AfterQueueChange = CheckStripePendingAsync
            });
        }
        finally
        {
            IsSyncingStripe = false;
            StripeSyncStatus = string.Empty;
        }
    }

    private static Task Notify(string title, string message)
    {
        App.AddNotification(title, message, NotificationType.Success);
        return Task.CompletedTask;
    }

    [RelayCommand]
    private void DismissStripeBanner() => StripeBannerVisible = false;

    #endregion

    #region Shopify sync banner

    [ObservableProperty]
    private bool _shopifyBannerVisible;

    [ObservableProperty]
    private string _shopifyBannerText = string.Empty;

    /// <summary>Checks what the store has waiting and shows the banner when there is any; a store that can't be reached leaves the banner as it was.</summary>
    private async Task CheckShopifyPendingAsync()
    {
        var data = App.CompanyManager?.CompanyData;
        var counts = await ShopifyPendingNotice.CheckCountsAsync(data, App.SharedHttpClient);
        if (counts == null)
        {
            if (data?.Settings.Integrations.Shopify.Connected != true)
                ShopifyBannerVisible = false;
            return;
        }

        ShopifyBannerText = ArgoBooks.Services.ShopifyBannerText.For(counts.Orders, counts.Refunds, counts.Payouts);
        ShopifyBannerVisible = counts.Orders + counts.Refunds + counts.Payouts > 0;
    }

    /// <summary>Runs the same store check the page runs when it is opened, for a link that lands while the page is already showing.</summary>
    public Task CheckShopifyPendingNowAsync() => CheckShopifyPendingAsync();

    [ObservableProperty]
    private bool _isSyncingShopify;

    [ObservableProperty]
    private string _shopifySyncStatus = string.Empty;

    [RelayCommand]
    private async Task SyncShopifyFromBannerAsync()
    {
        var data = App.CompanyManager?.CompanyData;
        var shopify = data?.Settings.Integrations.Shopify;
        if (data == null || shopify is not { Connected: true } || App.SharedHttpClient == null) return;

        IsSyncingShopify = true;
        try
        {
            await IntegrationImportFlow.RunShopifyAsync(data, App.SharedHttpClient, new IntegrationImportFlow.Host
            {
                SetStatus = v => ShopifySyncStatus = v,
                SetBusy = busy => IsSyncingShopify = busy,
                Inform = Notify,
                AfterChange = LoadRevenue,
                AfterQueueChange = RefreshShopifyQueueAsync
            });
        }
        finally
        {
            IsSyncingShopify = false;
            ShopifySyncStatus = string.Empty;
            // An ended connection is reconnected from Settings, so the banner has nothing more to offer.
            if (!shopify.Connected)
                ShopifyBannerVisible = false;
        }
    }

    /// <summary>Re-reads what waits, announcing the count again even if it matches the last one, since after an undo it returns to what it was before the import.</summary>
    private Task RefreshShopifyQueueAsync()
    {
        ShopifyPendingNotice.Forget();
        return CheckShopifyPendingAsync();
    }

    [RelayCommand]
    private void DismissShopifyBanner() => ShopifyBannerVisible = false;

    #endregion

    #region Square sync banner

    [ObservableProperty]
    private bool _squareBannerVisible;

    [ObservableProperty]
    private string _squareBannerText = string.Empty;

    /// <summary>Says what Square has waiting, or hides the banner when there is nothing.</summary>
    public void ShowSquareBanner(int days, int payouts)
    {
        SquareBannerVisible = days + payouts > 0;
        SquareBannerText = payouts == 0
            ? "Square has {0} ready to bring in.".TranslateFormat(days == 1 ? "1 day of sales".Translate() : "{0} days of sales".TranslateFormat(days))
            : "Square has {0} and {1} ready to bring in.".TranslateFormat(
                days == 1 ? "1 day of sales".Translate() : "{0} days of sales".TranslateFormat(days),
                payouts == 1 ? "1 payout".Translate() : "{0} payouts".TranslateFormat(payouts));
    }

    [ObservableProperty]
    private bool _isSyncingSquare;

    [ObservableProperty]
    private string _squareSyncStatus = string.Empty;

    [RelayCommand]
    private async Task ReviewSquareFromBannerAsync()
    {
        var data = App.CompanyManager?.CompanyData;
        if (!FeedsRelease.Ready || IsSyncingSquare || data == null || !data.Settings.Integrations.Square.Connected || App.SharedHttpClient is not { } http)
            return;

        IsSyncingSquare = true;
        try
        {
            await IntegrationImportFlow.RunSquareAsync(data, new FeedApiClient(http), new IntegrationImportFlow.Host
            {
                SetStatus = v => SquareSyncStatus = v,
                SetBusy = busy => IsSyncingSquare = busy,
                Inform = Notify,
                AfterChange = LoadRevenue
            }, SquareFeedSchedule.Kept(data));
        }
        finally
        {
            IsSyncingSquare = false;
            SquareSyncStatus = string.Empty;
        }
    }

    [RelayCommand]
    private void DismissSquareBanner() => SquareBannerVisible = false;

    #endregion

    #region Steam sync banner

    [ObservableProperty]
    private bool _steamBannerVisible;

    [ObservableProperty]
    private int _steamPendingCount;

    public string SteamBannerText => "Steam: new sales are ready to sync.".Translate();

    private int _lastNotifiedSteamPending;

    /// <summary>Checks whether Steam has changed days waiting and shows the banner if so; a Steam that can't be reached leaves the banner as it was.</summary>
    private async Task CheckSteamPendingAsync()
    {
        var data = App.CompanyManager?.CompanyData;
        var count = await SteamPendingCheck.CountAsync(data, App.SharedHttpClient);
        if (count == null)
        {
            if (data?.Settings.Integrations.Steam.Connected != true)
                SteamBannerVisible = false;
            return;
        }

        SteamPendingCount = count.Value;
        SteamBannerVisible = count > 0;

        if (count > 0 && count != _lastNotifiedSteamPending)
        {
            _lastNotifiedSteamPending = count.Value;
            App.AddNotification(
                "Steam".Translate(),
                "New Steam sales are ready to sync.".Translate(),
                NotificationType.Info,
                () => _ = App.OpenRevenueImportAsync(revenue => revenue.SyncSteamFromBannerCommand));
        }
        else if (count == 0)
        {
            _lastNotifiedSteamPending = 0;
        }
    }

    [ObservableProperty]
    private bool _isSyncingSteam;

    [ObservableProperty]
    private string _steamSyncStatus = string.Empty;

    [RelayCommand]
    private async Task SyncSteamFromBannerAsync()
    {
        var data = App.CompanyManager?.CompanyData;
        var steam = data?.Settings.Integrations.Steam;
        if (data == null || steam is not { Connected: true } || App.SharedHttpClient == null) return;

        IsSyncingSteam = true;
        try
        {
            await IntegrationImportFlow.RunSteamAsync(data, App.SharedHttpClient, new IntegrationImportFlow.Host
            {
                SetStatus = v => SteamSyncStatus = v,
                SetBusy = busy => IsSyncingSteam = busy,
                Inform = Notify,
                AfterChange = LoadRevenue,
                AfterQueueChange = CheckSteamPendingAsync
            });
        }
        finally
        {
            IsSyncingSteam = false;
            SteamSyncStatus = string.Empty;
        }
    }

    [RelayCommand]
    private void DismissSteamBanner() => SteamBannerVisible = false;

    #endregion

    #region Argo Books API sync banner

    [ObservableProperty]
    private bool _argoApiBannerVisible;

    [ObservableProperty]
    private int _argoApiPendingCount;

    public string ArgoApiBannerText =>
        ArgoApiPendingCount == 1
            ? "Argo Books API: 1 item is waiting to be imported.".Translate()
            : "Argo Books API: {0} items are waiting to be imported.".TranslateFormat(ArgoApiPendingCount);

    partial void OnArgoApiPendingCountChanged(int value) => OnPropertyChanged(nameof(ArgoApiBannerText));

    /// <summary>
    /// Checks whether a connected app has sent anything that is still waiting, and shows the
    /// Revenue-page banner if so. Called on every navigation here. A server the merchant does not
    /// control being briefly unreachable leaves the banner as it was and never stops the page loading.
    /// </summary>
    private async Task CheckArgoApiPendingAsync()
    {
        var count = await ArgoApiPendingNotice.CheckAsync(App.CompanyManager?.CompanyData, App.SharedHttpClient);
        if (count == null)
            return;

        ArgoApiPendingCount = count.Value;
        ArgoApiBannerVisible = count > 0;
    }

    [ObservableProperty]
    private bool _isSyncingArgoApi;

    [ObservableProperty]
    private string _argoApiSyncStatus = string.Empty;

    [RelayCommand]
    private async Task SyncArgoApiFromBannerAsync()
    {
        var data = App.CompanyManager?.CompanyData;
        var api = data?.Settings.Integrations.ArgoApi;
        if (data == null || api == null || !api.Enabled || App.SharedHttpClient == null) return;

        IsSyncingArgoApi = true;
        try
        {
            await IntegrationImportFlow.RunArgoApiAsync(data, App.SharedHttpClient, new IntegrationImportFlow.Host
            {
                SetStatus = v => ArgoApiSyncStatus = v,
                SetBusy = busy => IsSyncingArgoApi = busy,
                Inform = Notify,
                AfterChange = LoadRevenue,
                AfterQueueChange = RefreshArgoApiQueueAsync
            });
        }
        finally
        {
            IsSyncingArgoApi = false;
            ArgoApiSyncStatus = string.Empty;
        }
    }

    /// <summary>
    /// Re-reads the queue so the banner reflects it, announcing the count again even if it matches
    /// the last one, since after an undo it returns to what it was before the import.
    /// </summary>
    private Task RefreshArgoApiQueueAsync()
    {
        ArgoApiPendingNotice.Forget();
        return CheckArgoApiPendingAsync();
    }

    [RelayCommand]
    private void DismissArgoApiBanner() => ArgoApiBannerVisible = false;

    #endregion
}

/// <summary>
/// Display model for revenue/sales in the UI.
/// </summary>
public partial class RevenueDisplayItem : ObservableObject, ISelectableRow
{
    /// <summary>Ticked in select mode.</summary>
    [ObservableProperty]
    private bool _isSelected;

    /// <summary>Set on entries a recurring schedule produced, until the user accepts them.</summary>
    [ObservableProperty]
    private bool _needsReview;

    /// <summary>Stays true after the entry is accepted, so its origin is still visible.</summary>
    [ObservableProperty]
    private bool _isRecurring;

    [ObservableProperty]
    private string _id = string.Empty;

    [ObservableProperty]
    private string _accountantName = string.Empty;

    [ObservableProperty]
    private string _customerName = string.Empty;

    [ObservableProperty]
    private string _productDescription = string.Empty;

    [ObservableProperty]
    private string _productMoreText = string.Empty;

    [ObservableProperty]
    private string _categoryName = string.Empty;

    [ObservableProperty]
    private DateTime _date;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTotalAsPaid))]
    private decimal _total;

    [ObservableProperty]
    private decimal _totalUSD;

    [ObservableProperty]
    private decimal _amountUSD;

    [ObservableProperty]
    private decimal _taxAmountUSD;

    [ObservableProperty]
    private decimal _shippingCostUSD;

    [ObservableProperty]
    private decimal _discountUSD;

    [ObservableProperty]
    private decimal _unitPriceUSD;

    [ObservableProperty]
    private string _statusDisplay = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTotalAsPaid))]
    private bool _paid;

    /// <summary>
    /// Whether the Total column should render in the success/paid color.
    /// False when a fully-refunded revenue has netted to zero, at that
    /// point the row is "paid" historically but there's nothing left to
    /// celebrate, and the green styling reads as a balance still owed.
    /// </summary>
    public bool ShowTotalAsPaid => Paid && Total > 0;

    [ObservableProperty]
    private string _notes = string.Empty;

    [ObservableProperty]
    private string? _customerId;

    [ObservableProperty]
    private string? _categoryId;

    [ObservableProperty]
    private decimal _amount;

    [ObservableProperty]
    private decimal _taxAmount;

    [ObservableProperty]
    private decimal _taxRate;

    [ObservableProperty]
    private decimal _shippingCost;

    [ObservableProperty]
    private decimal _discount;

    [ObservableProperty]
    private int _quantity;

    [ObservableProperty]
    private decimal _unitPrice;

    [ObservableProperty]
    private PaymentMethod _paymentMethod;

    [ObservableProperty]
    private bool _isPendingConversion;

    [ObservableProperty]
    private string _originalCurrency = "USD";

    [ObservableProperty]
    private Bitmap? _customerAvatarBitmap;

    [ObservableProperty]
    private bool _hasCustomerAvatar;

    public string DateFormatted => DateFormatService.Format(Date);
    public string TotalFormatted => IsPendingConversion
        ? CurrencyService.Format(Total)
        : CurrencyService.FormatWithOriginal(Total, OriginalCurrency, TotalUSD, Date);
    public string AmountFormatted => IsPendingConversion
        ? CurrencyService.Format(Amount)
        : CurrencyService.FormatWithOriginal(Amount, OriginalCurrency, AmountUSD, Date);
    public string TaxAmountFormatted => IsPendingConversion
        ? CurrencyService.Format(TaxAmount)
        : CurrencyService.FormatWithOriginal(TaxAmount, OriginalCurrency, TaxAmountUSD, Date);
    public string TaxRateFormatted => $"{TaxRate:N1}%";
    public string ShippingCostFormatted => IsPendingConversion
        ? CurrencyService.Format(ShippingCost)
        : CurrencyService.FormatWithOriginal(ShippingCost, OriginalCurrency, ShippingCostUSD, Date);
    public string DiscountFormatted => IsPendingConversion
        ? $"-{CurrencyService.Format(Discount)}"
        : $"-{CurrencyService.FormatWithOriginal(Discount, OriginalCurrency, DiscountUSD, Date)}";
    public string UnitPriceFormatted => IsPendingConversion
        ? CurrencyService.Format(UnitPrice)
        : CurrencyService.FormatWithOriginal(UnitPrice, OriginalCurrency, UnitPriceUSD, Date);

    /// <summary>Friendly explanation for the info tooltip next to the "Pending" status badge.</summary>
    public string PendingConversionHint => CurrencyService.BuildPendingConversionHint(Total, OriginalCurrency, Date);

    // "-" stands in for a missing customer.
    public string CustomerInitials => CustomerName == "-" ? "?" : InitialsHelper.From(CustomerName);

    public bool IsReturned => StatusDisplay == "Returned";
    public bool IsPartialReturn => StatusDisplay == "Partial Return";
    public bool IsLostDamaged => StatusDisplay == "Lost / Damaged";
    public bool IsRefunded => StatusDisplay == "Refunded" || StatusDisplay == "Partially Refunded";

    /// <summary>Whether the sale has a return, which its status doesn't show once some of it is lost.</summary>
    public bool HasReturn { get; init; }

    /// <summary>Whether some of it is neither returned nor lost yet, so more of it can be returned or marked lost.</summary>
    public bool HasLeft { get; init; } = true;

    // Hide Lost/Returned controls for refunded rows, refund is its own
    // terminal state and shouldn't be intermixed with returns/loss tracking.
    public bool CanMarkAsReturned => HasLeft && !IsRefunded;
    public bool CanMarkAsLostDamaged => HasLeft && !IsRefunded;

    /// <summary>A sale with a return keeps its lines as they were, since the return points at them.</summary>
    public bool CanEdit => !IsFromPortal && !HasReturn;

    /// <summary>Why a filed return keeps this row from changing, or null when its date is not in one.</summary>
    public string? LockedTooltip { get; init; }

    public bool IsLocked => LockedTooltip != null;

    // Edit and Delete give the filed-return reason while the row is locked.
    public string EditTip => LockedTooltip ?? "Edit".Translate();
    /// <summary>Why a filed return keeps this row from being deleted, which includes the refund of one of its returns.</summary>
    public string? DeleteLockedTooltip { get; init; }

    public bool IsDeleteLocked => DeleteLockedTooltip != null;

    public string DeleteTip => DeleteLockedTooltip ?? "Delete".Translate();
    /// <summary>Why a filed refund keeps the latest return from being undone, or null when its refund is in an open period.</summary>
    public string? UndoReturnLockedTooltip { get; init; }

    public bool IsUndoReturnLocked => UndoReturnLockedTooltip != null;

    public string UndoReturnTip => UndoReturnLockedTooltip ?? "Undo Return".Translate();

    /// <summary>An unpaid sale with a return and no invoice, which can't be edited, is marked paid from its row.</summary>
    public bool CanMarkPaid => HasReturn && !Paid && !HasInvoiceId;

    // Revenue rows generated by a portal payment must not be hand-edited or they'll drift from the server-of-record. Edit button is hidden when this is true.
    [ObservableProperty]
    private bool _isFromPortal;

    [ObservableProperty]
    private bool _hasReceipt;

    [ObservableProperty]
    private string _receiptFilePath = string.Empty;

    [ObservableProperty]
    private bool _isHighlighted;

    [ObservableProperty]
    private string _invoiceId = string.Empty;

    public bool HasInvoiceId => !string.IsNullOrEmpty(InvoiceId);
    public bool CanGenerateInvoice => !Paid && !HasInvoiceId;

    // Receipt-column glyphs: invoice-backed revenues will never have a paper receipt (the invoice IS the receipt).
    public bool ShowReceiptDash => !HasReceipt && HasInvoiceId;
    public bool ShowReceiptX => !HasReceipt && !HasInvoiceId;
}
