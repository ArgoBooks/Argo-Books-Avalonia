using System.Collections.ObjectModel;
using ArgoBooks.Core;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.TaxReturn;
using ArgoBooks.Core.Services.AccountantExports;
using ArgoBooks.Core.Services.Czech;
using ArgoBooks.Core.Services.Nonprofit;
using ArgoBooks.Core.Utilities;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkiaSharp;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Models;
using ArgoBooks.Shared.Telemetry;

namespace ArgoBooks.ViewModels;

/// <summary>
/// ViewModel for the Reports page with 3-step wizard navigation.
/// </summary>
public partial class ReportsPageViewModel : ViewModelBase, ICleanupViewModel
{
    #region Report List for Step 1

    /// <summary>
    /// The sections of the Step 1 report list, Favorites first. A section with no row to show hides.
    /// </summary>
    public ObservableCollection<ReportListSection> ReportSections { get; } = [];

    private ReportListSection _favoritesSection = new(ReportSectionTitles.Favorites, isFavorites: true);
    private ReportListSection _customSection = new(ReportSectionTitles.YourCustomReports);
    private ReportListItem? _blankReportRow;
    private ReportListItem? _chartReportRow;

    /// <summary>The keys of the starred rows, in the order they were starred.</summary>
    private List<string> _favoriteKeys = [];

    [ObservableProperty]
    private string _reportSearchText = string.Empty;

    [ObservableProperty]
    private bool _hasNoReportMatches;

    partial void OnReportSearchTextChanged(string value) => RefreshReportList();

    [RelayCommand]
    private void ClearReportSearch() => ReportSearchText = string.Empty;

    private IEnumerable<ReportListItem> AllReportRows => ReportSections.Where(s => !s.IsFavorites).SelectMany(s => s.Items);

    /// <summary>
    /// Builds the sections in the language shown, so it runs again when the language changes.
    /// </summary>
    private void BuildReportSections()
    {
        ReportSections.Clear();
        _favoritesSection = new ReportListSection(ReportSectionTitles.Favorites, isFavorites: true);
        _customSection = new ReportListSection(ReportSectionTitles.YourCustomReports);
        _blankReportRow = new ReportListItem(ReportListItemKind.Template, ReportTemplateFactory.TemplateNames.Custom,
            "New blank report".Translate(), "Start from scratch".Translate(), ReportTemplateFactory.TemplateNames.Custom, isNew: true);
        _chartReportRow = new ReportListItem(ReportListItemKind.ChartPicker, "charts",
            "New report from charts".Translate(), "Select charts to include in your report".Translate(), isNew: true);

        ReportSections.Add(_favoritesSection);
        ReportSections.Add(new ReportListSection(ReportSectionTitles.BusinessOverview,
        [
            Report(ReportTemplateFactory.TemplateNames.IncomeStatement, "Income Statement".Translate(), "Shows if your business made or lost money".Translate()),
            Report(ReportTemplateFactory.TemplateNames.BalanceSheet, "Balance Sheet".Translate(), "Snapshot of what you own and owe".Translate()),
            Report(ReportTemplateFactory.TemplateNames.CashFlowStatement, "Cash Flow".Translate(), "Where your cash came from and went".Translate()),
            Report(ReportTemplateFactory.TemplateNames.FinancialOverview, "Financial Overview".Translate(), "Full financial breakdown".Translate()),
            Report(ReportTemplateFactory.TemplateNames.PerformanceAnalysis, "Performance Analysis".Translate(), "Business performance metrics".Translate())
        ]));
        ReportSections.Add(new ReportListSection(ReportSectionTitles.Nonprofit,
        [
            Report(ReportTemplateFactory.TemplateNames.StatementOfActivities, StatementTitle().Translate(),
                "Revenue, expenses and what each fund holds at the end of the year".Translate()),
            Report(ReportTemplateFactory.TemplateNames.FunctionalExpenses, "Statement of Functional Expenses".Translate(),
                "Each expense split between programs, management and fundraising".Translate())
        ]));
        ReportSections.Add(new ReportListSection(ReportSectionTitles.WhoOwesYou,
        [
            Report(ReportTemplateFactory.TemplateNames.ARaging, "AR Aging".Translate(), "Who owes you and for how long".Translate()),
            Report(ReportTemplateFactory.TemplateNames.OpenInvoices, "Open Invoices".Translate(), "Every invoice still waiting to be paid".Translate()),
            Report(ReportTemplateFactory.TemplateNames.CustomerStatement, "Customer Statement".Translate(), "What one customer owes you".Translate())
        ]));
        ReportSections.Add(new ReportListSection(ReportSectionTitles.SalesAndCustomers,
        [
            Report(ReportTemplateFactory.TemplateNames.MonthlyRevenue, "Revenue Overview".Translate(), "Summarize monthly revenue data".Translate()),
            Report(ReportTemplateFactory.TemplateNames.SalesByCustomer, "Sales by Customer".Translate(), "How much each customer bought".Translate()),
            Report(ReportTemplateFactory.TemplateNames.ProductSales, "Sales by Product".Translate(), "Units and revenue per product".Translate()),
            Report(ReportTemplateFactory.TemplateNames.CustomerAnalysis, "Customer Analysis".Translate(), "Analyze customer trends".Translate()),
            Report(ReportTemplateFactory.TemplateNames.GeographicAnalysis, "Geographic Analysis".Translate(), "Sales by region".Translate()),
            Report(ReportTemplateFactory.TemplateNames.ReturnsAnalysis, "Returns Analysis".Translate(), "Analyze product returns".Translate())
        ]));
        ReportSections.Add(new ReportListSection(ReportSectionTitles.WhatYouOwe,
        [
            Report(ReportTemplateFactory.TemplateNames.APaging, "AP Aging".Translate(), "Which bills you owe and how overdue".Translate()),
            Report(ReportTemplateFactory.TemplateNames.UnpaidBills, "Unpaid Bills".Translate(), "Every bill you still have to pay".Translate())
        ]));
        ReportSections.Add(new ReportListSection(ReportSectionTitles.Expenses,
        [
            Report(ReportTemplateFactory.TemplateNames.ExpenseBreakdown, "Expense Breakdown".Translate(), "Analyze spending patterns".Translate()),
            Report(ReportTemplateFactory.TemplateNames.ExpensesBySupplier, "Expenses by Supplier".Translate(), "How much you spent with each supplier".Translate()),
            Report(ReportTemplateFactory.TemplateNames.LossesAnalysis, "Losses Analysis".Translate(), "Analyze losses and damages".Translate())
        ]));
        ReportSections.Add(new ReportListSection(ReportSectionTitles.WhatYouOwn,
        [
            Report(ReportTemplateFactory.TemplateNames.InventoryValuation, "Inventory Valuation".Translate(), "What your stock is worth".Translate()),
            Report(ReportTemplateFactory.TemplateNames.AssetRegister, "Asset Register".Translate(), "What your assets cost and are worth now".Translate()),
            Report(ReportTemplateFactory.TemplateNames.Rentals, "Rentals".Translate(), "What is rented out and what it earned".Translate())
        ]));
        ReportSections.Add(new ReportListSection(ReportSectionTitles.Payroll,
        [
            Report(ReportTemplateFactory.TemplateNames.PayrollSummary, "Payroll Summary".Translate(), "What each employee was paid".Translate()),
            Report(ReportTemplateFactory.TemplateNames.PayrollRemittance, "Payroll Remittance".Translate(), "What you owe CRA for your payroll".Translate())
        ]));
        ReportSections.Add(new ReportListSection(ReportSectionTitles.Taxes,
        [
            new ReportListItem(ReportListItemKind.TaxReturnSummary, TaxReturnSummaryKey,
                "Tax Return Summary".Translate(), "Your income and expenses on the lines of your tax form".Translate()),
            Report(ReportTemplateFactory.TemplateNames.TaxSummary, "Sales Tax Summary".Translate(), "Tax you collected vs. tax you paid".Translate()),
            Report(ReportTemplateFactory.TemplateNames.SalesTaxLiability, "Sales Tax Liability".Translate(), "Sales tax owed for each filing period".Translate()),
            new ReportListItem(ReportListItemKind.CzechFlatTax, CzechFlatTaxKey,
                "Flat Tax".Translate(), "Your flat tax band, its income limit and the monthly payments".Translate())
        ]));
        ReportSections.Add(new ReportListSection(ReportSectionTitles.ForYourAccountant,
        [
            Report(ReportTemplateFactory.TemplateNames.GeneralLedger, "General Ledger".Translate(), "Full list of every transaction".Translate()),
            Report(ReportTemplateFactory.TemplateNames.TrialBalance, "Trial Balance".Translate(), "Every account's balance for your accountant".Translate()),
            new ReportListItem(ReportListItemKind.SendToAccountant, SendToAccountantKey,
                "Send to Accountant".Translate(), "Send your statements, transactions and receipts to your accountant".Translate()),
            new ReportListItem(ReportListItemKind.GifiFile, GifiFileKey,
                "GIFI File".Translate(), "Your balance sheet and income statement for T2 tax software".Translate()),
            new ReportListItem(ReportListItemKind.DatevExport, DatevExportKey,
                "DATEV Export".Translate(), "Your bookings, customers and suppliers for your tax adviser".Translate()),
            new ReportListItem(ReportListItemKind.PohodaExport, PohodaExportKey,
                "POHODA Export".Translate(), "Your invoices, expenses and bank payments for POHODA".Translate()),
            new ReportListItem(ReportListItemKind.DominioExport, DominioExportKey,
                "Domínio Export".Translate(), "Your NFS-e, receipts, expenses and DAS for your contador".Translate())
        ]));
        ReportSections.Add(_customSection);
    }

    private static string StatementTitle() =>
        NonprofitCountries.For(App.CompanyManager?.CompanyData).Statement(LanguageServiceTranslationProvider.Instance).ShortTitle;

    private const string TaxReturnSummaryKey = "action:tax-return-summary";
    private const string SendToAccountantKey = "action:send-to-accountant";
    private const string GifiFileKey = "action:gifi-file";
    private const string DatevExportKey = "action:datev-export";
    private const string PohodaExportKey = "action:pohoda-export";
    private const string DominioExportKey = "action:dominio-export";
    private const string CzechFlatTaxKey = "action:czech-flat-tax";

    private static ReportListItem Report(string templateName, string name, string description) =>
        new(ReportListItemKind.Template, templateName, name, description, templateName);

    /// <summary>Saved templates are keyed apart from the built-in ones, since a user can name a template anything.</summary>
    private static string SavedTemplateKey(string name) => "saved:" + name;

    /// <summary>
    /// Marks the starred rows, fills Favorites, and shows only the rows that match the search.
    /// </summary>
    private void RefreshReportList()
    {
        var rows = AllReportRows.ToList();
        var byKey = new Dictionary<string, ReportListItem>();
        foreach (var row in rows.Where(r => r.CanFavorite))
            byKey.TryAdd(row.FavoriteKey, row);

        foreach (var row in rows)
            row.IsFavorite = row.CanFavorite && _favoriteKeys.Contains(row.FavoriteKey);
        _favoritesSection.Items = _favoriteKeys.Select(byKey.GetValueOrDefault).OfType<ReportListItem>().ToList();

        var search = ReportSearchText.Trim();
        var showTaxSummary = ShowTaxSummary;
        var country = App.CompanyManager?.CompanyData?.Settings.Company.Country;
        foreach (var section in ReportSections)
            section.Show(section.Items.Where(r => IsOffered(r, showTaxSummary, country) && r.Matches(search)));

        HasNoReportMatches = ReportSections.All(s => !s.HasVisibleItems);
    }

    private static bool IsOffered(ReportListItem row, bool showTaxSummary, string? country) => row.Kind switch
    {
        ReportListItemKind.TaxReturnSummary => showTaxSummary,
        ReportListItemKind.GifiFile => AccountantExportAvailability.OffersGifi(country),
        ReportListItemKind.DatevExport => AccountantExportAvailability.OffersDatev(country),
        ReportListItemKind.DominioExport => AccountantExportAvailability.OffersDominio(country),
        ReportListItemKind.PohodaExport or ReportListItemKind.CzechFlatTax => CzechPack.IsOn(country),
        ReportListItemKind.Template when row.TemplateName == ReportTemplateFactory.TemplateNames.StatementOfActivities =>
            NonprofitPack.IsOn(App.CompanyManager?.CompanyData?.Settings) && App.HasPremiumFeatures,
        ReportListItemKind.Template when row.TemplateName == ReportTemplateFactory.TemplateNames.FunctionalExpenses =>
            NonprofitPack.IsOn(App.CompanyManager?.CompanyData?.Settings) && App.HasPremiumFeatures
            && NonprofitCountries.For(App.CompanyManager?.CompanyData).AnalysesExpensesByFunction,
        _ => true
    };

    private void LoadFavorites() =>
        _favoriteKeys = [.. App.CompanyManager?.CompanyData?.Settings.FavoriteReports ?? []];

    /// <summary>Writes the starred rows to the company's settings, which save with the company file.</summary>
    private void SaveFavorites()
    {
        var settings = App.CompanyManager?.CompanyData?.Settings;
        if (settings == null)
            return;

        settings.FavoriteReports = [.. _favoriteKeys];
        App.CompanyManager?.MarkAsChanged();
    }

    [RelayCommand]
    private void ToggleFavorite(ReportListItem? row)
    {
        if (row is not { CanFavorite: true })
            return;

        if (!_favoriteKeys.Remove(row.FavoriteKey))
            _favoriteKeys.Add(row.FavoriteKey);
        SaveFavorites();
        RefreshReportList();
    }

    /// <summary>Does what clicking the row's report does: picks its template, or opens its window.</summary>
    [RelayCommand]
    private void OpenReport(ReportListItem? row)
    {
        switch (row?.Kind)
        {
            case ReportListItemKind.Template or ReportListItemKind.SavedTemplate:
                SelectTemplate(row.TemplateName);
                break;
            case ReportListItemKind.TaxReturnSummary:
                OpenTaxSummary();
                break;
            case ReportListItemKind.SendToAccountant:
                OpenSendToAccountant();
                break;
            case ReportListItemKind.GifiFile:
                App.GifiExportModalViewModel?.Open();
                break;
            case ReportListItemKind.DatevExport:
                App.DatevExportModalViewModel?.Open();
                break;
            case ReportListItemKind.PohodaExport:
                App.PohodaExportModalViewModel?.Open();
                break;
            case ReportListItemKind.DominioExport:
                App.DominioExportModalViewModel?.Open();
                break;
            case ReportListItemKind.CzechFlatTax:
                App.CzechFlatTaxModalViewModel?.Open();
                break;
            case ReportListItemKind.ChartPicker:
                IsChartPickerOpen = true;
                break;
        }
    }

    #endregion

    #region Wizard Step Management

    [ObservableProperty]
    private int _currentStep = 1;

    [ObservableProperty]
    private bool _step1Completed;

    [ObservableProperty]
    private bool _step2Completed;

    [ObservableProperty]
    private string _currentStepTitle = "Template & Settings";

    partial void OnCurrentStepChanged(int value)
    {
        CurrentStepTitle = value switch
        {
            1 => "Template & Settings",
            2 => "Layout Designer",
            3 => "Preview & Export",
            _ => "Template & Settings"
        };
    }

    public bool IsStep1 => CurrentStep == 1;
    public bool IsStep2 => CurrentStep == 2;
    public bool IsStep3 => CurrentStep == 3;

    // Step indicator state properties
    public bool IsStep1Active => CurrentStep >= 1;
    public bool IsStep2Active => CurrentStep >= 2 || Step1Completed;
    public bool IsStep3Active => CurrentStep >= 3 || Step2Completed;
    public bool IsConnector1Active => CurrentStep > 1 || Step1Completed;
    public bool IsConnector2Active => CurrentStep > 2 || Step2Completed;

    // Show checkmark only when completed AND past that step (not currently on it)
    public bool IsStep1CompletedAndPast => Step1Completed && CurrentStep > 1;
    public bool IsStep2CompletedAndPast => Step2Completed && CurrentStep > 2;

    public bool CanGoBack => CurrentStep > 1;
    public bool CanGoNext => CurrentStep < 3;
    public bool IsOnFinalStep => CurrentStep == 3;

    /// <summary>
    /// Function to confirm discarding unsaved changes. Set by AppShellViewModel.
    /// Returns true if changes should be discarded (continue), false to cancel.
    /// </summary>
    public Func<Task<bool>>? ConfirmDiscardChangesAsync { get; set; }

    [RelayCommand]
    private void OpenSendToAccountant() => App.SendToAccountantModalViewModel?.Open();

    /// <summary>Whether the company is in Canada or the United States, the countries whose tax form the summary fills in.</summary>
    public bool ShowTaxSummary => App.CompanyManager?.CompanyData is { } data && TaxSummaryService.HasSummary(data);

    [RelayCommand]
    private void OpenTaxSummary() => App.TaxSummaryModalViewModel?.Open();

    [RelayCommand]
    private async Task GoToPreviousStepAsync()
    {
        if (CurrentStep > 1)
        {
            // Check for unsaved changes when going back from step 2 (Layout Designer)
            if (CurrentStep == 2 && HasUnsavedChanges)
            {
                if (ConfirmDiscardChangesAsync != null)
                {
                    var shouldContinue = await ConfirmDiscardChangesAsync();
                    if (!shouldContinue)
                    {
                        return; // User cancelled, don't go back
                    }
                }
            }

            // Reset completion flags when going back
            if (CurrentStep == 3)
            {
                Step2Completed = false;
            }
            else if (CurrentStep == 2)
            {
                Step1Completed = false;
                // Preserve chart selections and date preset before reloading template
                // (will be restored in ApplyConfigurationToPageSettings after template loads)
                _chartTypesToPreserve = Configuration.Filters.SelectedChartTypes.ToList();
                _datePresetToPreserve = SelectedDatePreset;

                // Clear undo history and reload the template to discard layout changes
                UndoRedoManager.Clear();
                LoadTemplate(SelectedTemplateName);

                // Clears the radio selection for a point-in-time report, mirroring OnSelectedTemplateNameChanged, which does not fire when the name has not changed.
                if (!IsDateRangeEnabled)
                {
                    foreach (var option in DatePresets)
                        option.IsSelected = false;
                }
            }

            CurrentStep--;
            NotifyStepChanged();
        }
    }

    /// <summary>
    /// Restores chart selections from a list of chart types.
    /// </summary>
    private void RestoreChartSelections(List<ChartDataType> chartTypes)
    {
        Configuration.Filters.SelectedChartTypes.Clear();
        Configuration.Filters.SelectedChartTypes.AddRange(chartTypes);

        foreach (var chart in AvailableCharts)
        {
            chart.IsSelected = chartTypes.Contains(chart.ChartType);
        }
    }

    private void NotifyStepChanged()
    {
        OnPropertyChanged(nameof(IsStep1));
        OnPropertyChanged(nameof(IsStep2));
        OnPropertyChanged(nameof(IsStep3));
        OnPropertyChanged(nameof(IsStep1Active));
        OnPropertyChanged(nameof(IsStep2Active));
        OnPropertyChanged(nameof(IsStep3Active));
        OnPropertyChanged(nameof(IsConnector1Active));
        OnPropertyChanged(nameof(IsConnector2Active));
        OnPropertyChanged(nameof(IsStep1CompletedAndPast));
        OnPropertyChanged(nameof(IsStep2CompletedAndPast));
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanGoNext));
        OnPropertyChanged(nameof(IsOnFinalStep));
    }

    [RelayCommand]
    private void GoToNextStep()
    {
        if (CurrentStep < 3)
        {
            if (CurrentStep == 1)
            {
                if (!IsChartPickerOpen && IsCustomerStatement && SelectedStatementCustomer == null)
                {
                    HasStatementCustomerError = true;
                    return;
                }

                Step1Completed = true;
                ApplyFiltersToConfiguration();
            }
            else if (CurrentStep == 2)
            {
                Step2Completed = true;
                GeneratePreview();
            }

            CurrentStep++;
            NotifyStepChanged();
        }
    }

    #endregion

    #region Step 1 - Template & Settings

    /// <summary>Whether step 1 shows the chart picker, for a report made of charts, in place of the report list.</summary>
    [ObservableProperty]
    private bool _isChartPickerOpen;

    [ObservableProperty]
    private int _tablePropertiesTabIndex;

    partial void OnIsChartPickerOpenChanged(bool value)
    {
        // Opening the chart picker resets template state, so a disabled date range does not carry over and the name reflects a custom report.
        if (value)
        {
            IsDateRangeEnabled = true;
            ReportName = ReportTemplateFactory.TemplateNames.Custom;
            Configuration.Title = ReportTemplateFactory.TemplateNames.Custom;
            PageOrientation = PageOrientation.Landscape;
            Configuration.PageOrientation = PageOrientation.Landscape;
        }
    }

    [RelayCommand]
    private void CloseChartPicker() => IsChartPickerOpen = false;

    [RelayCommand]
    private void SetTablePropertiesTab(string tabIndex)
    {
        if (int.TryParse(tabIndex, out var index))
        {
            TablePropertiesTabIndex = index;
        }
    }

    [ObservableProperty]
    private string _selectedTemplateName = ReportTemplateFactory.TemplateNames.Custom;

    [ObservableProperty]
    private string _reportName = "Untitled Report";

    partial void OnReportNameChanged(string value)
    {
        // Keep configuration title in sync with the report name
        Configuration.Title = value;

        // Keep export file path in sync with report name so switching templates
        // doesn't overwrite a previously exported file.
        if (!string.IsNullOrEmpty(ExportFilePath))
        {
            var dir = Path.GetDirectoryName(ExportFilePath) ?? "";
            var ext = Path.GetExtension(ExportFilePath);
            var newName = string.IsNullOrWhiteSpace(value) ? "Report" : value;
            ExportFilePath = Path.Combine(dir, $"{newName}{ext}");
        }

        PageSettingsRefreshRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Chart types to preserve during template reload (when going back from step 2).
    /// </summary>
    private List<ChartDataType>? _chartTypesToPreserve;

    /// <summary>
    /// Date preset to preserve during template reload (when going back from step 2).
    /// </summary>
    private string? _datePresetToPreserve;

    [ObservableProperty]
    private string _selectedDatePreset = DatePresetNames.ThisMonth;

    [ObservableProperty]
    private DateTimeOffset? _customStartDate;

    [ObservableProperty]
    private DateTimeOffset? _customEndDate;

    [ObservableProperty]
    private bool _isCustomDateRange;

    [ObservableProperty]
    private bool _isDateRangeEnabled = true;

    [ObservableProperty]
    private TransactionType _selectedTransactionType = TransactionType.Revenue;

    public ObservableCollection<DatePresetOption> DatePresets { get; } = [];

    // Chart selection - all charts in one list, use IsSelected property
    public ObservableCollection<ChartOption> AvailableCharts { get; } = [];

    // Chart categories for grouped display
    public ObservableCollection<ChartCategoryGroup> ChartCategories { get; } = [];

    /// <summary>Whether the chosen template is the Customer Statement, which asks for a customer.</summary>
    public bool IsCustomerStatement => SelectedTemplateName == ReportTemplateFactory.TemplateNames.CustomerStatement;

    public ObservableCollection<CustomerOption> StatementCustomerOptions { get; } = [];

    [ObservableProperty]
    private CustomerOption? _selectedStatementCustomer;

    [ObservableProperty]
    private bool _hasStatementCustomerError;

    public string StatementCustomerErrorMessage => "Please select a customer.".Translate();

    partial void OnSelectedStatementCustomerChanged(CustomerOption? value)
    {
        if (value != null)
            HasStatementCustomerError = false;
    }

    [ObservableProperty]
    private bool _showStatementActivity;

    partial void OnShowStatementActivityChanged(bool value)
    {
        if (!IsCustomerStatement)
            return;

        IsDateRangeEnabled = value;
        if (value && !DatePresets.Any(o => o.IsSelected))
            SelectDatePreset(DatePresets.FirstOrDefault(o => o.Name == DatePresetNames.LastMonth));
    }

    private void LoadStatementCustomers()
    {
        var selectedId = SelectedStatementCustomer?.Id;
        OptionLoader.Fill(StatementCustomerOptions,
            OptionLoader.Customers(App.CompanyManager?.CompanyData).AsOptions<CustomerOption>());
        SelectedStatementCustomer = StatementCustomerOptions.FirstOrDefault(c => c.Id == selectedId);
    }

    /// <summary>Whether the chosen template is Sales by Customer, which can narrow to one customer's sales.</summary>
    public bool IsSalesByCustomer => SelectedTemplateName == ReportTemplateFactory.TemplateNames.SalesByCustomer;

    public ObservableCollection<CustomerOption> SalesCustomerOptions { get; } = [];

    [ObservableProperty]
    private CustomerOption? _selectedSalesCustomer;

    private void LoadSalesCustomers()
    {
        var selectedId = SelectedSalesCustomer?.Id;
        OptionLoader.Fill(SalesCustomerOptions,
            OptionLoader.Customers(App.CompanyManager?.CompanyData).AsOptions<CustomerOption>(),
            new CustomerOption { Name = "All Customers" });
        SelectedSalesCustomer = SalesCustomerOptions.FirstOrDefault(c => c.Id == selectedId) ?? SalesCustomerOptions[0];
    }

    partial void OnSelectedTemplateNameChanged(string value)
    {
        IsDateRangeEnabled = value switch
        {
            ReportTemplateFactory.TemplateNames.BalanceSheet => false,
            ReportTemplateFactory.TemplateNames.CustomerStatement => ShowStatementActivity,
            _ => true
        };
        OnPropertyChanged(nameof(IsCustomerStatement));
        HasStatementCustomerError = false;
        if (IsCustomerStatement)
            LoadStatementCustomers();
        OnPropertyChanged(nameof(IsSalesByCustomer));
        if (IsSalesByCustomer)
            LoadSalesCustomers();
        LoadTemplate(value);

        // A nonprofit's statement reports a whole year, usually the one just finished.
        if (value is ReportTemplateFactory.TemplateNames.StatementOfActivities or ReportTemplateFactory.TemplateNames.FunctionalExpenses)
            SelectDatePreset(DatePresets.FirstOrDefault(o => o.Name == DatePresetNames.LastYear));

        // Clear radio button selection for point-in-time reports where date range is disabled
        if (!IsDateRangeEnabled)
        {
            foreach (var option in DatePresets)
                option.IsSelected = false;
        }
    }

    partial void OnSelectedDatePresetChanged(string value)
    {
        IsCustomDateRange = value == DatePresetNames.Custom;
        OnPropertyChanged(nameof(SelectedDatePresetOption));

        // Step 1 hands the range over on Next; in the designer the report already exists, so the
        // range has to reach it now. Going through PageSettingsDatePreset records it for undo.
        if (CurrentStep == 2)
        {
            ApplyDateRangeToConfiguration();
            PageSettingsDatePreset = value;
        }
    }

    partial void OnCustomStartDateChanged(DateTimeOffset? value) => OnCustomDatesChanged();

    partial void OnCustomEndDateChanged(DateTimeOffset? value) => OnCustomDatesChanged();

    private void OnCustomDatesChanged()
    {
        if (_applyingCustomPeriod)
            return;

        ApplyDesignerCustomDates();
        ShowCustomDatesAsPeriod();
    }

    /// <summary>The years a custom range can be picked from, newest first: from the first record to this year.</summary>
    public ObservableCollection<int> CustomPeriodYears { get; } = [];

    /// <summary>The choices beside the year: all of it, or one month.</summary>
    public IReadOnlyList<CustomMonthOption> CustomPeriodMonths { get; } =
    [
        new(null, "Whole Year".Translate()),
        .. Enumerable.Range(1, 12).Select(m => new CustomMonthOption(m, System.Globalization.CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(m).Translate()))
    ];

    [ObservableProperty]
    private int? _customPeriodYear;

    [ObservableProperty]
    private CustomMonthOption? _customPeriodMonth;

    private bool _applyingCustomPeriod;

    partial void OnIsCustomDateRangeChanged(bool value)
    {
        if (!value)
            return;

        var earliest = App.CompanyManager?.CompanyData?.GetEarliestDate().Year ?? DateTime.Today.Year;
        _applyingCustomPeriod = true;
        var selected = CustomPeriodYear;
        CustomPeriodYears.Clear();
        for (var year = DateTime.Today.Year; year >= earliest; year--)
            CustomPeriodYears.Add(year);
        CustomPeriodYear = selected;
        _applyingCustomPeriod = false;
    }

    partial void OnCustomPeriodYearChanged(int? value) => ApplyCustomPeriod();

    partial void OnCustomPeriodMonthChanged(CustomMonthOption? value) => ApplyCustomPeriod();

    /// <summary>Fills in the custom dates from the year and month picked. A month picked first means this year's.</summary>
    private void ApplyCustomPeriod()
    {
        if (_applyingCustomPeriod || (CustomPeriodYear == null && CustomPeriodMonth == null))
            return;

        _applyingCustomPeriod = true;
        CustomPeriodYear ??= DateTime.Today.Year;
        var (start, end) = DatePresetNames.YearOrMonth(CustomPeriodYear.Value, CustomPeriodMonth?.Month);
        CustomStartDate = new DateTimeOffset(start);
        CustomEndDate = new DateTimeOffset(end);
        _applyingCustomPeriod = false;

        ApplyDesignerCustomDates();
    }

    /// <summary>Shows the year and month that dates typed by hand make up, and clears them when the dates are neither.</summary>
    private void ShowCustomDatesAsPeriod()
    {
        int? year = null;
        CustomMonthOption? month = null;
        if (CustomStartDate?.Date is { Day: 1 } start && CustomEndDate?.Date is { } end)
        {
            if (DatePresetNames.YearOrMonth(start.Year).End == end && start.Month == 1)
            {
                year = start.Year;
                month = CustomPeriodMonths[0];
            }
            else if (DatePresetNames.YearOrMonth(start.Year, start.Month).End == end)
            {
                year = start.Year;
                month = CustomPeriodMonths[start.Month];
            }
        }

        _applyingCustomPeriod = true;
        CustomPeriodYear = year;
        CustomPeriodMonth = month;
        _applyingCustomPeriod = false;
    }

    private void ApplyDesignerCustomDates()
    {
        if (CurrentStep != 2 || !IsCustomDateRange)
            return;

        ApplyDateRangeToConfiguration();
        PageSettingsRefreshRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Gets or sets the selected date preset option for ComboBox binding in the properties panel.
    /// </summary>
    public DatePresetOption? SelectedDatePresetOption
    {
        get => DatePresets.FirstOrDefault(p => p.IsSelected);
        set
        {
            if (value != null)
                SelectDatePreset(value);
        }
    }

    [RelayCommand]
    private void ToggleChart(ChartOption chart)
    {
        chart.IsSelected = !chart.IsSelected;
    }

    [RelayCommand]
    private void ToggleSelectAllInCategory(ChartCategoryGroup category)
    {
        category.ToggleSelectAll();
    }

    [RelayCommand]
    private void SelectTemplate(string? templateName)
    {
        if (!string.IsNullOrEmpty(templateName))
        {
            SelectedTemplateName = templateName;
            IsChartPickerOpen = false;

            foreach (var row in AllReportRows)
                row.IsSelected = row.TemplateName == templateName;
        }
    }

    [RelayCommand]
    private void SelectDatePreset(DatePresetOption? preset)
    {
        if (preset != null)
        {
            SelectedDatePreset = preset.Name;

            // Update IsSelected on all date preset options
            foreach (var option in DatePresets)
            {
                option.IsSelected = option.Name == preset.Name;
            }
        }
    }

    #endregion

    #region Step 2 - Layout Designer

    [ObservableProperty]
    private ReportConfiguration _configuration = new();

    [ObservableProperty]
    private ReportElementBase? _selectedElement;

    /// <summary>
    /// Event raised when an element's properties change and the canvas needs to refresh.
    /// </summary>
    public event EventHandler<ReportElementBase>? ElementPropertyChanged;
    public event EventHandler? PageSettingsRefreshRequested;
    public event EventHandler? TemplateLoaded;
    public event EventHandler? PreviewFitToWindowRequested;
    public event EventHandler? CanvasRefreshRequested;

    partial void OnSelectedElementChanged(ReportElementBase? oldValue, ReportElementBase? newValue)
    {
        // Unsubscribe from old element
        if (oldValue != null)
        {
            oldValue.PropertyChanged -= OnElementPropertyChanged;
            oldValue.PropertyChanging -= OnElementPropertyChanging;
        }

        // Subscribe to new element
        if (newValue != null)
        {
            newValue.PropertyChanged += OnElementPropertyChanged;
            newValue.PropertyChanging += OnElementPropertyChanging;
        }

        OnPropertyChanged(nameof(SelectedChartElement));
        OnPropertyChanged(nameof(SelectedChartDataTypeOption));
        OnPropertyChanged(nameof(SelectedChartStyleOption));
        OnPropertyChanged(nameof(SelectedGeoLevelOption));
        OnPropertyChanged(nameof(SelectedLabelElement));
        OnPropertyChanged(nameof(SelectedImageElement));
        OnPropertyChanged(nameof(SelectedImageFileName));
        OnPropertyChanged(nameof(HasSelectedImage));
        OnPropertyChanged(nameof(SelectedTableElement));
        OnPropertyChanged(nameof(IsSelectedTableMaxRowsUnlimited));
        OnPropertyChanged(nameof(SelectedDateRangeElement));
        OnPropertyChanged(nameof(SelectedSummaryElement));
        OnPropertyChanged(nameof(IsChartSelected));
        OnPropertyChanged(nameof(IsLabelSelected));
        OnPropertyChanged(nameof(IsImageSelected));
        OnPropertyChanged(nameof(IsTableSelected));
        OnPropertyChanged(nameof(IsDateRangeSelected));
        OnPropertyChanged(nameof(IsSummarySelected));
        OnPropertyChanged(nameof(SelectedAccountingTableElement));
        OnPropertyChanged(nameof(IsAccountingTableSelected));
        OnPropertyChanged(nameof(ShowSectionHeaderColors));
        OnPropertyChanged(nameof(ShowTotalColors));
        OnPropertyChanged(nameof(ShowIncomeComparison));
        OnPropertyChanged(nameof(IsDistributionChartSelected));
        OnPropertyChanged(nameof(IsGeographicChartSelected));
    }

    private void OnElementPropertyChanging(object? sender, ElementPropertyChangingEventArgs e)
    {
        if (sender is ReportElementBase element)
        {
            // Skip ZOrder and Bounds - these are tracked through other mechanisms
            if (e.PropertyName is "ZOrder" or "Bounds")
                return;

            // Skip no-op changes (can happen during binding round-trips, e.g. when
            // NumericUpDown writes back the same value it just received)
            if (Equals(e.OldValue, e.NewValue))
                return;

            // For position/size changes, create a coalescing move/resize action.
            if (e.PropertyName is "X" or "Y" or "Width" or "Height")
            {
                // PropertyChanging fires before the change, so element still has old values
                var oldBounds = (element.X, element.Y, element.Width, element.Height);
                var newBounds = oldBounds;
                switch (e.PropertyName)
                {
                    case "X": newBounds.Item1 = (double)e.NewValue!; break;
                    case "Y": newBounds.Item2 = (double)e.NewValue!; break;
                    case "Width": newBounds.Item3 = (double)e.NewValue!; break;
                    case "Height": newBounds.Item4 = (double)e.NewValue!; break;
                }

                var isResize = e.PropertyName is "Width" or "Height";
                UndoRedoManager.RecordAction(new MoveResizeElementAction(
                    Configuration, element.Id, oldBounds, newBounds, isResize));
                return;
            }

            UndoRedoManager.RecordAction(new ElementPropertyChangeAction(
                Configuration,
                element.Id,
                element.DisplayName,
                e.PropertyName,
                e.OldValue,
                e.NewValue));
        }
    }

    private void OnElementPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (sender is ReportElementBase element)
        {
            // Raise event to notify view to refresh element content
            ElementPropertyChanged?.Invoke(this, element);

            // When the accounting table report type changes, update color property visibility
            if (e.PropertyName == nameof(AccountingTableReportElement.ReportType))
            {
                OnPropertyChanged(nameof(ShowSectionHeaderColors));
                OnPropertyChanged(nameof(ShowTotalColors));
                OnPropertyChanged(nameof(ShowIncomeComparison));
            }
        }
    }

    // Static empty instances to prevent null-traversal binding errors when no element is selected.
    // These are never added to Configuration, so PropertyChanging subscriptions won't fire on them.
    private static readonly ChartReportElement EmptyChart = new();
    private static readonly LabelReportElement EmptyLabel = new();
    private static readonly ImageReportElement EmptyImage = new();
    private static readonly TableReportElement EmptyTable = new();
    private static readonly DateRangeReportElement EmptyDateRange = new();
    private static readonly SummaryReportElement EmptySummary = new();
    private static readonly AccountingTableReportElement EmptyAccountingTable = new();

    // Typed accessors for element-specific properties (never null to avoid binding errors)
    public ChartReportElement SelectedChartElement => (SelectedElement as ChartReportElement) ?? EmptyChart;
    public LabelReportElement SelectedLabelElement => (SelectedElement as LabelReportElement) ?? EmptyLabel;
    public ImageReportElement SelectedImageElement => (SelectedElement as ImageReportElement) ?? EmptyImage;
    public string SelectedImageFileName => string.IsNullOrEmpty(SelectedImageElement.ImagePath)
        ? string.Empty
        : Path.GetFileName(SelectedImageElement.ImagePath);
    public bool HasSelectedImage => !string.IsNullOrEmpty(SelectedImageElement.ImagePath);
    public TableReportElement SelectedTableElement => (SelectedElement as TableReportElement) ?? EmptyTable;

    public bool IsSelectedTableMaxRowsUnlimited
    {
        get => SelectedTableElement.MaxRows == 0;
        set
        {
            if (SelectedElement is TableReportElement table)
                table.MaxRows = value ? 0 : 10;
            OnPropertyChanged();
        }
    }

    public DateRangeReportElement SelectedDateRangeElement => (SelectedElement as DateRangeReportElement) ?? EmptyDateRange;
    public SummaryReportElement SelectedSummaryElement => (SelectedElement as SummaryReportElement) ?? EmptySummary;
    public AccountingTableReportElement SelectedAccountingTableElement => (SelectedElement as AccountingTableReportElement) ?? EmptyAccountingTable;

    /// <summary>
    /// Whether the selected accounting table's report type produces section header rows.
    /// </summary>
    public bool ShowSectionHeaderColors => SelectedAccountingTableElement.ReportType
        is not (AccountingReportType.AccountsReceivableAging or AccountingReportType.AccountsPayableAging or AccountingReportType.CustomerStatement
            or AccountingReportType.SalesByCustomer or AccountingReportType.ExpensesBySupplier or AccountingReportType.PayrollSummary
            or AccountingReportType.InventoryValuation or AccountingReportType.OpenInvoices or AccountingReportType.UnpaidBills
            or AccountingReportType.SalesTaxLiability);

    /// <summary>
    /// Whether the selected accounting table can show comparison columns, which only an Income Statement has.
    /// </summary>
    public bool ShowIncomeComparison => SelectedAccountingTableElement.ReportType == AccountingReportType.IncomeStatement;

    /// <summary>
    /// Whether the selected accounting table's report type produces total/grand total rows.
    /// </summary>
    public bool ShowTotalColors => SelectedAccountingTableElement.ReportType
        is AccountingReportType.BalanceSheet or AccountingReportType.AccountsReceivableAging or AccountingReportType.AccountsPayableAging
            or AccountingReportType.CustomerStatement
            or AccountingReportType.SalesByCustomer or AccountingReportType.ExpensesBySupplier or AccountingReportType.PayrollSummary
            or AccountingReportType.Rentals or AccountingReportType.AssetRegister or AccountingReportType.TrialBalance
            or AccountingReportType.InventoryValuation or AccountingReportType.OpenInvoices or AccountingReportType.UnpaidBills
            or AccountingReportType.SalesTaxLiability or AccountingReportType.StatementOfActivities or AccountingReportType.FunctionalExpenses;

    /// <summary>
    /// Gets or sets the selected chart style as a ChartStyleOption for the ComboBox binding.
    /// Converts between ChartStyleOption and ReportChartStyle.
    /// </summary>
    public ChartStyleOption? SelectedChartStyleOption
    {
        get => SelectedChartElement is { } chart
            ? ChartStyleOptions.FirstOrDefault(o => o.Value == chart.ChartStyle)
            : null;
        set
        {
            if (value != null && SelectedChartElement is { } chart)
            {
                chart.ChartStyle = value.Value;
                OnPropertyChanged();
            }
        }
    }

    /// <summary>
    /// The level the selected chart groups by, for the ComboBox binding.
    /// </summary>
    public GeoLevelOption? SelectedGeoLevelOption
    {
        get => GeoLevelOptions.FirstOrDefault(o => o.Value == SelectedChartElement.GeoLevel);
        set
        {
            if (value != null && SelectedElement is ChartReportElement chart)
            {
                chart.GeoLevel = value.Value;
                OnPropertyChanged();
            }
        }
    }

    /// <summary>
    /// Whether the selected chart groups by where somebody is, which is what a level applies to.
    /// </summary>
    public bool IsGeographicChartSelected => SelectedChartElement.ChartType.GroupsByPlace();

    // Type checking properties for conditional visibility
    public bool IsChartSelected => SelectedElement is ChartReportElement;
    public bool IsLabelSelected => SelectedElement is LabelReportElement;
    public bool IsImageSelected => SelectedElement is ImageReportElement;
    public bool IsTableSelected => SelectedElement is TableReportElement;
    public bool IsDateRangeSelected => SelectedElement is DateRangeReportElement;
    public bool IsSummarySelected => SelectedElement is SummaryReportElement;
    public bool IsAccountingTableSelected => SelectedElement is AccountingTableReportElement;

    /// <summary>
    /// Whether the selected chart is a distribution/pie chart that benefits from legend display.
    /// </summary>
    public bool IsDistributionChartSelected => SelectedChartElement.ChartType is
        ChartDataType.WorldMap or
        ChartDataType.RevenueDistribution or
        ChartDataType.ExpensesDistribution or
        ChartDataType.ReturnReasons or
        ChartDataType.LossReasons or
        ChartDataType.ReturnsByCategory or
        ChartDataType.LossesByCategory or
        ChartDataType.ReturnsByProduct or
        ChartDataType.LossesByProduct or
        ChartDataType.CountriesOfOrigin or
        ChartDataType.CountriesOfDestination or
        ChartDataType.CompaniesOfOrigin or
        ChartDataType.CompaniesOfDestination or
        ChartDataType.AccountantsTransactions or
        ChartDataType.TopCustomersByRevenue or
        ChartDataType.CustomerPaymentStatus or
        ChartDataType.ActiveVsInactiveCustomers;

    [ObservableProperty]
    private bool _showGrid = true;

    [ObservableProperty]
    private int _gridSize = 10;

    [ObservableProperty]
    private bool _snapToGrid = true;

    [ObservableProperty]
    private double _canvasWidth = 1123;

    [ObservableProperty]
    private double _canvasHeight = 794;

    [ObservableProperty]
    private double _zoomLevel = 1.0;

    [ObservableProperty]
    private bool _isElementPanelExpanded = true;

    private bool _isApplyingPageWidth;

    /// <summary>
    /// Opens or closes the element panel because the page changed width. Not saved, since it is
    /// not the user's choice.
    /// </summary>
    public void SetElementPanelExpandedForWidth(bool expanded)
    {
        _isApplyingPageWidth = true;
        try
        {
            IsElementPanelExpanded = expanded;
        }
        finally
        {
            _isApplyingPageWidth = false;
        }
    }

    #region Page Management

    [ObservableProperty]
    private int _currentDesignerPage = 1;

    /// <summary>
    /// Callback to get the viewport center position from the canvas (page number, local X, local Y).
    /// Set by the View code-behind when the canvas is available.
    /// </summary>
    public Func<(int PageNumber, double LocalX, double LocalY)>? GetViewportCenter { get; set; }

    public bool CanDeletePage => Configuration.PageCount > 1;

    [RelayCommand]
    private void AddPage() => InsertPage(Configuration.PageCount + 1);

    /// <summary>Adds a blank page as page <paramref name="newPageNumber"/>, moving the pages from there on down one.</summary>
    private void InsertPage(int newPageNumber)
    {
        var action = new AddPageAction(Configuration, newPageNumber);
        UndoRedoManager.RecordAction(action);
        action.Redo();
        OnPropertyChanged(nameof(CanDeletePage));

        // The redraw is asked for first, so the canvas waits for the new page to exist before scrolling to it.
        CanvasRefreshRequested?.Invoke(this, EventArgs.Empty);
        CurrentDesignerPage = newPageNumber;
        PageScrollRequested?.Invoke(this, newPageNumber);
    }

    /// <summary>Raised to bring a page into view, such as one just added.</summary>
    public event EventHandler<int>? PageScrollRequested;

    private void DeletePage(int pageToDelete)
    {
        if (Configuration.PageCount <= 1) return;

        var elementsOnPage = Configuration.Elements
            .Where(e => e.PageNumber == pageToDelete).ToList();

        // Record undo action before making changes
        UndoRedoManager.RecordAction(new DeletePageAction(Configuration, pageToDelete, elementsOnPage));

        foreach (var element in elementsOnPage)
        {
            Configuration.Elements.Remove(element);
        }

        // Renumber elements on higher pages
        foreach (var element in Configuration.Elements.Where(e => e.PageNumber > pageToDelete))
        {
            element.PageNumber--;
        }

        Configuration.PageCount--;

        // Navigate to a valid page
        if (CurrentDesignerPage > Configuration.PageCount)
        {
            CurrentDesignerPage = Configuration.PageCount;
        }

        SelectedElement = null;
        OnPropertyChanged(nameof(CanDeletePage));
        CanvasRefreshRequested?.Invoke(this, EventArgs.Empty);
    }

    [ObservableProperty]
    private bool _isPageContextMenuOpen;

    [ObservableProperty]
    private double _pageContextMenuX;

    [ObservableProperty]
    private double _pageContextMenuY;

    private int _pageContextMenuPage;

    /// <summary>Opens the page menu for <paramref name="pageNumber"/>, the page that was right-clicked.</summary>
    public void ShowPageContextMenu(double x, double y, int pageNumber)
    {
        _pageContextMenuPage = pageNumber;
        PageContextMenuX = x;
        PageContextMenuY = y;
        IsPageContextMenuOpen = true;
    }

    [RelayCommand]
    private void HidePageContextMenu() => IsPageContextMenuOpen = false;

    [RelayCommand]
    private void PageContextMenuAddPage()
    {
        HidePageContextMenu();
        InsertPage(_pageContextMenuPage + 1);
    }

    [RelayCommand]
    private void PageContextMenuDeletePage()
    {
        HidePageContextMenu();
        DeletePage(_pageContextMenuPage);
    }

    #endregion

    #region Context Menu

    [ObservableProperty]
    private bool _isContextMenuOpen;

    [ObservableProperty]
    private double _contextMenuX;

    [ObservableProperty]
    private double _contextMenuY;

    /// <summary>
    /// Shows the context menu at the specified position.
    /// </summary>
    public void ShowContextMenu(double x, double y)
    {
        ContextMenuX = x;
        ContextMenuY = y;
        IsContextMenuOpen = true;
    }

    [RelayCommand]
    private void HideContextMenu()
    {
        IsContextMenuOpen = false;
    }

    [RelayCommand]
    private void ContextMenuBringToFront()
    {
        BringToFront();
        HideContextMenu();
    }

    [RelayCommand]
    private void ContextMenuSendToBack()
    {
        SendToBack();
        HideContextMenu();
    }

    [RelayCommand]
    private void ContextMenuDuplicate()
    {
        DuplicateSelectedElements();
        HideContextMenu();
    }

    [RelayCommand]
    private void ContextMenuDelete()
    {
        DeleteSelectedElements();
        HideContextMenu();
    }

    #endregion

    [ObservableProperty]
    private bool _isSaveTemplateOpen;

    [ObservableProperty]
    private bool _showSaveConfirmation;

    [ObservableProperty]
    private bool _showNoChangesMessage;

    public UndoRedoManager UndoRedoManager { get; } = new();

    /// <summary>
    /// Gets whether the report has unsaved changes (changes since last save).
    /// </summary>
    public bool HasUnsavedChanges => UndoRedoManager.HasUnsavedChanges;

    /// <summary>
    /// ViewModel for the undo/redo button group control.
    /// </summary>
    public UndoRedoButtonGroupViewModel UndoRedoViewModel { get; }

    public ObservableCollection<ReportElementBase> SelectedElements { get; } = [];

    // Properties for toolbar button enabling
    public bool HasSelectedElements => SelectedElements.Count > 0;
    public bool HasMultipleSelectedElements => SelectedElements.Count > 1;

    private void NotifySelectionChanged()
    {
        OnPropertyChanged(nameof(HasSelectedElements));
        OnPropertyChanged(nameof(HasMultipleSelectedElements));
    }

    [RelayCommand]
    private void SelectElement(ReportElementBase? element)
    {
        SelectedElements.Clear();
        if (element != null)
        {
            SelectedElements.Add(element);
            SelectedElement = element;
        }
        else
        {
            SelectedElement = null;
        }
        NotifySelectionChanged();
    }

    [RelayCommand]
    private void ClearSelection()
    {
        SelectedElements.Clear();
        SelectedElement = null;
        NotifySelectionChanged();
    }

    /// <summary>
    /// Syncs selection from the canvas control.
    /// </summary>
    public void SyncSelection(List<ReportElementBase> selectedElements)
    {
        SelectedElements.Clear();
        foreach (var element in selectedElements)
        {
            SelectedElements.Add(element);
        }
        SelectedElement = selectedElements.FirstOrDefault();
        NotifySelectionChanged();
    }

    partial void OnConfigurationChanged(ReportConfiguration value)
    {
        _ = value;
        UpdateCanvasDimensions();
    }

    private void UpdateCanvasDimensions()
    {
        var (width, height) = PageDimensions.GetDimensions(Configuration.PageSize, Configuration.PageOrientation);
        CanvasWidth = width;
        CanvasHeight = height;
    }

    [RelayCommand]
    private void AddElement(ReportElementType elementType)
    {
        // Get element dimensions first so we can center it
        var (width, height) = elementType switch
        {
            ReportElementType.Chart => (300.0, 200.0),
            ReportElementType.Table => (400.0, 200.0),
            ReportElementType.Label => (200.0, 40.0),
            ReportElementType.Image => (150.0, 150.0),
            ReportElementType.DateRange => (200.0, 30.0),
            ReportElementType.Summary => (200.0, 120.0),
            ReportElementType.AccountingTable => (500.0, 600.0),
            _ => (200.0, 40.0)
        };

        // Place at the center of the user's current viewport
        var viewportCenter = GetViewportCenter?.Invoke();
        int pageNumber;
        double centerX, centerY;

        if (viewportCenter.HasValue)
        {
            pageNumber = viewportCenter.Value.PageNumber;
            centerX = viewportCenter.Value.LocalX;
            centerY = viewportCenter.Value.LocalY;
        }
        else
        {
            // Fallback: top-left of content area on current page
            pageNumber = CurrentDesignerPage;
            var margins = Configuration.PageMargins;
            var headerHeight = Configuration.ShowHeader
                ? PageDimensions.GetHeaderHeight(Configuration.ShowCompanyDetails)
                : 0;
            centerX = margins.Left + width / 2;
            centerY = headerHeight + margins.Top + height / 2;
        }

        // Center the element on the viewport center point
        var elementX = centerX - width / 2;
        var elementY = centerY - height / 2;

        // Clamp to content bounds
        var (pageWidth, pageHeight) = PageDimensions.GetDimensions(Configuration.PageSize, Configuration.PageOrientation);
        var ml = Configuration.PageMargins.Left;
        var mr = Configuration.PageMargins.Right;
        var mt = Configuration.PageMargins.Top;
        var mb = Configuration.PageMargins.Bottom;
        var hh = Configuration.ShowHeader ? PageDimensions.GetHeaderHeight(Configuration.ShowCompanyDetails) : 0;
        var fh = Configuration.ShowFooter ? PageDimensions.FooterHeight : 0;
        var contentLeft = ml;
        var contentTop = hh + mt;
        var contentRight = pageWidth - mr;
        var contentBottom = pageHeight - fh - mb;

        elementX = Math.Max(contentLeft, Math.Min(elementX, contentRight - width));
        elementY = Math.Max(contentTop, Math.Min(elementY, contentBottom - height));

        ReportElementBase element = elementType switch
        {
            ReportElementType.Chart => new ChartReportElement { X = elementX, Y = elementY, Width = width, Height = height },
            ReportElementType.Table => new TableReportElement { X = elementX, Y = elementY, Width = width, Height = height },
            ReportElementType.Label => new LabelReportElement { X = elementX, Y = elementY, Width = width, Height = height },
            ReportElementType.Image => new ImageReportElement { X = elementX, Y = elementY, Width = width, Height = height },
            ReportElementType.DateRange => new DateRangeReportElement { X = elementX, Y = elementY, Width = width, Height = height },
            ReportElementType.Summary => new SummaryReportElement { X = elementX, Y = elementY, Width = width, Height = height },
            ReportElementType.AccountingTable => new AccountingTableReportElement { X = elementX, Y = elementY, Width = width, Height = height },
            _ => new LabelReportElement()
        };

        element.PageNumber = pageNumber;
        Configuration.AddElement(element);
        UndoRedoManager.RecordAction(new AddElementAction(Configuration, element));

        // Recording is suppressed while selection is set up, because a binding write-back of a rounded value would log a spurious move.
        UndoRedoManager.SuppressRecording = true;
        try
        {
            SelectedElement = element;
            SelectedElements.Clear();
            SelectedElements.Add(element);
            NotifySelectionChanged();
            OnPropertyChanged(nameof(Configuration));
        }
        finally
        {
            UndoRedoManager.SuppressRecording = false;
        }
    }

    [RelayCommand]
    private void DeleteSelectedElements()
    {
        foreach (var element in SelectedElements.ToList())
        {
            UndoRedoManager.RecordAction(new RemoveElementAction(Configuration, element));
            Configuration.RemoveElement(element.Id);
        }
        SelectedElements.Clear();
        SelectedElement = null;
        NotifySelectionChanged();
        OnPropertyChanged(nameof(Configuration));
    }

    [RelayCommand]
    private void DuplicateSelectedElements()
    {
        if (SelectedElements.Count == 0) return;

        var newElements = new List<ReportElementBase>();
        const double offset = 20; // Offset for duplicated elements

        foreach (var element in SelectedElements.ToList())
        {
            var clone = element.Clone();
            clone.X += offset;
            clone.Y += offset;

            // Clamp position to stay within canvas bounds
            clone.X = Math.Max(0, Math.Min(clone.X, CanvasWidth - clone.Width));
            clone.Y = Math.Max(0, Math.Min(clone.Y, CanvasHeight - clone.Height));

            Configuration.AddElement(clone);
            UndoRedoManager.RecordAction(new AddElementAction(Configuration, clone));
            newElements.Add(clone);
        }

        // Select the duplicated elements, suppress recording to avoid spurious
        // undo entries from binding write-backs during selection setup.
        UndoRedoManager.SuppressRecording = true;
        try
        {
            SelectedElements.Clear();
            foreach (var element in newElements)
            {
                SelectedElements.Add(element);
            }
            SelectedElement = newElements.FirstOrDefault();
            NotifySelectionChanged();
            OnPropertyChanged(nameof(Configuration));
        }
        finally
        {
            UndoRedoManager.SuppressRecording = false;
        }
    }

    [RelayCommand]
    private void Undo()
    {
        if (UndoRedoManager.CanUndo)
        {
            UndoRedoManager.Undo();
            OnPropertyChanged(nameof(Configuration));
        }
    }

    [RelayCommand]
    private void Redo()
    {
        if (UndoRedoManager.CanRedo)
        {
            UndoRedoManager.Redo();
            OnPropertyChanged(nameof(Configuration));
        }
    }

    [RelayCommand]
    private void BringToFront()
    {
        if (SelectedElement == null) return;
        if (Configuration.Elements.All(e => e == SelectedElement || e.ZOrder < SelectedElement.ZOrder)) return;

        var oldZOrders = Configuration.Elements.ToDictionary(e => e.Id, e => e.ZOrder);
        var maxZ = Configuration.Elements.Max(e => e.ZOrder);
        SelectedElement.ZOrder = maxZ + 1;
        var newZOrders = Configuration.Elements.ToDictionary(e => e.Id, e => e.ZOrder);

        UndoRedoManager.RecordAction(new ZOrderChangeAction(Configuration, oldZOrders, newZOrders, "Bring to Front".Translate()));
        OnPropertyChanged(nameof(Configuration));
    }

    [RelayCommand]
    private void SendToBack()
    {
        if (SelectedElement == null) return;
        if (Configuration.Elements.All(e => e == SelectedElement || e.ZOrder > SelectedElement.ZOrder)) return;

        var oldZOrders = Configuration.Elements.ToDictionary(e => e.Id, e => e.ZOrder);
        var minZ = Configuration.Elements.Min(e => e.ZOrder);

        foreach (var element in Configuration.Elements)
        {
            if (element.Id != SelectedElement.Id)
                element.ZOrder++;
        }
        SelectedElement.ZOrder = minZ;

        var newZOrders = Configuration.Elements.ToDictionary(e => e.Id, e => e.ZOrder);
        UndoRedoManager.RecordAction(new ZOrderChangeAction(Configuration, oldZOrders, newZOrders, "Send to Back".Translate()));
        OnPropertyChanged(nameof(Configuration));
    }

    [RelayCommand]
    private void AlignElements(ElementAlignment alignment)
    {
        if (SelectedElements.Count == 0) return;

        var oldBounds = SelectedElements.ToDictionary(e => e.Id, e => e.BoundsWithPage);

        if (SelectedElements.Count == 1)
        {
            // Single element: align to canvas
            var element = SelectedElements[0];
            switch (alignment)
            {
                case ElementAlignment.Left:
                    element.X = 0;
                    break;
                case ElementAlignment.Right:
                    element.X = CanvasWidth - element.Width;
                    break;
                case ElementAlignment.Top:
                    element.Y = 0;
                    break;
                case ElementAlignment.Bottom:
                    element.Y = CanvasHeight - element.Height;
                    break;
                case ElementAlignment.CenterH:
                    element.X = (CanvasWidth - element.Width) / 2;
                    break;
                case ElementAlignment.CenterV:
                    element.Y = (CanvasHeight - element.Height) / 2;
                    break;
            }
        }
        else
        {
            // Multiple elements: align to first selected element
            var reference = SelectedElements[0];
            foreach (var element in SelectedElements.Skip(1))
            {
                switch (alignment)
                {
                    case ElementAlignment.Left:
                        element.X = reference.X;
                        break;
                    case ElementAlignment.Right:
                        element.X = reference.X + reference.Width - element.Width;
                        break;
                    case ElementAlignment.Top:
                        element.Y = reference.Y;
                        break;
                    case ElementAlignment.Bottom:
                        element.Y = reference.Y + reference.Height - element.Height;
                        break;
                    case ElementAlignment.CenterH:
                        element.X = reference.X + (reference.Width - element.Width) / 2;
                        break;
                    case ElementAlignment.CenterV:
                        element.Y = reference.Y + (reference.Height - element.Height) / 2;
                        break;
                }
            }
        }

        var newBounds = SelectedElements.ToDictionary(e => e.Id, e => e.BoundsWithPage);
        if (newBounds.All(b => b.Value == oldBounds[b.Key])) return;
        UndoRedoManager.RecordAction(new BatchMoveResizeAction(Configuration, oldBounds, newBounds, "Align {0}".TranslateFormat(alignment)));
        OnPropertyChanged(nameof(Configuration));
    }

    [RelayCommand]
    private void DistributeElements(DistributeDirection direction)
    {
        if (SelectedElements.Count < 3) return;

        var oldBounds = SelectedElements.ToDictionary(e => e.Id, e => e.BoundsWithPage);

        var sorted = direction == DistributeDirection.Horizontal
            ? SelectedElements.OrderBy(e => e.X).ToList()
            : SelectedElements.OrderBy(e => e.Y).ToList();

        if (direction == DistributeDirection.Horizontal)
        {
            var totalWidth = sorted.Sum(e => e.Width);
            var minX = sorted.First().X;
            var maxX = sorted.Last().X + sorted.Last().Width;
            var spacing = (maxX - minX - totalWidth) / (sorted.Count - 1);

            var currentX = minX;
            foreach (var element in sorted)
            {
                element.X = currentX;
                currentX += element.Width + spacing;
            }
        }
        else
        {
            var totalHeight = sorted.Sum(e => e.Height);
            var minY = sorted.First().Y;
            var maxY = sorted.Last().Y + sorted.Last().Height;
            var spacing = (maxY - minY - totalHeight) / (sorted.Count - 1);

            var currentY = minY;
            foreach (var element in sorted)
            {
                element.Y = currentY;
                currentY += element.Height + spacing;
            }
        }

        var newBounds = SelectedElements.ToDictionary(e => e.Id, e => e.BoundsWithPage);
        if (newBounds.All(b => b.Value == oldBounds[b.Key])) return;
        UndoRedoManager.RecordAction(new BatchMoveResizeAction(Configuration, oldBounds, newBounds, "Distribute {0}".TranslateFormat(direction.ToString())));
        OnPropertyChanged(nameof(Configuration));
    }

    [RelayCommand]
    private void MatchSize(MatchSizeMode mode)
    {
        if (SelectedElements.Count < 2) return;

        var oldBounds = SelectedElements.ToDictionary(e => e.Id, e => e.BoundsWithPage);
        var reference = SelectedElements[0];

        foreach (var element in SelectedElements.Skip(1))
        {
            switch (mode)
            {
                case MatchSizeMode.Width:
                    element.Width = reference.Width;
                    break;
                case MatchSizeMode.Height:
                    element.Height = reference.Height;
                    break;
                case MatchSizeMode.Both:
                    element.Width = reference.Width;
                    element.Height = reference.Height;
                    break;
            }
        }

        var newBounds = SelectedElements.ToDictionary(e => e.Id, e => e.BoundsWithPage);
        if (newBounds.All(b => b.Value == oldBounds[b.Key])) return;
        UndoRedoManager.RecordAction(new BatchMoveResizeAction(Configuration, oldBounds, newBounds, "Match {0}".TranslateFormat(mode.ToString())));
        OnPropertyChanged(nameof(Configuration));
    }

    [RelayCommand]
    private void ZoomIn()
    {
        ZoomLevel = Math.Min(Controls.Reports.SkiaReportDesignCanvas.MaxZoom, ZoomLevel + 0.1);
    }

    [RelayCommand]
    private void ZoomOut()
    {
        ZoomLevel = Math.Max(Controls.Reports.SkiaReportDesignCanvas.MinZoom, ZoomLevel - 0.1);
    }

    [RelayCommand]
    private async Task BrowseImagePathAsync()
    {
        if (SelectedElement is not ImageReportElement) return;

        var topLevel = App.DesktopMainWindow;

        if (topLevel?.StorageProvider != null)
        {
            var filters = new[]
            {
                new FilePickerFileType("Image files") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp", "*.gif"] }
            };

            var result = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Select Image",
                AllowMultiple = false,
                FileTypeFilter = filters
            });

            if (result.Count > 0)
            {
                SelectedImageElement.ImagePath = result[0].Path.LocalPath;
                OnPropertyChanged(nameof(SelectedImageElement));
                OnPropertyChanged(nameof(SelectedImageFileName));
                OnPropertyChanged(nameof(HasSelectedImage));
                OnPropertyChanged(nameof(Configuration));
            }
        }
    }

    [RelayCommand]
    private void RemoveImage()
    {
        if (SelectedElement is not ImageReportElement) return;
        SelectedImageElement.ImagePath = string.Empty;
        OnPropertyChanged(nameof(SelectedImageElement));
        OnPropertyChanged(nameof(SelectedImageFileName));
        OnPropertyChanged(nameof(HasSelectedImage));
        OnPropertyChanged(nameof(Configuration));
    }

    /// <summary>
    /// Returns true if we are editing an existing custom template (not a built-in template).
    /// </summary>
    private bool IsEditingCustomTemplate =>
        !string.IsNullOrEmpty(SelectedTemplateName) &&
        !ReportTemplateFactory.IsBuiltInTemplate(SelectedTemplateName);

    /// <summary>
    /// Saves the current configuration to the current custom template.
    /// </summary>
    private async Task<bool> SaveToCurrentTemplateAsync()
    {
        var savePoint = UndoRedoManager.SavePoint;
        var success = await _templateStorage.SaveTemplateAsync(Configuration, SelectedTemplateName);
        if (success)
        {
            LoadCustomTemplates();
            UndoRedoManager.MarkSaved(savePoint);
            // Show save confirmation message
            ShowSaveConfirmation = true;
            await Task.Delay(2000);
            ShowSaveConfirmation = false;
        }
        else
        {
            await App.ShowErrorDialogAsync(
                "Save Failed".Translate(),
                "Failed to save the template. Please check that you have write permissions to the templates folder.".Translate());
        }
        return success;
    }

    [RelayCommand]
    private async Task OpenSaveTemplate()
    {
        // If editing an existing custom template, save directly without showing modal
        if (IsEditingCustomTemplate)
        {
            if (!HasUnsavedChanges)
            {
                ShowNoChangesMessage = true;
                await Task.Delay(2000);
                ShowNoChangesMessage = false;
                return;
            }

            await SaveToCurrentTemplateAsync();
            return;
        }

        IsSaveTemplateOpen = true;
    }

    [RelayCommand]
    private void CloseSaveTemplate()
    {
        IsSaveTemplateOpen = false;
        _saveTemplateCompletionSource?.TrySetResult(false);
    }

    private TaskCompletionSource<bool>? _saveTemplateCompletionSource;

    /// <summary>
    /// Opens the save template modal and waits for it to close.
    /// Returns true if template was saved successfully, false if cancelled.
    /// </summary>
    public async Task<bool> OpenSaveTemplateAndWaitAsync()
    {
        // If editing an existing custom template, save directly without showing modal
        if (IsEditingCustomTemplate)
        {
            return await SaveToCurrentTemplateAsync();
        }

        _saveTemplateCompletionSource = new TaskCompletionSource<bool>();
        IsSaveTemplateOpen = true;
        return await _saveTemplateCompletionSource.Task;
    }

    #endregion

    #region Step 3 - Preview & Export

    public ObservableCollection<Bitmap> PreviewPageImages { get; } = new();

    [ObservableProperty]
    private ExportFormat _selectedExportFormat = ExportFormat.PDF;

    [ObservableProperty]
    private int _exportQuality = 95;

    [ObservableProperty]
    private string _exportFilePath = string.Empty;

    [ObservableProperty]
    private string _exportFileName = "Report";

    partial void OnExportFilePathChanged(string value)
    {
        // Sync file name from file path (without triggering a loop)
        var nameFromPath = Path.GetFileNameWithoutExtension(value);
        if (!string.IsNullOrEmpty(nameFromPath) && nameFromPath != _exportFileName)
        {
            _exportFileName = nameFromPath;
            OnPropertyChanged(nameof(ExportFileName));
        }
    }

    partial void OnExportFileNameChanged(string value)
    {
        // Sync file path from file name (without triggering a loop)
        if (!string.IsNullOrEmpty(ExportFilePath))
        {
            var dir = Path.GetDirectoryName(ExportFilePath) ?? "";
            var ext = Path.GetExtension(ExportFilePath);
            var newName = string.IsNullOrWhiteSpace(value) ? "Report" : value;
            var newPath = Path.Combine(dir, $"{newName}{ext}");
            if (newPath != _exportFilePath)
            {
                _exportFilePath = newPath;
                OnPropertyChanged(nameof(ExportFilePath));
            }
        }
    }

    [ObservableProperty]
    private bool _openAfterExport = true;

    [ObservableProperty]
    private double _previewZoom = 1.0;

    [ObservableProperty]
    private double _previewDisplayWidth = 612;

    [ObservableProperty]
    private bool _isExporting;

    [ObservableProperty]
    private string? _exportMessage;

    private void GeneratePreview()
    {
        try
        {
            var companyData = App.CompanyManager?.CompanyData;
            var (width, height) = PageDimensions.GetDimensions(Configuration.PageSize, Configuration.PageOrientation);

            // Store display width (original page width for zoom calculations)
            PreviewDisplayWidth = width;

            // Render at 2x resolution for sharper zoom, but display at original size
            const int resolutionMultiplier = 2;
            Configuration.Use24HourFormat = TimeZoneService.Is24HourFormat;
            Configuration.CompanyLogoPath = App.CompanyManager?.CurrentCompanyLogoPath;
            Configuration.MaxPieSlices = ChartSettingsService.GetMaxPieSlices();
            using var renderer = new ReportRenderer(Configuration, companyData, 1f, LanguageServiceTranslationProvider.Instance, App.ErrorLogger,
                Data.Regions.NameFor);

            // Dispose previous page bitmaps
            foreach (var bmp in PreviewPageImages)
                bmp.Dispose();
            PreviewPageImages.Clear();

            // Compute continuation plan for overflow handling
            renderer.ComputeContinuationPlan();
            var continuationPlan = renderer.GetContinuationPlan();
            var effectivePages = continuationPlan?.Pages ?? [];
            var pageCount = Math.Max(1, effectivePages.Count > 0 ? effectivePages.Count : Configuration.PageCount);

            if (effectivePages.Count > 0)
            {
                foreach (var effectivePage in effectivePages)
                {
                    using var skBitmap = renderer.CreateEffectivePagePreview(effectivePage, width * resolutionMultiplier, height * resolutionMultiplier);
                    var bitmap = ConvertToBitmap(skBitmap);
                    if (bitmap != null)
                        PreviewPageImages.Add(bitmap);
                }
            }
            else
            {
                for (int page = 1; page <= pageCount; page++)
                {
                    using var skBitmap = renderer.CreatePagePreview(page, width * resolutionMultiplier, height * resolutionMultiplier);
                    var bitmap = ConvertToBitmap(skBitmap);
                    if (bitmap != null)
                        PreviewPageImages.Add(bitmap);
                }
            }

            // Request fit-to-window after preview is generated
            PreviewFitToWindowRequested?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.Unknown, "Failed to generate report preview");
            foreach (var bmp in PreviewPageImages)
                bmp.Dispose();
            PreviewPageImages.Clear();
        }
    }

    /// <summary>The path with " (2)", " (3)" and so on added to its name until nothing the export writes exists yet, so an export never replaces an earlier one.</summary>
    private static string UnusedExportPath(string path, bool pageFiles)
    {
        if (!pageFiles)
            return UnusedPath.ForFile(path);

        // A report exported as one image per page writes name_p1, name_p2 and so on, so any of those counts as taken.
        return UnusedPath.ForFile(path, candidate =>
        {
            var dir = Path.GetDirectoryName(candidate) ?? "";
            return Directory.Exists(dir)
                   && Directory.EnumerateFiles(dir, $"{Path.GetFileNameWithoutExtension(candidate)}_p*{Path.GetExtension(candidate)}").Any();
        });
    }

    [RelayCommand]
    private async Task ExportReportAsync()
    {
        if (string.IsNullOrWhiteSpace(ExportFilePath))
        {
            ExportMessage = "Please specify a file path.";
            return;
        }

        IsExporting = true;
        ExportMessage = null;

        try
        {
            var companyData = App.CompanyManager?.CompanyData;
            Configuration.Use24HourFormat = TimeZoneService.Is24HourFormat;
            Configuration.CompanyLogoPath = App.CompanyManager?.CurrentCompanyLogoPath;
            Configuration.MaxPieSlices = ChartSettingsService.GetMaxPieSlices();
            using var renderer = new ReportRenderer(Configuration, companyData, PageDimensions.RenderScale, LanguageServiceTranslationProvider.Instance, App.ErrorLogger,
                Data.Regions.NameFor) { FreePlan = !App.HasPremiumFeatures };

            bool success;
            string exportPath;
            if (SelectedExportFormat == ExportFormat.PDF)
            {
                // PDF handles multi-page internally
                exportPath = UnusedExportPath(ExportFilePath, pageFiles: false);
                success = await renderer.ExportToPdfAsync(exportPath);
            }
            else
            {
                // Compute continuation plan for multi-page support
                renderer.ComputeContinuationPlan();
                var plan = renderer.GetContinuationPlan();
                var effectivePageCount = renderer.EffectivePageCount;
                exportPath = UnusedExportPath(ExportFilePath, pageFiles: effectivePageCount > 1);

                if (effectivePageCount > 1)
                {
                    // Multi-page image export: export each page as a separate file
                    var dir = Path.GetDirectoryName(exportPath) ?? "";
                    var baseName = Path.GetFileNameWithoutExtension(exportPath);
                    var ext = Path.GetExtension(exportPath);
                    success = true;

                    if (plan?.Pages.Count > 0)
                    {
                        foreach (var effectivePage in plan.Pages)
                        {
                            var pageFilePath = Path.Combine(dir, $"{baseName}_p{effectivePage.EffectivePageNumber}{ext}");
                            var pageSuccess = await renderer.ExportEffectivePageToImageAsync(pageFilePath, effectivePage, SelectedExportFormat, ExportQuality);
                            if (!pageSuccess) success = false;
                        }
                    }
                    else
                    {
                        for (int page = 1; page <= Configuration.PageCount; page++)
                        {
                            var pageFilePath = Path.Combine(dir, $"{baseName}_p{page}{ext}");
                            var pageSuccess = await renderer.ExportPageToImageAsync(pageFilePath, page, SelectedExportFormat, ExportQuality);
                            if (!pageSuccess) success = false;
                        }
                    }
                }
                else
                {
                    success = await renderer.ExportToImageAsync(exportPath, SelectedExportFormat, ExportQuality);
                }
            }

            if (success)
            {
                _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.ReportGenerated, ReportTelemetryContext());
                var doneMessage = exportPath == ExportFilePath
                    ? "Export completed successfully!"
                    : $"{Path.GetFileName(ExportFilePath)} already exists, so this was saved as {Path.GetFileName(exportPath)}.";
                ExportMessage = doneMessage;

                // Auto-dismiss success message after 5 seconds
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await Task.Delay(5000);
                        Dispatcher.UIThread.Post(() =>
                        {
                            if (ExportMessage == doneMessage)
                                ExportMessage = string.Empty;
                        });
                    }
                    catch (Exception ex)
                    {
                        App.ErrorLogger?.LogError(ex, ErrorCategory.Unknown, "Failed to auto-dismiss export message");
                    }
                });

                // Save export settings for next time
                await SaveExportSettingsAsync();

                if (OpenAfterExport && File.Exists(exportPath))
                {
                    Core.Platform.UrlHelper.SafeOpenUrl(new Uri(exportPath).AbsoluteUri);
                }
            }
            else
            {
                ExportMessage = "Export failed. Please check the file path and try again.";
            }
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.Export, "Failed to export report");
            ExportMessage = "The report couldn't be exported. Check that the folder still exists and try again.";
        }
        finally
        {
            IsExporting = false;
        }
    }

    [RelayCommand]
    private void SelectExportFormat(ExportFormat format)
    {
        SelectedExportFormat = format;
        // Update file extension if a path is already set
        if (!string.IsNullOrEmpty(ExportFilePath))
        {
            var dir = Path.GetDirectoryName(ExportFilePath) ?? "";
            var name = Path.GetFileNameWithoutExtension(ExportFilePath);
            var newExt = format.FileExtension();
            ExportFilePath = Path.Combine(dir, $"{name}{newExt}");
        }
    }

    [RelayCommand]
    private async Task BrowseExportPathAsync()
    {
        // Use last export directory, or default to Desktop
        var lastDir = App.SettingsService?.GlobalSettings.ReportExport.LastExportDirectory;
        var defaultPath = !string.IsNullOrEmpty(lastDir) && Directory.Exists(lastDir)
            ? lastDir
            : Environment.GetFolderPath(Environment.SpecialFolder.Desktop);

        var topLevel = App.DesktopMainWindow;

        if (topLevel?.StorageProvider != null)
        {
            var startFolder = await topLevel.StorageProvider.TryGetFolderFromPathAsync(defaultPath);
            var result = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Select Export Folder",
                SuggestedStartLocation = startFolder,
                AllowMultiple = false
            });

            if (result is { Count: > 0 })
            {
                var selectedDir = result[0].Path.LocalPath;
                var fileName = string.IsNullOrWhiteSpace(ExportFileName) ? "Report" : ExportFileName;
                var extension = SelectedExportFormat.FileExtension();
                ExportFilePath = Path.Combine(selectedDir, $"{fileName}{extension}");
            }
        }
    }

    private async Task SaveExportSettingsAsync()
    {
        if (App.SettingsService?.GlobalSettings.ReportExport is { } settings)
        {
            settings.LastExportDirectory = Path.GetDirectoryName(ExportFilePath);
            settings.OpenAfterExport = OpenAfterExport;
            await App.SettingsService.SaveGlobalSettingsAsync();
        }
    }

    #endregion

    #region Page Settings Properties

    [ObservableProperty]
    private PageSize _pageSize = PageSize.A4;

    [ObservableProperty]
    private PageOrientation _pageOrientation = PageOrientation.Landscape;

    [ObservableProperty]
    private double _marginTop = 40;

    [ObservableProperty]
    private double _marginRight = 40;

    [ObservableProperty]
    private double _marginBottom = 40;

    [ObservableProperty]
    private double _marginLeft = 40;

    [ObservableProperty]
    private bool _showHeader = true;

    [ObservableProperty]
    private bool _showFooter = true;

    [ObservableProperty]
    private bool _showPageNumbers = true;

    [ObservableProperty]
    private bool _showCompanyDetails;

    [ObservableProperty]
    private string _backgroundColor = AppColors.White;

    [ObservableProperty]
    private double _titleFontSize = 18;

    [ObservableProperty]
    private string _pageSettingsDatePreset = DatePresetNames.ThisMonth;

    public ObservableCollection<PageSize> PageSizes { get; } =
        new(Enum.GetValues<PageSize>());

    public ObservableCollection<PageOrientation> Orientations { get; } =
        new(Enum.GetValues<PageOrientation>());

    // Element property enum collections - uses GetDisplayName() extension method for consistent naming
    // Product Revenue Trend needs a product picked, which only the Analytics page offers, so a report has nothing to draw for it.
    public ObservableCollection<ChartDataTypeOption> ChartTypeOptions { get; } =
        new(Enum.GetValues<ChartDataType>()
            .Where(t => t != ChartDataType.ProductRevenueTrend)
            .Select(t => new ChartDataTypeOption(t, t.GetDisplayName().Translate())));

    /// <summary>
    /// Gets or sets the selected chart data type option, syncing with SelectedChartElement.ChartType.
    /// </summary>
    public ChartDataTypeOption? SelectedChartDataTypeOption
    {
        get => SelectedElement is ChartReportElement
            ? ChartTypeOptions.FirstOrDefault(o => o.Value == SelectedChartElement.ChartType)
            : null;
        set
        {
            if (SelectedElement is ChartReportElement && value != null)
            {
                SelectedChartElement.ChartType = value.Value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsDistributionChartSelected));
                OnPropertyChanged(nameof(IsGeographicChartSelected));
                OnPropertyChanged(nameof(SelectedGeoLevelOption));
            }
        }
    }

    public ObservableCollection<GeoLevelOption> GeoLevelOptions { get; } =
    [
        new(GeoLevel.Country, "Country".Translate()),
        new(GeoLevel.Region, "Region".Translate()),
        new(GeoLevel.City, "City".Translate())
    ];

    public ObservableCollection<ChartStyleOption> ChartStyleOptions { get; } =
    [
        new(ReportChartStyle.Bar, "Column"),
        new(ReportChartStyle.Line, "Line"),
        new(ReportChartStyle.StepLine, "Step Line"),
        new(ReportChartStyle.Area, "Area"),
        new(ReportChartStyle.Scatter, "Scatter")
    ];

    public ObservableCollection<ImageScaleMode> ImageScaleModes { get; } =
        new(Enum.GetValues<ImageScaleMode>());

    public ObservableCollection<AccountingReportType> AccountingReportTypes { get; } =
        new(Enum.GetValues<AccountingReportType>());

    public ObservableCollection<IncomeComparison> IncomeComparisons { get; } =
        new(Enum.GetValues<IncomeComparison>());

    public ObservableCollection<TableSortOrder> TableSortOrders { get; } =
        new(Enum.GetValues<TableSortOrder>());

    public ObservableCollection<TransactionType> TransactionTypes { get; } =
        new(Enum.GetValues<TransactionType>());

    public ObservableCollection<TransactionType> SummaryTransactionTypes { get; } =
        [TransactionType.Revenue, TransactionType.Expenses];

    public ObservableCollection<HorizontalTextAlignment> HorizontalAlignments { get; } =
        new(Enum.GetValues<HorizontalTextAlignment>());

    public ObservableCollection<VerticalTextAlignment> VerticalAlignments { get; } =
        new(Enum.GetValues<VerticalTextAlignment>());

    public ObservableCollection<string> FontFamilies { get; } =
        ["Segoe UI", "Arial", "Times New Roman", "Calibri", "Courier New", "Georgia", "Verdana", "Trebuchet MS", "DejaVu Sans", "Liberation Sans", "Noto Sans"];

    public ObservableCollection<string> DateFormats { get; } =
        ["MM/dd/yyyy", "dd/MM/yyyy", "yyyy-MM-dd", "MMMM d, yyyy", "MMM d, yyyy", "d MMMM yyyy", "d MMM yyyy"];

    // --- Page settings undo/redo helpers ---

    /// <summary>
    /// Captures the current page settings as a snapshot for undo/redo.
    /// </summary>
    private PageSettingsSnapshot CapturePageSettingsSnapshot() => new(
        PageSize, PageOrientation,
        MarginTop, MarginRight, MarginBottom, MarginLeft,
        ShowHeader, ShowFooter, ShowPageNumbers, ShowCompanyDetails,
        BackgroundColor, TitleFontSize, PageSettingsDatePreset);

    /// <summary>
    /// Records a page settings change for undo/redo using coalescing.
    /// Call BEFORE applying the change to Configuration (pass the pre-change snapshot).
    /// </summary>
    private void RecordPageSettingsChange(PageSettingsSnapshot before, PageSettingsSnapshot after)
    {
        if (before != after)
        {
            UndoRedoManager.RecordAction(new PageSettingsChangeAction(
                Configuration, before, after, ApplyPageSettingsSnapshot));
        }
    }

    // Partial methods to update Configuration immediately when page settings change
    partial void OnPageSizeChanged(PageSize oldValue, PageSize newValue)
    {
        var before = CapturePageSettingsSnapshot() with { PageSize = oldValue };
        Configuration.PageSize = newValue;
        UpdateCanvasDimensions();
        PageSettingsRefreshRequested?.Invoke(this, EventArgs.Empty);
        RecordPageSettingsChange(before, CapturePageSettingsSnapshot());
    }

    partial void OnPageOrientationChanged(PageOrientation oldValue, PageOrientation newValue)
    {
        var before = CapturePageSettingsSnapshot() with { PageOrientation = oldValue };
        Configuration.PageOrientation = newValue;
        UpdateCanvasDimensions();
        PageSettingsRefreshRequested?.Invoke(this, EventArgs.Empty);
        RecordPageSettingsChange(before, CapturePageSettingsSnapshot());
    }

    partial void OnMarginTopChanged(double oldValue, double newValue)
    {
        var before = CapturePageSettingsSnapshot() with { MarginTop = oldValue };
        Configuration.PageMargins = new ReportMargins(MarginLeft, newValue, MarginRight, MarginBottom);
        PageSettingsRefreshRequested?.Invoke(this, EventArgs.Empty);
        RecordPageSettingsChange(before, CapturePageSettingsSnapshot());
    }

    partial void OnMarginRightChanged(double oldValue, double newValue)
    {
        var before = CapturePageSettingsSnapshot() with { MarginRight = oldValue };
        Configuration.PageMargins = new ReportMargins(MarginLeft, MarginTop, newValue, MarginBottom);
        PageSettingsRefreshRequested?.Invoke(this, EventArgs.Empty);
        RecordPageSettingsChange(before, CapturePageSettingsSnapshot());
    }

    partial void OnMarginBottomChanged(double oldValue, double newValue)
    {
        var before = CapturePageSettingsSnapshot() with { MarginBottom = oldValue };
        Configuration.PageMargins = new ReportMargins(MarginLeft, MarginTop, MarginRight, newValue);
        PageSettingsRefreshRequested?.Invoke(this, EventArgs.Empty);
        RecordPageSettingsChange(before, CapturePageSettingsSnapshot());
    }

    partial void OnMarginLeftChanged(double oldValue, double newValue)
    {
        var before = CapturePageSettingsSnapshot() with { MarginLeft = oldValue };
        Configuration.PageMargins = new ReportMargins(newValue, MarginTop, MarginRight, MarginBottom);
        PageSettingsRefreshRequested?.Invoke(this, EventArgs.Empty);
        RecordPageSettingsChange(before, CapturePageSettingsSnapshot());
    }

    partial void OnShowHeaderChanged(bool oldValue, bool newValue)
    {
        var before = CapturePageSettingsSnapshot() with { ShowHeader = oldValue };
        Configuration.ShowHeader = newValue;
        PageSettingsRefreshRequested?.Invoke(this, EventArgs.Empty);
        RecordPageSettingsChange(before, CapturePageSettingsSnapshot());
    }

    partial void OnShowFooterChanged(bool oldValue, bool newValue)
    {
        var before = CapturePageSettingsSnapshot() with { ShowFooter = oldValue };
        Configuration.ShowFooter = newValue;
        PageSettingsRefreshRequested?.Invoke(this, EventArgs.Empty);
        RecordPageSettingsChange(before, CapturePageSettingsSnapshot());
    }

    partial void OnShowPageNumbersChanged(bool oldValue, bool newValue)
    {
        var before = CapturePageSettingsSnapshot() with { ShowPageNumbers = oldValue };
        Configuration.ShowPageNumbers = newValue;
        PageSettingsRefreshRequested?.Invoke(this, EventArgs.Empty);
        RecordPageSettingsChange(before, CapturePageSettingsSnapshot());
    }

    partial void OnShowCompanyDetailsChanged(bool oldValue, bool newValue)
    {
        var before = CapturePageSettingsSnapshot() with { ShowCompanyDetails = oldValue };
        Configuration.ShowCompanyDetails = newValue;
        PageSettingsRefreshRequested?.Invoke(this, EventArgs.Empty);
        RecordPageSettingsChange(before, CapturePageSettingsSnapshot());
    }

    partial void OnBackgroundColorChanged(string? oldValue, string newValue)
    {
        var before = CapturePageSettingsSnapshot() with { BackgroundColor = oldValue! };
        Configuration.BackgroundColor = newValue;
        PageSettingsRefreshRequested?.Invoke(this, EventArgs.Empty);
        RecordPageSettingsChange(before, CapturePageSettingsSnapshot());
    }

    partial void OnTitleFontSizeChanged(double oldValue, double newValue)
    {
        var before = CapturePageSettingsSnapshot() with { TitleFontSize = oldValue };
        Configuration.TitleFontSize = newValue;
        PageSettingsRefreshRequested?.Invoke(this, EventArgs.Empty);
        RecordPageSettingsChange(before, CapturePageSettingsSnapshot());
    }

    partial void OnPageSettingsDatePresetChanged(string? oldValue, string newValue)
    {
        var before = CapturePageSettingsSnapshot() with { DatePreset = oldValue! };
        Configuration.Filters.DatePresetName = newValue;

        // Sync the step-1 SelectedDatePreset so everything stays consistent
        SelectedDatePreset = newValue;
        foreach (var option in DatePresets)
        {
            option.IsSelected = option.Name == newValue;
        }

        PageSettingsRefreshRequested?.Invoke(this, EventArgs.Empty);
        RecordPageSettingsChange(before, CapturePageSettingsSnapshot());
    }

    private void ApplyPageSettingsSnapshot(PageSettingsSnapshot s)
    {
        PageSize = s.PageSize;
        PageOrientation = s.PageOrientation;
        MarginTop = s.MarginTop;
        MarginRight = s.MarginRight;
        MarginBottom = s.MarginBottom;
        MarginLeft = s.MarginLeft;
        ShowHeader = s.ShowHeader;
        ShowFooter = s.ShowFooter;
        ShowPageNumbers = s.ShowPageNumbers;
        ShowCompanyDetails = s.ShowCompanyDetails;
        BackgroundColor = s.BackgroundColor;
        TitleFontSize = s.TitleFontSize;
        PageSettingsDatePreset = s.DatePreset;

        SelectedDatePreset = s.DatePreset;
        foreach (var option in DatePresets)
        {
            option.IsSelected = option.Name == s.DatePreset;
        }

        UpdateCanvasDimensions();
        PageSettingsRefreshRequested?.Invoke(this, EventArgs.Empty);
        OnPropertyChanged(nameof(Configuration));
    }

    #endregion

    #region Save Template Properties

    [ObservableProperty]
    private string _saveTemplateName = string.Empty;

    [ObservableProperty]
    private string? _saveTemplateMessage;

    [RelayCommand]
    private async Task SaveTemplateAsync()
    {
        if (string.IsNullOrWhiteSpace(SaveTemplateName))
        {
            SaveTemplateMessage = "Please enter a template name.";
            return;
        }

        var storage = new ReportTemplateStorage();

        if (storage.TemplateExists(SaveTemplateName))
        {
            SaveTemplateMessage = "A template with this name already exists.";
            return;
        }

        var savePoint = UndoRedoManager.SavePoint;
        var success = await storage.SaveTemplateAsync(Configuration, SaveTemplateName);

        if (success)
        {
            // Close modal immediately
            IsSaveTemplateOpen = false;
            SaveTemplateMessage = null;

            // Update SelectedTemplateName to the new template name so subsequent saves
            // will save to this template directly (without showing the save modal)
            SelectedTemplateName = SaveTemplateName;

            // Refresh custom templates list
            LoadCustomTemplates();

            UndoRedoManager.MarkSaved(savePoint);

            // Show the "Saved" overlay notification
            ShowSaveConfirmation = true;
            await Task.Delay(2000);
            ShowSaveConfirmation = false;

            // Signal successful save to any waiting callers
            _saveTemplateCompletionSource?.TrySetResult(true);
        }
        else
        {
            SaveTemplateMessage = "Failed to save template. Please try again.";
        }
    }

    #endregion

    #region Delete Template Properties

    [ObservableProperty]
    private bool _isDeleteTemplateOpen;

    [ObservableProperty]
    private string _templateToDelete = string.Empty;

    [RelayCommand]
    private void OpenDeleteTemplate(string templateName)
    {
        TemplateToDelete = templateName;
        IsDeleteTemplateOpen = true;
    }

    [RelayCommand]
    private void CloseDeleteTemplate()
    {
        IsDeleteTemplateOpen = false;
        TemplateToDelete = string.Empty;
    }

    [RelayCommand]
    private void ConfirmDeleteTemplate()
    {
        if (string.IsNullOrEmpty(TemplateToDelete)) return;

        var success = _templateStorage.DeleteTemplate(TemplateToDelete);
        if (success)
        {
            // If we're deleting the currently selected template, clear selection state
            if (SelectedTemplateName == TemplateToDelete)
            {
                SelectedTemplateName = ReportTemplateFactory.TemplateNames.Custom;

                // Clear date range selection since the selected template was deleted
                foreach (var option in DatePresets)
                    option.IsSelected = false;
                SelectedDatePreset = string.Empty;
                IsCustomDateRange = false;
                CustomStartDate = null;
                CustomEndDate = null;
            }

            if (_favoriteKeys.Remove(SavedTemplateKey(TemplateToDelete)))
                SaveFavorites();

            // Refresh custom templates list
            LoadCustomTemplates();
        }

        IsDeleteTemplateOpen = false;
        TemplateToDelete = string.Empty;
    }

    #endregion

    #region Rename Template

    [ObservableProperty]
    private bool _isRenameTemplateOpen;

    [ObservableProperty]
    private string _templateToRename = string.Empty;

    [ObservableProperty]
    private string _renameTemplateNewName = string.Empty;

    [RelayCommand]
    private void OpenRenameTemplate(string templateName)
    {
        TemplateToRename = templateName;
        RenameTemplateNewName = templateName;
        IsRenameTemplateOpen = true;
    }

    [RelayCommand]
    private void CloseRenameTemplate()
    {
        IsRenameTemplateOpen = false;
        TemplateToRename = string.Empty;
        RenameTemplateNewName = string.Empty;
    }

    [RelayCommand]
    private async Task ConfirmRenameTemplateAsync()
    {
        if (string.IsNullOrEmpty(TemplateToRename) || string.IsNullOrEmpty(RenameTemplateNewName)) return;
        if (TemplateToRename == RenameTemplateNewName)
        {
            CloseRenameTemplate();
            return;
        }

        var success = await _templateStorage.RenameTemplateAsync(TemplateToRename, RenameTemplateNewName);
        if (success)
        {
            // If we're renaming the currently selected template, update the selection
            if (SelectedTemplateName == TemplateToRename)
            {
                SelectedTemplateName = RenameTemplateNewName;
            }

            var favorite = _favoriteKeys.IndexOf(SavedTemplateKey(TemplateToRename));
            if (favorite >= 0)
            {
                _favoriteKeys[favorite] = SavedTemplateKey(RenameTemplateNewName);
                SaveFavorites();
            }

            // Refresh custom templates list
            LoadCustomTemplates();
        }

        IsRenameTemplateOpen = false;
        TemplateToRename = string.Empty;
        RenameTemplateNewName = string.Empty;
    }

    #endregion

    #region Constructor & Initialization

    private readonly ReportTemplateStorage _templateStorage;

    public ReportsPageViewModel() : this(new ReportTemplateStorage())
    {
    }

    /// <summary>
    /// Takes the template store, so tests can keep it away from the user's saved templates.
    /// </summary>
    internal ReportsPageViewModel(ReportTemplateStorage templateStorage)
    {
        _templateStorage = templateStorage;
        UndoRedoViewModel = new UndoRedoButtonGroupViewModel(UndoRedoManager);
        UndoRedoViewModel.ActionPerformed += (_, _) => OnPropertyChanged(nameof(Configuration));

        // Load element panel and grid state from settings
        var uiSettings = App.SettingsService?.GlobalSettings.Ui;
        if (uiSettings != null)
        {
            _isElementPanelExpanded = !uiSettings.ReportsElementPanelCollapsed;
            _showGrid = uiSettings.ReportsShowGrid;
        }

        InitializeCollections();
        LoadTemplate(SelectedTemplateName);
        InitializeExportSettings();

        // Subscribe to language changes to refresh preview with updated translations
        LanguageService.Instance.LanguageChanged += OnLanguageChanged;

        // Subscribe to currency changes to regenerate any open report
        CurrencyService.CurrencyChanged += OnCurrencyChanged;
    }

    /// <summary>
    /// Called when the language changes. Refreshes the preview to update translations.
    /// </summary>
    private void OnLanguageChanged(object? sender, LanguageChangedEventArgs e)
    {
        // Notify property changes for any translated properties
        OnPropertyChanged(nameof(CurrentStepTitle));

        var selected = AllReportRows.FirstOrDefault(r => r.IsSelected)?.TemplateName;
        BuildReportSections();
        LoadCustomTemplates();
        foreach (var row in AllReportRows)
            row.IsSelected = selected != null && row.TemplateName == selected;
        OnPropertyChanged(nameof(DatePresets));

        // Refresh the preview and canvas to show translated content
        GeneratePreview();
        CanvasRefreshRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Called when the currency changes. Regenerates the preview and refreshes the canvas
    /// so any currently open report reflects the new currency.
    /// </summary>
    private void OnCurrencyChanged(object? sender, EventArgs e)
    {
        GeneratePreview();
        CanvasRefreshRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Refreshes the report design canvas (e.g. after company logo changes), and the report list, whose Tax Return Summary row follows the company's country.
    /// </summary>
    public void RefreshCanvas()
    {
        OnPropertyChanged(nameof(ShowTaxSummary));
        LoadFavorites();
        RefreshReportList();
        CanvasRefreshRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Cleans up event subscriptions when the view model is no longer needed.
    /// </summary>
    public void Cleanup()
    {
        LanguageService.Instance.LanguageChanged -= OnLanguageChanged;
        CurrencyService.CurrencyChanged -= OnCurrencyChanged;

        foreach (var bmp in PreviewPageImages)
            bmp.Dispose();
        PreviewPageImages.Clear();
    }

    /// <summary>
    /// Saves the element panel state when it changes.
    /// </summary>
    partial void OnIsElementPanelExpandedChanged(bool value)
    {
        if (_isApplyingPageWidth)
            return;

        var settings = App.SettingsService?.GlobalSettings;
        if (settings != null)
        {
            settings.Ui.ReportsElementPanelCollapsed = !value;
            _ = App.SettingsService?.SaveGlobalSettingsAsync();
        }
    }

    /// <summary>
    /// Saves the grid visibility state when it changes.
    /// </summary>
    partial void OnShowGridChanged(bool value)
    {
        var settings = App.SettingsService?.GlobalSettings;
        if (settings != null)
        {
            settings.Ui.ReportsShowGrid = value;
            _ = App.SettingsService?.SaveGlobalSettingsAsync();
        }
    }

    private void InitializeExportSettings()
    {
        // Load settings from persisted storage
        var settings = App.SettingsService?.GlobalSettings.ReportExport;
        if (settings != null)
            OpenAfterExport = settings.OpenAfterExport;

        // Set default export path to Desktop
        var desktopPath = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
        var extension = SelectedExportFormat.FileExtension();
        var defaultName = string.IsNullOrWhiteSpace(ReportName) ? "Report" : ReportName;
        ExportFilePath = Path.Combine(desktopPath, $"{defaultName}{extension}");
    }

    private void InitializeCollections()
    {
        LoadFavorites();
        BuildReportSections();
        LoadCustomTemplates();

        foreach (var preset in DatePresetNames.GetAllPresets())
        {
            DatePresets.Add(new DatePresetOption(preset));
        }

        // Load available charts
        InitializeChartOptions();
    }

    private void LoadCustomTemplates()
    {
        var saved = _templateStorage.GetSavedTemplateNames()
            .Select(name => new ReportListItem(ReportListItemKind.SavedTemplate, SavedTemplateKey(name), name, string.Empty, name)
            {
                IsSelected = name == SelectedTemplateName
            });
        _customSection.Items = [.. saved, _blankReportRow!, _chartReportRow!];
        RefreshReportList();
    }

    private void InitializeChartOptions()
    {
        AvailableCharts.Clear();
        ChartCategories.Clear();

        const string revenueColor = AppColors.MdBlue;
        const string revenueLight = AppColors.MdBlueLight;
        const string expenseColor = AppColors.MdRed;
        const string expenseLight = AppColors.MdRedLight;
        const string financialColor = AppColors.MdGreen;
        const string financialLight = AppColors.MdGreenLight;
        const string transactionColor = AppColors.MdOrange;
        const string transactionLight = AppColors.MdOrangeLight;
        const string geographicColor = AppColors.MdPurple;
        const string geographicLight = AppColors.MdPurpleLight;
        const string accountantColor = AppColors.MdCyan;
        const string accountantLight = AppColors.MdCyanLight;
        const string returnColor = AppColors.MdPink;
        const string returnLight = AppColors.MdPinkLight;
        const string lossColor = AppColors.MdBrown;
        const string lossLight = AppColors.MdBrownLight;
        const string customerColor = AppColors.MdIndigo;
        const string customerLight = AppColors.MdIndigoLight;

        var revenueCharts = new ObservableCollection<ChartOption>
        {
            new(ChartDataType.TotalRevenue, ChartDataType.TotalRevenue.GetDisplayName(), "Revenue over time", "Revenue", Icons.LineChart, revenueColor, revenueLight),
            new(ChartDataType.RevenueDistribution, ChartDataType.RevenueDistribution.GetDisplayName(), "Revenue by category", "Revenue", Icons.PieChart, revenueColor, revenueLight)
        };

        var expenseCharts = new ObservableCollection<ChartOption>
        {
            new(ChartDataType.TotalExpenses, ChartDataType.TotalExpenses.GetDisplayName(), "Expenses over time", "Expenses", Icons.LineChart, expenseColor, expenseLight),
            new(ChartDataType.ExpensesDistribution, ChartDataType.ExpensesDistribution.GetDisplayName(), "Expenses by category", "Expenses", Icons.PieChart, expenseColor, expenseLight)
        };

        var financialCharts = new ObservableCollection<ChartOption>
        {
            new(ChartDataType.TotalProfits, ChartDataType.TotalProfits.GetDisplayName(), "Profit over time", "Financial", Icons.TrendUp, financialColor, financialLight),
            new(ChartDataType.RevenueVsExpenses, ChartDataType.RevenueVsExpenses.GetDisplayName(), "Compare revenue and costs", "Financial", Icons.Compare, financialColor, financialLight)
        };

        var transactionCharts = new ObservableCollection<ChartOption>
        {
            new(ChartDataType.AverageTransactionValue, ChartDataType.AverageTransactionValue.GetDisplayName(), "Average transaction amounts", "Transactions", Icons.Payments, transactionColor, transactionLight),
            new(ChartDataType.TotalTransactions, ChartDataType.TotalTransactions.GetDisplayName(), "Transaction volume", "Transactions", Icons.RevenueChart, transactionColor, transactionLight),
            new(ChartDataType.AverageShippingCosts, ChartDataType.AverageShippingCosts.GetDisplayName(), "Mean shipping cost per period", "Transactions", Icons.Suppliers, transactionColor, transactionLight)
        };

        var geographicCharts = new ObservableCollection<ChartOption>
        {
            new(ChartDataType.WorldMap, ChartDataType.WorldMap.GetDisplayName(), "Sales distribution on a world map", "Geographic", Icons.Globe, geographicColor, geographicLight),
            new(ChartDataType.CountriesOfOrigin, ChartDataType.CountriesOfOrigin.GetDisplayName(), "Sales by origin country", "Geographic", Icons.MapPin, geographicColor, geographicLight),
            new(ChartDataType.CountriesOfDestination, ChartDataType.CountriesOfDestination.GetDisplayName(), "Sales by destination country", "Geographic", Icons.MapPin, geographicColor, geographicLight),
            new(ChartDataType.CompaniesOfOrigin, ChartDataType.CompaniesOfOrigin.GetDisplayName(), "Sales by supplier company", "Geographic", Icons.Departments, geographicColor, geographicLight),
            new(ChartDataType.CompaniesOfDestination, ChartDataType.CompaniesOfDestination.GetDisplayName(), "Sales by destination company", "Geographic", Icons.Departments, geographicColor, geographicLight)
        };

        var accountantCharts = new ObservableCollection<ChartOption>
        {
            new(ChartDataType.AccountantsTransactions, ChartDataType.AccountantsTransactions.GetDisplayName(), "Volume of transactions per accountant", "Personnel", Icons.Person, accountantColor, accountantLight)
        };

        var customerCharts = new ObservableCollection<ChartOption>
        {
            new(ChartDataType.TopCustomersByRevenue, ChartDataType.TopCustomersByRevenue.GetDisplayName(), "Highest revenue customers", "Customers", Icons.Customers, customerColor, customerLight),
            new(ChartDataType.CustomerPaymentStatus, ChartDataType.CustomerPaymentStatus.GetDisplayName(), "Payment status breakdown", "Customers", Icons.Payments, customerColor, customerLight),
            new(ChartDataType.CustomerGrowth, ChartDataType.CustomerGrowth.GetDisplayName(), "Customer acquisition trends", "Customers", Icons.GrowthChart, customerColor, customerLight),
            new(ChartDataType.CustomerLifetimeValue, ChartDataType.CustomerLifetimeValue.GetDisplayName(), "Average customer value", "Customers", Icons.Heart, customerColor, customerLight),
            new(ChartDataType.ActiveVsInactiveCustomers, ChartDataType.ActiveVsInactiveCustomers.GetDisplayName(), "Customer activity status", "Customers", Icons.Customers, customerColor, customerLight),
            new(ChartDataType.RentalsPerCustomer, ChartDataType.RentalsPerCustomer.GetDisplayName(), "Rental frequency by customer", "Customers", Icons.Key, customerColor, customerLight)
        };

        var returnCharts = new ObservableCollection<ChartOption>
        {
            new(ChartDataType.ReturnsOverTime, ChartDataType.ReturnsOverTime.GetDisplayName(), "Return trends", "Returns", Icons.Return, returnColor, returnLight),
            new(ChartDataType.ReturnReasons, ChartDataType.ReturnReasons.GetDisplayName(), "Why items are returned", "Returns", Icons.WarningCircle, returnColor, returnLight),
            new(ChartDataType.ReturnFinancialImpact, ChartDataType.ReturnFinancialImpact.GetDisplayName(), "Total cost of returns", "Returns", Icons.DollarSign, returnColor, returnLight),
            new(ChartDataType.ReturnsByCategory, ChartDataType.ReturnsByCategory.GetDisplayName(), "Return volume grouped by category", "Returns", Icons.Categories, returnColor, returnLight),
            new(ChartDataType.ReturnsByProduct, ChartDataType.ReturnsByProduct.GetDisplayName(), "Return volume grouped by product", "Returns", Icons.Products, returnColor, returnLight),
            new(ChartDataType.ExpenseVsRevenueReturns, ChartDataType.ExpenseVsRevenueReturns.GetDisplayName(), "Compare expense and revenue returns", "Returns", Icons.Compare, returnColor, returnLight)
        };

        var lossCharts = new ObservableCollection<ChartOption>
        {
            new(ChartDataType.LossesOverTime, ChartDataType.LossesOverTime.GetDisplayName(), "Loss trends", "Losses", Icons.LostDamaged, lossColor, lossLight),
            new(ChartDataType.LossReasons, ChartDataType.LossReasons.GetDisplayName(), "Why items are lost", "Losses", Icons.WarningCircle, lossColor, lossLight),
            new(ChartDataType.LossFinancialImpact, ChartDataType.LossFinancialImpact.GetDisplayName(), "Total cost of losses", "Losses", Icons.DollarSign, lossColor, lossLight),
            new(ChartDataType.LossesByCategory, ChartDataType.LossesByCategory.GetDisplayName(), "Loss volume grouped by category", "Losses", Icons.Categories, lossColor, lossLight),
            new(ChartDataType.LossesByProduct, ChartDataType.LossesByProduct.GetDisplayName(), "Loss volume grouped by product", "Losses", Icons.Products, lossColor, lossLight),
            new(ChartDataType.ExpenseVsRevenueLosses, ChartDataType.ExpenseVsRevenueLosses.GetDisplayName(), "Compare expense and revenue losses", "Losses", Icons.Compare, lossColor, lossLight)
        };

        // Add all charts to AvailableCharts (flat list for backward compatibility)
        foreach (var chart in revenueCharts) AvailableCharts.Add(chart);
        foreach (var chart in expenseCharts) AvailableCharts.Add(chart);
        foreach (var chart in financialCharts) AvailableCharts.Add(chart);
        foreach (var chart in transactionCharts) AvailableCharts.Add(chart);
        foreach (var chart in geographicCharts) AvailableCharts.Add(chart);
        foreach (var chart in accountantCharts) AvailableCharts.Add(chart);
        foreach (var chart in customerCharts) AvailableCharts.Add(chart);
        foreach (var chart in returnCharts) AvailableCharts.Add(chart);
        foreach (var chart in lossCharts) AvailableCharts.Add(chart);

        // Create category groups for grouped display
        ChartCategories.Add(new ChartCategoryGroup("Revenue", revenueCharts));
        ChartCategories.Add(new ChartCategoryGroup("Expenses", expenseCharts));
        ChartCategories.Add(new ChartCategoryGroup("Financial", financialCharts));
        ChartCategories.Add(new ChartCategoryGroup("Transactions", transactionCharts));
        ChartCategories.Add(new ChartCategoryGroup("Geographic", geographicCharts));
        ChartCategories.Add(new ChartCategoryGroup("Personnel", accountantCharts));
        ChartCategories.Add(new ChartCategoryGroup("Customers", customerCharts));
        ChartCategories.Add(new ChartCategoryGroup("Returns", returnCharts));
        ChartCategories.Add(new ChartCategoryGroup("Losses", lossCharts));
    }

    private void LoadTemplate(string templateName)
    {
        if (ReportTemplateFactory.IsBuiltInTemplate(templateName))
        {
            Configuration = ReportTemplateFactory.CreateFromTemplate(templateName);
            // The statement's name depends on the country the nonprofit reports in.
            if (templateName == ReportTemplateFactory.TemplateNames.StatementOfActivities)
                Configuration.Title = StatementTitle();
            UndoRedoManager.SuppressRecording = true;
            try { ApplyConfigurationToPageSettings(); }
            finally { UndoRedoManager.SuppressRecording = false; }
        }
        else
        {
            // Try to load custom template asynchronously
            Task.Run(async () =>
            {
                var config = await _templateStorage.LoadTemplateAsync(templateName);
                // Update configuration and page settings on UI thread
                await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    if (config == null)
                    {
                        // Show error message if template couldn't be loaded
                        await App.ShowErrorDialogAsync(
                            "Load Failed".Translate(),
                            "Failed to load the template '{0}'. The file may be corrupted or missing.".TranslateFormat(templateName));
                    }
                    Configuration = config ?? new ReportConfiguration();
                    UndoRedoManager.SuppressRecording = true;
                    try { ApplyConfigurationToPageSettings(); }
                    finally { UndoRedoManager.SuppressRecording = false; }
                    // Fire event to refresh canvas after template loads
                    TemplateLoaded?.Invoke(this, EventArgs.Empty);
                });
            });
        }
    }

    /// <summary>
    /// Applies the current configuration settings to the page setting properties.
    /// </summary>
    private void ApplyConfigurationToPageSettings()
    {
        // Update report name from configuration
        if (!string.IsNullOrEmpty(Configuration.Title))
        {
            ReportName = Configuration.Title;
        }

        // Update page settings from configuration
        PageSize = Configuration.PageSize;
        PageOrientation = Configuration.PageOrientation;
        MarginTop = Configuration.PageMargins.Top;
        MarginRight = Configuration.PageMargins.Right;
        MarginBottom = Configuration.PageMargins.Bottom;
        MarginLeft = Configuration.PageMargins.Left;
        ShowHeader = Configuration.ShowHeader;
        ShowFooter = Configuration.ShowFooter;
        ShowPageNumbers = Configuration.ShowPageNumbers;
        ShowCompanyDetails = Configuration.ShowCompanyDetails;
        BackgroundColor = Configuration.BackgroundColor;
        TitleFontSize = Configuration.TitleFontSize;

        // Check if we need to restore a preserved date preset (when going back from step 2)
        if (_datePresetToPreserve != null)
        {
            SelectedDatePreset = _datePresetToPreserve;
            PageSettingsDatePreset = _datePresetToPreserve;

            // Update IsSelected on all date preset options
            foreach (var option in DatePresets)
            {
                option.IsSelected = option.Name == _datePresetToPreserve;
            }

            _datePresetToPreserve = null;
        }
        else if (IsDateRangeEnabled &&
                 (string.IsNullOrEmpty(SelectedDatePreset) || !DatePresets.Any(o => o.IsSelected)))
        {
            // Only set a date preset if the user hasn't already selected one.
            // Default to "Last 30 days" when no selection exists.
            var defaultPreset = DatePresetNames.Last30Days;
            SelectedDatePreset = defaultPreset;
            PageSettingsDatePreset = defaultPreset;

            foreach (var option in DatePresets)
            {
                option.IsSelected = option.Name == defaultPreset;
            }
        }

        SelectedTransactionType = Configuration.Filters.TransactionType;

        // Check if we need to restore preserved chart selections (when going back from step 2)
        if (_chartTypesToPreserve != null)
        {
            RestoreChartSelections(_chartTypesToPreserve);
            _chartTypesToPreserve = null;
        }
        else
        {
            // Update selected charts - reset all and mark selected ones from configuration
            foreach (var chart in AvailableCharts)
            {
                chart.IsSelected = Configuration.Filters.SelectedChartTypes.Contains(chart.ChartType);
            }
        }

        UpdateCanvasDimensions();
        UndoRedoManager.Clear();
        OnPropertyChanged(nameof(Configuration));

        // Notify view to fit canvas to window
        TemplateLoaded?.Invoke(this, EventArgs.Empty);
    }

    private void ApplyDateRangeToConfiguration()
    {
        Configuration.Filters.DatePresetName = SelectedDatePreset;

        if (IsCustomDateRange)
        {
            Configuration.Filters.StartDate = CustomStartDate?.DateTime;
            Configuration.Filters.EndDate = CustomEndDate?.DateTime;
        }
        else if (!string.IsNullOrEmpty(SelectedDatePreset))
        {
            var data = App.CompanyManager?.CompanyData;
            var (start, end) = DatePresetNames.GetDateRange(SelectedDatePreset, data?.GetEarliestDate(), FinancialYear.For(data));
            Configuration.Filters.StartDate = start;
            Configuration.Filters.EndDate = end;
        }
    }

    /// <summary>
    /// Which report was made and in what format, for telemetry. A template the user saved is sent as
    /// "saved", since its name is whatever they typed.
    /// </summary>
    private string ReportTelemetryContext()
    {
        var template = IsChartPickerOpen
            ? ReportTemplateFactory.TemplateNames.Custom
            : ReportTemplateFactory.IsBuiltInTemplate(SelectedTemplateName) ? SelectedTemplateName : "saved";
        if (IsSalesByCustomer && !string.IsNullOrEmpty(Configuration.Filters.CustomerId))
            template += " (one customer)";
        return $"{template}:{SelectedExportFormat}";
    }

    private void ApplyFiltersToConfiguration()
    {
        // A report made in the chart picker is always landscape
        if (IsChartPickerOpen)
        {
            PageOrientation = PageOrientation.Landscape;
            Configuration.PageOrientation = PageOrientation.Landscape;
        }

        Configuration.Title = ReportName;
        Configuration.Filters.TransactionType = SelectedTransactionType;

        if (IsCustomerStatement)
        {
            Configuration.Filters.CustomerId = SelectedStatementCustomer?.Id;
            Configuration.Filters.StatementShowsActivity = ShowStatementActivity;
        }
        else if (IsSalesByCustomer)
        {
            Configuration.Filters.CustomerId = SelectedSalesCustomer?.Id is { Length: > 0 } id ? id : null;
        }

        // Set date format from DateFormatService for consistent X-axis labeling
        Configuration.Filters.DateFormat = DateFormatService.GetCurrentDotNetFormat();

        ApplyDateRangeToConfiguration();

        // Page-settings undo snapshots carry the preset. Left at the template's, undoing any page
        // setting in the designer would switch the report back to that range.
        UndoRedoManager.SuppressRecording = true;
        try { PageSettingsDatePreset = SelectedDatePreset; }
        finally { UndoRedoManager.SuppressRecording = false; }

        Configuration.Filters.SelectedChartTypes.Clear();
        foreach (var chart in AvailableCharts.Where(c => c.IsSelected))
        {
            Configuration.Filters.SelectedChartTypes.Add(chart.ChartType);
        }

        // Sync chart elements with selection (add new, remove deselected)
        SyncChartElementsWithSelection();

        // Notify view to sync canvas with new elements
        OnPropertyChanged(nameof(Configuration));
    }

    /// <summary>
    /// Syncs ChartReportElement objects with the selected chart types.
    /// Creates elements for newly selected charts, removes elements for deselected charts,
    /// and rearranges all chart elements in a grid layout.
    /// </summary>
    private void SyncChartElementsWithSelection()
    {
        // From the chart picker every non-chart element from a previous template goes, since this mode is charts only.
        if (IsChartPickerOpen)
        {
            foreach (var element in Configuration.Elements
                         .Where(e => e is not ChartReportElement && e is not DateRangeReportElement)
                         .ToList())
            {
                Configuration.RemoveElement(element.Id);
            }
        }

        var selectedChartTypes = Configuration.Filters.SelectedChartTypes.ToHashSet();

        var existingChartElements = Configuration.Elements
            .OfType<ChartReportElement>()
            .ToList();

        // Remove chart elements for deselected charts
        foreach (var chartElement in existingChartElements)
        {
            if (!selectedChartTypes.Contains(chartElement.ChartType))
            {
                Configuration.RemoveElement(chartElement.Id);
            }
        }

        // Get chart types that already have elements (after removal)
        var existingChartTypes = Configuration.Elements
            .OfType<ChartReportElement>()
            .Select(e => e.ChartType)
            .ToHashSet();

        // Add new chart elements for selected charts that don't have elements yet
        foreach (var chartType in Configuration.Filters.SelectedChartTypes)
        {
            if (!existingChartTypes.Contains(chartType))
            {
                Configuration.AddElement(new ChartReportElement
                {
                    ChartType = chartType,
                    X = 0,
                    Y = 0,
                    Width = 200,
                    Height = 150
                });
            }
        }

        // Rearrange all chart elements in a grid layout
        RearrangeChartElements();
    }

    /// <summary>
    /// Rearranges all chart elements in a grid layout.
    /// Only rearranges if HasManualChartLayout is false (no manual positioning has been done).
    /// </summary>
    private void RearrangeChartElements()
    {
        // Skip rearranging if user has manually positioned elements
        if (Configuration.HasManualChartLayout)
            return;

        var chartElements = Configuration.Elements
            .OfType<ChartReportElement>()
            .ToList();

        if (chartElements.Count == 0)
            return;

        // Use LayoutContext for consistent positioning that accounts for
        // top margin, date range space, and footer/bottom margin
        var context = new TemplateLayoutHelper.LayoutContext(Configuration);
        const double spacing = 10;

        // Determine grid dimensions based on number of charts
        var chartCount = chartElements.Count;
        int columns = chartCount <= 2 ? chartCount : (chartCount <= 4 ? 2 : 3);
        int rows = (int)Math.Ceiling((double)chartCount / columns);

        var cellWidth = (context.ContentWidth - (spacing * (columns - 1))) / columns;
        var cellHeight = (context.ContentHeight - (spacing * (rows - 1))) / rows;

        // Cap cell height so 1-2 charts don't stretch to fill the full page.
        // Use the same height as a 2-row layout (like 4 charts in a 2×2 grid).
        var maxCellHeight = (context.ContentHeight - spacing) / 2;
        cellHeight = Math.Min(cellHeight, maxCellHeight);

        // Position each chart element in the grid below date range area
        for (int i = 0; i < chartElements.Count; i++)
        {
            int row = i / columns;
            int col = i % columns;

            chartElements[i].X = context.MarginLeft + (col * (cellWidth + spacing));
            chartElements[i].Y = context.ContentTop + (row * (cellHeight + spacing));
            chartElements[i].Width = cellWidth;
            chartElements[i].Height = cellHeight;
        }
    }

    private static Bitmap? ConvertToBitmap(SKBitmap skBitmap)
    {
        try
        {
            using var image = SKImage.FromBitmap(skBitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            using var stream = new MemoryStream();
            data.SaveTo(stream);
            stream.Position = 0;
            return new Bitmap(stream);
        }
        catch
        {
            return null;
        }
    }

    #endregion
}

/// <summary>
/// Represents a chart option for selection with category and icon information.
/// </summary>
public partial class ChartOption(
    ChartDataType chartType,
    string name,
    string description,
    string category,
    string iconData,
    string iconForeground,
    string iconBackground)
    : ObservableObject
{
    public ChartDataType ChartType { get; } = chartType;
    public string Name { get; } = name;
    public string Description { get; } = description;
    public string Category { get; } = category;
    public string IconData { get; } = iconData;
    public string IconForeground { get; } = iconForeground;
    public string IconBackground { get; } = iconBackground;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>
/// Represents a category group of chart options with "Select All" functionality.
/// </summary>
public class ChartCategoryGroup : ObservableObject
{
    public ChartCategoryGroup(string name, ObservableCollection<ChartOption> charts)
    {
        Name = name;
        Charts = charts;

        // Subscribe to each chart's selection changes
        foreach (var chart in Charts)
        {
            chart.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ChartOption.IsSelected))
                {
                    OnPropertyChanged(nameof(IsAllSelected));
                }
            };
        }
    }

    public string Name { get; }
    public ObservableCollection<ChartOption> Charts { get; }

    /// <summary>
    /// Gets whether all charts in this category are selected.
    /// </summary>
    public bool IsAllSelected => Charts.All(c => c.IsSelected);

    /// <summary>
    /// Toggles selection of all charts in this category.
    /// </summary>
    public void ToggleSelectAll()
    {
        var newState = !IsAllSelected;
        foreach (var chart in Charts)
        {
            chart.IsSelected = newState;
        }
        OnPropertyChanged(nameof(IsAllSelected));
    }
}

/// <summary>
/// Represents a date preset option for selection.
/// </summary>
public partial class DatePresetOption(string name) : ObservableObject
{
    public string Name { get; } = name;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>
/// A choice in the custom date range's month box: one month, or the whole year when <paramref name="Month"/> is null.
/// </summary>
public sealed record CustomMonthOption(int? Month, string Name);

/// <summary>Asks the Reports page to open with one of its built-in reports picked, as a page's own report button does.</summary>
public sealed record ReportTemplateRequest(string TemplateName);

/// <summary>
/// The section titles of the Step 1 report list, in English; the list shows them translated.
/// </summary>
public static class ReportSectionTitles
{
    public const string Favorites = "Favorites";
    public const string BusinessOverview = "Business overview";
    public const string Nonprofit = "Nonprofit";
    public const string WhoOwesYou = "Who owes you";
    public const string SalesAndCustomers = "Sales and customers";
    public const string WhatYouOwe = "What you owe";
    public const string Expenses = "Expenses";
    public const string WhatYouOwn = "What you own";
    public const string Payroll = "Payroll";
    public const string Taxes = "Taxes";
    public const string ForYourAccountant = "For your accountant";
    public const string YourCustomReports = "Your custom reports";
}

/// <summary>
/// What clicking a row of the report list does.
/// </summary>
public enum ReportListItemKind
{
    Template,
    SavedTemplate,
    TaxReturnSummary,
    SendToAccountant,
    GifiFile,
    DatevExport,
    PohodaExport,
    DominioExport,
    CzechFlatTax,
    ChartPicker
}

/// <summary>
/// A row of the Step 1 report list.
/// </summary>
public partial class ReportListItem(
    ReportListItemKind kind,
    string favoriteKey,
    string name,
    string description,
    string? templateName = null,
    bool isNew = false)
    : ObservableObject
{
    public ReportListItemKind Kind { get; } = kind;

    /// <summary>What the company's settings record when the row is starred.</summary>
    public string FavoriteKey { get; } = favoriteKey;

    /// <summary>The name shown: translated, except a saved template's, which is what the user typed.</summary>
    public string Name { get; } = name;

    public string Description { get; } = description;
    public string? TemplateName { get; } = templateName;

    /// <summary>Whether the row starts a new report rather than opening one, which leaves it nothing to star.</summary>
    public bool IsNew { get; } = isNew;

    public bool CanFavorite => !IsNew;
    public bool IsSavedTemplate => Kind == ReportListItemKind.SavedTemplate;

    public string FavoriteTooltip => IsFavorite ? "Remove from favorites".Translate() : "Add to favorites".Translate();

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FavoriteTooltip))]
    private bool _isFavorite;

    /// <summary>Whether the name or description shown holds the search.</summary>
    public bool Matches(string search) =>
        search.Length == 0 ||
        Name.Contains(search, StringComparison.CurrentCultureIgnoreCase) ||
        Description.Contains(search, StringComparison.CurrentCultureIgnoreCase);
}

/// <summary>
/// A titled section of the Step 1 report list.
/// </summary>
public partial class ReportListSection(string title, List<ReportListItem>? items = null, bool isFavorites = false) : ObservableObject
{
    public string Title { get; } = title;
    public bool IsFavorites { get; } = isFavorites;

    public string DisplayTitle => Title.Translate();

    /// <summary>Every row of the section, whether or not the search shows it.</summary>
    public List<ReportListItem> Items { get; set; } = items ?? [];

    /// <summary>The rows the search and the company leave showing.</summary>
    public ObservableCollection<ReportListItem> VisibleItems { get; } = [];

    [ObservableProperty]
    private bool _hasVisibleItems;

    public void Show(IEnumerable<ReportListItem> rows)
    {
        var shown = rows.ToList();
        // The rows are only rebuilt when they change, so starring a row does not redraw the whole list under the pointer.
        if (!shown.SequenceEqual(VisibleItems))
        {
            VisibleItems.Clear();
            foreach (var row in shown)
                VisibleItems.Add(row);
        }
        HasVisibleItems = shown.Count > 0;
    }
}

/// <summary>
/// Represents a chart style option with a display name.
/// </summary>
public record ChartStyleOption(ReportChartStyle Value, string DisplayName)
{
    public override string ToString() => DisplayName;
}

/// <summary>
/// Represents a geographic grouping level with a display name.
/// </summary>
public record GeoLevelOption(GeoLevel Value, string DisplayName)
{
    public override string ToString() => DisplayName;
}

/// <summary>
/// Represents a chart data type option with a display name.
/// </summary>
public record ChartDataTypeOption(ChartDataType Value, string DisplayName)
{
    public override string ToString() => DisplayName;
}
