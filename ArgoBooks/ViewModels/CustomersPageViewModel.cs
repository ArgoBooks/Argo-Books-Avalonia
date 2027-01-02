using System.Globalization;
using ArgoBooks.Controls;
using ArgoBooks.Controls.ColumnWidths;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Helpers;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Rentals;
using ArgoBooks.Core.Services;
using ArgoBooks.Services;
using ArgoBooks.Utilities;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>
/// ViewModel for the Customers page.
/// </summary>
public partial class CustomersPageViewModel : SortablePageViewModelBase
{
    #region Statistics

    [ObservableProperty]
    private int _totalCustomers;

    [ObservableProperty]
    private int _activeCustomers;

    [ObservableProperty]
    private int _newThisMonth;

    #endregion

    #region Table Column Widths

    /// <summary>
    /// Column widths manager for the table (shared across page navigations).
    /// </summary>
    public CustomersTableColumnWidths ColumnWidths => App.CustomersColumnWidths;

    #endregion

    #region Column Visibility

    private static readonly ColumnVisibilityDefaults ColumnDefaults = new("Customers", new Dictionary<string, bool>
    {
        ["Customer"] = true,
        ["Email"] = true,
        ["Phone"] = true,
        ["Address"] = true,
        ["Country"] = true,
    });

    protected override ColumnVisibilityDefaults ColumnVisibility => ColumnDefaults;

    [ObservableProperty]
    private bool _showCustomerColumn = ColumnDefaults.Load("Customer");

    [ObservableProperty]
    private bool _showEmailColumn = ColumnDefaults.Load("Email");

    [ObservableProperty]
    private bool _showPhoneColumn = ColumnDefaults.Load("Phone");

    [ObservableProperty]
    private bool _showAddressColumn = ColumnDefaults.Load("Address");

    [ObservableProperty]
    private bool _showCountryColumn = ColumnDefaults.Load("Country");

    #endregion

    #region Search and Filter

    [ObservableProperty]
    private string? _searchQuery;

    partial void OnSearchQueryChanged(string? value)
        => DebounceSearch(() =>
        {
            CurrentPage = 1;
            FilterCustomers();
        });

    [ObservableProperty]
    private string _filterPaymentStatus = "All";

    [ObservableProperty]
    private string _filterCustomerStatus = "All";

    [ObservableProperty]
    private string _filterCountry = "All";

    /// <summary>Outstanding balance bounds, compared in the display currency.</summary>
    [ObservableProperty]
    private string? _filterOutstandingMin;

    [ObservableProperty]
    private string? _filterOutstandingMax;

    [ObservableProperty]
    private DateTime? _filterLastRentalFrom;

    [ObservableProperty]
    private DateTime? _filterLastRentalTo;

    [ObservableProperty]
    private string _filterTag = "All";

    #endregion

    #region Customers Collection

    /// <summary>
    /// All customers (unfiltered).
    /// </summary>
    private readonly List<Customer> _allCustomers = [];

    /// <summary>
    /// Customers for display in the table.
    /// </summary>
    public BatchObservableCollection<CustomerDisplayItem> Customers { get; } = [];

    #endregion

    #region Pagination

    /// <inheritdoc />
    protected override void OnSortOrPageChanged() => FilterCustomers();

    #endregion

    #region Constructor

    /// <summary>
    /// Default constructor.
    /// </summary>
    public CustomersPageViewModel()
    {
        LoadCustomers();

        EnableDeferredUndoRefresh(p => p == PageNames.Customers, LoadCustomers);

        // Subscribe to customer modal events to refresh data
        if (App.CustomerModalsViewModel != null)
        {
            App.CustomerModalsViewModel.CustomerSaved += OnCustomerSaved;
            App.CustomerModalsViewModel.CustomerDeleted += OnCustomerDeleted;
            App.CustomerModalsViewModel.ManageTags.TagsChanged += OnTagsChanged;
            App.CustomerModalsViewModel.FiltersApplied += OnFiltersApplied;
            App.CustomerModalsViewModel.FiltersCleared += OnFiltersCleared;
        }
    }

    /// <summary>
    /// Unsubscribes from the events wired up in the constructor so the VM isn't kept alive (and
    /// reacting) after a company switch.
    /// </summary>
    public override void Cleanup()
    {
        base.Cleanup();
        if (App.CustomerModalsViewModel != null)
        {
            App.CustomerModalsViewModel.CustomerSaved -= OnCustomerSaved;
            App.CustomerModalsViewModel.CustomerDeleted -= OnCustomerDeleted;
            App.CustomerModalsViewModel.ManageTags.TagsChanged -= OnTagsChanged;
            App.CustomerModalsViewModel.FiltersApplied -= OnFiltersApplied;
            App.CustomerModalsViewModel.FiltersCleared -= OnFiltersCleared;
        }
    }

    /// <summary>
    /// Handles customer saved event from modals.
    /// </summary>
    private void OnCustomerSaved(object? sender, EventArgs e)
    {
        LoadCustomers();
    }

    /// <summary>
    /// Reloads the list after a tag is renamed, recoloured or deleted, keeping an applied tag filter on the renamed tag.
    /// </summary>
    internal void OnTagsChanged(object? sender, TagsChangedEventArgs e)
    {
        if (e.RenamedFrom != null && FilterTag != "All" && string.Equals(FilterTag, e.RenamedFrom, StringComparison.OrdinalIgnoreCase))
            FilterTag = e.RenamedTo!;
        else if (e.Deleted != null && FilterTag != "All" && string.Equals(FilterTag, e.Deleted, StringComparison.OrdinalIgnoreCase))
        {
            FilterTag = "All";
            ActiveFilterCount = Math.Max(0, ActiveFilterCount - 1);
        }
        LoadCustomers();
    }

    /// <summary>
    /// Handles customer deleted event from modals.
    /// </summary>
    private void OnCustomerDeleted(object? sender, EventArgs e)
    {
        LoadCustomers();
    }

    /// <summary>
    /// Handles filters applied event from modals.
    /// </summary>
    internal void OnFiltersApplied(object? sender, EventArgs e)
    {
        if (sender is CustomerModalsViewModel modals)
        {
            FilterPaymentStatus = modals.FilterPaymentStatus;
            FilterCustomerStatus = modals.FilterCustomerStatus;
            FilterCountry = modals.FilterCountry;
            FilterOutstandingMin = modals.FilterOutstandingMin;
            FilterOutstandingMax = modals.FilterOutstandingMax;
            FilterLastRentalFrom = modals.FilterLastRentalFrom;
            FilterLastRentalTo = modals.FilterLastRentalTo;
            FilterTag = modals.FilterTag;
            ActiveFilterCount = modals.ActiveFilterCount;
        }
        CurrentPage = 1;
        RefreshShowingLoading();
    }

    protected override void ClearTableFilters() => App.CustomerModalsViewModel?.ClearFiltersCommand.Execute(null);

    /// <summary>
    /// Handles filters cleared event from modals.
    /// </summary>
    internal void OnFiltersCleared(object? sender, EventArgs e)
    {
        ActiveFilterCount = 0;
        FilterPaymentStatus = "All";
        FilterCustomerStatus = "All";
        FilterCountry = "All";
        FilterOutstandingMin = null;
        FilterOutstandingMax = null;
        FilterLastRentalFrom = null;
        FilterLastRentalTo = null;
        FilterTag = "All";
        SearchQuery = null;
        CurrentPage = 1;
        RefreshShowingLoading();
    }

    #endregion

    #region Data Loading

    /// <summary>
    /// Loads customers from the company data.
    /// </summary>
    internal void LoadCustomers()
    {
        _allCustomers.Clear();
        Customers.Clear();

        var companyData = App.CompanyManager?.CompanyData;
        if (companyData?.Customers == null)
            return;

        _allCustomers.AddRange(companyData.Customers);
        UpdateStatistics();
        FilterCustomers();
    }

    /// <summary>
    /// Updates the statistics based on current data.
    /// </summary>
    private void UpdateStatistics()
    {
        TotalCustomers = _allCustomers.Count;
        ActiveCustomers = _allCustomers.Count(c => c.Status == EntityStatus.Active);
        var monthStart = new DateTime(DateTime.Now.Year, DateTime.Now.Month, 1);
        // Customers are stamped in UTC when created, but the month starts at local midnight.
        NewThisMonth = _allCustomers.Count(c => (c.CreatedAt.Kind == DateTimeKind.Utc ? c.CreatedAt.ToLocalTime() : c.CreatedAt) >= monthStart);
    }

    /// <summary>
    /// Filters customers based on search query and filters.
    /// </summary>
    internal void FilterCustomers()
    {
        IEnumerable<Customer> filtered = _allCustomers;

        // Apply search filter
        if (!string.IsNullOrWhiteSpace(SearchQuery))
        {
            filtered = filtered
                .RankBySearch(SearchQuery, c => [c.Name, c.Email, c.Phone, c.Id, .. c.Tags])
                .ToList();
        }

        if (FilterCustomerStatus != "All")
        {
            var status = FilterCustomerStatus == "Inactive" ? EntityStatus.Inactive : EntityStatus.Active;
            filtered = filtered.Where(c => c.Status == status);
        }

        if (FilterLastRentalFrom.HasValue || FilterLastRentalTo.HasValue)
        {
            var lastRentals = LastRentalDates(App.CompanyManager?.CompanyData?.Rentals ?? []);
            var from = FilterLastRentalFrom?.Date;
            var to = FilterLastRentalTo?.Date;
            filtered = filtered.Where(c => lastRentals.TryGetValue(c.Id, out var last)
                                           && (from == null || last >= from)
                                           && (to == null || last <= to));
        }

        if (FilterTag != "All")
        {
            var tag = FilterTag;
            filtered = filtered.Where(c => c.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase));
        }

        if (FilterCountry != "All")
        {
            var country = Countries.NormalizeCountryOrKeep(FilterCountry);
            filtered = filtered.Where(c => string.Equals(
                Countries.NormalizeCountryOrKeep(c.Address.Country), country, StringComparison.OrdinalIgnoreCase));
        }

        var outstandingMin = ParseAmount(FilterOutstandingMin);
        var outstandingMax = ParseAmount(FilterOutstandingMax);
        if (FilterPaymentStatus != "All" || outstandingMin.HasValue || outstandingMax.HasValue)
        {
            var standings = PaymentStandings(App.CompanyManager?.CompanyData?.Invoices ?? [], DateTime.Today, CurrencyService.GetDisplayAmount);
            var paymentStatus = FilterPaymentStatus;
            filtered = filtered.Where(c =>
            {
                var standing = standings.GetValueOrDefault(c.Id);
                return (paymentStatus == "All" || PaymentStatusOf(standing) == paymentStatus)
                       && (!outstandingMin.HasValue || standing.Outstanding >= outstandingMin.Value)
                       && (!outstandingMax.HasValue || standing.Outstanding <= outstandingMax.Value);
            });
        }

        var settings = App.CompanyManager?.CompanyData?.Settings ?? new Core.Models.CompanySettings();
        var displayItems = filtered.Select(customer =>
        {
            var addressParts = new List<string>();
            if (!string.IsNullOrWhiteSpace(customer.Address.Street))
                addressParts.Add(customer.Address.Street);
            if (!string.IsNullOrWhiteSpace(customer.Address.City))
                addressParts.Add(customer.Address.City);
            if (!string.IsNullOrWhiteSpace(customer.Address.State))
                addressParts.Add(customer.Address.State);
            var addressString = addressParts.Count > 0 ? string.Join(", ", addressParts) : "-";

            return new CustomerDisplayItem
            {
                Id = customer.Id,
                Name = customer.Name,
                Email = string.IsNullOrWhiteSpace(customer.Email) ? "-" : customer.Email,
                Phone = string.IsNullOrWhiteSpace(customer.Phone) ? "-" : customer.Phone,
                Address = addressString,
                Country = string.IsNullOrWhiteSpace(customer.Address.Country) ? "-" : customer.Address.Country,
                Status = customer.Status,
                Tags = customer.Tags.Select(t => TagChip.For(settings, t)).ToList(),
                IsHighlighted = customer.Id == HighlightTransactionId
            };
        }).ToList();

        // Apply sorting (only if not searching, since search has its own relevance sorting)
        if (string.IsNullOrWhiteSpace(SearchQuery) || SortDirection != SortDirection.None)
        {
            displayItems = displayItems.ApplySort(
                SortColumn,
                SortDirection,
                new Dictionary<string, Func<CustomerDisplayItem, object?>>
                {
                    ["Name"] = c => c.Name,
                    ["Email"] = c => c.Email,
                    ["Phone"] = c => c.Phone,
                    ["Address"] = c => c.Address
                },
                c => c.Name);
        }

        NavigateToHighlightedItem(displayItems, x => x.Id);

        var pagedCustomers = Paginate(displayItems, "customer");

        // Avatars are read from disk, so only the rows on this page load theirs.
        var companyData = App.CompanyManager?.CompanyData;
        foreach (var item in pagedCustomers)
        {
            var avatar = AvatarBitmapLoader.LoadCustomer(companyData?.GetCustomer(item.Id));
            item.AvatarBitmap = avatar;
            item.HasAvatar = avatar != null;
        }

        Customers.ReplaceAll(pagedCustomers);
    }

    /// <summary>The day each customer's latest rental starts, leaving out cancelled rentals, which never happened.</summary>
    internal static Dictionary<string, DateTime> LastRentalDates(IEnumerable<RentalRecord> rentals) =>
        rentals
            .Where(r => r.Status != RentalStatus.Cancelled && !string.IsNullOrEmpty(r.CustomerId))
            .GroupBy(r => r.CustomerId)
            .ToDictionary(g => g.Key, g => g.Max(r => r.StartDate).Date);

    /// <summary>What a customer owes on open invoices, in the currency the amounts are typed in, and how many days late the oldest overdue one is.</summary>
    internal readonly record struct PaymentStanding(decimal Outstanding, int DaysPastDue);

    /// <summary>Beyond the AR aging report's last bucket (90+ days).</summary>
    internal const int DelinquentAfterDays = 90;

    /// <summary>
    /// Standings by customer id, over the invoices the Invoices page counts as outstanding: drafts
    /// were never sent, and paid or cancelled invoices are settled. Each balance converts from USD
    /// through <paramref name="convert"/> at its invoice's issue date, as invoices do everywhere else.
    /// </summary>
    internal static Dictionary<string, PaymentStanding> PaymentStandings(
        IEnumerable<Invoice> invoices, DateTime today, Func<decimal, DateTime, decimal> convert) =>
        invoices
            .Where(i => i.Status is not (InvoiceStatus.Draft or InvoiceStatus.Paid or InvoiceStatus.Cancelled or InvoiceStatus.WrittenOff))
            .GroupBy(i => i.CustomerId)
            .ToDictionary(g => g.Key, g => new PaymentStanding(
                g.Sum(i => convert(i.EffectiveBalanceUSD, i.IssueDate)),
                g.Where(i => i.IsOverdue)
                    .Select(i => Math.Max(1, (today.Date - i.DueDate.Date).Days))
                    .DefaultIfEmpty(0)
                    .Max()));

    /// <summary>
    /// The payment status filter's tiers, which don't overlap: Current has nothing overdue, Overdue is
    /// up to 90 days late, Delinquent is later than that.
    /// </summary>
    internal static string PaymentStatusOf(PaymentStanding standing) => standing.DaysPastDue switch
    {
        > DelinquentAfterDays => "Delinquent",
        > 0 => "Overdue",
        _ => "Current"
    };

    private static decimal? ParseAmount(string? text) =>
        decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) ? amount : null;

    #endregion

    #region Add Customer

    /// <summary>
    /// Opens the Add Customer modal.
    /// </summary>
    [RelayCommand]
    private void OpenAddModal()
    {
        App.CustomerModalsViewModel?.OpenAddModal();
    }

    #endregion

    #region Edit Customer

    /// <summary>
    /// Opens the Edit Customer modal.
    /// </summary>
    [RelayCommand]
    private void OpenEditModal(CustomerDisplayItem? item)
    {
        App.CustomerModalsViewModel?.OpenEditModal(item);
    }

    #endregion

    #region Delete Customer

    /// <summary>
    /// Opens the delete confirmation dialog.
    /// </summary>
    [RelayCommand]
    private void OpenDeleteConfirm(CustomerDisplayItem? item)
    {
        App.CustomerModalsViewModel?.OpenDeleteConfirm(item);
    }

    #endregion

    #region Filter Modal

    [RelayCommand]
    private void OpenManageTags()
    {
        App.CustomerModalsViewModel?.ManageTags.Open();
    }

    /// <summary>
    /// Opens the filter modal.
    /// </summary>
    [RelayCommand]
    private void OpenFilterModal()
    {
        App.CustomerModalsViewModel?.OpenFilterModal();
    }

    #endregion

    #region Customer History Modal

    /// <summary>
    /// Opens the customer history modal.
    /// </summary>
    [RelayCommand]
    private void OpenHistoryModal(CustomerDisplayItem? item)
    {
        App.CustomerModalsViewModel?.OpenHistoryModal(item);
    }

    #endregion
}

/// <summary>
/// Display model for customers in the UI.
/// </summary>
public partial class CustomerDisplayItem : ObservableObject
{
    [ObservableProperty]
    private string _id = string.Empty;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _email = string.Empty;

    [ObservableProperty]
    private string _phone = string.Empty;

    [ObservableProperty]
    private string _address = string.Empty;

    [ObservableProperty]
    private string _country = string.Empty;

    [ObservableProperty]
    private EntityStatus _status = EntityStatus.Active;

    [ObservableProperty]
    private Bitmap? _avatarBitmap;

    [ObservableProperty]
    private bool _hasAvatar;

    public IReadOnlyList<TagChip> Tags { get; init; } = [];

    public bool HasTags => Tags.Count > 0;

    /// <summary>Every tag in full, for when the row's chips are cut off; null so an untagged row shows no tooltip.</summary>
    public string? TagsTooltip => HasTags ? CustomerTags.Join(Tags.Select(t => t.Name)) : null;

    /// <summary>
    /// Gets the initials from the customer name for avatar display.
    /// </summary>
    public string Initials => InitialsHelper.From(Name);

    [ObservableProperty]
    private bool _isHighlighted;
}

/// <summary>
/// Display model for customer transaction history.
/// </summary>
public class CustomerHistoryItem
{
    public DateTime Date { get; set; }
    public string Type { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    /// <summary>The amount in the display currency.</summary>
    public decimal Amount { get; set; }

    /// <summary>True while the exchange rate for the record's date is not known yet.</summary>
    public bool IsPending { get; set; }

    public string Status { get; set; } = string.Empty;

    public string DateFormatted => Date.ToString(Core.Data.DateFormats.Short);
    public string AmountFormatted => IsPending ? CurrencyService.PendingMarker
        : Amount < 0 ? $"-{CurrencyService.Format(Math.Abs(Amount))}" : CurrencyService.Format(Amount);
}

