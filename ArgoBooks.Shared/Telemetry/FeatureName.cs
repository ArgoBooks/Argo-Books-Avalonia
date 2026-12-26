namespace ArgoBooks.Shared.Telemetry;

/// <summary>
/// Features that can be tracked.
/// </summary>
public enum FeatureName
{
    // Reports
    ReportGenerated,

    // Receipts
    ReceiptScanned,

    // Data Management
    DataImported,
    BackupCreated,
    BackupRestored,
    // Backups ship switched off, so whether people turn them on is the measure of the feature. BackupCreated lags and cannot tell "never enabled" from "enabled, nothing has triggered yet".
    BackupSettingsChanged,

    // Transactions
    InvoiceCreated,
    InvoiceSent,
    QuoteCreated,
    QuoteSent,
    QuoteConverted,
    ExpenseCreated,
    RevenueCreated,
    PaymentRecorded,
    BankMatchConfirmed,

    // Inventory
    ProductCreated,
    CategoryCreated,
    LocationCreated,
    StockAdjusted,
    PurchaseOrderCreated,
    ReturnRecorded,
    LostDamagedRecorded,

    // Contacts
    CustomerCreated,
    SupplierCreated,

    // Rentals
    RentalItemCreated,
    RentalRecordCreated,

    // Charts
    ChartExportedToGoogleSheets,
    ChartExportedToExcel,

    // Settings
    ThemeChanged,
    LanguageChanged,

    // Onboarding
    CompanyCreated,
    ChecklistStepCompleted,
    OnboardingCompleted,
    OnboardingSkipped,
    SampleCompanyOpened,
    FirstStepChosen,

    // Attempts, so a completion can be divided by one. Without the denominator, abandonment is invisible.
    CompanyCreateOpened,
    ReceiptScanOpened,
    InvoiceCreateOpened,
    ExpenseCreateOpened,
    RevenueCreateOpened,
    ReportOpened,

    // The import funnel. The stage or reason travels in the context string, so a new failure
    // mode needs neither a new enum value nor a server change.
    ImportOpened,
    ImportPreviewShown,
    ImportAbandoned,
    ImportFailed,
    ImportDiagnosticSent,
    ReceiptScanFailed,

    // The paywall. Shown is the wall someone hit, opened is them acting on it; the limit or
    // entry point is in the context on both, so the pair divides into a conversion rate.
    UpgradePromptShown,
    UpgradeModalOpened,
    // The end of the paywall: a key typed into the app, with the outcome in the context. The failures are the point.
    LicenseKeyRedeemed,

    // A page rendered with nothing in it, with the page in the context.
    EmptyStateShown,

    // The dashboard's one-at-a-time banners (source_survey, update_email or review, in the context): shown, acted on, or closed.
    BannerShown,
    BannerOpened,
    BannerDismissed,

    // Fixed assets. Created carries where it was added from and its type; disposed carries sold or scrapped.
    AssetCreated,
    AssetDisposed,

    // Owner money entered: the context says whether it went in or out.
    OwnerMoneyCreated,

    // A loan added: the context says whether it was already owed before the books started or newly borrowed.
    LoanCreated,

    // A trip logged, with desktop or phone in the context, and a year of the mileage log saved as a PDF.
    TripAdded,
    MileageLogExported,

    // Mileage paid back to someone who drove their own car, with expense or payroll in the context.
    MileagePaidBack,

    // A sales tax return filed, with the frequency and whether it paid or was refunded in the context.
    SalesTaxFiled,

    // A bulk edit, with the records, the change and how many in the context, such as "expense:supplier:12".
    BulkEdited,

    // A scanned receipt saved as an expense, with which fields were corrected first in the context. Discarded is one closed without saving.
    ReceiptScanSaved,
    ReceiptScanDiscarded,

    WelcomeShown,

    // Payroll
    PayRunDrafted,
    PayRunApproved,
    PayStubsExported,
    T4SlipsGenerated,
    T4XmlGenerated,
    RoeWorksheetGenerated,
    RoeXmlGenerated,
    ContractorSlipsGenerated,
    ContractorSlipsFiled,
    TaxSummaryDownloaded,

    // US year end: W-2s made, the SSA's EFW2 file built, and a quarterly or annual form marked filed with its kind in the context.
    W2sGenerated,
    Efw2FileGenerated,
    UsFormMarkedFiled,

    // The dashboard editor
    DashboardCustomized,
    DashboardReset,

    // Year-end books sent to an accountant
    AccountantPackSent,

    // Each carries the versions in its context, so the stats show how many offered updates were applied, and how many applied ones installed or failed.
    UpdateOffered,
    UpdateApplied,
    UpdateInstalled,
    UpdateFailed,

    // Sent when the Velopack copy on Windows removes the copy the old installer put in Program Files.
    OldInstallRemoved,

    // A schedule the user set up, and the transactions it produced on a later open.
    RecurringScheduleCreated,
    RecurringTransactionsGenerated,

    // The provider is in the context.
    PaymentProviderConnected,

    PhonePaired,

    // set, changed or removed, in the context.
    CompanyPasswordSet,

    // An expense, revenue or invoice copied into a new form, with which one in the context.
    RecordDuplicated,

    // How long it took, in the duration. The context holds what prompted it, whether the file is
    // encrypted, and its size band, such as "manual:plain:1-10MB".
    CompanyOpened,
    CompanySaved,

    // How well a scan or import read. Checked is its own check against the printed totals, such as "bank-pdf:fixed".
    ImportChecked,

    // An imported expense or revenue changed or deleted within 30 days, with its source and the changed fields, such as "bank-pdf:date,amount".
    ImportedRecordCorrected,
    ImportedRecordDeleted,

    // Bank rows the user left out of an import, such as "bank-pdf:8/120", and a statement line ignored on the bank matching page.
    ImportRowsUnticked,
    ImportedLineIgnored,

    // An unpaid invoice written off as a bad debt.
    InvoiceWrittenOff,

    // A filed sales tax period opened for corrections, with its filing frequency in the context.
    SalesTaxPeriodUnlocked,

    // A customer given their first tag, with "new" or "edit" in the context.
    CustomerTagged
}
