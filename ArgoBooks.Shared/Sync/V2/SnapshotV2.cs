using System.Text.Json.Serialization;
using ArgoBooks.Core.Services;
using ArgoBooks.Shared.Localization;

namespace ArgoBooks.Shared.Sync.V2;

/// <summary>The read-only copy of the books the desktop sends the phone, with every amount already in the company's currency and every figure the one the desktop shows.</summary>
public sealed class PhoneSnapshot
{
    /// <summary>The schema this build writes and reads; a phone shows "update the app" for a higher one.</summary>
    public const int CurrentSchema = 2;

    [JsonPropertyName("schema")] public int Schema { get; set; } = CurrentSchema;

    [JsonPropertyName("desktopVersion")] public string DesktopVersion { get; set; } = string.Empty;

    /// <summary>When the desktop built it, in UTC by the desktop's clock.</summary>
    [JsonPropertyName("generatedAt")] public DateTime GeneratedAt { get; set; }

    /// <summary>The company file's lineage: a Save As copy gets a new one, so its revisions are never compared with the original's.</summary>
    [JsonPropertyName("lineageId")] public string LineageId { get; set; } = string.Empty;

    /// <summary>The file's save count within its lineage; a phone keeps the higher revision of the same lineage.</summary>
    [JsonPropertyName("revision")] public long Revision { get; set; }

    /// <summary>When the company file was last saved, in UTC, or null when the desktop doesn't know.</summary>
    [JsonPropertyName("fileSavedAt")] public DateTime? FileSavedAt { get; set; }

    /// <summary>The desktop install that built it.</summary>
    [JsonPropertyName("installId")] public string? InstallId { get; set; }

    /// <summary>The desktop's date when it built the figures, which "this month" and "overdue" are counted from.</summary>
    [JsonPropertyName("today")] public DateOnly Today { get; set; }

    /// <summary>The first date the lists cover; anything older is left out unless it is still open, such as an unpaid invoice.</summary>
    [JsonPropertyName("historyFrom")] public DateOnly HistoryFrom { get; set; }

    [JsonPropertyName("capabilities")] public SnapCapabilities Capabilities { get; set; } = new();

    [JsonPropertyName("company")] public SnapCompany Company { get; set; } = new();

    [JsonPropertyName("figures")] public SnapFigures Figures { get; set; } = new();

    [JsonPropertyName("lists")] public SnapLists Lists { get; set; } = new();

    /// <summary>What the desktop did with the phone's recent ops, newest last.</summary>
    [JsonPropertyName("appliedOps")] public List<PhoneOpResult> AppliedOps { get; set; } = [];
}

/// <summary>What the desktop can do for the phone.</summary>
public sealed class SnapCapabilities
{
    /// <summary>The <see cref="PhoneOpKinds"/> this desktop books; the phone sends no other kind.</summary>
    [JsonPropertyName("opKinds")] public List<string> OpKinds { get; set; } = [];

    /// <summary>Whether the desktop can email invoices, which needs the payment portal set up.</summary>
    [JsonPropertyName("invoiceSend")] public bool InvoiceSend { get; set; }

    /// <summary>Whether the desktop books an expense or revenue under a category named by <see cref="TransactionAddData.NewCategoryName"/>.</summary>
    [JsonPropertyName("newCategories")] public bool NewCategories { get; set; }

    /// <summary>The largest photo, in bytes before base64, the phone may attach to an op.</summary>
    [JsonPropertyName("maxReceiptBytes")] public long MaxReceiptBytes { get; set; }

    /// <summary>The payment methods the desktop's forms offer, in their order.</summary>
    [JsonPropertyName("paymentMethods")] public List<SnapChoice> PaymentMethods { get; set; } = [];

    /// <summary>The currencies the desktop books an expense or revenue in, by code; empty from a desktop that sends no list.</summary>
    [JsonPropertyName("currencies")] public List<SnapCurrency> Currencies { get; set; } = [];
}

/// <summary>A value the desktop stores and the words it shows for it.</summary>
public sealed class SnapChoice
{
    [JsonPropertyName("value")] public string Value { get; set; } = string.Empty;

    [JsonPropertyName("label")] public string Label { get; set; } = string.Empty;
}

/// <summary>The plans a company can be on, as <see cref="SnapCompany.Plan"/> carries them.</summary>
public static class SnapPlans
{
    public const string Free = "free";
    public const string Premium = "premium";
    public const string PremiumPayroll = "premium-payroll";
}

public sealed class SnapCompany
{
    public const string Kilometres = "km";
    public const string Miles = "miles";

    [JsonPropertyName("uid")] public string Uid { get; set; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;

    [JsonPropertyName("email")] public string? Email { get; set; }

    [JsonPropertyName("phone")] public string? Phone { get; set; }

    /// <summary>The address on one line: street, city, province or state, and postal code.</summary>
    [JsonPropertyName("address")] public string? Address { get; set; }

    [JsonPropertyName("country")] public string? Country { get; set; }

    /// <summary>The province or state.</summary>
    [JsonPropertyName("region")] public string? Region { get; set; }

    [JsonPropertyName("currency")] public SnapCurrency Currency { get; set; } = new();

    /// <summary>The company's date format setting, such as "MM/DD/YYYY".</summary>
    [JsonPropertyName("dateFormat")] public string DateFormat { get; set; } = "MM/DD/YYYY";

    /// <summary><see cref="Kilometres"/> or <see cref="Miles"/>.</summary>
    [JsonPropertyName("mileageUnit")] public string MileageUnit { get; set; } = Kilometres;

    /// <summary>What the business pays per unit of distance, or null when it has no rate set.</summary>
    [JsonPropertyName("mileageRate")] public decimal? MileageRate { get; set; }

    /// <summary>The month the company's years start in; the desktop counts calendar years, so it is 1.</summary>
    [JsonPropertyName("fiscalYearStartMonth")] public int FiscalYearStartMonth { get; set; } = 1;

    /// <summary>One of <see cref="SnapPlans"/>.</summary>
    [JsonPropertyName("plan")] public string Plan { get; set; } = SnapPlans.Free;

    [JsonPropertyName("features")] public SnapFeatures Features { get; set; } = new();

    [JsonPropertyName("taxRegistrations")] public List<SnapTaxRegistration> TaxRegistrations { get; set; } = [];
}

public sealed class SnapCurrency
{
    /// <summary>The ISO code, such as "CAD".</summary>
    [JsonPropertyName("code")] public string Code { get; set; } = "USD";

    [JsonPropertyName("symbol")] public string Symbol { get; set; } = "$";

    /// <summary>2 for most currencies, 0 for one without minor units such as JPY.</summary>
    [JsonPropertyName("decimalPlaces")] public int DecimalPlaces { get; set; } = 2;

    /// <summary>The name the desktop's currency list shows, such as "Canadian Dollar".</summary>
    [JsonPropertyName("name")] public string? Name { get; set; }

    /// <summary>The amount written the way the desktop writes it, such as "$1,234.56".</summary>
    public string Format(decimal amount) => MoneyFormat.Format(amount, Symbol, DecimalPlaces);
}

/// <summary>The sections the desktop shows for this company; the phone hides the same ones.</summary>
public sealed class SnapFeatures
{
    [JsonPropertyName("inventory")] public bool Inventory { get; set; }

    [JsonPropertyName("rentals")] public bool Rentals { get; set; }

    [JsonPropertyName("payroll")] public bool Payroll { get; set; }

    [JsonPropertyName("mileage")] public bool Mileage { get; set; }
}

public sealed class SnapTaxRegistration
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;

    /// <summary>The tax agency's name, such as "Canada Revenue Agency".</summary>
    [JsonPropertyName("agency")] public string Agency { get; set; } = string.Empty;

    /// <summary>The registration number printed on invoices, such as a GST number.</summary>
    [JsonPropertyName("number")] public string? Number { get; set; }

    [JsonPropertyName("country")] public string Country { get; set; } = string.Empty;

    [JsonPropertyName("region")] public string? Region { get; set; }

    /// <summary>How often it files, such as "Quarterly".</summary>
    [JsonPropertyName("frequency")] public string Frequency { get; set; } = string.Empty;
}

/// <summary>The keys of the periods the figures cover.</summary>
public static class SnapPeriodKeys
{
    public const string ThisMonth = "this-month";
    public const string LastMonth = "last-month";
    public const string ThisQuarter = "this-quarter";
    public const string ThisYear = "this-year";
    public const string LastYear = "last-year";
    public const string Last12Months = "last-12-months";

    public static IReadOnlyList<string> All { get; } = [ThisMonth, LastMonth, ThisQuarter, ThisYear, LastYear, Last12Months];
}

/// <summary>Figures the desktop computed, so the phone never adds up records itself.</summary>
public sealed class SnapFigures
{
    /// <summary>The dashboard's revenue, expenses and net profit for each of <see cref="SnapPeriodKeys"/>.</summary>
    [JsonPropertyName("periods")] public List<SnapPeriod> Periods { get; set; } = [];

    /// <summary>Money in and out for each of the last 24 months, oldest first, counted as the dashboard's revenue and expenses.</summary>
    [JsonPropertyName("cashFlow")] public List<SnapCashFlowMonth> CashFlow { get; set; } = [];

    [JsonPropertyName("receivables")] public SnapReceivables Receivables { get; set; } = new();

    /// <summary>Bills received and not yet paid.</summary>
    [JsonPropertyName("payables")] public SnapPayables Payables { get; set; } = new();

    [JsonPropertyName("stock")] public SnapStock Stock { get; set; } = new();

    /// <summary>The largest expense categories of each period, as the Income Statement groups them.</summary>
    [JsonPropertyName("topExpenseCategories")] public List<SnapCategoryTotals> TopExpenseCategories { get; set; } = [];

    /// <summary>The largest customers of each period, as the Sales by Customer report counts their sales.</summary>
    [JsonPropertyName("salesByCustomer")] public List<SnapCustomerTotals> SalesByCustomer { get; set; } = [];

    /// <summary>Each registration's filing periods, newest first, as the Sales Tax page lists them.</summary>
    [JsonPropertyName("salesTax")] public List<SnapSalesTaxRow> SalesTax { get; set; } = [];

    /// <summary>The Income Statement and Balance Sheet for this month, this quarter, this year and last year.</summary>
    [JsonPropertyName("reports")] public List<SnapReportSet> Reports { get; set; } = [];
}

public sealed class SnapPeriod
{
    /// <summary>One of <see cref="SnapPeriodKeys"/>.</summary>
    [JsonPropertyName("key")] public string Key { get; set; } = string.Empty;

    /// <summary>The period's name, such as "This Month".</summary>
    [JsonPropertyName("label")] public string Label { get; set; } = string.Empty;

    [JsonPropertyName("from")] public DateOnly From { get; set; }

    [JsonPropertyName("to")] public DateOnly To { get; set; }

    /// <summary>The dashboard's Total Revenue: money collected less refunds, tax included.</summary>
    [JsonPropertyName("revenue")] public decimal Revenue { get; set; }

    /// <summary>The dashboard's Total Expenses, tax included.</summary>
    [JsonPropertyName("expenses")] public decimal Expenses { get; set; }

    /// <summary>The dashboard's Net Profit: before tax, after the cost of goods sold.</summary>
    [JsonPropertyName("netProfit")] public decimal NetProfit { get; set; }

    /// <summary>Net profit as a fraction of revenue (0.25 is 25%), or null when there was no revenue.</summary>
    [JsonPropertyName("margin")] public decimal? Margin { get; set; }

    /// <summary>True when the desktop shows "Pending" for revenue, because an exchange rate isn't in yet.</summary>
    [JsonPropertyName("revenuePending")] public bool RevenuePending { get; set; }

    [JsonPropertyName("expensesPending")] public bool ExpensesPending { get; set; }

    [JsonPropertyName("netProfitPending")] public bool NetProfitPending { get; set; }

    /// <summary>The same figures for the period the dashboard compares with, or null when there is none.</summary>
    [JsonPropertyName("previous")] public SnapPeriodTotals? Previous { get; set; }

    /// <summary>The dashboard's change against the previous period, or null where the dashboard shows none.</summary>
    [JsonPropertyName("change")] public SnapPeriodChange Change { get; set; } = new();
}

public sealed class SnapPeriodTotals
{
    [JsonPropertyName("from")] public DateOnly From { get; set; }

    [JsonPropertyName("to")] public DateOnly To { get; set; }

    [JsonPropertyName("revenue")] public decimal Revenue { get; set; }

    [JsonPropertyName("expenses")] public decimal Expenses { get; set; }

    [JsonPropertyName("netProfit")] public decimal NetProfit { get; set; }
}

/// <summary>The dashboard cards' percent changes, unrounded (12.5 is up 12.5%; the cards show one decimal place), each null where the card shows none.</summary>
public sealed class SnapPeriodChange
{
    [JsonPropertyName("revenue")] public double? Revenue { get; set; }

    [JsonPropertyName("expenses")] public double? Expenses { get; set; }

    [JsonPropertyName("netProfit")] public double? NetProfit { get; set; }
}

public sealed class SnapCashFlowMonth
{
    /// <summary>The month as yyyy-MM.</summary>
    [JsonPropertyName("month")] public string Month { get; set; } = string.Empty;

    [JsonPropertyName("moneyIn")] public decimal MoneyIn { get; set; }

    [JsonPropertyName("moneyOut")] public decimal MoneyOut { get; set; }

    /// <summary>True when part of the month is waiting for an exchange rate, so its figures are incomplete.</summary>
    [JsonPropertyName("pending")] public bool Pending { get; set; }
}

/// <summary>Money customers owe on invoices, as the dashboard and the Accounts Receivable Aging report count it.</summary>
public sealed class SnapReceivables
{
    /// <summary>The dashboard's Outstanding Invoices: every sent invoice with a balance.</summary>
    [JsonPropertyName("outstanding")] public decimal Outstanding { get; set; }

    [JsonPropertyName("outstandingCount")] public int OutstandingCount { get; set; }

    /// <summary>The dashboard's Overdue Invoices.</summary>
    [JsonPropertyName("overdue")] public decimal Overdue { get; set; }

    [JsonPropertyName("overdueCount")] public int OverdueCount { get; set; }

    /// <summary>True when the desktop shows "Pending" for these totals.</summary>
    [JsonPropertyName("pending")] public bool Pending { get; set; }

    [JsonPropertyName("aging")] public SnapAging Aging { get; set; } = new();
}

/// <summary>What the outstanding invoices owe by how long past their due date, in the Accounts Receivable Aging report's buckets, as of today.</summary>
public sealed class SnapAging
{
    [JsonPropertyName("current")] public decimal Current { get; set; }

    [JsonPropertyName("d1to30")] public decimal Days1To30 { get; set; }

    [JsonPropertyName("d31to60")] public decimal Days31To60 { get; set; }

    [JsonPropertyName("d61to90")] public decimal Days61To90 { get; set; }

    [JsonPropertyName("over90")] public decimal Over90 { get; set; }

    [JsonPropertyName("total")] public decimal Total { get; set; }

    [JsonPropertyName("pending")] public bool Pending { get; set; }
}

/// <summary>Unpaid bills, as the Expenses page's Bills to pay card counts them: credits for returns come off, and a bill returned in full owes nothing.</summary>
public sealed class SnapPayables
{
    [JsonPropertyName("outstanding")] public decimal Outstanding { get; set; }

    [JsonPropertyName("outstandingCount")] public int OutstandingCount { get; set; }

    [JsonPropertyName("overdue")] public decimal Overdue { get; set; }

    [JsonPropertyName("overdueCount")] public int OverdueCount { get; set; }

    [JsonPropertyName("pending")] public bool Pending { get; set; }
}

/// <summary>Stock on hand, as the dashboard's Inventory Value card counts it.</summary>
public sealed class SnapStock
{
    [JsonPropertyName("value")] public decimal Value { get; set; }

    [JsonPropertyName("pending")] public bool Pending { get; set; }

    [JsonPropertyName("itemCount")] public int ItemCount { get; set; }

    [JsonPropertyName("lowStockCount")] public int LowStockCount { get; set; }

    [JsonPropertyName("outOfStockCount")] public int OutOfStockCount { get; set; }
}

public sealed class SnapCategoryTotals
{
    /// <summary>One of <see cref="SnapPeriodKeys"/>.</summary>
    [JsonPropertyName("periodKey")] public string PeriodKey { get; set; } = string.Empty;

    /// <summary>Up to ten categories, largest first.</summary>
    [JsonPropertyName("categories")] public List<SnapCategoryAmount> Categories { get; set; } = [];

    /// <summary>All the period's expenses as the Income Statement counts them, before tax, so the rest is this less the categories listed.</summary>
    [JsonPropertyName("total")] public decimal Total { get; set; }

    [JsonPropertyName("pending")] public bool Pending { get; set; }
}

public sealed class SnapCategoryAmount
{
    /// <summary>The category, or null for expenses with no category.</summary>
    [JsonPropertyName("categoryId")] public string? CategoryId { get; set; }

    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;

    [JsonPropertyName("amount")] public decimal Amount { get; set; }
}

public sealed class SnapCustomerTotals
{
    /// <summary>One of <see cref="SnapPeriodKeys"/>.</summary>
    [JsonPropertyName("periodKey")] public string PeriodKey { get; set; } = string.Empty;

    /// <summary>Up to thirty customers, largest first.</summary>
    [JsonPropertyName("customers")] public List<SnapCustomerAmount> Customers { get; set; } = [];

    /// <summary>How many customers bought something in the period, the ones not listed included.</summary>
    [JsonPropertyName("customerCount")] public int CustomerCount { get; set; }

    /// <summary>All the period's sales before tax, less refunds, so the rest is this less the customers listed.</summary>
    [JsonPropertyName("total")] public decimal Total { get; set; }

    /// <summary>The sales still waiting for an exchange rate, which aren't counted yet.</summary>
    [JsonPropertyName("pendingCount")] public int PendingCount { get; set; }
}

public sealed class SnapCustomerAmount
{
    /// <summary>The customer, or null for sales with no customer on file.</summary>
    [JsonPropertyName("customerId")] public string? CustomerId { get; set; }

    /// <summary>The customer's name, or null for sales with no customer on file.</summary>
    [JsonPropertyName("name")] public string? Name { get; set; }

    [JsonPropertyName("amount")] public decimal Amount { get; set; }
}

public enum SnapSalesTaxStatus
{
    /// <summary>The period hasn't ended.</summary>
    Open,

    /// <summary>Ended and owing, with its due date still ahead.</summary>
    Due,

    Overdue,

    /// <summary>Ended with nothing to pay or claim.</summary>
    NothingToPay,

    Filed
}

/// <summary>One filing period on the Sales Tax page, in the currency its registration files in.</summary>
public sealed class SnapSalesTaxRow
{
    /// <summary>The registration, or empty for a company that files one return without registrations.</summary>
    [JsonPropertyName("registrationId")] public string RegistrationId { get; set; } = string.Empty;

    [JsonPropertyName("agency")] public string Agency { get; set; } = string.Empty;

    /// <summary>The period as people name it, such as "Q1 2026" or "March 2026".</summary>
    [JsonPropertyName("periodLabel")] public string PeriodLabel { get; set; } = string.Empty;

    [JsonPropertyName("periodStart")] public DateOnly PeriodStart { get; set; }

    [JsonPropertyName("periodEnd")] public DateOnly PeriodEnd { get; set; }

    [JsonPropertyName("dueDate")] public DateOnly? DueDate { get; set; }

    /// <summary>The ISO code of the currency the amounts are in, which is the registration's and can differ from the company's.</summary>
    [JsonPropertyName("currency")] public string Currency { get; set; } = string.Empty;

    [JsonPropertyName("collected")] public decimal Collected { get; set; }

    [JsonPropertyName("refunded")] public decimal Refunded { get; set; }

    /// <summary>Tax paid on purchases that is claimed back.</summary>
    [JsonPropertyName("claimable")] public decimal Claimable { get; set; }

    /// <summary>What the period owes; below zero is a refund due.</summary>
    [JsonPropertyName("owed")] public decimal Owed { get; set; }

    [JsonPropertyName("filed")] public bool Filed { get; set; }

    /// <summary>True when the return is filed and not opened again for changes, so the desktop refuses a new expense or revenue dated in the period.</summary>
    [JsonPropertyName("locked")] public bool Locked { get; set; }

    /// <summary>The day the return was filed and paid.</summary>
    [JsonPropertyName("filedOn")] public DateOnly? FiledOn { get; set; }

    [JsonPropertyName("status")] public SnapSalesTaxStatus Status { get; set; }

    /// <summary>True when something in the period is waiting for an exchange rate, so what it owes isn't known yet.</summary>
    [JsonPropertyName("pending")] public bool Pending { get; set; }
}

public sealed class SnapReportSet
{
    /// <summary>One of <see cref="SnapPeriodKeys"/>.</summary>
    [JsonPropertyName("periodKey")] public string PeriodKey { get; set; } = string.Empty;

    [JsonPropertyName("from")] public DateOnly From { get; set; }

    /// <summary>The last day of the period, which the Balance Sheet is as of.</summary>
    [JsonPropertyName("to")] public DateOnly To { get; set; }

    [JsonPropertyName("profitAndLoss")] public SnapReportTable ProfitAndLoss { get; set; } = new();

    [JsonPropertyName("balanceSheet")] public SnapReportTable BalanceSheet { get; set; } = new();
}

/// <summary>A report table as the desktop renders it.</summary>
public sealed class SnapReportTable
{
    [JsonPropertyName("title")] public string Title { get; set; } = string.Empty;

    [JsonPropertyName("subtitle")] public string Subtitle { get; set; } = string.Empty;

    /// <summary>The ISO code the amounts are in: the company's, or USD when an exchange rate the report needs is missing.</summary>
    [JsonPropertyName("currency")] public string Currency { get; set; } = string.Empty;

    [JsonPropertyName("rows")] public List<SnapReportRow> Rows { get; set; } = [];

    [JsonPropertyName("footnote")] public string? Footnote { get; set; }
}

public enum SnapReportRowKind
{
    Header,
    Row,
    Subtotal,
    Total,
    GrandTotal
}

public sealed class SnapReportRow
{
    [JsonPropertyName("label")] public string Label { get; set; } = string.Empty;

    /// <summary>The amount exactly as the desktop writes it, such as "$1,234.56", "($50.00)" or "Pending"; null on a header.</summary>
    [JsonPropertyName("amount")] public string? Amount { get; set; }

    /// <summary>The amount as a number, or null when it is pending or the row has none.</summary>
    [JsonPropertyName("value")] public decimal? Value { get; set; }

    /// <summary>How far the label is indented: 0 for a section, 1 for a line in it.</summary>
    [JsonPropertyName("level")] public int Level { get; set; }

    [JsonPropertyName("kind")] public SnapReportRowKind Kind { get; set; }

    /// <summary>True for subtotal, total and grand total rows.</summary>
    [JsonPropertyName("isTotal")] public bool IsTotal { get; set; }
}

/// <summary>The records the phone lists, each with its desktop id and, when it came from the phone, the phone's id for it.</summary>
public sealed class SnapLists
{
    /// <summary>Expenses and revenue together, newest first.</summary>
    [JsonPropertyName("transactions")] public List<SnapTransaction> Transactions { get; set; } = [];

    /// <summary>Newest first.</summary>
    [JsonPropertyName("invoices")] public List<SnapInvoice> Invoices { get; set; } = [];

    [JsonPropertyName("quotes")] public List<SnapQuote> Quotes { get; set; } = [];

    /// <summary>By name.</summary>
    [JsonPropertyName("customers")] public List<SnapCustomer> Customers { get; set; } = [];

    [JsonPropertyName("suppliers")] public List<SnapSupplier> Suppliers { get; set; } = [];

    [JsonPropertyName("products")] public List<SnapProduct> Products { get; set; } = [];

    [JsonPropertyName("categories")] public List<SnapCategory> Categories { get; set; } = [];

    [JsonPropertyName("trips")] public List<SnapTrip> Trips { get; set; } = [];

    [JsonPropertyName("cars")] public List<SnapCar> Cars { get; set; } = [];

    [JsonPropertyName("payRuns")] public List<SnapPayRun> PayRuns { get; set; } = [];

    [JsonPropertyName("employees")] public List<SnapEmployee> Employees { get; set; } = [];

    /// <summary>The receipts' details; the images themselves stay on the computer.</summary>
    [JsonPropertyName("receipts")] public List<SnapReceipt> Receipts { get; set; } = [];

    /// <summary>The most recently added records, newest first.</summary>
    [JsonPropertyName("recentActivity")] public List<SnapActivity> RecentActivity { get; set; } = [];
}

public enum SnapTransactionKind
{
    Expense,
    Revenue
}

/// <summary>An expense or a sale, with its amounts converted to the company's currency and its total as recorded in <see cref="Currency"/>.</summary>
public sealed class SnapTransaction : IJsonOnDeserialized
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;

    [JsonPropertyName("kind")] public SnapTransactionKind Kind { get; set; }

    [JsonPropertyName("date")] public DateOnly Date { get; set; }

    [JsonPropertyName("description")] public string Description { get; set; } = string.Empty;

    /// <summary>A pay run's wages for one person, sent as "Wages" with no name, lines or notes, and shown in the phone's language.</summary>
    [JsonPropertyName("isWages")] public bool IsWages { get; set; }

    /// <summary>The supplier of an expense or the customer of a sale.</summary>
    [JsonPropertyName("counterpartyId")] public string? CounterpartyId { get; set; }

    [JsonPropertyName("counterpartyName")] public string? CounterpartyName { get; set; }

    /// <summary>The category of the first line's product, which is where the desktop files the record.</summary>
    [JsonPropertyName("categoryId")] public string? CategoryId { get; set; }

    /// <summary>That category's name, or "Uncategorized".</summary>
    [JsonPropertyName("categoryName")] public string CategoryName { get; set; } = string.Empty;

    [JsonPropertyName("lines")] public List<SnapLine> Lines { get; set; } = [];

    /// <summary>The amount before tax.</summary>
    [JsonPropertyName("subtotal")] public decimal Subtotal { get; set; }

    [JsonPropertyName("tax")] public decimal Tax { get; set; }

    [JsonPropertyName("shipping")] public decimal Shipping { get; set; }

    [JsonPropertyName("discount")] public decimal Discount { get; set; }

    [JsonPropertyName("fee")] public decimal Fee { get; set; }

    [JsonPropertyName("total")] public decimal Total { get; set; }

    [JsonPropertyName("taxParts")] public List<SnapTaxPart> TaxParts { get; set; } = [];

    /// <summary>The ISO code it was recorded in, which is usually the company's own.</summary>
    [JsonPropertyName("currency")] public string Currency { get; set; } = string.Empty;

    /// <summary>The total as recorded, in <see cref="Currency"/>, for matching a receipt against it.</summary>
    [JsonPropertyName("originalTotal")] public decimal OriginalTotal { get; set; }

    /// <summary>True when the desktop shows "Pending" because the exchange rate isn't in yet; the amounts are then in <see cref="Currency"/>.</summary>
    [JsonPropertyName("pending")] public bool Pending { get; set; }

    /// <summary>The desktop's payment method name, such as "CreditCard".</summary>
    [JsonPropertyName("paymentMethod")] public string PaymentMethod { get; set; } = string.Empty;

    [JsonPropertyName("paymentMethodLabel")] public string PaymentMethodLabel { get; set; } = string.Empty;

    /// <summary>An expense with a due date, to be paid after it was received.</summary>
    [JsonPropertyName("isBill")] public bool IsBill { get; set; }

    /// <summary>Whether the money has changed hands: a bill once paid, a sale once collected.</summary>
    [JsonPropertyName("isPaid")] public bool IsPaid { get; set; }

    [JsonPropertyName("dueDate")] public DateOnly? DueDate { get; set; }

    [JsonPropertyName("paidDate")] public DateOnly? PaidDate { get; set; }

    /// <summary>A sale's payment status as the desktop stores it, such as "Paid", "Partial" or "Unpaid"; null for an expense.</summary>
    [JsonPropertyName("paymentStatus")] public string? PaymentStatus { get; set; }

    /// <summary>The invoice a sale was made from.</summary>
    [JsonPropertyName("invoiceId")] public string? InvoiceId { get; set; }

    [JsonPropertyName("notes")] public string? Notes { get; set; }

    /// <summary>The ids of the receipts kept with it, in <see cref="SnapLists.Receipts"/>.</summary>
    [JsonPropertyName("receiptIds")] public List<string> ReceiptIds { get; set; } = [];

    /// <summary>Whether a receipt is kept with it, so the phone can offer to attach a new one to a record without one.</summary>
    [JsonPropertyName("hasReceipt")] public bool HasReceipt { get; set; }

    /// <summary>The file name of the first receipt kept with it.</summary>
    [JsonPropertyName("receiptFileName")] public string? ReceiptFileName { get; set; }

    /// <summary>Flagged on the desktop for a second look.</summary>
    [JsonPropertyName("needsReview")] public bool NeedsReview { get; set; }

    /// <summary>The phone's id for it when the phone added it.</summary>
    [JsonPropertyName("phoneUid")] public string? PhoneUid { get; set; }

    void IJsonOnDeserialized.OnDeserialized()
    {
        if (IsWages)
            Description = SharedText.Translate("Wages");
    }
}

/// <summary>A line of an expense, sale, invoice or quote, in the company's currency.</summary>
public sealed class SnapLine
{
    [JsonPropertyName("productId")] public string? ProductId { get; set; }

    [JsonPropertyName("productName")] public string? ProductName { get; set; }

    [JsonPropertyName("description")] public string Description { get; set; } = string.Empty;

    [JsonPropertyName("quantity")] public decimal Quantity { get; set; }

    /// <summary>The unit the quantity counts, such as "hours", or null.</summary>
    [JsonPropertyName("unit")] public string? Unit { get; set; }

    [JsonPropertyName("unitPrice")] public decimal UnitPrice { get; set; }

    [JsonPropertyName("discount")] public decimal Discount { get; set; }

    /// <summary>Quantity times price less the discount, before tax.</summary>
    [JsonPropertyName("amount")] public decimal Amount { get; set; }
}

/// <summary>One tax on a record, such as GST at 5%.</summary>
public sealed class SnapTaxPart
{
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;

    /// <summary>The rate as a percentage: 5 is 5%.</summary>
    [JsonPropertyName("percent")] public decimal Percent { get; set; }

    [JsonPropertyName("amount")] public decimal Amount { get; set; }
}

/// <summary>An invoice with everything its detail page shows, in the company's currency like <see cref="SnapTransaction"/>.</summary>
public sealed class SnapInvoice
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;

    /// <summary>The number printed on it, such as "#INV-2026-00012".</summary>
    [JsonPropertyName("number")] public string Number { get; set; } = string.Empty;

    [JsonPropertyName("customerId")] public string CustomerId { get; set; } = string.Empty;

    [JsonPropertyName("customerName")] public string CustomerName { get; set; } = string.Empty;

    [JsonPropertyName("issueDate")] public DateOnly IssueDate { get; set; }

    [JsonPropertyName("dueDate")] public DateOnly DueDate { get; set; }

    /// <summary>The desktop's status name, such as "Sent", "Partial", "Paid" or "Overdue".</summary>
    [JsonPropertyName("status")] public string Status { get; set; } = string.Empty;

    /// <summary>The status as the desktop's list shows it.</summary>
    [JsonPropertyName("statusLabel")] public string StatusLabel { get; set; } = string.Empty;

    [JsonPropertyName("isDraft")] public bool IsDraft { get; set; }

    /// <summary>Counted in the dashboard's Outstanding Invoices: sent, not cancelled or written off, and with a balance.</summary>
    [JsonPropertyName("isOpen")] public bool IsOpen { get; set; }

    /// <summary>Overdue on <see cref="PhoneSnapshot.Today"/>; a later day is overdue when it is open and after <see cref="DueDate"/>.</summary>
    [JsonPropertyName("isOverdue")] public bool IsOverdue { get; set; }

    [JsonPropertyName("lines")] public List<SnapLine> Lines { get; set; } = [];

    [JsonPropertyName("subtotal")] public decimal Subtotal { get; set; }

    [JsonPropertyName("discount")] public decimal Discount { get; set; }

    [JsonPropertyName("shipping")] public decimal Shipping { get; set; }

    /// <summary>The custom fee, named by <see cref="FeeLabel"/>.</summary>
    [JsonPropertyName("fee")] public decimal Fee { get; set; }

    [JsonPropertyName("feeLabel")] public string? FeeLabel { get; set; }

    [JsonPropertyName("tax")] public decimal Tax { get; set; }

    [JsonPropertyName("taxParts")] public List<SnapTaxPart> TaxParts { get; set; } = [];

    /// <summary>A refundable security deposit included in the total.</summary>
    [JsonPropertyName("deposit")] public decimal Deposit { get; set; }

    [JsonPropertyName("total")] public decimal Total { get; set; }

    /// <summary>What has been paid, less refunds.</summary>
    [JsonPropertyName("amountPaid")] public decimal AmountPaid { get; set; }

    [JsonPropertyName("balance")] public decimal Balance { get; set; }

    [JsonPropertyName("payments")] public List<SnapPayment> Payments { get; set; } = [];

    /// <summary>What happened to it, oldest first.</summary>
    [JsonPropertyName("history")] public List<SnapHistoryEntry> History { get; set; } = [];

    [JsonPropertyName("notes")] public string? Notes { get; set; }

    /// <summary>Changes whenever anything shown here changes, so an op can say which version the phone saw.</summary>
    [JsonPropertyName("revision")] public string Revision { get; set; } = string.Empty;

    /// <summary>The ISO code the invoice is in, which is usually the company's own.</summary>
    [JsonPropertyName("currency")] public string Currency { get; set; } = string.Empty;

    /// <summary>The total in <see cref="Currency"/>.</summary>
    [JsonPropertyName("originalTotal")] public decimal OriginalTotal { get; set; }

    /// <summary>The balance in <see cref="Currency"/>, which is what a payment recorded from the phone is measured against.</summary>
    [JsonPropertyName("originalBalance")] public decimal OriginalBalance { get; set; }

    /// <summary>True when the desktop shows "Pending" because the exchange rate isn't in yet; the amounts are then in <see cref="Currency"/>.</summary>
    [JsonPropertyName("pending")] public bool Pending { get; set; }

    [JsonPropertyName("phoneUid")] public string? PhoneUid { get; set; }
}

public sealed class SnapPayment
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;

    [JsonPropertyName("date")] public DateOnly Date { get; set; }

    /// <summary>Below zero for a refund, credit note or write-off.</summary>
    [JsonPropertyName("amount")] public decimal Amount { get; set; }

    [JsonPropertyName("paymentMethod")] public string PaymentMethod { get; set; } = string.Empty;

    [JsonPropertyName("paymentMethodLabel")] public string PaymentMethodLabel { get; set; } = string.Empty;

    [JsonPropertyName("reference")] public string? Reference { get; set; }

    [JsonPropertyName("notes")] public string? Notes { get; set; }

    /// <summary>Also true for credit notes and write-offs, so a phone reads <see cref="IsBadDebt"/> first, then <see cref="IsCreditNote"/>.</summary>
    [JsonPropertyName("isRefund")] public bool IsRefund { get; set; }

    /// <summary>Goods returned on account rather than money given back; also true for a write-off.</summary>
    [JsonPropertyName("isCreditNote")] public bool IsCreditNote { get; set; }

    /// <summary>A written-off amount rather than money received.</summary>
    [JsonPropertyName("isBadDebt")] public bool IsBadDebt { get; set; }

    /// <summary>True for a payment the customer made through the payment portal.</summary>
    [JsonPropertyName("isOnline")] public bool IsOnline { get; set; }

    [JsonPropertyName("phoneUid")] public string? PhoneUid { get; set; }
}

public sealed class SnapHistoryEntry
{
    /// <summary>What happened, such as "Sent" or "Payment Recorded".</summary>
    [JsonPropertyName("action")] public string Action { get; set; } = string.Empty;

    /// <summary>When, in UTC.</summary>
    [JsonPropertyName("at")] public DateTime At { get; set; }

    [JsonPropertyName("details")] public string? Details { get; set; }
}

public sealed class SnapQuote
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;

    [JsonPropertyName("number")] public string Number { get; set; } = string.Empty;

    [JsonPropertyName("customerId")] public string CustomerId { get; set; } = string.Empty;

    [JsonPropertyName("customerName")] public string CustomerName { get; set; } = string.Empty;

    [JsonPropertyName("issueDate")] public DateOnly IssueDate { get; set; }

    [JsonPropertyName("validUntil")] public DateOnly ValidUntil { get; set; }

    /// <summary>The desktop's status name, such as "Sent", "Accepted" or "Declined".</summary>
    [JsonPropertyName("status")] public string Status { get; set; } = string.Empty;

    [JsonPropertyName("statusLabel")] public string StatusLabel { get; set; } = string.Empty;

    /// <summary>Sent and past its valid-until date on <see cref="PhoneSnapshot.Today"/>.</summary>
    [JsonPropertyName("isExpired")] public bool IsExpired { get; set; }

    [JsonPropertyName("lines")] public List<SnapLine> Lines { get; set; } = [];

    [JsonPropertyName("subtotal")] public decimal Subtotal { get; set; }

    [JsonPropertyName("tax")] public decimal Tax { get; set; }

    [JsonPropertyName("taxParts")] public List<SnapTaxPart> TaxParts { get; set; } = [];

    [JsonPropertyName("total")] public decimal Total { get; set; }

    [JsonPropertyName("notes")] public string? Notes { get; set; }

    /// <summary>The invoice it became, once accepted and converted.</summary>
    [JsonPropertyName("convertedInvoiceId")] public string? ConvertedInvoiceId { get; set; }

    [JsonPropertyName("history")] public List<SnapHistoryEntry> History { get; set; } = [];

    /// <summary>The ISO code the quote is in.</summary>
    [JsonPropertyName("currency")] public string Currency { get; set; } = string.Empty;

    [JsonPropertyName("originalTotal")] public decimal OriginalTotal { get; set; }

    [JsonPropertyName("pending")] public bool Pending { get; set; }
}

public sealed class SnapAddress
{
    [JsonPropertyName("street")] public string? Street { get; set; }

    [JsonPropertyName("city")] public string? City { get; set; }

    /// <summary>The province or state.</summary>
    [JsonPropertyName("state")] public string? State { get; set; }

    [JsonPropertyName("postalCode")] public string? PostalCode { get; set; }

    [JsonPropertyName("country")] public string? Country { get; set; }
}

public sealed class SnapCustomer
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;

    [JsonPropertyName("companyName")] public string? CompanyName { get; set; }

    [JsonPropertyName("email")] public string? Email { get; set; }

    [JsonPropertyName("phone")] public string? Phone { get; set; }

    [JsonPropertyName("address")] public SnapAddress? Address { get; set; }

    [JsonPropertyName("notes")] public string? Notes { get; set; }

    [JsonPropertyName("tags")] public List<string> Tags { get; set; } = [];

    /// <summary>The desktop's status name, such as "Active" or "Inactive".</summary>
    [JsonPropertyName("status")] public string Status { get; set; } = string.Empty;

    /// <summary>What the customer owes on invoices, as the Customers page counts it.</summary>
    [JsonPropertyName("balance")] public decimal Balance { get; set; }

    /// <summary>The part of <see cref="Balance"/> that is past due.</summary>
    [JsonPropertyName("overdue")] public decimal Overdue { get; set; }

    [JsonPropertyName("openInvoiceCount")] public int OpenInvoiceCount { get; set; }

    /// <summary>Every sale to the customer, tax included.</summary>
    [JsonPropertyName("lifetimeSales")] public decimal LifetimeSales { get; set; }

    /// <summary>The date of the customer's latest sale or invoice.</summary>
    [JsonPropertyName("lastActivity")] public DateOnly? LastActivity { get; set; }

    /// <summary>True when part of these figures is waiting for an exchange rate.</summary>
    [JsonPropertyName("pending")] public bool Pending { get; set; }

    /// <summary>What the latest sale to the customer used, or null when there is none.</summary>
    [JsonPropertyName("defaults")] public SnapDefaults? Defaults { get; set; }
}

/// <summary>A supplier; contractors' tax numbers and legal names stay on the computer.</summary>
public sealed class SnapSupplier
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;

    [JsonPropertyName("contactPerson")] public string? ContactPerson { get; set; }

    [JsonPropertyName("email")] public string? Email { get; set; }

    [JsonPropertyName("phone")] public string? Phone { get; set; }

    [JsonPropertyName("address")] public SnapAddress? Address { get; set; }

    [JsonPropertyName("website")] public string? Website { get; set; }

    [JsonPropertyName("paymentTerms")] public string? PaymentTerms { get; set; }

    [JsonPropertyName("notes")] public string? Notes { get; set; }

    [JsonPropertyName("isContractor")] public bool IsContractor { get; set; }

    /// <summary>Every expense from the supplier, tax included.</summary>
    [JsonPropertyName("totalSpent")] public decimal TotalSpent { get; set; }

    /// <summary>What unpaid bills from the supplier come to.</summary>
    [JsonPropertyName("owed")] public decimal Owed { get; set; }

    [JsonPropertyName("lastActivity")] public DateOnly? LastActivity { get; set; }

    [JsonPropertyName("pending")] public bool Pending { get; set; }

    /// <summary>What the latest expense from the supplier used, or null when there is none.</summary>
    [JsonPropertyName("defaults")] public SnapDefaults? Defaults { get; set; }
}

/// <summary>How the latest expense from a supplier, or sale to a customer, was filed, so the phone can fill in the next one the same way and say where that came from.</summary>
public sealed class SnapDefaults
{
    /// <summary>The expense or sale these come from.</summary>
    [JsonPropertyName("transactionId")] public string TransactionId { get; set; } = string.Empty;

    [JsonPropertyName("date")] public DateOnly Date { get; set; }

    /// <summary>The product of its first line.</summary>
    [JsonPropertyName("productId")] public string? ProductId { get; set; }

    [JsonPropertyName("productName")] public string? ProductName { get; set; }

    [JsonPropertyName("categoryId")] public string? CategoryId { get; set; }

    [JsonPropertyName("categoryName")] public string? CategoryName { get; set; }

    /// <summary>The desktop's payment method name.</summary>
    [JsonPropertyName("paymentMethod")] public string? PaymentMethod { get; set; }

    /// <summary>The ISO code it was recorded in.</summary>
    [JsonPropertyName("currency")] public string? Currency { get; set; }

    /// <summary>The tax codes it used, the record's own first and then its lines', such as "CA:gst" or "custom:3".</summary>
    [JsonPropertyName("taxCodeIds")] public List<string> TaxCodeIds { get; set; } = [];
}

public sealed class SnapProduct
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;

    [JsonPropertyName("sku")] public string? Sku { get; set; }

    [JsonPropertyName("description")] public string? Description { get; set; }

    [JsonPropertyName("categoryId")] public string? CategoryId { get; set; }

    [JsonPropertyName("categoryName")] public string? CategoryName { get; set; }

    /// <summary>"Product" or "Service".</summary>
    [JsonPropertyName("itemType")] public string ItemType { get; set; } = string.Empty;

    /// <summary>What it is used for: "Revenue" for something sold, "Expense" for something bought, or "Rental".</summary>
    [JsonPropertyName("type")] public string Type { get; set; } = string.Empty;

    [JsonPropertyName("unitPrice")] public decimal UnitPrice { get; set; }

    [JsonPropertyName("costPrice")] public decimal CostPrice { get; set; }

    /// <summary>The unit it is counted in, such as "Each".</summary>
    [JsonPropertyName("unit")] public string Unit { get; set; } = string.Empty;

    [JsonPropertyName("trackInventory")] public bool TrackInventory { get; set; }

    /// <summary>Units on hand across every location, or null for a product whose stock isn't tracked.</summary>
    [JsonPropertyName("inStock")] public decimal? InStock { get; set; }

    /// <summary>On hand less what is reserved.</summary>
    [JsonPropertyName("available")] public decimal? Available { get; set; }

    [JsonPropertyName("reorderPoint")] public decimal ReorderPoint { get; set; }

    /// <summary>"InStock", "LowStock", "OutOfStock" or "Overstock" for a tracked product.</summary>
    [JsonPropertyName("stockStatus")] public string? StockStatus { get; set; }

    /// <summary>The desktop's status name, such as "Active".</summary>
    [JsonPropertyName("status")] public string Status { get; set; } = string.Empty;

    [JsonPropertyName("supplierId")] public string? SupplierId { get; set; }
}

public sealed class SnapCategory
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;

    /// <summary>"Revenue", "Expense" or "Rental".</summary>
    [JsonPropertyName("type")] public string Type { get; set; } = string.Empty;

    [JsonPropertyName("parentId")] public string? ParentId { get; set; }

    /// <summary>A colour such as "#4F46E5".</summary>
    [JsonPropertyName("color")] public string? Color { get; set; }

    /// <summary>An emoji.</summary>
    [JsonPropertyName("icon")] public string? Icon { get; set; }
}

public sealed class SnapTrip
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;

    [JsonPropertyName("date")] public DateOnly Date { get; set; }

    [JsonPropertyName("whereTo")] public string WhereTo { get; set; } = string.Empty;

    [JsonPropertyName("purpose")] public string Purpose { get; set; } = string.Empty;

    /// <summary>In <see cref="SnapCompany.MileageUnit"/>.</summary>
    [JsonPropertyName("distance")] public decimal Distance { get; set; }

    [JsonPropertyName("carId")] public string? CarId { get; set; }

    [JsonPropertyName("carName")] public string? CarName { get; set; }

    [JsonPropertyName("driverName")] public string? DriverName { get; set; }

    /// <summary>Whether the driver has been paid back for it.</summary>
    [JsonPropertyName("isPaid")] public bool IsPaid { get; set; }

    [JsonPropertyName("paidAmount")] public decimal? PaidAmount { get; set; }

    [JsonPropertyName("phoneUid")] public string? PhoneUid { get; set; }
}

public sealed class SnapCar
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;

    /// <summary>"Business" for the business's own car, "Personal" for one a person is paid back for driving.</summary>
    [JsonPropertyName("kind")] public string Kind { get; set; } = string.Empty;

    [JsonPropertyName("ownerName")] public string? OwnerName { get; set; }
}

/// <summary>A pay run's totals; what each person was paid stays on the computer.</summary>
public sealed class SnapPayRun
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;

    [JsonPropertyName("payDate")] public DateOnly PayDate { get; set; }

    [JsonPropertyName("periodStart")] public DateOnly PeriodStart { get; set; }

    [JsonPropertyName("periodEnd")] public DateOnly PeriodEnd { get; set; }

    /// <summary>"Draft", "Approved", "Void", or "Reversal" for the run that cancels a voided one with negative amounts.</summary>
    [JsonPropertyName("status")] public string Status { get; set; } = string.Empty;

    [JsonPropertyName("employeeCount")] public int EmployeeCount { get; set; }

    [JsonPropertyName("totalGross")] public decimal TotalGross { get; set; }

    [JsonPropertyName("totalNetPay")] public decimal TotalNetPay { get; set; }

    /// <summary>Tax and contributions taken from employees' pay.</summary>
    [JsonPropertyName("totalWithheld")] public decimal TotalWithheld { get; set; }

    [JsonPropertyName("totalEmployerShare")] public decimal TotalEmployerShare { get; set; }

    /// <summary>What goes to the government for the run.</summary>
    [JsonPropertyName("totalRemittance")] public decimal TotalRemittance { get; set; }

    /// <summary>Gross pay plus the employer's share.</summary>
    [JsonPropertyName("totalCost")] public decimal TotalCost { get; set; }
}

/// <summary>A person on the payroll; their identity numbers, address, tax claims and pay rate stay on the computer.</summary>
public sealed class SnapEmployee
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;

    /// <summary>How they are paid, such as "Salaried" or "Hourly".</summary>
    [JsonPropertyName("role")] public string Role { get; set; } = string.Empty;

    /// <summary>"Active", "Left" or "Archived".</summary>
    [JsonPropertyName("status")] public string Status { get; set; } = string.Empty;
}

/// <summary>A receipt's details; the image stays in the company file.</summary>
public sealed class SnapReceipt
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;

    [JsonPropertyName("transactionId")] public string? TransactionId { get; set; }

    /// <summary>"expense", "revenue" or null.</summary>
    [JsonPropertyName("transactionKind")] public string? TransactionKind { get; set; }

    [JsonPropertyName("fileName")] public string FileName { get; set; } = string.Empty;

    [JsonPropertyName("fileType")] public string? FileType { get; set; }

    [JsonPropertyName("fileSize")] public long FileSize { get; set; }

    /// <summary>The amount read off the receipt, as recorded.</summary>
    [JsonPropertyName("amount")] public decimal Amount { get; set; }

    [JsonPropertyName("date")] public DateOnly Date { get; set; }

    [JsonPropertyName("supplier")] public string? Supplier { get; set; }

    /// <summary>"Manual", "AI Scanned" or "Mobile".</summary>
    [JsonPropertyName("source")] public string Source { get; set; } = string.Empty;

    [JsonPropertyName("createdAt")] public DateTime CreatedAt { get; set; }

    [JsonPropertyName("phoneUid")] public string? PhoneUid { get; set; }
}

/// <summary>A record recently added to the books.</summary>
public sealed class SnapActivity
{
    /// <summary>When it was added, in UTC; a time after <see cref="PhoneSnapshot.GeneratedAt"/> comes from a clock that ran ahead and shows as then.</summary>
    [JsonPropertyName("at")] public DateTime At { get; set; }

    /// <summary>One of <see cref="PhoneRecordKinds"/>.</summary>
    [JsonPropertyName("kind")] public string Kind { get; set; } = string.Empty;

    [JsonPropertyName("recordId")] public string RecordId { get; set; } = string.Empty;

    [JsonPropertyName("title")] public string Title { get; set; } = string.Empty;

    [JsonPropertyName("detail")] public string? Detail { get; set; }

    /// <summary>The money involved, in the company's currency, or null.</summary>
    [JsonPropertyName("amount")] public decimal? Amount { get; set; }

    /// <summary>True when the phone added it.</summary>
    [JsonPropertyName("fromPhone")] public bool FromPhone { get; set; }
}
