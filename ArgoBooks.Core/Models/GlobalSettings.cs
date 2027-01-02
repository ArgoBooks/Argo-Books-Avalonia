using ArgoBooks.Core.Models.Dashboard;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Core.Models;

/// <summary>
/// Global application settings stored in the AppData directory.
/// </summary>
public class GlobalSettings
{
    public List<string> RecentCompanies { get; set; } = [];
    public UpdateSettings Updates { get; set; } = new();
    public UiSettings Ui { get; set; } = new();
    public LicenseSettings License { get; set; } = new();
    public WindowStateSettings? WindowState { get; set; }
    public ReportExportSettings ReportExport { get; set; } = new();
    public TutorialSettings Tutorial { get; set; } = new();
    public UpdateEmailSettings UpdateEmail { get; set; } = new();
    public ReviewPromptSettings ReviewPrompt { get; set; } = new();
    public BackupSettings Backups { get; set; } = new();

    /// <summary>Import prompts the user chose not to see again, by key; app-wide, since they explain importing rather than one company.</summary>
    public List<string> HiddenImportPrompts { get; set; } = [];

    /// <summary>
    /// Send a bank statement or spreadsheet that would not import, so the reason can be
    /// found and fixed. On by default: an import that fails for nobody's benefit is the
    /// thing this exists to stop. Off here means nothing is ever sent.
    ///
    /// Declared rather than asked about each time, so it is in Settings and in the privacy
    /// policy instead of in a dialog. Sending a person's bank statement without telling them
    /// at all is not something a setting can make acceptable.
    /// </summary>
    public bool SendFailedImportsForDiagnosis { get; set; } = true;

    /// <summary>Whether the app collects usage data, error reports and crash reports and sends them to Argo Books. Off, nothing is kept or sent.</summary>
    public bool SendUsageData { get; set; } = true;

    /// <summary>
    /// Set once the per-user file type registrations written by 2.0.13 and earlier have been
    /// removed, so the one-time cleanup does not run again.
    /// </summary>
    public bool LegacyFileAssociationsCleared { get; set; }

    /// <summary>When this computer's Premium trial ends, as last read from the website, so its features keep working offline. Null when it never had one.</summary>
    public DateTime? PremiumTrialEndsUtc { get; set; }

    /// <summary>The latest time the trial has been measured at, so turning the computer's clock back while offline gains no trial time.</summary>
    public DateTime? PremiumTrialClockUtc { get; set; }

    /// <summary>Set once the app has said the trial is over, so it says so only once.</summary>
    public bool PremiumTrialEndShown { get; set; }

    /// <summary>Set once the dashboard card that starts the trial is closed.</summary>
    public bool PremiumTrialWelcomeDismissed { get; set; }

    /// <summary>Set once the dashboard card for the trial's last days is closed.</summary>
    public bool PremiumTrialEndingDismissed { get; set; }

    /// <summary>What this computer did with Premium's features while the trial ran.</summary>
    public PremiumTrialUsage PremiumTrialUsage { get; set; } = new();

    /// <summary>The name a Philippine CAS user signs changes and printouts with on this computer, as BIR asks each record to carry.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? BirUserName { get; set; }

    /// <summary>This copy's Refer a friend code, kept once the window has shown it, so a free copy knows to ask for free months at startup.</summary>
    public string? ReferLinkCode { get; set; }

    /// <summary>A fingerprint of the licence key that free months from Refer a friend switched on, so its end reads as the months running out.</summary>
    public string? ReferFreeMonthsKey { get; set; }
}

/// <summary>
/// Counts of Premium features used during the trial, which the trial's last days and its end describe back to the user.
/// </summary>
public class PremiumTrialUsage
{
    public int PayrollRuns { get; set; }
    public int InsightsOpens { get; set; }
    public int ApiKeysCreated { get; set; }
    public bool BiometricSignInTurnedOn { get; set; }

    /// <summary>Every scanned receipt saved. The trial keeps the free plan's monthly scan allowance, so none can go past it.</summary>
    public int ReceiptsScanned { get; set; }
}

public class UpdateSettings
{
    public bool AutoOpenRecentAfterUpdate { get; set; } = true;

    /// <summary>
    /// A company file that could not open because it was saved by a newer version, when the
    /// user chose to update from that prompt. Opened in place of the most recent company after
    /// the restart.
    /// </summary>
    public string? FileToOpenAfterUpdate { get; set; }

    /// <summary>
    /// The version an accepted update was installing, which the next launch compares with the version it is running to report whether the install took.
    /// </summary>
    public string? PendingUpdateVersion { get; set; }

    /// <summary>
    /// The version that accepted that update.
    /// </summary>
    public string? PendingUpdateFromVersion { get; set; }

    /// <summary>
    /// How many launches have tried to remove the copy the old Windows installer left in Program Files, so a user who keeps saying no is not asked forever.
    /// </summary>
    public int OldInstallRemovalAttempts { get; set; }
}

public class UiSettings
{
    public bool SidebarCollapsed { get; set; } = false;
    public bool ReportsElementPanelCollapsed { get; set; } = false;
    public string Theme { get; set; } = "Dark";
    public string AccentColor { get; set; } = "Blue";
    public string Language { get; set; } = "English";

    /// <summary>How large the whole app is drawn, as a percentage.</summary>
    public int Zoom { get; set; } = 100;

    /// <summary>
    /// App version that last refreshed cached translation files. When this differs from
    /// the running version, cached translations are re-downloaded so users on the new
    /// version get the latest translations.
    /// </summary>
    public string? LastLanguageVersion { get; set; }
    /// <summary>
    /// User's preferred timezone for displaying times, as a system timezone identifier.
    /// Starts as the computer's own.
    /// </summary>
    public string TimeZone { get; set; } = TimeZoneInfo.Local.Id;

    /// <summary>Set once a saved "UTC" that nobody chose has been moved to the computer's time zone, so a later pick of UTC is kept.</summary>
    public bool TimeZoneDefaultMoved { get; set; }
    /// <summary>
    /// User's preferred time format. "12h" for 12-hour (AM/PM), "24h" for 24-hour.
    /// </summary>
    public string TimeFormat { get; set; } = "12h";
    public ChartSettings Chart { get; set; } = new();

    /// <summary>
    /// Per-company chart settings, keyed by company file path.
    /// </summary>
    public Dictionary<string, CompanyChartPreferences> CompanyChartSettings { get; set; } = new();

    public QuickActionsSettings QuickActions { get; set; } = new();
    public EmojiPickerSettings EmojiPicker { get; set; } = new();

    /// <summary>
    /// Persisted sidebar section expanded states, keyed by section key (e.g., "Main", "Transactions").
    /// Value is true when expanded, false when collapsed.
    /// </summary>
    public Dictionary<string, bool> SidebarSectionExpanded { get; set; } = new();

    /// <summary>
    /// Persisted column visibility settings per page.
    /// Key is the page name (e.g., "Expenses"), value is a dictionary of column name to visibility.
    /// </summary>
    public Dictionary<string, Dictionary<string, bool>> ColumnVisibility { get; set; } = new();

    /// <summary>
    /// Whether the grid is shown on the report designer canvas.
    /// </summary>
    public bool ReportsShowGrid { get; set; } = true;

    /// <summary>
    /// Per-company dashboard layouts, keyed by company file path.
    /// </summary>
    public Dictionary<string, DashboardLayout> CompanyDashboardLayouts { get; set; } = new();
}

public class EmojiPickerSettings
{
    /// <summary>
    /// Recently used emojis (most recent first).
    /// </summary>
    public List<string> RecentEmojis { get; set; } = [];

    /// <summary>
    /// User's favorite emojis.
    /// </summary>
    public List<string> FavoriteEmojis { get; set; } = [];

    /// <summary>
    /// Maximum number of recent emojis to store.
    /// </summary>
    public int MaxRecentEmojis { get; set; } = 24;
}

public class QuickActionsSettings
{
    // Primary actions (shown by default)
    public bool ShowNewInvoice { get; set; } = true;
    public bool ShowNewExpense { get; set; } = true;
    public bool ShowNewRevenue { get; set; } = true;
    public bool ShowScanReceipt { get; set; } = true;
    public bool ShowImportBankStatement { get; set; } = false;

    // Contact actions
    public bool ShowNewCustomer { get; set; } = false;
    public bool ShowNewSupplier { get; set; } = false;

    // Product & Inventory actions
    public bool ShowNewProduct { get; set; } = false;

    // Rental actions
    public bool ShowNewRentalItem { get; set; } = false;
    public bool ShowNewRentalRecord { get; set; } = true;

    // Organization actions
    public bool ShowNewCategory { get; set; } = false;
    public bool ShowNewLocation { get; set; } = false;

    // Order & Stock actions
    public bool ShowNewPurchaseOrder { get; set; } = false;
    public bool ShowNewStockAdjustment { get; set; } = false;
}

public class ChartSettings
{
    /// <summary>
    /// Maximum number of slices to show in pie charts before grouping into "Other".
    /// </summary>
    public int MaxPieSlices { get; set; } = 6;
}

/// <summary>
/// The chart type and date range last chosen for one company.
/// </summary>
public class CompanyChartPreferences
{
    public string ChartType { get; set; } = "Line";
    public string DateRange { get; set; } = "This Month";
    public DateTime? CustomStartDate { get; set; }
    public DateTime? CustomEndDate { get; set; }
}

public class LicenseSettings
{
    /// <summary>
    /// Obfuscated license data (encrypted with machine-specific key).
    /// </summary>
    public string? LicenseData { get; set; }

    /// <summary>
    /// Salt used for obfuscation.
    /// </summary>
    public string? Salt { get; set; }

    /// <summary>
    /// IV used for obfuscation.
    /// </summary>
    public string? Iv { get; set; }
}

/// <summary>
/// Whether the optional "email me about updates" offer has been answered. The address itself is
/// deliberately not kept here: it lives only on the list the person can unsubscribe from, so
/// nothing in the company file or the settings ties a machine to an identity.
/// </summary>
public class UpdateEmailSettings
{
    /// <summary>Set when the offer was declined, so the dashboard stops asking.</summary>
    public bool Dismissed { get; set; }

    /// <summary>Set once a confirmation email has been requested, for the same reason.</summary>
    public bool Submitted { get; set; }
}

/// <summary>The dashboard's request for a review, made at most twice.</summary>
public class ReviewPromptSettings
{
    /// <summary>Set when the first request was declined, so the dashboard waits before asking once more.</summary>
    public bool Dismissed { get; set; }

    /// <summary>When the first request was declined, which starts the wait before the last one.</summary>
    public DateTime? DismissedUtc { get; set; }

    /// <summary>Set when the second request was declined too, so the dashboard stops asking.</summary>
    public bool DismissedAgain { get; set; }

    /// <summary>Set once the review page has been opened, so the dashboard stops asking.</summary>
    public bool Opened { get; set; }
}

public class ReportExportSettings
{
    public string? LastExportDirectory { get; set; }
    public bool OpenAfterExport { get; set; } = true;
}

/// <summary>
/// Settings for the first-time user tutorial system.
/// </summary>
public class TutorialSettings
{
    /// <summary>
    /// Whether the user has completed or dismissed the initial welcome tutorial.
    /// </summary>
    public bool HasCompletedWelcomeTutorial { get; set; } = false;

    /// <summary>
    /// Whether the user has completed the interactive app tour.
    /// </summary>
    public bool HasCompletedAppTour { get; set; } = false;

    /// <summary>
    /// The file path of the company where the tutorial was started.
    /// Tutorial will only show on this company until completed or dismissed.
    /// </summary>
    public string? TutorialStartedOnCompanyPath { get; set; }

    /// <summary>
    /// Whether the user skipped the tutorial entirely.
    /// </summary>
    public bool HasSkippedTutorial { get; set; } = false;

    /// <summary>
    /// Whether to show the setup checklist on the dashboard.
    /// </summary>
    public bool ShowSetupChecklist { get; set; } = true;

    /// <summary>
    /// Completed setup checklist items by their identifier.
    /// </summary>
    public List<string> CompletedChecklistItems { get; set; } = [];

    /// <summary>
    /// Pages that have been visited (for first-visit hints).
    /// </summary>
    public List<string> VisitedPages { get; set; } = [];

    /// <summary>
    /// Whether to show first-visit hints on pages.
    /// </summary>
    public bool ShowFirstVisitHints { get; set; } = true;

    /// <summary>
    /// When the user first started using the app.
    /// </summary>
    public DateTime? FirstLaunchDate { get; set; }

    /// <summary>
    /// Whether the post-onboarding source survey has been shown to the user.
    /// </summary>
    public bool HasShownSourceSurvey { get; set; } = false;

    /// <summary>
    /// The user's answer to "Where did you hear about Argo Books?". One of:
    /// google, bing, youtube, reddit, friend, email, other. Null if not answered.
    /// </summary>
    public string? SourceSurveyAnswer { get; set; }

    /// <summary>
    /// Whether the user explicitly dismissed the source survey without answering.
    /// </summary>
    public bool IsSourceSurveyDismissed { get; set; } = false;

    /// <summary>
    /// The user's answer to "What do you mainly want to use it for?", asked beside the source
    /// question. A key from the website's list of goals. Null if not answered.
    /// </summary>
    public string? SurveyGoalAnswer { get; set; }

    /// <summary>
    /// Whether the app has asked, on closing with nothing recorded, what the person was hoping
    /// to do. Asked once, answered or not.
    /// </summary>
    public bool HasAskedExitSurvey { get; set; }
}
