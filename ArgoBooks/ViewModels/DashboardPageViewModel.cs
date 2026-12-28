using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
using ArgoBooks.ViewModels.Dashboard;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>
/// ViewModel for the Dashboard page.
/// Provides an overview of key business metrics, recent transactions, and quick actions.
/// Widget data loading is delegated to <see cref="DashboardLayoutViewModel"/>.
/// </summary>
public partial class DashboardPageViewModel : ChartPageViewModelBase, ICleanupViewModel
{
    protected override void ReloadForChartSettings(bool styleChangeOnly) => LoadDashboardData();

    protected override ChartLoaderService ChartLoaderFor(ChartDataType? chartDataType) => GetChartLoaderForType(chartDataType);

    [ObservableProperty]
    private bool _hasPremium;

    #region Date Range

    // Flag to prevent duplicate data loading when changing settings locally
    // Stores the previous selection before opening custom range modal
    #endregion

    #region Chart Type

    #endregion

    #region Welcome Subtitle

    /// <summary>
    /// Gets the welcome subtitle text, which changes based on whether this is a sample company.
    /// </summary>
    public string WelcomeSubtitle => _companyManager?.IsSampleCompany == true
        ? "You're exploring a sample company. Feel free to experiment!".Translate()
        : "Welcome back! Here is an overview of your business.".Translate();

    /// <summary>
    /// Whether the current company is a sample company (dashboard changes won't persist).
    /// </summary>
    public bool IsSampleCompany => _companyManager?.IsSampleCompany == true;

    /// <summary>
    /// Re-reads the two properties above. Both are computed live but only a notification makes
    /// a binding look again, and Save As turns the sample company into the user's own without
    /// closing anything or navigating, so the page on screen would otherwise keep warning about
    /// a sample company that is no longer open.
    /// </summary>
    public void RefreshSampleCompanyState()
    {
        OnPropertyChanged(nameof(WelcomeSubtitle));
        OnPropertyChanged(nameof(IsSampleCompany));
    }

    #endregion

    #region Empty State Date Range Detection

    /// <summary>
    /// True when financial data (revenues or expenses) exists in all time but the current
    /// date range filter is excluding it. Used to show "no data in selected date range" messages.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDateRangeBanner))]
    private bool _showFinancialDateRangeMessage;

    /// <summary>
    /// Whether to actually show the "no data in the selected date range" banner: only when there
    /// genuinely is no data in range AND the dashboard isn't being edited (the banner is noise and
    /// gets in the way while arranging widgets).
    /// </summary>
    public bool ShowDateRangeBanner => ShowFinancialDateRangeMessage && !LayoutViewModel.IsEditMode;

    #endregion

    #region Company Data Reference


    #endregion

    #region Widget Layout

    /// <summary>
    /// Gets the dashboard layout view model that manages all widgets.
    /// </summary>
    public DashboardLayoutViewModel LayoutViewModel { get; } = new();

    #endregion

    #region Constructor

    public DashboardPageViewModel()
    {
        // Wire up checklist navigation for SetupChecklist widgets
        // (handled when widgets fire NavigationRequested)

        // Initialize the shared chart settings service
        ChartSettings.Initialize();

        // Subscribe to chart settings changes from other pages
        ChartSettings.ChartTypeChanged += OnChartSettingsChartTypeChanged;
        ChartSettings.DateRangeChanged += OnChartSettingsDateRangeChanged;

        // Subscribe to theme changes to reload charts with new colors
        ThemeService.Instance.ThemeChanged += OnThemeChanged;

        // Subscribe to date format changes to refresh charts and transaction dates
        DateFormatService.DateFormatChanged += OnDateFormatChanged;

        // Subscribe to currency changes to refresh all monetary displays
        CurrencyService.CurrencyChanged += OnCurrencyChanged;

        // Hide the date-range banner while editing the dashboard (re-evaluate when edit mode toggles).
        LayoutViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DashboardLayoutViewModel.IsEditMode))
                OnPropertyChanged(nameof(ShowDateRangeBanner));
        };

        // Re-evaluate the source-survey banner whenever the user answers,
        // dismisses, or the tutorial state changes.
        TutorialService.Instance.SourceSurveyVisibilityChanged += OnSourceSurveyVisibilityChanged;
        TutorialService.Instance.TutorialStateChanged += OnTutorialStateChanged;
        App.PlanStatusChanged += OnPlanStatusChanged;
        RefreshSourceSurveyBanner();
    }

    /// <summary>Works out again which of the one-at-a-time banners shows.</summary>
    public void RefreshBanners() => RefreshSourceSurveyBanner();

    private void OnPlanStatusChanged(object? sender, PlanStatusChangedEventArgs e)
    {
        HasPremium = e.HasPremium;
        RefreshBanners();
    }

    #region Source Survey Banner

    [ObservableProperty]
    private bool _showSourceSurveyBanner;

    [ObservableProperty]
    private string _sourceSurveyBannerMessage = string.Empty;

    public void RefreshSourceSurveyBanner()
    {
        var tutorial = TutorialService.Instance;
        // Someone working through the checklist is asked when they finish it; this banner is
        // for everyone the checklist will never reach.
        ShowSourceSurveyBanner =
            (tutorial.HasSkippedTutorial || tutorial.IsSetupChecklistDismissed) &&
            tutorial.ShouldShowSourceSurvey();

        // The banner names whichever question is still open. Someone whose source is already
        // known, or who answered it in an earlier version, only has the second one left.
        SourceSurveyBannerMessage = tutorial.ShouldAskSurveySource()
            ? "Quick question: where did you hear about Argo Books?".Translate()
            : "Quick question: what do you mainly want to use Argo Books for?".Translate();

        // Never both at once, and the survey wins, so this has to follow it.
        RefreshTrialCards();
    }

    private void OnSourceSurveyVisibilityChanged(object? sender, bool shown)
    {
        // After the overlay opens/closes, recompute banner visibility.
        // Once the user answers or dismisses, ShouldShowSourceSurvey() returns false.
        RefreshSourceSurveyBanner();
    }

    // Named handler (not a lambda) so Cleanup can unsubscribe it; an anonymous delegate would leave
    // this VM rooted on TutorialService for the rest of the app's lifetime.
    private void OnTutorialStateChanged(object? sender, EventArgs e) => RefreshSourceSurveyBanner();

    partial void OnShowSourceSurveyBannerChanged(bool value) => TrackBannerShown(value, SourceSurveyBanner);

    [RelayCommand]
    private void OpenSourceSurvey()
    {
        TrackBanner(FeatureName.BannerOpened, SourceSurveyBanner);
        TutorialService.Instance.RequestShowSourceSurvey();
    }

    #endregion

    #region Premium Trial Cards

    [ObservableProperty]
    private bool _showTrialWelcome;

    [ObservableProperty]
    private bool _showTrialEnding;

    [ObservableProperty]
    private string _trialWelcomeTitle = string.Empty;

    [ObservableProperty]
    private string _trialEndingTitle = string.Empty;

    [ObservableProperty]
    private string _trialEndingBody = string.Empty;

    /// <summary>Whether the last-days card offers the things to try, which it does when nothing only Premium unlocks has been used.</summary>
    [ObservableProperty]
    private bool _trialEndingSuggests;

    [ObservableProperty]
    private bool _trialOffersPayroll;

    /// <summary>Shows the card that starts the trial, or the card for its last three days, but never during the welcome and tour, in the sample company, or once closed.</summary>
    public void RefreshTrialCards()
    {
        var settings = App.SettingsService?.GlobalSettings;
        var data = _companyManager?.CompanyData;
        var daysLeft = PremiumTrialService.DaysLeft(settings?.PremiumTrialEndsUtc, App.PremiumTrialNowUtc);
        if (settings == null || data == null || daysLeft == 0 || !App.IsOnPremiumTrial ||
            _companyManager?.IsSampleCompany == true || ShowSourceSurveyBanner || IsOnboardingUnfinished())
        {
            ShowTrialEnding = false;
            ShowTrialWelcome = false;
        }
        else
        {
            TrialOffersPayroll = PayrollAccess.CoversCountry(PayrollAccess.CountryFor(data));
            TrialWelcomeTitle = PremiumTrialMessages.WelcomeTitle(daysLeft);
            TrialEndingTitle = PremiumTrialMessages.EndingTitle(daysLeft);
            TrialEndingBody = PremiumTrialMessages.EndingBody(settings.PremiumTrialUsage);
            TrialEndingSuggests = !PremiumTrialUsageTracker.UsedPremium(settings.PremiumTrialUsage);

            ShowTrialEnding = PremiumTrialUsageTracker.IsEndingSoon(daysLeft) && !settings.PremiumTrialEndingDismissed;
            // Waits for the first transaction, so it never lands on top of the first-run checklist in an empty company.
            var hasUsedTheApp = data.Expenses.Count > 0 || data.Revenues.Count > 0 || data.Invoices.Count > 0;
            ShowTrialWelcome = !ShowTrialEnding && !settings.PremiumTrialWelcomeDismissed && hasUsedTheApp;
        }

        RefreshUpdateEmailBanner();
    }

    private static bool IsOnboardingUnfinished()
    {
        var tutorial = TutorialService.Instance;
        return tutorial.ShouldShowTutorialOnCurrentCompany() &&
               !(tutorial.HasCompletedWelcomeTutorial && tutorial.HasCompletedAppTour);
    }

    partial void OnShowTrialWelcomeChanged(bool value) => TrackBannerShown(value, TrialWelcomeBanner);

    partial void OnShowTrialEndingChanged(bool value) => TrackBannerShown(value, TrialEndingBanner);

    private string TrialCardName => ShowTrialEnding ? TrialEndingBanner : TrialWelcomeBanner;

    [RelayCommand]
    private void TryInsights()
    {
        TrackBanner(FeatureName.BannerOpened, TrialCardName + ":insights");
        App.NavigationService?.NavigateTo("Insights");
    }

    [RelayCommand]
    private void TryReceiptScan()
    {
        TrackBanner(FeatureName.BannerOpened, TrialCardName + ":scan");
        App.RunQuickAction(PageNames.Receipts, "OpenScanModal");
    }

    [RelayCommand]
    private void TryPayroll()
    {
        TrackBanner(FeatureName.BannerOpened, TrialCardName + ":payroll");
        App.NavigationService?.NavigateTo("PayRuns");
    }

    [RelayCommand]
    private void SeeTrialPlans()
    {
        TrackBanner(FeatureName.BannerOpened, TrialEndingBanner);
        CloseTrialCards(endingToo: true);
        App.OpenUpgradeModal("trial-ending");
    }

    [RelayCommand]
    private void DismissTrialWelcome()
    {
        TrackBanner(FeatureName.BannerDismissed, TrialWelcomeBanner);
        CloseTrialCards(endingToo: false);
    }

    [RelayCommand]
    private void DismissTrialEnding()
    {
        TrackBanner(FeatureName.BannerDismissed, TrialEndingBanner);
        CloseTrialCards(endingToo: true);
    }

    // Closing the last-days card closes the welcome too, so it does not come back in its place.
    private void CloseTrialCards(bool endingToo)
    {
        if (App.SettingsService is { } service)
        {
            service.GlobalSettings.PremiumTrialWelcomeDismissed = true;
            if (endingToo)
                service.GlobalSettings.PremiumTrialEndingDismissed = true;
            _ = service.SaveGlobalSettingsAsync();
        }
        RefreshTrialCards();
    }

    #endregion

    #region Update Email Banner

    [ObservableProperty]
    private bool _showUpdateEmailBanner;

    /// <summary>
    /// Offers update emails once the person has actually used the app, and never alongside the
    /// source survey, which is the one question worth more than this. Held back until there is
    /// some data because asking on an empty dashboard is asking a stranger.
    /// </summary>
    public void RefreshUpdateEmailBanner()
    {
        var settings = App.SettingsService?.GlobalSettings?.UpdateEmail;
        if (settings == null || settings.Dismissed || settings.Submitted || ShowSourceSurveyBanner || ShowTrialWelcome || ShowTrialEnding)
        {
            ShowUpdateEmailBanner = false;
        }
        else
        {
            var data = _companyManager?.CompanyData;
            var hasUsedTheApp = data != null &&
                (data.Expenses.Count > 0 || data.Revenues.Count > 0 || data.Invoices.Count > 0);

            ShowUpdateEmailBanner = hasUsedTheApp && _companyManager?.IsSampleCompany != true;
        }

        // One banner at a time, and this is the last in line, so it follows the other two.
        RefreshReviewBanner();
    }

    partial void OnShowUpdateEmailBannerChanged(bool value) => TrackBannerShown(value, UpdateEmailBanner);

    [RelayCommand]
    private void OpenUpdateEmailSettings()
    {
        var modal = App.UpdateEmailModalViewModel;
        if (modal == null) return;

        TrackBanner(FeatureName.BannerOpened, UpdateEmailBanner);
        modal.Subscribed -= OnUpdateEmailSubscribed;
        modal.Subscribed += OnUpdateEmailSubscribed;
        modal.Open();
    }

    private void OnUpdateEmailSubscribed(object? sender, EventArgs e)
    {
        ShowUpdateEmailBanner = false;
        if (sender is UpdateEmailModalViewModel modal)
            modal.Subscribed -= OnUpdateEmailSubscribed;
    }

    [RelayCommand]
    private void DismissUpdateEmailBanner()
    {
        TrackBanner(FeatureName.BannerDismissed, UpdateEmailBanner);
        var service = App.SettingsService;
        if (service != null)
        {
            service.GlobalSettings.UpdateEmail.Dismissed = true;
            _ = service.SaveGlobalSettingsAsync();
        }
        ShowUpdateEmailBanner = false;
    }

    #endregion

    #region Review Banner

    [ObservableProperty]
    private bool _showReviewBanner;

    /// <summary>
    /// Asks for a review once someone has had the app a while and is plainly using it, and
    /// never beside the survey or the update email offer. See
    /// <see cref="SurveyPrompts.ShouldAskForReview"/>.
    /// </summary>
    public void RefreshReviewBanner()
    {
        var settings = App.SettingsService?.GlobalSettings;
        var data = _companyManager?.CompanyData;
        if (settings == null || data == null || ShowSourceSurveyBanner || ShowTrialWelcome || ShowTrialEnding || ShowUpdateEmailBanner)
        {
            ShowReviewBanner = false;
            return;
        }

        // A "Not now" saved without a date starts its month's wait today.
        if (settings.ReviewPrompt is { Dismissed: true, DismissedUtc: null })
        {
            settings.ReviewPrompt.DismissedUtc = DateTime.UtcNow;
            _ = App.SettingsService?.SaveGlobalSettingsAsync();
        }

        ShowReviewBanner = SurveyPrompts.ShouldAskForReview(
            settings.ReviewPrompt,
            settings.Tutorial.FirstLaunchDate,
            data.Expenses.Count + data.Revenues.Count + data.Invoices.Count,
            _companyManager?.IsSampleCompany == true,
            DateTime.UtcNow,
            App.LicenseService?.IsAppSumoLicense() == true);
    }

    partial void OnShowReviewBannerChanged(bool value) => TrackBannerShown(value, ReviewBannerName);

    // The second ask is counted apart from the first, to show whether asking again brings in reviews.
    private static string ReviewBannerName =>
        App.SettingsService?.GlobalSettings.ReviewPrompt.Dismissed == true ? ReviewAgainBanner : ReviewBanner;

    [RelayCommand]
    private void OpenReviewPage()
    {
        TrackBanner(FeatureName.BannerOpened, ReviewBannerName);
        // Only buyers can review on AppSumo, so the review page sends AppSumo buyers there instead of G2.
        var from = App.LicenseService?.IsAppSumoLicense() == true ? "&from=appsumo" : "";
        UrlHelper.SafeOpenUrl($"{ApiConfig.BaseUrl}/review/?source=app-review{from}");
        CloseReviewBanner(s => s.Opened = true);
    }

    [RelayCommand]
    private void DismissReviewBanner()
    {
        TrackBanner(FeatureName.BannerDismissed, ReviewBannerName);
        CloseReviewBanner(s => SurveyPrompts.DeclineReview(s, DateTime.UtcNow));
    }

    private void CloseReviewBanner(Action<ReviewPromptSettings> record)
    {
        var service = App.SettingsService;
        if (service != null)
        {
            record(service.GlobalSettings.ReviewPrompt);
            _ = service.SaveGlobalSettingsAsync();
        }
        ShowReviewBanner = false;
    }

    #endregion

    #region Sales Tax Banner

    [ObservableProperty]
    private bool _showSalesTaxBanner;

    [ObservableProperty]
    private string _salesTaxBannerMessage = string.Empty;

    /// <summary>
    /// Reminds the business of a sales tax return due within two weeks or overdue, once it has chosen how
    /// often it files. It stays until the return is filed, unlike the other banners, which can be closed.
    /// </summary>
    public void RefreshSalesTaxBanner()
    {
        var data = _companyManager?.CompanyData;
        if (data == null || SalesTaxBannerText(data, DateTime.Today) is not { } message)
        {
            ShowSalesTaxBanner = false;
            return;
        }

        SalesTaxBannerMessage = message;
        ShowSalesTaxBanner = true;
    }

    /// <summary>The reminder for the return coming due, naming its agency, or null when none is.</summary>
    internal static string? SalesTaxBannerText(CompanyData data, DateTime today, SalesTaxRulesService? rules = null)
    {
        if (SalesTaxPeriods.ComingDue(data, today, rules: rules) is not { Registration: var reg, Row: var row } || row.Period.DueDate is not { } dueDate)
            return null;

        var name = SalesTaxPeriods.NameOf(row.Period, row.Frequency);
        var date = DateFormatService.Format(dueDate);
        // A company with no registrations files one return, which has no agency to name.
        if (string.IsNullOrEmpty(reg.Id))
        {
            return dueDate < today
                ? "Your sales tax return for {0} was due on {1}.".TranslateFormat(name, date)
                : "Your sales tax return for {0} is due on {1}.".TranslateFormat(name, date);
        }

        var agency = TaxRegistrationText.AgencyName(reg, rules ?? SalesTaxRulesService.Shared);
        return dueDate < today
            ? "{0} {1} was due {2}.".TranslateFormat(agency, name, date)
            : "{0} {1} is due {2}.".TranslateFormat(agency, name, date);
    }

    partial void OnShowSalesTaxBannerChanged(bool value) => TrackBannerShown(value, SalesTaxBanner);

    [RelayCommand]
    private void OpenSalesTax()
    {
        TrackBanner(FeatureName.BannerOpened, SalesTaxBanner);
        App.NavigationService?.NavigateTo(PageNames.SalesTax);
    }

    #endregion

    #region Banner Tracking

    private const string SourceSurveyBanner = "source_survey";
    private const string UpdateEmailBanner = "update_email";
    private const string ReviewBanner = "review";
    private const string ReviewAgainBanner = "review_again";
    private const string SalesTaxBanner = "sales_tax";
    private const string TrialWelcomeBanner = "trial_welcome";
    private const string TrialEndingBanner = "trial_ending";

    // A banner counts as shown when it appears, not on every refresh that keeps it up.
    private static void TrackBannerShown(bool shown, string banner)
    {
        if (shown)
            TrackBanner(FeatureName.BannerShown, banner);
    }

    private static void TrackBanner(FeatureName feature, string banner) =>
        _ = App.TelemetryManager?.TrackFeatureAsync(feature, banner);

    #endregion

    private void OnThemeChanged(object? sender, ThemeMode e)
    {
        LoadDashboardData();
    }

    private void OnDateFormatChanged(object? sender, EventArgs e)
    {
        LoadDashboardData();
    }

    private void OnCurrencyChanged(object? sender, EventArgs e)
    {
        LoadDashboardData();
    }

    #endregion

    #region Data Loading

    /// <summary>
    /// Initializes the ViewModel with the company manager.
    /// </summary>
    public void Initialize(CompanyManager companyManager)
    {
        // The page factory reuses this view model and calls Initialize on every visit, so
        // subscribing without removing first would reload the dashboard once per past visit.
        if (_companyManager != null)
            _companyManager.CompanyDataChanged -= OnCompanyDataChanged;
        _companyManager = companyManager;

        // Initialize the widget layout system
        LayoutViewModel.Initialize(companyManager);

        // Load data through the full flow (includes CorrectRentalStatuses)
        LoadDashboardData();

        // Mark dashboard as explored when initialized
        TutorialService.Instance.CompleteChecklistItem(TutorialService.ChecklistItems.ExploreDashboard);

        // Notify properties that depend on company manager
        RefreshSampleCompanyState();
        RefreshBanners();

        _companyManager.CompanyDataChanged -= OnCompanyDataChanged;
        _companyManager.CompanyDataChanged += OnCompanyDataChanged;

        // Subscribe to language changes to refresh translated chart titles
        LanguageService.Instance.LanguageChanged -= OnLanguageChanged;
        LanguageService.Instance.LanguageChanged += OnLanguageChanged;
    }

    /// <summary>
    /// Whether the dashboard is the page on screen. Changes made while it isn't skip the reload:
    /// the page factory calls <see cref="Initialize"/> on every visit, which reloads it anyway.
    /// </summary>
    private static bool IsOnScreen =>
        App.NavigationService is not { } navigation || navigation.CurrentPageName == PageNames.Dashboard;

    /// <summary>
    /// Cleans up event subscriptions.
    /// </summary>
    public void Cleanup()
    {
        if (_companyManager != null)
        {
            _companyManager.CompanyDataChanged -= OnCompanyDataChanged;
        }

        // Unsubscribe from chart settings events
        ChartSettings.ChartTypeChanged -= OnChartSettingsChartTypeChanged;
        ChartSettings.DateRangeChanged -= OnChartSettingsDateRangeChanged;

        // Unsubscribe from theme, date format, and currency changes
        ThemeService.Instance.ThemeChanged -= OnThemeChanged;
        DateFormatService.DateFormatChanged -= OnDateFormatChanged;
        CurrencyService.CurrencyChanged -= OnCurrencyChanged;

        // Unsubscribe from language changes
        LanguageService.Instance.LanguageChanged -= OnLanguageChanged;

        // Unsubscribe from tutorial / source-survey events
        TutorialService.Instance.SourceSurveyVisibilityChanged -= OnSourceSurveyVisibilityChanged;
        TutorialService.Instance.TutorialStateChanged -= OnTutorialStateChanged;
        App.PlanStatusChanged -= OnPlanStatusChanged;

        if (App.UpdateEmailModalViewModel is { } updateEmailModal)
            updateEmailModal.Subscribed -= OnUpdateEmailSubscribed;

        // Cleanup widget layout
        LayoutViewModel.Cleanup();
    }

    private void OnLanguageChanged(object? sender, LanguageChangedEventArgs e)
    {
        // Refresh all widget data for translation changes
        LoadDashboardData();

        // Refresh welcome subtitle for translation
        OnPropertyChanged(nameof(WelcomeSubtitle));
        RefreshBanners();

        // Force ComboBox to re-render items with new translations
        // by refreshing the collection (items don't change, but triggers re-render)
        var currentSelection = SelectedDateRange;
        DateRangeOptions.Clear();
        foreach (var option in DatePresetNames.StandardDateRangeOptions)
        {
            DateRangeOptions.Add(option);
        }
        // Restore selection without triggering data reload
        _isLocalSettingChange = true;
        try
        {
            ChartSettings.SelectedDateRange = currentSelection;
            OnPropertyChanged(nameof(SelectedDateRange));
        }
        finally
        {
            _isLocalSettingChange = false;
        }
    }

    private void OnCompanyDataChanged(object? sender, EventArgs e)
    {
        LoadDashboardData();
        RefreshBanners();
    }

    /// <summary>
    /// Loads all dashboard data from the company data.
    /// </summary>
    public void LoadDashboardData()
    {
        var data = _companyManager?.CompanyData;
        if (data == null || !IsOnScreen) return;

        RefreshPresetDates();
        RefreshSalesTaxBanner();

        // Correct rental statuses before displaying
        CorrectRentalStatuses(data);

        // Show date range message only when data exists but the current range has no matching records
        var isFiltered = SelectedDateRange != DateRangePreset.AllTime.GetDisplayName();
        var hasAnyData = data.Revenues.Count > 0 || data.Expenses.Count > 0;
        var hasDataInRange = hasAnyData && (
            data.Revenues.Any(s => s.Date >= StartDate && s.Date <= EndDate) ||
            data.Expenses.Any(p => p.Date >= StartDate && p.Date <= EndDate));
        ShowFinancialDateRangeMessage = isFiltered && hasAnyData && !hasDataInRange;

        // Delegate all widget data loading to the layout VM
        LayoutViewModel.LoadAllWidgetData();
    }

    /// <summary>
    /// Corrects rental statuses based on due dates.
    /// </summary>
    private static void CorrectRentalStatuses(CompanyData data)
    {
        // Mark active rentals as overdue if past due
        foreach (var rental in data.Rentals.Where(r => r.Status == RentalStatus.Active))
        {
            if (rental.IsOverdue)
            {
                rental.Status = RentalStatus.Overdue;
            }
        }

        // Reset incorrectly marked overdue rentals back to active if due date is in the future
        foreach (var rental in data.Rentals.Where(r => r.Status == RentalStatus.Overdue))
        {
            if (DateTime.Today <= rental.DueDate.Date)
            {
                rental.Status = RentalStatus.Active;
            }
        }
    }

    #endregion

    #region Chart Context Menu Overrides

    /// <summary>
    /// Event raised when exporting to Excel is requested.
    /// The View should subscribe to this and handle the file save dialog.
    /// </summary>
    public event EventHandler<ExcelExportEventArgs>? ExcelExportRequested;

    /// <inheritdoc />
    protected override void OnExportToExcel()
    {
        var loader = GetChartLoaderForType(SelectedChartDataType);
        var exportData = loader.GetExportDataForChart(SelectedChartDataType);
        if (exportData == null || exportData.Labels.Length == 0)
        {
            // No data to export
            return;
        }

        var chartTitle = SelectedChartDataType?.GetDisplayName() ?? exportData.ChartTitle;

        // Raise event for View to handle file save dialog
        ExcelExportRequested?.Invoke(this, new ExcelExportEventArgs
        {
            ChartTitle = chartTitle,
            Labels = exportData.Labels,
            Values = exportData.Values,
            SeriesName = exportData.SeriesName,
            ChartType = exportData.ChartType,
            ChartStyle = loader.SelectedChartStyle,
            AdditionalSeries = exportData.AdditionalSeries
        });
    }

    /// <inheritdoc />
    protected override void OnResetChartZoom()
    {
        if (SelectedChartDataType is not { } chartType) return;

        foreach (var row in LayoutViewModel.Rows)
        {
            foreach (var widget in row.Widgets)
            {
                if (widget.WidgetViewModel is UnifiedChartWidgetViewModel chartVm
                    && chartVm.ChartDataType == chartType)
                {
                    ChartLoaderService.ResetZoom(chartVm.XAxes, chartVm.YAxes);
                    return;
                }
            }
        }
    }

    /// <summary>
    /// Finds the ChartLoaderService for the widget matching the given chart type,
    /// falling back to the dashboard-level instance.
    /// </summary>
    private ChartLoaderService GetChartLoaderForType(ChartDataType? chartDataType)
    {
        if (chartDataType is not { } type) return ChartLoaderService;

        foreach (var row in LayoutViewModel.Rows)
        {
            foreach (var widget in row.Widgets)
            {
                if (widget.WidgetViewModel is UnifiedChartWidgetViewModel chartVm
                    && chartVm.ChartDataType == type)
                {
                    return chartVm.ChartLoaderService;
                }
            }
        }

        return ChartLoaderService;
    }

    #endregion
}

#region View Models for Lists

/// <summary>
/// Represents a recent transaction item for display.
/// </summary>
public class RecentTransactionItem
{
    public string Id { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Amount { get; set; } = string.Empty;
    public decimal AmountValue { get; set; }
    public DateTime Date { get; set; }
    public string DateFormatted { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string StatusVariant { get; set; } = "neutral";
    public bool IsIncome { get; set; }
    public string CustomerName { get; set; } = string.Empty;

    // Helper properties for status variant styling
    public bool HasStatus => !string.IsNullOrEmpty(Status);
    public bool IsStatusSuccess => StatusVariant == "success";
    public bool IsStatusWarning => StatusVariant == "warning";
    public bool IsStatusError => StatusVariant == "error";
    public bool IsStatusInfo => StatusVariant == "info";
    public bool IsStatusNeutral => StatusVariant == "neutral" || string.IsNullOrEmpty(StatusVariant);
}

/// <summary>
/// Represents an active rental item for display.
/// </summary>
public class ActiveRentalItem
{
    public string Id { get; set; } = string.Empty;
    public string ItemName { get; set; } = string.Empty;
    public string CustomerName { get; set; } = string.Empty;
    public DateTime StartDate { get; set; }
    public string StartDateFormatted { get; set; } = string.Empty;
    public DateTime DueDate { get; set; }
    public string DueDateFormatted { get; set; } = string.Empty;
    public string RateAmount { get; set; } = string.Empty;
    public string RateType { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string StatusVariant { get; set; } = "success";
    public int DaysRemaining { get; set; }
    public bool IsOverdue { get; set; }

    public string DaysRemainingText => IsOverdue
        ? $"{Math.Abs(DaysRemaining)} days overdue"
        : DaysRemaining == 0
            ? "Due today"
            : $"{DaysRemaining} days left";
}

/// <summary>
/// Event arguments for Google Sheets export status changes.
/// </summary>
public class GoogleSheetsExportEventArgs : EventArgs
{
    /// <summary>
    /// Gets or sets whether an export is currently in progress.
    /// </summary>
    public bool IsExporting { get; set; }

    /// <summary>
    /// Gets or sets whether the export completed successfully.
    /// </summary>
    public bool IsSuccess { get; set; }

    /// <summary>
    /// Gets or sets the URL of the created spreadsheet.
    /// </summary>
    public string? SpreadsheetUrl { get; set; }

    /// <summary>
    /// Gets or sets the error message if the export failed.
    /// </summary>
    public string? ErrorMessage { get; set; }

    /// <summary>
    /// Gets or sets the cancellation token source for cancelling the export.
    /// </summary>
    public CancellationTokenSource? CancellationTokenSource { get; set; }
}

/// <summary>
/// Event arguments for saving a chart as an image.
/// </summary>
public class SaveChartImageEventArgs : EventArgs
{
    /// <summary>
    /// Gets or sets the identifier of the chart to save.
    /// </summary>
    public string ChartId { get; set; } = string.Empty;
}

/// <summary>
/// Event arguments for Excel export requests.
/// </summary>
public class ExcelExportEventArgs : EventArgs
{
    public string ChartTitle { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the labels (categories/dates) for the chart data.
    /// </summary>
    public string[] Labels { get; set; } = [];

    /// <summary>
    /// Gets or sets the primary series values.
    /// </summary>
    public double[] Values { get; set; } = [];

    /// <summary>
    /// Gets or sets the name of the primary series.
    /// </summary>
    public string SeriesName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the chart type for export formatting.
    /// </summary>
    public ChartType ChartType { get; set; }

    /// <summary>
    /// Gets or sets additional series for multi-series charts.
    /// </summary>
    public List<(string Name, double[] Values)> AdditionalSeries { get; set; } = [];

    /// <summary>
    /// Gets or sets the visual chart style (Line, Column, Area, etc.).
    /// </summary>
    public ChartStyle ChartStyle { get; set; } = ChartStyle.Line;

    /// <summary>
    /// Returns true if this is a multi-series chart.
    /// </summary>
    public bool IsMultiSeries => AdditionalSeries.Count > 0;

    /// <summary>
    /// Returns true if this is a distribution/pie chart.
    /// </summary>
    public bool IsDistribution => ChartType == ChartType.Distribution;

    /// <summary>
    /// Returns true if this is a region map chart (geographic heat map).
    /// </summary>
    public bool IsRegionMap => RegionMapData.Count > 0;

    /// <summary>
    /// Gets or sets the region map data (country display name to value).
    /// </summary>
    public Dictionary<string, double> RegionMapData { get; set; } = [];
}

/// <summary>
/// Navigation parameter for navigating to a specific transaction.
/// </summary>
public class TransactionNavigationParameter(string transactionId)
{
    /// <summary>
    /// Gets the transaction ID to highlight.
    /// </summary>
    public string TransactionId { get; } = transactionId;
}

#endregion
