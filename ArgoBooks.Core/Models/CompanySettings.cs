using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.Core.Models.Inventory;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Portal;

namespace ArgoBooks.Core.Models;

/// <summary>
/// Company-specific settings stored inside the .argo file.
/// </summary>
public class CompanySettings
{
    [JsonPropertyName("appVersion")]
    public string AppVersion { get; set; } = "1.0.0";

    /// <summary>When the company was created, which tells its backups apart from those of another company with the same name.</summary>
    [JsonPropertyName("createdAt")]
    public DateTime? CreatedAt { get; set; }

    /// <summary>A GUID naming this company's books, which accountant's copies, changes files and plan passes carry to tell them apart from another company's.</summary>
    [JsonPropertyName("companyId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CompanyId { get; set; }

    /// <summary>The signed plan pass the licence check last returned for this company, which every accountant's copy carries.</summary>
    [JsonPropertyName("planPass")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PlanPass { get; set; }

    /// <summary>The copy out with the accountant, or inside a copy where it came from. Null until the first copy is made.</summary>
    [JsonPropertyName("accountantBooks")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AccountantBooksSettings? AccountantBooks { get; set; }

    private bool _changesMade;

    /// <summary>
    /// Runtime-only flag to track unsaved changes. Not persisted to JSON.
    /// </summary>
    [JsonIgnore]
    public bool ChangesMade
    {
        get => _changesMade;
        set
        {
            _changesMade = value;
            if (value)
                ChangeCount++;
        }
    }

    /// <summary>
    /// Counts the times <see cref="ChangesMade"/> was set, so a save can tell whether an edit
    /// arrived while it was writing. Runtime only.
    /// </summary>
    [JsonIgnore]
    public long ChangeCount { get; private set; }

    /// <summary>
    /// Tracks the newest month of data when backtesting was last run.
    /// Format: "2025-12" (year-month). Used to avoid redundant backtests.
    /// </summary>
    [JsonPropertyName("lastBacktestedMonth")]
    public string? LastBacktestedMonth { get; set; }

    /// <summary>
    /// Tracks the backtest algorithm version. When the algorithm changes,
    /// this triggers a full re-backtest with the updated logic.
    /// </summary>
    [JsonPropertyName("backtestVersion")]
    public string? BacktestVersion { get; set; }

    /// <summary>
    /// Version marker for the one-time invoice-totals healing pass that runs on
    /// open. When it matches the app's current heal version, the pass is skipped.
    /// </summary>
    [JsonPropertyName("invoiceTotalsHealedVersion")]
    public string? InvoiceTotalsHealedVersion { get; set; }

    /// <summary>
    /// Marks that revenue-linked payments have been folded into their Revenue rows.
    /// See <c>CompanyManager.MigrateRevenueLinkedPayments</c>.
    /// </summary>
    [JsonPropertyName("revenuePaymentsMigratedVersion")]
    public string? RevenuePaymentsMigratedVersion { get; set; }

    /// <summary>
    /// Set once the stock on hand when cost of goods sold began has been set aside as opening units.
    /// See CompanyManager.StartCostOfGoodsIfNeeded.
    /// </summary>
    [JsonPropertyName("costOfGoodsStartedVersion")]
    public string? CostOfGoodsStartedVersion { get; set; }

    /// <summary>
    /// Set once the returns a Stripe or Argo Books API sync brought in have had their refunds recorded.
    /// See CompanyManager.RecordImportedRefundsIfNeeded.
    /// </summary>
    [JsonPropertyName("importedRefundsRecordedVersion")]
    public string? ImportedRefundsRecordedVersion { get; set; }

    /// <summary>Records that the schedules in this file are linked to their drafts, so the link runs once per file.</summary>
    [JsonPropertyName("recurringSourcesLinkedVersion")]
    public string? RecurringSourcesLinkedVersion { get; set; }

    /// <summary>Records that every saved record has been given a tax code and tax parts, so the update runs once per file.</summary>
    [JsonPropertyName("taxCodesHealedVersion")]
    public string? TaxCodesHealedVersion { get; set; }

    /// <summary>
    /// Set when the invoice editor's prompt about blank company details is dismissed, for the user
    /// who leaves the address, phone and email off their invoices deliberately.
    /// </summary>
    [JsonPropertyName("companyDetailsPromptDismissed")]
    public bool CompanyDetailsPromptDismissed { get; set; }

    /// <summary>The reports starred on the Reports page, in the order they were starred.</summary>
    [JsonPropertyName("favoriteReports")]
    public List<string> FavoriteReports { get; set; } = [];

    [JsonPropertyName("company")]
    public CompanyInfo Company { get; set; } = new();

    /// <summary>
    /// The business bank balance at the start of the day the company began recording, so the
    /// Balance Sheet's cash starts from it rather than from zero. Null until one is entered.
    /// </summary>
    [JsonPropertyName("openingBalance")]
    public OpeningBalance? OpeningBalance { get; set; }
    [JsonPropertyName("features")]
    public FeatureSettings Features { get; set; } = new();
    [JsonPropertyName("localization")]
    public LocalizationSettings Localization { get; set; } = new();
    [JsonPropertyName("notifications")]
    public NotificationSettings Notifications { get; set; } = new();
    [JsonPropertyName("security")]
    public SecuritySettings Security { get; set; } = new();
    [JsonPropertyName("invoiceEmail")]
    public InvoiceEmailSettings InvoiceEmail { get; set; } = new();
    [JsonPropertyName("purchaseOrderEmail")]
    public PurchaseOrderEmailSettings PurchaseOrderEmail { get; set; } = new();
    [JsonPropertyName("paymentPortal")]
    public PortalSettings PaymentPortal { get; set; } = new();
    [JsonPropertyName("integrations")]
    public IntegrationsSettings Integrations { get; set; } = new();
    [JsonPropertyName("mobileSync")]
    public MobileSyncSettings MobileSync { get; set; } = new();

    /// <summary>
    /// Bank categorization rules for automated bank statement matching. Per company; edited in
    /// the Settings modal and learned automatically when categorizing rows during bank import.
    /// Stored here (a company setting) so edits save/cancel with the rest of the settings.
    /// </summary>
    [JsonPropertyName("bankCategoryRules")]
    public List<BankMatching.BankCategoryRule> BankCategoryRules { get; set; } = [];

    /// <summary>
    /// The colour of each customer tag, by tag name, matched ignoring case. A tag missing here is
    /// gray. Entries stay when no customer uses the tag, so a tag added back keeps its colour.
    /// </summary>
    [JsonPropertyName("customerTagColors")]
    public Dictionary<string, CustomerTagColor> CustomerTagColors { get; set; } = [];

    /// <summary>Logos replaced since documents went out under them. See <see cref="RetiredLogo"/>.</summary>
    [JsonPropertyName("retiredLogos")]
    public List<RetiredLogo> RetiredLogos { get; set; } = [];

    /// <summary>The product that paid-back mileage is booked to, kept by id so a rename does not lose it.</summary>
    [JsonPropertyName("mileageProductId")]
    public string? MileageProductId { get; set; }

    [JsonPropertyName("mileageCategoryId")]
    public string? MileageCategoryId { get; set; }

    /// <summary>The category card tips paid out are booked to.</summary>
    [JsonPropertyName("tipsCategoryId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TipsCategoryId { get; set; }

    /// <summary>Paid back per distance unit in countries whose tax authority publishes no rate.</summary>
    [JsonPropertyName("mileageRate")]
    public decimal? MileageRate { get; set; }

    /// <summary>The unit the trips are logged in, set only when it differs from the country's usual one. Null follows the country.</summary>
    [JsonPropertyName("mileageUnit")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DistanceUnit? MileageUnit { get; set; }

    /// <summary>An Indian business's document number series. Null until the business numbers its first document or changes a pattern.</summary>
    [JsonPropertyName("documentSeries")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DocumentSeriesSettings? DocumentSeries { get; set; }

    /// <summary>The owner's own wording for sharing an invoice on WhatsApp, with the email's placeholders. Null uses Argo Books' wording.</summary>
    [JsonPropertyName("whatsAppMessage")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? WhatsAppMessage { get; set; }

    /// <summary>The company's e-invoicing setup and credentials. Null until the business opens the E-invoicing tab.</summary>
    [JsonPropertyName("eInvoicing")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EInvoicing.Settings.EInvoicingSettings? EInvoicing { get; set; }

    /// <summary>The GIFI codes and DATEV accounts the owner picked for their accountant's files. Null until they change one.</summary>
    [JsonPropertyName("accountantExports")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AccountantExportSettings? AccountantExports { get; set; }
}

/// <summary>
/// Which optional sidebar sections this company shows. Null means the user has not chosen, which
/// is what lets <see cref="IndustryFeatureDefaults"/> supply a starting point without ever
/// overriding a deliberate choice made later in Settings.
/// </summary>
public class FeatureSettings
{
    [JsonPropertyName("showInventory")]
    public bool? ShowInventory { get; set; }
    [JsonPropertyName("showRentals")]
    public bool? ShowRentals { get; set; }
    [JsonPropertyName("showPayroll")]
    public bool? ShowPayroll { get; set; }
    [JsonPropertyName("showQuotes")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ShowQuotes { get; set; }
    [JsonPropertyName("showReceipts")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ShowReceipts { get; set; }
    [JsonPropertyName("showMileage")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ShowMileage { get; set; }
    [JsonPropertyName("showAssets")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ShowAssets { get; set; }
    [JsonPropertyName("showLoans")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ShowLoans { get; set; }
}

/// <summary>
/// A bank balance at the start of a day, kept in the currency it was entered in, so changing the
/// company's currency later converts it at that day's rate rather than changing its value.
/// It already includes every transaction dated before <see cref="Date"/>.
/// </summary>
public sealed record OpeningBalance
{
    [JsonPropertyName("amount")]
    public decimal Amount { get; init; }

    [JsonPropertyName("currency")]
    public string Currency { get; init; } = "USD";

    [JsonPropertyName("date")]
    public DateTime Date { get; init; }
}

public class CompanyInfo
{
    /// <summary>The business type a sole owner picks, which some due dates depend on.</summary>
    public const string SoleProprietorship = "Sole Proprietorship";

    // The stored text is the same in every country, so a company keeps its type and its due dates when its country changes.
    public const string Partnership = "Partnership";
    public const string Corporation = "Corporation";
    public const string Llc = "LLC";
    public const string SCorporation = "S Corporation";
    public const string CCorporation = "C Corporation";
    public const string CoOperative = "Co-operative";
    public const string LimitedCompany = "Limited Company";
    public const string Llp = "LLP";
    public const string Charity = "Charity";
    public const string NonProfit = "Non-Profit";
    public const string Trust = "Trust";
    public const string LookThroughCompany = "Look-Through Company";
    public const string HinduUndividedFamily = "HUF";
    public const string OtherBusinessType = "Other";

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;
    [JsonPropertyName("businessType")]
    public string? BusinessType { get; set; }

    /// <summary>True for a company saved as a corporation before its country listed limited companies apart, so its type shows without a legal form it may not have.</summary>
    [JsonPropertyName("corporationFromBefore")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CorporationFromBefore { get; set; }

    /// <summary>The month the financial year starts in, or null to follow the country (see <see cref="FinancialYear"/>).</summary>
    [JsonPropertyName("financialYearStartMonth")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? FinancialYearStartMonth { get; set; }

    /// <summary>The day of that month it starts on, which is 6 for the United Kingdom's tax year and otherwise 1.</summary>
    [JsonPropertyName("financialYearStartDay")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? FinancialYearStartDay { get; set; }
    [JsonPropertyName("industry")]
    public string? Industry { get; set; }
    [JsonPropertyName("email")]
    public string? Email { get; set; }
    [JsonPropertyName("phone")]
    public string? Phone { get; set; }
    [JsonPropertyName("address")]
    public string? Address { get; set; }
    [JsonPropertyName("city")]
    public string? City { get; set; }
    [JsonPropertyName("provinceState")]
    public string? ProvinceState { get; set; }
    [JsonPropertyName("country")]
    public string? Country { get; set; }
    [JsonPropertyName("logoFileName")]
    public string? LogoFileName { get; set; }

    /// <summary>
    /// Postal code. Only payroll needs it so far, because a T4 carries the employer's full
    /// address, but it is ordinary company information rather than a payroll field.
    /// </summary>
    [JsonPropertyName("postalCode")]
    public string? PostalCode { get; set; }

    /// <summary>An Indian company's PAN, TAN, turnover last year, UPI ID and the facts Indian tax rules depend on. Null outside India until set.</summary>
    [JsonPropertyName("india")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public India.CompanyIndia? India { get; set; }

    /// <summary>A Czech business's IČO, register entry, QR Platba account and flat tax. Null outside Czechia until set.</summary>
    [JsonPropertyName("czech")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Czech.CompanyCzech? Czech { get; set; }

    /// <summary>A Philippine business's TIN, RDO and its registration of Argo Books as a CAS with the BIR. Null outside the Philippines until set.</summary>
    [JsonPropertyName("philippines")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Philippines.CompanyPhilippines? Philippines { get; set; }
    /// <summary>A Spanish business's income tax method, activity and IRPF facts. Null outside Spain until set.</summary>
    [JsonPropertyName("spain")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Spain.CompanySpain? Spain { get; set; }

    /// <summary>A Brazilian company's Simples Nacional facts. Null outside Brazil until set.</summary>
    [JsonPropertyName("brazil")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Brazil.CompanyBrazil? Brazil { get; set; }

    /// <summary>The identifiers e-invoices need beyond the name, address and VAT number. Null until set.</summary>
    [JsonPropertyName("eInvoicing")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EInvoicing.Details.CompanyEInvoiceIdentity? EInvoicing { get; set; }

    /// <summary>The employer's US payroll accounts. Null until they are set up.</summary>
    [JsonPropertyName("usPayroll")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public UsPayrollSetup? UsPayroll { get; set; }

    /// <summary>The employer's Indian payroll setup. Null until it is set up, when a pay run uses the default setup.</summary>
    [JsonPropertyName("indiaPayroll")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Payroll.India.IndiaPayrollSetup? IndiaPayroll { get; set; }

    /// <summary>The employer's South African payroll setup. Null until it is set up, when a pay run uses the default setup.</summary>
    [JsonPropertyName("zaPayroll")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Payroll.Za.ZaPayrollSetup? ZaPayroll { get; set; }

    /// <summary>The employer's Singapore payroll setup. Null until it is set up, when a pay run uses the default setup.</summary>
    [JsonPropertyName("sgPayroll")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Payroll.Sg.SgPayrollSetup? SgPayroll { get; set; }

    /// <summary>The employer's Irish payroll setup. Null until it is set up, when a pay run uses the default setup.</summary>
    [JsonPropertyName("iePayroll")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Payroll.Ie.IePayrollSetup? IePayroll { get; set; }

    /// <summary>The employer's Colombian payroll setup. Null until it is set up, when a pay run uses the default setup.</summary>
    [JsonPropertyName("coPayroll")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Payroll.Co.CoPayrollSetup? CoPayroll { get; set; }

    /// <summary>For a franchised location, the template it started from, its agreement and the reports it sent. Null otherwise.</summary>
    [JsonPropertyName("franchise")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Franchise.FranchiseLink? Franchise { get; set; }

    /// <summary>A nonprofit's registration and receipt settings. Null until they are set up.</summary>
    [JsonPropertyName("nonprofit")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Nonprofit.NonprofitSetup? Nonprofit { get; set; }

    /// <summary>
    /// How often the business files sales tax. Null until it is chosen on the Sales Tax page, and only then
    /// does the dashboard remind the business of a return coming due.
    /// </summary>
    [JsonPropertyName("salesTaxFrequency")]
    public SalesTaxFrequency? SalesTaxFrequency { get; set; }

    /// <summary>
    /// The month (1 to 12) the business's tax year starts in, which yearly and quarterly sales tax periods count
    /// from. Null for the country's usual one: July in Australia, January elsewhere.
    /// </summary>
    [JsonPropertyName("salesTaxYearStartMonth")]
    public int? SalesTaxYearStartMonth { get; set; }

    /// <summary>The agencies the business is registered with for sales tax, each with how it files there.</summary>
    [JsonPropertyName("salesTaxRegistrations")]
    public List<SalesTax.TaxRegistration> SalesTaxRegistrations { get; set; } = [];

    /// <summary>
    /// CRA payroll program account, the fifteen character BN15 in the form 000000000RP0000.
    /// Required on both the T4 slip (box 54) and the summary, and CRA validates that the two
    /// match, so it is stored once here rather than per employee.
    /// </summary>
    [JsonPropertyName("payrollAccountNumber")]
    public string? PayrollAccountNumber { get; set; }

    /// <summary>
    /// The person CRA should call about a T4 filing, required on the summary. Kept separate
    /// from the company's own name and phone because it is a named individual, and because a
    /// bookkeeper filing on the owner's behalf puts themselves here.
    /// </summary>
    [JsonPropertyName("payrollContactName")]
    public string? PayrollContactName { get; set; }

    [JsonPropertyName("payrollContactPhone")]
    public string? PayrollContactPhone { get; set; }

    /// <summary>
    /// Where CRA writes back about an electronic filing. Required by the T619 transmittal record
    /// that wraps every submission, and the only field of it this app did not already hold.
    ///
    /// CRA states it is used "to facilitate communication regarding the processing of information
    /// returns received", so it is where a rejection or a query arrives. Getting it wrong is
    /// quiet: the submission goes through and the answer goes nowhere.
    /// </summary>
    [JsonPropertyName("payrollContactEmail")]
    public string? PayrollContactEmail { get; set; }

    /// <summary>
    /// The Revenu Quebec identification number, ten digits then a two letter file code then
    /// four digits, as in 1234567890RS0001. Needed only by an employer with Quebec staff, and
    /// it is NOT the CRA payroll account number: a Quebec employer holds both, files a T4 with
    /// one and an RL-1 with the other, and the two look nothing alike.
    /// </summary>
    [JsonPropertyName("quebecIdentificationNumber")]
    public string? QuebecIdentificationNumber { get; set; }

    /// <summary>The US employer identification number, digits only.</summary>
    [JsonPropertyName("ein")]
    public string? Ein { get; set; }

    /// <summary>The Australian business number, digits only, typed in the taxable payments window; when empty, the GST registration's number is used.</summary>
    [JsonPropertyName("abn")]
    public string? Abn { get; set; }

    /// <summary>
    /// How often CRA expects the deductions, which it assigns and tells the employer rather than
    /// anything derivable from the pay runs here.
    ///
    /// Defaults to regular. That is where most small employers sit, and it is also the value
    /// every existing company file will deserialize to, which matches what the app assumed
    /// before this setting existed.
    /// </summary>
    [JsonPropertyName("remitterType")]
    public Payroll.RemitterType RemitterType { get; set; } = Payroll.RemitterType.Regular;

    /// <summary>
    /// The outside accountant the year-end books are sent to, remembered from the last send.
    /// </summary>
    [JsonPropertyName("accountantName")]
    public string? AccountantName { get; set; }

    [JsonPropertyName("accountantEmail")]
    public string? AccountantEmail { get; set; }

    [JsonPropertyName("accountantFirm")]
    public string? AccountantFirm { get; set; }

    /// <summary>The linked accountant's referral code, which fills in the upgrade window's code field.</summary>
    [JsonPropertyName("accountantCode")]
    public string? AccountantCode { get; set; }

    /// <summary>Whether the website has verified the linked accountant's professional membership.</summary>
    [JsonPropertyName("accountantVerified")]
    public bool AccountantVerified { get; set; }

    /// <summary>When the accountant was invited from this company, or null when they were never invited.</summary>
    [JsonPropertyName("accountantInvitedAt")]
    public DateTime? AccountantInvitedAt { get; set; }
}

public class LocalizationSettings
{
    /// <summary>
    /// The display language name (e.g., "English", "French", "German").
    /// </summary>
    [JsonPropertyName("language")]
    public string Language { get; set; } = "English";
    [JsonPropertyName("currency")]
    public string Currency { get; set; } = "USD";
    [JsonPropertyName("dateFormat")]
    public string DateFormat { get; set; } = Data.DateFormats.Default;
}

public class NotificationSettings
{
    [JsonPropertyName("lowStockAlert")]
    public bool LowStockAlert { get; set; } = true;
    [JsonPropertyName("outOfStockAlert")]
    public bool OutOfStockAlert { get; set; } = true;
    [JsonPropertyName("invoiceOverdueAlert")]
    public bool InvoiceOverdueAlert { get; set; } = true;
    [JsonPropertyName("rentalOverdueAlert")]
    public bool RentalOverdueAlert { get; set; } = true;
    [JsonPropertyName("unsavedChangesReminder")]
    public bool UnsavedChangesReminder { get; set; } = true;
    [JsonPropertyName("unsavedChangesReminderMinutes")]
    public int UnsavedChangesReminderMinutes { get; set; } = 5;

    /// <summary>Whether the Due dates window's returns and payments come as notifications from 3 days before each date.</summary>
    [JsonPropertyName("dueDateReminders")]
    public bool DueDateReminders { get; set; } = true;

    /// <summary>
    /// The date when startup notifications were last checked/sent.
    /// Used to avoid sending duplicate notifications on each app open.
    /// </summary>
    [JsonPropertyName("lastAlertCheckDate")]
    public DateTime? LastAlertCheckDate { get; set; }
}

public class SecuritySettings
{
    [JsonPropertyName("autoLockEnabled")]
    public bool AutoLockEnabled { get; set; } = false;
    [JsonPropertyName("autoLockMinutes")]
    public int AutoLockMinutes { get; set; } = 5;
    [JsonPropertyName("biometricEnabled")]
    public bool BiometricEnabled { get; set; } = false;
}

/// <summary>
/// A logo that has been replaced, kept because documents sent under it still draw with it.
/// Stored once and pointed at by id, not copied onto every document.
/// </summary>
public class RetiredLogo
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("base64")]
    public string Base64 { get; set; } = string.Empty;
}
