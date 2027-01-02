using System.Collections.ObjectModel;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Services;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Utilities;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>
/// ViewModel for the Quick Actions panel (command palette).
/// </summary>
public partial class QuickActionsViewModel : ViewModelBase
{
    private readonly INavigationService? _navigationService;
    private readonly List<QuickActionItem> _allActions = [];
    private SidebarViewModel? _sidebarViewModel;

    /// <summary>Whether an action's title or description contains the current search as typed.</summary>
    private bool _actionsMatchAsTyped;

    #region Properties

    [ObservableProperty]
    private string? _searchQuery;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private bool _isDropdownMode;

    [ObservableProperty]
    private int _selectedIndex;

    /// <summary>
    /// Gets the sidebar width for layout positioning.
    /// </summary>
    public double SidebarWidth => _sidebarViewModel?.Width ?? 250;

    /// <summary>
    /// Filtered quick actions based on search query.
    /// </summary>
    public ObservableCollection<QuickActionItem> QuickActions { get; } = [];

    /// <summary>
    /// Filtered navigation pages based on search query.
    /// </summary>
    public ObservableCollection<QuickActionItem> NavigationItems { get; } = [];

    /// <summary>
    /// Filtered tools and settings based on search query.
    /// </summary>
    public ObservableCollection<QuickActionItem> ToolsItems { get; } = [];

    /// <summary>
    /// Top results with strong matches (shown first when searching).
    /// </summary>
    public ObservableCollection<QuickActionItem> TopResults { get; } = [];

    /// <summary>
    /// Data search results from CompanyData (customers, products, invoices, etc.).
    /// </summary>
    public ObservableCollection<QuickActionItem> SearchResults { get; } = [];

    /// <summary>
    /// Gets whether there are any data search results visible.
    /// </summary>
    public bool HasSearchResults => SearchResults.Count > 0;

    /// <summary>
    /// Gets whether there are any top results visible.
    /// </summary>
    public bool HasTopResults => TopResults.Count > 0;

    /// <summary>
    /// Gets whether there are any quick actions visible.
    /// </summary>
    public bool HasQuickActions => QuickActions.Count > 0;

    /// <summary>
    /// Gets whether there are any navigation items visible.
    /// </summary>
    public bool HasNavigationItems => NavigationItems.Count > 0;

    /// <summary>
    /// Gets whether there are any tools items visible.
    /// </summary>
    public bool HasToolsItems => ToolsItems.Count > 0;

    /// <summary>
    /// Gets whether there are any results at all.
    /// </summary>
    public bool HasResults => HasSearchResults || HasTopResults || HasQuickActions || HasNavigationItems || HasToolsItems;

    #endregion

    /// <summary>
    /// Creates a new QuickActionsViewModel.
    /// </summary>
    public QuickActionsViewModel() : this(null)
    {
    }

    /// <summary>
    /// Creates a new QuickActionsViewModel with navigation service.
    /// </summary>
    public QuickActionsViewModel(INavigationService? navigationService)
    {
        _navigationService = navigationService;
        InitializeActions();
        FilterActions(null);

        // Subscribe to language changes to refresh translated content
        LanguageService.Instance.LanguageChanged += OnLanguageChanged;
    }

    /// <summary>
    /// Called when the language changes. Refreshes the lists to update translations.
    /// </summary>
    private void OnLanguageChanged(object? sender, LanguageChangedEventArgs e)
    {
        // Re-filter to force ItemsControls to re-render with new translations
        FilterActions(SearchQuery);
    }

    /// <summary>
    /// Sets the sidebar view model to track sidebar width for centering.
    /// </summary>
    public void SetSidebarViewModel(SidebarViewModel sidebarViewModel)
    {
        _sidebarViewModel = sidebarViewModel;
        _sidebarViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SidebarViewModel.Width))
            {
                OnPropertyChanged(nameof(SidebarWidth));
            }
        };
    }

    /// <summary>
    /// Initializes all available actions.
    /// </summary>
    private void InitializeActions()
    {
        // Quick Actions - Creation tasks
        _allActions.AddRange([
            new QuickActionItem("New Invoice", "Create a new invoice", Icons.Invoices, QuickActionType.QuickAction, "Invoices", "OpenAddModal"),
            new QuickActionItem("New Quote", "Quote a price before you invoice it", Icons.Quotes, QuickActionType.QuickAction, "Quotes", "OpenAddModal"),
            new QuickActionItem("New Expense", "Record a new expense", Icons.Expenses, QuickActionType.QuickAction, "Expenses", "OpenAddModal"),
            new QuickActionItem("New Revenue", "Record a new revenue entry", Icons.Revenue, QuickActionType.QuickAction, "Revenue", "OpenAddModal"),
            new QuickActionItem("Money In", "Record money you put into the business", Icons.Add, QuickActionType.QuickAction, "OwnerMoneyIn", "OpenAddModal", pageName: PageNames.OwnerMoney),
            new QuickActionItem("Money Out", "Record money you took out of the business", Icons.Minus, QuickActionType.QuickAction, "OwnerMoneyOut", "OpenAddModal", pageName: PageNames.OwnerMoney),
            new QuickActionItem("New Loan", "Record money you borrowed or still owe", Icons.Add, QuickActionType.QuickAction, "NewLoan", "OpenAddModal", pageName: PageNames.Loans),
            new QuickActionItem("Record Loan Payment", "Record a payment on a loan", Icons.Payments, QuickActionType.QuickAction, "RecordLoanPayment", "OpenAddModal", pageName: PageNames.Loans),
            new QuickActionItem("Add Trip", "Record a trip you drove for the business", Icons.Gauge, QuickActionType.QuickAction, "AddTrip", "OpenAddModal", pageName: PageNames.Mileage),
            new QuickActionItem("Scan Receipt", "Scan and import a receipt using AI", Icons.ScanReceipt, QuickActionType.QuickAction, "Receipts", "OpenScanModal"),
            new QuickActionItem("Import Bank Statement", "Import transactions from a bank statement", Icons.Bank, QuickActionType.QuickAction, null, "OpenBankImport"),
            new QuickActionItem("New Customer", "Add a new customer", Icons.NewCustomer, QuickActionType.QuickAction, "Customers", "OpenAddModal"),
            new QuickActionItem("New Product", "Add a new product or service", Icons.NewProduct, QuickActionType.QuickAction, "Products", "OpenAddModal"),
            new QuickActionItem("New Supplier", "Add a new supplier", Icons.Suppliers, QuickActionType.QuickAction, "Suppliers", "OpenAddModal"),
            new QuickActionItem("New Rental Item", "Add a new rental item", Icons.RentalInventory, QuickActionType.QuickAction, "RentalInventory", "OpenAddModal"),
            new QuickActionItem("New Rental Record", "Create a new rental transaction", Icons.RentalRecords, QuickActionType.QuickAction, "RentalRecords", "OpenAddModal"),
            new QuickActionItem("New Category", "Add a new category", Icons.Categories, QuickActionType.QuickAction, "Categories", "OpenAddModal"),
            new QuickActionItem("New Location", "Add a new location", Icons.Locations, QuickActionType.QuickAction, "Locations", "OpenAddModal"),
            new QuickActionItem("New Purchase Order", "Create a new purchase order", Icons.NewPurchaseOrder, QuickActionType.QuickAction, "PurchaseOrders", "OpenAddModal"),
            new QuickActionItem("New Stock Adjustment", "Record a stock adjustment", Icons.NewStockAdjustment, QuickActionType.QuickAction, "StockAdjustments", "OpenAddModal"),
        ]);

        // Navigation - Go to pages
        _allActions.AddRange([
            // Main
            new QuickActionItem("Dashboard", "Go to Dashboard", Icons.Dashboard, QuickActionType.Navigation, "Dashboard"),
            new QuickActionItem("Analytics", "View analytics and charts", Icons.Analytics, QuickActionType.Navigation, "Analytics"),
            new QuickActionItem("Reports", "Generate and view reports", Icons.Reports, QuickActionType.Navigation, "Reports"),
            new QuickActionItem("Insights", "View business insights (Premium)", Icons.Insights, QuickActionType.Navigation, "Insights"),
            new QuickActionItem("Sales Tax", "Sales tax collected, paid and owed", Icons.SalesTax, QuickActionType.Navigation, "SalesTax"),

            // Transactions
            new QuickActionItem("Expenses", "View and manage expenses", Icons.Expenses, QuickActionType.Navigation, "Expenses"),
            new QuickActionItem("Revenue", "View and manage revenue", Icons.Revenue, QuickActionType.Navigation, "Revenue"),
            new QuickActionItem("Owner Money", "Money you put into the business or took out", Icons.Cash, QuickActionType.Navigation, PageNames.OwnerMoney),
            new QuickActionItem("Loans", "Money you owe and the payments on it", Icons.DollarCircle, QuickActionType.Navigation, PageNames.Loans),
            new QuickActionItem("Mileage", "Business trips and the odometer readings for each year", Icons.Gauge, QuickActionType.Navigation, PageNames.Mileage),
            new QuickActionItem("Invoices", "Manage invoices", Icons.Invoices, QuickActionType.Navigation, "Invoices"),
            new QuickActionItem("Quotes", "Manage quotes", Icons.Quotes, QuickActionType.Navigation, "Quotes"),
            new QuickActionItem("Receipts", "View and manage receipts", Icons.Receipts, QuickActionType.Navigation, "Receipts"),
            new QuickActionItem("Bank Matching", "Match bank transactions to your records", Icons.Bank, QuickActionType.Navigation, "BankMatching"),
            new QuickActionItem("Purchase Orders", "Manage purchase orders", Icons.PurchaseOrders, QuickActionType.Navigation, "PurchaseOrders"),
            new QuickActionItem("Returns", "Manage returns", Icons.Returns, QuickActionType.Navigation, "Returns"),
            new QuickActionItem("Lost & Damaged", "Track lost and damaged items", Icons.LostDamaged, QuickActionType.Navigation, "LostDamaged"),

            // Contacts
            new QuickActionItem("Customers", "Manage customers", Icons.Customers, QuickActionType.Navigation, "Customers"),
            new QuickActionItem("Suppliers", "Manage suppliers", Icons.Suppliers, QuickActionType.Navigation, "Suppliers"),
            new QuickActionItem("Assets", "Land, buildings, vehicles and equipment", Icons.Assets, QuickActionType.Navigation, "Assets"),

            // Payroll
            new QuickActionItem("Employees", "The people you pay", Icons.Customers, QuickActionType.Navigation, "Employees"),
            new QuickActionItem("Pay Runs", "Run payroll and see past pay runs", Icons.Payments, QuickActionType.Navigation, "PayRuns"),

            // Inventory
            new QuickActionItem("Products", "Manage products and services", Icons.Products, QuickActionType.Navigation, "Products"),
            new QuickActionItem("Stock Levels", "Monitor inventory levels", Icons.StockLevels, QuickActionType.Navigation, "StockLevels"),
            new QuickActionItem("Adjustments", "Manage stock adjustments", Icons.Adjustments, QuickActionType.Navigation, "StockAdjustments"),
            new QuickActionItem("Categories", "Manage categories", Icons.Categories, QuickActionType.Navigation, "Categories"),
            new QuickActionItem("Locations", "Manage locations (Enterprise)", Icons.Locations, QuickActionType.Navigation, "Locations"),

            // Rentals
            new QuickActionItem("Rental Inventory", "Manage rental items", Icons.RentalInventory, QuickActionType.Navigation, "RentalInventory"),
            new QuickActionItem("Rental Records", "View rental transactions", Icons.RentalRecords, QuickActionType.Navigation, "RentalRecords"),

            // Franchise
            new QuickActionItem("Royalty roll-up", "Every location's sales, royalties and payments", Icons.Percent, QuickActionType.Navigation, PageNames.RoyaltyRollUp),
            new QuickActionItem("Franchisees", "Locations and their franchise agreements", Icons.Locations, QuickActionType.Navigation, PageNames.Franchisees),
            new QuickActionItem("Royalties", "Monthly royalty statements for head office", Icons.Percent, QuickActionType.Navigation, PageNames.Royalties),
        ]);

        // Tools & Settings
        _allActions.AddRange([
            new QuickActionItem("Settings", "Configure application settings", Icons.Settings, QuickActionType.Tools, null, "OpenSettings"),
            new QuickActionItem("Edit Company", "Edit company information", Icons.EditCompany, QuickActionType.Tools, null, "OpenEditCompany"),
            new QuickActionItem("Check for Updates", "Check for application updates", Icons.CheckForUpdates, QuickActionType.Tools, null, "OpenCheckForUpdates"),
            new QuickActionItem("Export Data", "Export your data", Icons.ExportData, QuickActionType.Tools, null, "OpenExport"),
            new QuickActionItem("Import Data", "Import data from file", Icons.ImportData, QuickActionType.Tools, null, "OpenImport"),
            new QuickActionItem("Help & Support", "Get help and documentation", Icons.Help, QuickActionType.Tools, null, "OpenHelp"),
            new QuickActionItem("Keyboard Shortcuts", "View keyboard shortcuts", Icons.KeyboardShortcuts, QuickActionType.Tools, null, "OpenKeyboardShortcuts"),
        ]);
    }

    /// <summary>
    /// Filters actions based on search query.
    /// </summary>
    partial void OnSearchQueryChanged(string? value)
    {
        FilterActions(value);
    }


    /// <summary>Whether the company has the page an action goes to: the franchise pages only for head office or a location, and each only for its side.</summary>
    private static bool Offered(QuickActionItem action)
    {
        var role = Core.Services.Franchise.FranchisePack.RoleOf(App.CompanyManager?.CompanyData);
        return action.PageName switch
        {
            PageNames.RoyaltyRollUp or PageNames.Franchisees => role == Core.Services.Franchise.FranchiseRole.HeadOffice,
            PageNames.Royalties => role == Core.Services.Franchise.FranchiseRole.Location,
            _ => true
        };
    }

    /// <summary>
    /// Filters all action lists based on query using fuzzy matching.
    /// </summary>
    private void FilterActions(string? query)
    {
        QuickActions.Clear();
        NavigationItems.Clear();
        ToolsItems.Clear();
        TopResults.Clear();

        IEnumerable<(QuickActionItem Item, double Score, double TitleScore, double FieldScore)> scoredItems;

        if (string.IsNullOrWhiteSpace(query))
        {
            // No query - show all items with score 1, no title score tracking needed
            scoredItems = _allActions.Where(Offered).Select(a => (a, 1.0, 0.0, 1.0));
        }
        else
        {
            // Use Levenshtein-based fuzzy search with title prioritization
            scoredItems = _allActions
                .Where(Offered)
                .Select(a =>
                {
                    var titleScore = LevenshteinDistance.ComputeSearchScore(query, a.Title);
                    var descScore = LevenshteinDistance.ComputeSearchScore(query, a.Description);

                    // A strong title match wins, a weak one with a strong description match gets a small boost, and otherwise the best of the two is used.
                    double finalScore;
                    if (titleScore >= LevenshteinDistance.StrongMatchScore)
                    {
                        // Strong title match - prioritize heavily
                        finalScore = titleScore + (descScore > 0 ? descScore * 0.05 : 0);
                    }
                    else if (descScore >= LevenshteinDistance.StrongMatchScore && titleScore < LevenshteinDistance.StrongMatchScore)
                    {
                        // Strong description match but weak/no title match - reduce score
                        // This prevents "Scan Receipt" (desc contains "import") from ranking high for "export"
                        finalScore = descScore * 0.75;
                    }
                    else
                    {
                        // Both are fuzzy/weak matches - use max
                        finalScore = Math.Max(titleScore, descScore);
                    }

                    return (Item: a, Score: finalScore, TitleScore: titleScore, FieldScore: Math.Max(titleScore, descScore));
                })
                .Where(x => x.Score > 0) // Only include matches
                .OrderByDescending(x => x.Score);
        }

        var filteredList = scoredItems.ToList();
        _actionsMatchAsTyped = !string.IsNullOrWhiteSpace(query) && filteredList.Exists(x => x.FieldScore >= LevenshteinDistance.StrongMatchScore);
        LevenshteinDistance.KeepLiteralMatchesIfAny(filteredList, x => x.FieldScore);

        // When searching, put strong title matches in Top Results section
        if (!string.IsNullOrWhiteSpace(query))
        {
            var topResultItems = new HashSet<QuickActionItem>();
            foreach (var (item, _, _, _) in filteredList.Where(x => x.TitleScore >= LevenshteinDistance.StrongMatchScore).Take(4))
            {
                TopResults.Add(item);
                topResultItems.Add(item);
            }

            // Exclude top results from other categories to avoid duplication
            var remainingItems = filteredList
                .Where(x => !topResultItems.Contains(x.Item))
                .Select(x => x.Item)
                .ToList();

            foreach (var item in remainingItems.Where(a => a.Type == QuickActionType.QuickAction).Take(6))
                QuickActions.Add(item);

            foreach (var item in remainingItems.Where(a => a.Type == QuickActionType.Navigation).Take(8))
                NavigationItems.Add(item);

            foreach (var item in remainingItems.Where(a => a.Type == QuickActionType.Tools).Take(4))
                ToolsItems.Add(item);
        }
        else
        {
            // No query - show every item, grouped by category.
            var items = filteredList.Select(x => x.Item).ToList();

            foreach (var item in items.Where(a => a.Type == QuickActionType.QuickAction))
                QuickActions.Add(item);

            foreach (var item in items.Where(a => a.Type == QuickActionType.Navigation))
                NavigationItems.Add(item);

            foreach (var item in items.Where(a => a.Type == QuickActionType.Tools))
                ToolsItems.Add(item);
        }

        // Searching the company's records scores every record, so it waits for a pause in typing.
        // The previous query's records go now, so Enter can never open one that no longer matches.
        SearchResults.Clear();
        if (string.IsNullOrWhiteSpace(query))
        {
            CancelPendingSearch();
        }
        else
        {
            DebounceSearch(() => RunDataSearch(query));
        }

        OnPropertyChanged(nameof(HasSearchResults));
        OnPropertyChanged(nameof(HasTopResults));
        OnPropertyChanged(nameof(HasQuickActions));
        OnPropertyChanged(nameof(HasNavigationItems));
        OnPropertyChanged(nameof(HasToolsItems));
        OnPropertyChanged(nameof(HasResults));

        SelectedIndex = -1;
    }

    #region Commands

    /// <summary>
    /// Opens the Quick Actions panel in dropdown mode (below search box).
    /// Preserves any existing search query.
    /// </summary>
    [RelayCommand]
    private void OpenDropdown()
    {
        IsDropdownMode = true;
        IsOpen = true;
        // Don't clear SearchQuery - it may already be set from the header
        FilterActions(SearchQuery);
    }

    /// <summary>
    /// Opens the Quick Actions panel in modal mode (centered).
    /// </summary>
    [RelayCommand]
    private void OpenModal()
    {
        IsDropdownMode = false;
        IsOpen = true;
        SearchQuery = null;
        FilterActions(null);
    }

    /// <summary>
    /// Opens the Quick Actions panel (defaults to modal mode).
    /// </summary>
    [RelayCommand]
    private void Open()
    {
        OpenModal();
    }

    /// <summary>
    /// Closes the Quick Actions panel.
    /// </summary>
    [RelayCommand]
    private void Close()
    {
        IsOpen = false;
        SearchQuery = null;
    }

    /// <summary>
    /// Executes the selected action.
    /// </summary>
    [RelayCommand]
    private void ExecuteAction(QuickActionItem? action)
    {
        if (action == null)
            return;

        Close();
        ActionExecuted?.Invoke(this, EventArgs.Empty);

        if (!string.IsNullOrEmpty(action.PageName))
        {
            // For search results, navigate with highlight parameter
            if (action.Type == QuickActionType.SearchResult && action.EntityId != null)
            {
                _navigationService?.NavigateTo(action.PageName, new TransactionNavigationParameter(action.EntityId));
            }
            else
            {
                _navigationService?.NavigateTo(action.PageName);
            }
        }

        // Execute action after navigation if specified (not for search results)
        if (action.Type != QuickActionType.SearchResult && !string.IsNullOrEmpty(action.ActionName))
        {
            ActionRequested?.Invoke(this, new QuickActionEventArgs(action.NavigationTarget, action.ActionName));
        }
    }

    /// <summary>
    /// Event raised when an action needs to be executed after navigation.
    /// </summary>
    public event EventHandler<QuickActionEventArgs>? ActionRequested;

    /// <summary>
    /// Event raised when the user picks an item, before it runs.
    /// </summary>
    public event EventHandler? ActionExecuted;

    /// <summary>
    /// Moves selection up.
    /// </summary>
    [RelayCommand]
    private void MoveUp()
    {
        var totalCount = SearchResults.Count + TopResults.Count + QuickActions.Count + NavigationItems.Count + ToolsItems.Count;
        if (totalCount == 0) return;
        SelectedIndex = (SelectedIndex - 1 + totalCount) % totalCount;
    }

    /// <summary>
    /// Moves selection down.
    /// </summary>
    [RelayCommand]
    private void MoveDown()
    {
        var totalCount = SearchResults.Count + TopResults.Count + QuickActions.Count + NavigationItems.Count + ToolsItems.Count;
        if (totalCount == 0) return;
        SelectedIndex = (SelectedIndex + 1) % totalCount;
    }

    /// <summary>
    /// All result items in visual order (must match the section order in QuickActionsPanel.axaml
    /// so SelectedIndex lines up with the rendered rows; data Results render last).
    /// </summary>
    private IEnumerable<QuickActionItem> OrderedItems =>
        TopResults.Concat(QuickActions).Concat(NavigationItems).Concat(ToolsItems).Concat(SearchResults);

    /// <summary>
    /// Highlights the item at the new selected index (and clears the rest) so the searchbox can
    /// keep focus while the user navigates with the arrow keys.
    /// </summary>
    partial void OnSelectedIndexChanged(int value)
    {
        var index = 0;
        foreach (var item in OrderedItems)
        {
            item.IsSelected = index == value;
            index++;
        }
    }

    /// <summary>
    /// Executes the currently selected action.
    /// </summary>
    [RelayCommand]
    private void ExecuteSelected()
    {
        var allItems = OrderedItems.ToList();
        if (SelectedIndex >= 0 && SelectedIndex < allItems.Count)
        {
            ExecuteAction(allItems[SelectedIndex]);
        }
        // Typing clears the highlight, so Enter straight after a search opens the top match.
        else if (SelectedIndex < 0 && !string.IsNullOrWhiteSpace(SearchQuery) && allItems.Count > 0)
        {
            ExecuteAction(allItems[0]);
        }
    }

    #endregion

    #region Data Search

    private const int MaxResultsPerType = 3;
    private const int MaxTotalResults = 15;

    /// <summary>
    /// Replaces SearchResults with the company records matching <paramref name="query"/>.
    /// </summary>
    private void RunDataSearch(string query)
    {
        SearchResults.Clear();

        // Actions that only look like the search go once a record contains it as typed.
        if (SearchCompanyData(query) && !_actionsMatchAsTyped)
        {
            QuickActions.Clear();
            NavigationItems.Clear();
            ToolsItems.Clear();
            OnPropertyChanged(nameof(HasQuickActions));
            OnPropertyChanged(nameof(HasNavigationItems));
            OnPropertyChanged(nameof(HasToolsItems));
        }

        OnPropertyChanged(nameof(HasSearchResults));
        OnPropertyChanged(nameof(HasResults));
        OnSelectedIndexChanged(SelectedIndex);
    }

    /// <summary>
    /// Searches CompanyData collections and populates SearchResults. Returns whether any record
    /// contains the search as typed.
    /// </summary>
    private bool SearchCompanyData(string query)
    {
        var companyData = App.CompanyManager?.CompanyData;
        if (companyData == null) return false;

        // Every match is scored, but only the few shown get a row, which formats amounts and dates.
        var results = new List<(double Score, string Target, Func<QuickActionItem> Create)>();

        void Add(double score, string target, Func<QuickActionItem> create)
        {
            if (score > 0)
                results.Add((score, target, create));
        }

        // Customers
        foreach (var c in companyData.Customers)
        {
            Add(LevenshteinDistance.BestScore(query, c.Name, c.Id, c.CompanyName ?? "", c.Email, c.Phone), "Customers",
                () => new QuickActionItem(c.Name, string.IsNullOrWhiteSpace(c.CompanyName) ? c.Email : c.CompanyName, Icons.Customers, QuickActionType.SearchResult, "Customers", entityId: c.Id));
        }

        // Products
        foreach (var p in companyData.Products)
        {
            Add(LevenshteinDistance.BestScore(query, p.Name, p.Id, p.Sku, p.Description), "Products",
                () => new QuickActionItem(p.Name, string.IsNullOrWhiteSpace(p.Sku) ? p.Description : $"SKU: {p.Sku}", Icons.Products, QuickActionType.SearchResult, "Products", entityId: p.Id));
        }

        // Categories
        foreach (var cat in companyData.Categories)
        {
            Add(LevenshteinDistance.BestScore(query, cat.Name, cat.Description ?? ""), "Categories",
                () => new QuickActionItem(cat.Name, $"{cat.Type} category", Icons.Categories, QuickActionType.SearchResult, "Categories", entityId: cat.Id));
        }

        // Invoices
        foreach (var inv in companyData.Invoices)
        {
            var customerName = companyData.GetCustomer(inv.CustomerId)?.Name ?? "";
            var status = InvoiceTotalsService.DisplayStatus(inv).ToString();
            Add(LevenshteinDistance.BestScore(query, inv.InvoiceNumber, customerName, status), "Invoices",
                () => new QuickActionItem(inv.InvoiceNumber, $"{customerName} · {status}", Icons.Invoices, QuickActionType.SearchResult, "Invoices", entityId: inv.Id));
        }

        // Quotes
        foreach (var q in companyData.Quotes)
        {
            var customerName = companyData.GetCustomer(q.CustomerId)?.Name ?? "";
            Add(LevenshteinDistance.BestScore(query, q.QuoteNumber, customerName, q.Status.ToString()), "Quotes",
                () => new QuickActionItem(q.QuoteNumber, $"{customerName} · {q.Status}", Icons.Quotes, QuickActionType.SearchResult, "Quotes", entityId: q.Id));
        }

        // Expenses
        foreach (var e in companyData.Expenses)
        {
            Add(LevenshteinDistance.BestScore(query, e.Description, e.ReferenceNumber, e.Notes, e.Id), "Expenses",
                () => new QuickActionItem(e.Description, $"{CurrencyService.Format(e.Amount)} · {e.Date:MMM dd, yyyy}", Icons.Expenses, QuickActionType.SearchResult, "Expenses", entityId: e.Id));
        }

        // Revenues
        foreach (var r in companyData.Revenues)
        {
            Add(LevenshteinDistance.BestScore(query, r.Description, r.ReferenceNumber, r.Notes, r.Id), "Revenue",
                () => new QuickActionItem(r.Description, $"{CurrencyService.Format(r.Amount)} · {r.Date:MMM dd, yyyy}", Icons.Revenue, QuickActionType.SearchResult, "Revenue", entityId: r.Id));
        }

        foreach (var o in companyData.OwnerMoney)
        {
            Add(LevenshteinDistance.BestScore(query, o.Id, o.Description), PageNames.OwnerMoney,
                () => new QuickActionItem(string.IsNullOrWhiteSpace(o.Description) ? o.Id : o.Description,
                    $"{(o.Direction == OwnerMoneyDirection.In ? "Money in".Translate() : "Money out".Translate())} · {CurrencyInfo.FormatAmount(o.Amount, o.Currency)} · {o.Date:MMM dd, yyyy}",
                    Icons.Cash, QuickActionType.SearchResult, PageNames.OwnerMoney, entityId: o.Id));
        }

        foreach (var l in companyData.Loans)
        {
            Add(LevenshteinDistance.BestScore(query, l.Id, l.Name, l.Lender), PageNames.Loans,
                () => new QuickActionItem(l.Name,
                    string.IsNullOrWhiteSpace(l.Lender) ? l.Id : $"{l.Lender} · {l.Id}",
                    Icons.DollarCircle, QuickActionType.SearchResult, PageNames.Loans, entityId: l.Id));
        }

        // Suppliers
        foreach (var s in companyData.Suppliers)
        {
            Add(LevenshteinDistance.BestScore(query, s.Name, s.Id, s.ContactPerson, s.Email), "Suppliers",
                () => new QuickActionItem(s.Name, string.IsNullOrWhiteSpace(s.ContactPerson) ? s.Email : s.ContactPerson, Icons.Suppliers, QuickActionType.SearchResult, "Suppliers", entityId: s.Id));
        }

        // Payments. They have no page of their own, so a hit opens the invoice it belongs to.
        foreach (var p in companyData.Payments)
        {
            if (string.IsNullOrEmpty(p.InvoiceId))
                continue;
            Add(LevenshteinDistance.BestScore(query, p.Id, p.ReferenceNumber ?? "", p.InvoiceId), "Invoices",
                () => new QuickActionItem(p.Id, $"{CurrencyService.Format(p.Amount)} · {p.PaymentMethod}", Icons.Payments, QuickActionType.SearchResult, "Invoices", entityId: p.InvoiceId));
        }

        // Rental Records
        foreach (var r in companyData.Rentals)
        {
            var customerName = companyData.GetCustomer(r.CustomerId)?.Name ?? "";
            Add(LevenshteinDistance.BestScore(query, r.Id, customerName, r.Status.ToString()), "RentalRecords",
                () => new QuickActionItem(r.Id, $"{customerName} · {r.Status}", Icons.RentalRecords, QuickActionType.SearchResult, "RentalRecords", entityId: r.Id));
        }

        // Inventory Items
        foreach (var i in companyData.Inventory)
        {
            var product = companyData.GetProduct(i.ProductId);
            var location = companyData.GetLocation(i.LocationId);
            var productName = product?.Name ?? "";
            Add(LevenshteinDistance.BestScore(query, productName, i.Sku, product?.Sku ?? "", location?.Name ?? ""), "StockLevels",
                () => new QuickActionItem($"{productName} @ {location?.Name ?? "Unknown"}", $"SKU: {i.Sku} · In Stock: {i.InStock}", Icons.StockLevels, QuickActionType.SearchResult, "StockLevels", entityId: i.Id));
        }

        foreach (var po in companyData.PurchaseOrders)
        {
            var supplierName = companyData.GetSupplier(po.SupplierId)?.Name ?? "";
            Add(LevenshteinDistance.BestScore(query, po.PoNumber, supplierName, po.Status.ToString()), "PurchaseOrders",
                () => new QuickActionItem(po.PoNumber, $"{supplierName} · {po.Status}", Icons.PurchaseOrders, QuickActionType.SearchResult, "PurchaseOrders", entityId: po.Id));
        }

        // Records that only look like the search go when a record or an action contains it as typed.
        var recordsMatchAsTyped = results.Exists(r => r.Score >= LevenshteinDistance.StrongMatchScore);
        if (recordsMatchAsTyped || _actionsMatchAsTyped)
            results.RemoveAll(r => r.Score < LevenshteinDistance.StrongMatchScore);

        // Sort by score and take top results, max 3 per type
        var typeCounts = new Dictionary<string, int>();
        var added = 0;
        foreach (var (_, target, create) in results.OrderByDescending(r => r.Score))
        {
            if (added >= MaxTotalResults) break;
            typeCounts.TryGetValue(target, out var count);
            if (count >= MaxResultsPerType) continue;
            typeCounts[target] = count + 1;
            SearchResults.Add(create());
            added++;
        }

        return recordsMatchAsTyped;
    }

    #endregion
}

/// <summary>
/// Represents a quick action item.
/// </summary>
public class QuickActionItem : ObservableObject
{
    /// <summary>
    /// Whether this item is the currently highlighted result (keyboard navigation). Kept separate
    /// from focus so the searchbox can retain focus while the user arrows through results.
    /// </summary>
    public bool IsSelected
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <summary>
    /// Action title.
    /// </summary>
    public string Title { get; }

    /// <summary>
    /// Action description.
    /// </summary>
    public string Description { get; }

    /// <summary>
    /// Icon path data.
    /// </summary>
    public string IconData { get; }

    /// <summary>
    /// Type of action.
    /// </summary>
    public QuickActionType Type { get; }

    /// <summary>
    /// Navigation target page name (if applicable).
    /// </summary>
    public string? NavigationTarget { get; }

    /// <summary>
    /// The page the action opens, which is the navigation target unless the action names one of its own.
    /// </summary>
    public string? PageName { get; }

    /// <summary>
    /// Action name to execute after navigation (e.g., "OpenAddModal").
    /// </summary>
    public string? ActionName { get; }

    /// <summary>
    /// Entity ID for search results (used for row highlighting on navigation).
    /// </summary>
    public string? EntityId { get; }

    /// <summary>
    /// Creates a new QuickActionItem.
    /// </summary>
    public QuickActionItem(string title, string description, string iconData, QuickActionType type, string? navigationTarget = null, string? actionName = null, string? entityId = null, string? pageName = null)
    {
        Title = title;
        Description = description;
        IconData = iconData;
        Type = type;
        NavigationTarget = navigationTarget;
        PageName = pageName ?? navigationTarget;
        ActionName = actionName;
        EntityId = entityId;
    }
}

/// <summary>
/// Types of quick actions.
/// </summary>
public enum QuickActionType
{
    /// <summary>
    /// Quick action (create, add, etc.).
    /// </summary>
    QuickAction,

    /// <summary>
    /// Navigation to a page.
    /// </summary>
    Navigation,

    /// <summary>
    /// Tools and settings.
    /// </summary>
    Tools,

    /// <summary>
    /// Data search result from CompanyData.
    /// </summary>
    SearchResult
}

/// <summary>
/// Event args for quick action execution.
/// </summary>
public class QuickActionEventArgs : EventArgs
{
    /// <summary>
    /// The navigation target page name.
    /// </summary>
    public string? NavigationTarget { get; }

    /// <summary>
    /// The action to execute after navigation.
    /// </summary>
    public string ActionName { get; }

    /// <summary>
    /// Creates a new QuickActionEventArgs.
    /// </summary>
    public QuickActionEventArgs(string? navigationTarget, string actionName)
    {
        NavigationTarget = navigationTarget;
        ActionName = actionName;
    }
}
