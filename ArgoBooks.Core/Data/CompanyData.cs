using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Insights;
using ArgoBooks.Core.Models.Inventory;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Rentals;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Data;

/// <summary>
/// Main container for all company data.
/// This class holds all data collections that are stored in the .argo file.
/// </summary>
public class CompanyData
{
    /// <summary>
    /// Company settings (stored as appSettings.json).
    /// </summary>
    [JsonPropertyName("settings")]
    public CompanySettings Settings { get; init; } = new();

    /// <summary>
    /// ID counters for generating sequential IDs.
    /// </summary>
    [JsonPropertyName("idCounters")]
    public IdCounters IdCounters { get; init; } = new();

    #region Entities

    /// <summary>
    /// All customers.
    /// </summary>
    [JsonPropertyName("customers")]
    public List<Customer> Customers { get; init; } = [];

    /// <summary>
    /// All products and services.
    /// </summary>
    [JsonPropertyName("products")]
    public List<Product> Products { get; init; } = [];

    /// <summary>
    /// All suppliers.
    /// </summary>
    [JsonPropertyName("suppliers")]
    public List<Supplier> Suppliers { get; init; } = [];

    /// <summary>
    /// Everyone on the payroll, including those who have left. Employees are archived rather
    /// than removed, because a T4 must still be produceable for someone who left mid-year.
    /// </summary>
    [JsonPropertyName("employees")]
    public List<Models.Payroll.Employee> Employees { get; init; } = [];

    /// <summary>
    /// Every payroll ever run, including voided ones and the reversals that cancelled them.
    /// Nothing is removed: an approved run's figures are what the employee's pay stub says.
    /// </summary>
    [JsonPropertyName("payRuns")]
    public List<Models.Payroll.PayRun> PayRuns { get; init; } = [];

    /// <summary>The US payroll forms the business has filed. Null until the first one is filed.</summary>
    [JsonPropertyName("usFiledForms")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<UsFiledForm>? UsFiledForms { get; set; }

    /// <summary>The Indian GST returns the business has marked as filed. Null until the first one is.</summary>
    [JsonPropertyName("gstFiledReturns")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<Models.SalesTax.GstFiledReturn>? GstFiledReturns { get; set; }

    /// <summary>The Spanish returns the business has marked as filed with the AEAT. Null until the first one is.</summary>
    [JsonPropertyName("spainFiledReturns")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<Models.Spain.SpainFiledReturn>? SpainFiledReturns { get; set; }

    /// <summary>The GSTR-2B statements the business has imported, with the choices made matching them. Null until the first import.</summary>
    [JsonPropertyName("gstr2bStatements")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<Models.India.Gstr2bStatement>? Gstr2bStatements { get; set; }
    /// <summary>The Indian company's supplier TDS deposits, filed Form 140 statements and certificates sent. Null until the first is recorded.</summary>
    [JsonPropertyName("supplierTds")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Models.India.SupplierTdsRecords? SupplierTds { get; set; }
    /// <summary>The Indian company's salary TDS challans and the payroll returns it marked as filed: Form 138 and the state Professional Tax and welfare fund returns. Null until the first is recorded.</summary>
    [JsonPropertyName("indiaPayrollFilings")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Models.Payroll.India.IndiaPayrollFilingRecords? IndiaPayrollFilings { get; set; }
    /// <summary>The South African company's payroll payments and the returns it marked as filed. Null until the first is recorded.</summary>
    [JsonPropertyName("zaPayrollFilings")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Models.Payroll.Za.ZaPayrollFilingRecords? ZaPayrollFilings { get; set; }
    /// <summary>The Singapore company's payroll payments and the returns it marked as filed. Null until the first is recorded.</summary>
    [JsonPropertyName("sgPayrollFilings")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Models.Payroll.Sg.SgPayrollFilingRecords? SgPayrollFilings { get; set; }
    /// <summary>The Irish company's RPN and AEPN imports, Revenue submissions with their responses, MyFutureFund and Enhanced Reporting files, statements accepted and payments recorded. Null until the first is recorded.</summary>
    [JsonPropertyName("iePayrollFilings")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Models.Payroll.Ie.IePayrollFilingRecords? IePayrollFilings { get; set; }
    /// <summary>The Colombian company's nómina electrónica documents and its PILA and withholding payments. Null until the first is recorded.</summary>
    [JsonPropertyName("coPayrollFilings")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Models.Payroll.Co.CoPayrollFilingRecords? CoPayrollFilings { get; set; }

    /// <summary>A franchisor's template, locations and the monthly reports they sent. Null for every company that is not a head office.</summary>
    [JsonPropertyName("franchise")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Models.Franchise.FranchiseBooks? Franchise { get; set; }
    /// <summary>A nonprofit's funds, grants, donation receipts and Gift Aid declarations. Null until the first fund is set up.</summary>
    [JsonPropertyName("nonprofit")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Models.Nonprofit.NonprofitBooks? Nonprofit { get; set; }
    /// <summary>The credit and debit notes and corrective documents the business has made, saved as gstNotes.json. Null until the first one is.</summary>
    [JsonPropertyName("gstNotes")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<Models.Invoices.CorrectionNote>? CorrectionNotes { get; set; }
    /// <summary>E-invoices waiting to be sent or asked about. Null until the first one is queued.</summary>
    [JsonPropertyName("eInvoiceOutbox")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<EInvoicing.Outbox.EInvoiceOutboxItem>? EInvoiceOutbox { get; set; }
    /// <summary>Supplier e-invoices fetched or added, whether or not they became expenses yet. Null until the first arrives.</summary>
    [JsonPropertyName("incomingEInvoices")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<EInvoicing.Incoming.IncomingEInvoice>? IncomingEInvoices { get; set; }
    /// <summary>A Singapore business's sales and purchase data passed to IRAS under the GST InvoiceNow Requirement, saved as irasInvoiceData.json. Null until the first is.</summary>
    [JsonPropertyName("irasInvoiceData")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<EInvoicing.Singapore.IrasDataSubmission>? IrasData { get; set; }
    /// <summary>The Spanish business's VERI*FACTU records in the order they were made, each chained to the one before. Null until the first.</summary>
    [JsonPropertyName("verifactu")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<EInvoicing.Spanish.VerifactuLink>? Verifactu { get; set; }

    /// <summary>
    /// All categories (revenue, expense, rental).
    /// </summary>
    [JsonPropertyName("categories")]
    public List<Category> Categories { get; init; } = [];

    /// <summary>
    /// All accountants.
    /// </summary>
    [JsonPropertyName("accountants")]
    public List<Accountant> Accountants { get; init; } = [];

    /// <summary>
    /// All warehouse/storage locations.
    /// </summary>
    [JsonPropertyName("locations")]
    public List<Location> Locations { get; init; } = [];

    /// <summary>
    /// Land, buildings, vehicles and equipment the business keeps for years.
    /// </summary>
    [JsonPropertyName("assets")]
    public List<Models.Assets.FixedAsset> Assets { get; init; } = [];

    /// <summary>
    /// The sales tax returns filed, each with the payment made or refund received.
    /// </summary>
    [JsonPropertyName("salesTaxFilings")]
    public List<SalesTaxFiling> SalesTaxFilings { get; init; } = [];

    /// <summary>The tax codes the company made itself, with ids custom:{id}.</summary>
    [JsonPropertyName("taxCodes")]
    public List<Models.SalesTax.TaxCode> TaxCodes { get; init; } = [];

    /// <summary>
    /// Money the owner put into the business or took out of it.
    /// </summary>
    [JsonPropertyName("ownerMoney")]
    public List<OwnerMoneyEntry> OwnerMoney { get; init; } = [];

    /// <summary>Money the business owes a lender, one record per loan.</summary>
    [JsonPropertyName("loans")]
    public List<Loan> Loans { get; init; } = [];

    /// <summary>Opening balances, borrowings and payments on the loans.</summary>
    [JsonPropertyName("loanEntries")]
    public List<LoanEntry> LoanEntries { get; init; } = [];

    /// <summary>The amount on each contractor's tax slip for a year.</summary>
    [JsonPropertyName("contractorSlipAmounts")]
    public List<ContractorSlipAmount> ContractorSlipAmounts { get; init; } = [];

    /// <summary>The form line chosen for an expense category on the tax return summary.</summary>
    [JsonPropertyName("taxCategoryLines")]
    public List<TaxCategoryLine> TaxCategoryLines { get; init; } = [];

    /// <summary>The vehicle and home business-use shares entered for each tax year.</summary>
    [JsonPropertyName("taxSummaryYears")]
    public List<TaxSummaryYear> TaxSummaryYears { get; init; } = [];

    /// <summary>The cars in the mileage log, the business's own and those of people paid back for driving them.</summary>
    [JsonPropertyName("cars")]
    public List<Models.Mileage.Car> Cars { get; init; } = [];

    /// <summary>The trips in the mileage log.</summary>
    [JsonPropertyName("trips")]
    public List<Models.Mileage.Trip> Trips { get; init; } = [];

    /// <summary>Each car's odometer readings for each year of the mileage log.</summary>
    [JsonPropertyName("mileageYears")]
    public List<Models.Mileage.MileageYear> MileageYears { get; init; } = [];

    #endregion

    #region Transactions

    /// <summary>
    /// All revenue transactions.
    /// </summary>
    [JsonPropertyName("revenues")]
    public List<Revenue> Revenues { get; init; } = [];

    /// <summary>
    /// All expense transactions.
    /// </summary>
    [JsonPropertyName("expenses")]
    public List<Expense> Expenses { get; init; } = [];

    /// <summary>
    /// All invoices.
    /// </summary>
    [JsonPropertyName("invoices")]
    public List<Invoice> Invoices { get; init; } = [];

    /// <summary>
    /// All quotes offered to customers. Kept apart from <see cref="Invoices"/> so a quote can
    /// never be counted as money owed or earned.
    /// </summary>
    [JsonPropertyName("quotes")]
    public List<Quote> Quotes { get; init; } = [];

    /// <summary>
    /// All payments received.
    /// </summary>
    [JsonPropertyName("payments")]
    public List<Payment> Payments { get; init; } = [];

    /// <summary>
    /// Imported bank statements kept for the Bank Matching feature, so match progress
    /// survives reload. Reference data only; never aggregated into financials.
    /// </summary>
    [JsonPropertyName("bankImportSessions")]
    public List<Models.BankMatching.BankImportSession> BankImportSessions { get; init; } = [];

    /// <summary>
    /// All recurring invoice schedules.
    /// </summary>
    [JsonPropertyName("recurringInvoices")]
    public List<RecurringInvoice> RecurringInvoices { get; init; } = [];

    /// <summary>
    /// Schedules that generate expenses or revenue on a cadence.
    /// </summary>
    [JsonPropertyName("recurringTransactions")]
    public List<RecurringTransaction> RecurringTransactions { get; init; } = [];

    #endregion

    #region Inventory

    /// <summary>
    /// All inventory items (stock levels).
    /// </summary>
    [JsonPropertyName("inventory")]
    public List<InventoryItem> Inventory { get; init; } = [];

    /// <summary>
    /// All stock adjustments.
    /// </summary>
    [JsonPropertyName("stockAdjustments")]
    public List<StockAdjustment> StockAdjustments { get; init; } = [];

    /// <summary>
    /// All stock transfers.
    /// </summary>
    [JsonPropertyName("stockTransfers")]
    public List<StockTransfer> StockTransfers { get; init; } = [];

    /// <summary>
    /// All purchase orders.
    /// </summary>
    [JsonPropertyName("purchaseOrders")]
    public List<PurchaseOrder> PurchaseOrders { get; init; } = [];

    #endregion

    #region Rentals

    /// <summary>
    /// All rental inventory items.
    /// </summary>
    [JsonPropertyName("rentalInventory")]
    public List<RentalItem> RentalInventory { get; init; } = [];

    /// <summary>
    /// All rental records.
    /// </summary>
    [JsonPropertyName("rentals")]
    public List<RentalRecord> Rentals { get; init; } = [];

    #endregion

    #region Tracking

    /// <summary>
    /// All return records.
    /// </summary>
    [JsonPropertyName("returns")]
    public List<Return> Returns { get; init; } = [];

    /// <summary>
    /// All lost/damaged records.
    /// </summary>
    [JsonPropertyName("lostDamaged")]
    public List<LostDamaged> LostDamaged { get; init; } = [];

    /// <summary>
    /// All receipts.
    /// </summary>
    [JsonPropertyName("receipts")]
    public List<Receipt> Receipts { get; init; } = [];

    /// <summary>
    /// Phones paired to this company for mobile sync.
    /// </summary>
    [JsonPropertyName("pairedDevices")]
    public List<PairedDevice> PairedDevices { get; init; } = [];

    /// <summary>
    /// ScanUids of phone-captured transactions already ingested via <c>CaptureIngestService</c>. Lets
    /// mobile-sync de-dupe a re-delivered capture restart-safe (not just for the current app session).
    /// Bounded to the most recently ingested 1000 entries.
    /// </summary>
    [JsonPropertyName("ingestedScanUids")]
    public List<string> IngestedScanUids { get; set; } = [];

    /// <summary>What this file has done with the ops its phones sent (phoneSync.json).</summary>
    [JsonPropertyName("phoneSync")]
    public PhoneSyncState PhoneSync { get; set; } = new();

    #endregion

    #region Invoice Templates

    /// <summary>
    /// All custom invoice templates for email sending.
    /// </summary>
    [JsonPropertyName("invoiceTemplates")]
    public List<InvoiceTemplate> InvoiceTemplates { get; init; } = [];

    #endregion

    #region Pending Conversions

    /// <summary>
    /// Records waiting for their exchange rate, the conversion queue itself. Saved in the .argo file
    /// with the records it converts, and the only copy that is (docs/Calculations.md Rule 4).
    /// </summary>
    [JsonPropertyName("pendingConversions")]
    public List<PendingConversion> PendingConversions { get; init; } = [];

    #endregion

    #region Insights

    /// <summary>
    /// Historical forecast records for accuracy tracking.
    /// </summary>
    [JsonPropertyName("forecastRecords")]
    public List<ForecastAccuracyRecord> ForecastRecords { get; init; } = [];

    #endregion

    #region Version History

    /// <summary>
    /// Audit event log for version history tracking.
    /// Records all entity changes for audit trail and undo support.
    /// </summary>
    [JsonPropertyName("eventLog")]
    public List<AuditEvent> EventLog { get; init; } = [];

    #endregion

    #region Accountant's Copy

    /// <summary>Inside an accountant's copy, its records as the client made it, which the accountant's changes are found against (accountantBaseline.json).</summary>
    [JsonPropertyName("accountantBaseline")]
    public Services.Accountant.CopyBaseline? AccountantBaseline { get; set; }

    #endregion

    #region State Tracking

    /// <summary>
    /// Gets or sets whether there are unsaved changes.
    /// </summary>
    [JsonIgnore]
    public bool ChangesMade
    {
        get => Settings.ChangesMade;
        set => Settings.ChangesMade = value;
    }

    /// <summary>
    /// Counts edits, see <see cref="CompanySettings.ChangeCount"/>.
    /// </summary>
    [JsonIgnore]
    public long ChangeCount => Settings.ChangeCount;

    #endregion

    #region Helper Methods

    /// <summary>
    /// Gets the earliest date across all dated collections (revenues, expenses, payments,
    /// invoices, stock adjustments, purchase orders, and rental records).
    /// Returns DateTime.Today if no dated records exist.
    /// </summary>
    public DateTime GetEarliestDate()
    {
        // Use year 1900 as minimum to avoid DateTime arithmetic overflow from default/unset dates
        var minValid = new DateTime(1900, 1, 1);
        DateTime MinDate(IEnumerable<DateTime> source) => source.Where(d => d >= minValid).DefaultIfEmpty(DateTime.Today).Min();

        var dates = new List<DateTime>();
        if (Revenues.Count > 0) dates.Add(MinDate(Revenues.Select(r => r.Date)));
        if (Expenses.Count > 0) dates.Add(MinDate(Expenses.Select(e => e.Date)));
        if (Payments.Count > 0) dates.Add(MinDate(Payments.Select(p => p.Date)));
        if (Invoices.Count > 0) dates.Add(MinDate(Invoices.Select(i => i.IssueDate)));
        if (StockAdjustments.Count > 0) dates.Add(MinDate(StockAdjustments.Select(s => s.Timestamp)));
        if (PurchaseOrders.Count > 0) dates.Add(MinDate(PurchaseOrders.Select(p => p.OrderDate)));
        if (Rentals.Count > 0) dates.Add(MinDate(Rentals.Select(r => r.StartDate)));

        return dates.Count > 0 ? dates.Min() : DateTime.Today;
    }

    #region Cached Lookups

    [JsonIgnore] private readonly LookupCache<Customer> _customerLookup = new(c => c.Id);
    [JsonIgnore] private readonly LookupCache<Product> _productLookup = new(p => p.Id);
    [JsonIgnore] private readonly LookupCache<Supplier> _supplierLookup = new(s => s.Id);
    [JsonIgnore] private readonly LookupCache<Category> _categoryLookup = new(c => c.Id);
    [JsonIgnore] private readonly LookupCache<Accountant> _accountantLookup = new(a => a.Id);
    [JsonIgnore] private readonly LookupCache<Location> _locationLookup = new(l => l.Id);
    [JsonIgnore] private readonly LookupCache<Invoice> _invoiceLookup = new(i => i.Id);
    [JsonIgnore] private readonly LookupCache<Receipt> _receiptLookup = new(r => r.Id);

    /// <summary>
    /// An Id lookup over one collection, rebuilt when the collection changes. Records are only
    /// added at the end or removed, so any change moves the count or the last record; checking
    /// the count alone missed a delete followed by an add.
    /// </summary>
    private sealed class LookupCache<T>(Func<T, string> keySelector) where T : class
    {
        private Dictionary<string, T>? _lookup;
        private int _count;
        private T? _last;

        public T? Get(List<T> list, string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            var last = list.Count > 0 ? list[^1] : null;
            if (_lookup == null || _count != list.Count || !ReferenceEquals(_last, last))
            {
                _lookup = BuildLookup(list, keySelector);
                _count = list.Count;
                _last = last;
            }
            return _lookup.GetValueOrDefault(id);
        }

        public void Invalidate() => _lookup = null;
    }

    private static Dictionary<string, T> BuildLookup<T>(List<T> list, Func<T, string> keySelector)
    {
        var dict = new Dictionary<string, T>(list.Count, StringComparer.Ordinal);
        foreach (var item in list)
        {
            var key = keySelector(item);
            // First match wins, as the FirstOrDefault scans these replaced did.
            if (!string.IsNullOrEmpty(key))
                dict.TryAdd(key, item);
        }
        return dict;
    }

    /// <summary>
    /// Invalidates all cached lookup dictionaries. Call after changing a record's Id, which
    /// leaves the collection itself as it was.
    /// </summary>
    public void InvalidateLookupCaches()
    {
        _customerLookup.Invalidate();
        _productLookup.Invalidate();
        _supplierLookup.Invalidate();
        _categoryLookup.Invalidate();
        _accountantLookup.Invalidate();
        _locationLookup.Invalidate();
        _invoiceLookup.Invalidate();
        _receiptLookup.Invalidate();
    }

    #endregion

    /// <summary>
    /// Gets a customer by ID.
    /// </summary>
    public Customer? GetCustomer(string id) => _customerLookup.Get(Customers, id);

    /// <summary>
    /// Gets a product by ID.
    /// </summary>
    public Product? GetProduct(string id) => _productLookup.Get(Products, id);

    /// <summary>
    /// Gets a supplier by ID.
    /// </summary>
    public Supplier? GetSupplier(string id) => _supplierLookup.Get(Suppliers, id);

    /// <summary>
    /// Gets a category by ID.
    /// </summary>
    public Category? GetCategory(string id) => _categoryLookup.Get(Categories, id);

    /// <summary>
    /// Gets an accountant by ID.
    /// </summary>
    public Accountant? GetAccountant(string id) => _accountantLookup.Get(Accountants, id);

    /// <summary>
    /// Gets a location by ID.
    /// </summary>
    public Location? GetLocation(string id) => _locationLookup.Get(Locations, id);

    /// <summary>
    /// Gets an invoice by ID.
    /// </summary>
    public Invoice? GetInvoice(string id) => _invoiceLookup.Get(Invoices, id);

    /// <summary>
    /// Gets a receipt by ID.
    /// </summary>
    public Receipt? GetReceipt(string id) => _receiptLookup.Get(Receipts, id);

    /// <summary>
    /// Every document kept against one expense or sale, oldest first.
    /// </summary>
    /// <param name="transaction">The record the documents belong to.</param>
    /// <param name="transactionType">"Expense" or "Revenue". A sale and an expense can hold the
    /// same id, so the kind is part of the lookup. A receipt saved without a kind matches either,
    /// since hiding it would be worse than showing it twice.</param>
    public List<Receipt> ReceiptsFor(Transaction transaction, string transactionType)
    {
        var documents = Receipts
            .Where(r => r.TransactionId == transaction.Id
                        && (r.TransactionType == transactionType || string.IsNullOrEmpty(r.TransactionType)))
            .OrderBy(r => r.CreatedAt)
            .ToList();

        // A document attached when a record could hold only one is named from the record's side
        // alone, so without this it would vanish from the form, the viewer and the accountant pack.
        if (!string.IsNullOrEmpty(transaction.ReceiptId)
            && documents.All(r => r.Id != transaction.ReceiptId)
            && GetReceipt(transaction.ReceiptId) is { } named)
        {
            documents.Insert(0, named);
        }

        return documents;
    }

    /// <summary>The lost or damaged records a purchase or sale was marked with, or none when another record shares its id, since they name it by id alone.</summary>
    public List<LostDamaged> LostDamagedFor(string transactionId, bool isExpense)
    {
        var shared = (isExpense ? Revenues.Any(r => r.Id == transactionId) : Expenses.Any(e => e.Id == transactionId))
                     || Inventory.Any(i => i.Id == transactionId);
        return shared ? [] : LostDamaged.Where(ld => ld.InventoryItemId == transactionId).ToList();
    }

    /// <summary>
    /// Gets an invoice template by ID.
    /// </summary>
    public InvoiceTemplate? GetInvoiceTemplate(string id) =>
        InvoiceTemplates.FirstOrDefault(t => t.Id == id);

    /// <summary>
    /// Marks the data as modified.
    /// </summary>
    public void MarkAsModified()
    {
        Settings.ChangesMade = true;
    }

    /// <summary>
    /// Marks the data as saved (not modified).
    /// </summary>
    public void MarkAsSaved()
    {
        Settings.ChangesMade = false;
    }

    /// <summary>
    /// Marks the data as saved, unless something changed after <paramref name="changeCount"/>
    /// was read from <see cref="ChangeCount"/>, since that edit may not be in the file.
    /// </summary>
    public void MarkAsSaved(long changeCount)
    {
        if (Settings.ChangeCount == changeCount)
            Settings.ChangesMade = false;
    }

    #endregion
}

/// <summary>
/// Counters for generating sequential IDs.
/// </summary>
public class IdCounters
{
    // Every counter the company file saves, read off its JSON contract so a counter added later is
    // copied, rewound and raised with the rest without being listed here.
    private static readonly (Func<object, object?> Get, Action<object, object?> Set)[] All =
        JsonSerializerOptions.Default.GetTypeInfo(typeof(IdCounters)).Properties
            .Where(p => p.PropertyType == typeof(int) && p.Get != null && p.Set != null)
            .Select(p => (p.Get!, p.Set!))
            .ToArray();

    public IdCounters Clone()
    {
        var copy = new IdCounters();
        copy.CopyFrom(this);
        return copy;
    }

    public void CopyFrom(IdCounters other)
    {
        foreach (var (get, set) in All)
            set(this, get(other));
    }

    /// <summary>
    /// Undoes an import: each counter goes back to <paramref name="before"/>, but only while it is
    /// still where the import left it (<paramref name="after"/>). One that has moved on issued an id
    /// to a record the undo does not remove, and lowering it would issue that id again.
    /// </summary>
    public void RewindTo(IdCounters before, IdCounters after)
    {
        foreach (var (get, set) in All)
        {
            if ((int)get(this)! == (int)get(after)!)
                set(this, get(before));
        }
    }

    /// <summary>Redoes an import: up to <paramref name="after"/>, never down, so an id issued meanwhile stays issued.</summary>
    public void RaiseTo(IdCounters after)
    {
        foreach (var (get, set) in All)
            set(this, Math.Max((int)get(this)!, (int)get(after)!));
    }

    [JsonPropertyName("customer")]
    public int Customer { get; set; }

    [JsonPropertyName("product")]
    public int Product { get; set; }

    [JsonPropertyName("supplier")]
    public int Supplier { get; set; }

    [JsonPropertyName("category")]
    public int Category { get; set; }

    [JsonPropertyName("accountant")]
    public int Accountant { get; set; }

    [JsonPropertyName("location")]
    public int Location { get; set; }

    [JsonPropertyName("revenue")]
    public int Revenue { get; set; }

    [JsonPropertyName("expense")]
    public int Expense { get; set; }

    [JsonPropertyName("invoice")]
    public int Invoice { get; set; }

    [JsonPropertyName("quote")]
    public int Quote { get; set; }

    [JsonPropertyName("payment")]
    public int Payment { get; set; }

    [JsonPropertyName("recurringInvoice")]
    public int RecurringInvoice { get; set; }

    [JsonPropertyName("recurringTransaction")]
    public int RecurringTransaction { get; set; }

    [JsonPropertyName("inventoryItem")]
    public int InventoryItem { get; set; }

    [JsonPropertyName("stockAdjustment")]
    public int StockAdjustment { get; set; }

    [JsonPropertyName("stockTransfer")]
    public int StockTransfer { get; set; }

    [JsonPropertyName("ownerMoney")]
    public int OwnerMoney { get; set; }

    [JsonPropertyName("loan")]
    public int Loan { get; set; }

    [JsonPropertyName("loanEntry")]
    public int LoanEntry { get; set; }

    [JsonPropertyName("trip")]
    public int Trip { get; set; }

    [JsonPropertyName("car")]
    public int Car { get; set; }

    [JsonPropertyName("purchaseOrder")]
    public int PurchaseOrder { get; set; }

    [JsonPropertyName("rentalItem")]
    public int RentalItem { get; set; }

    [JsonPropertyName("rental")]
    public int Rental { get; set; }

    [JsonPropertyName("return")]
    public int Return { get; set; }

    [JsonPropertyName("lostDamaged")]
    public int LostDamaged { get; set; }

    [JsonPropertyName("receipt")]
    public int Receipt { get; set; }

    [JsonPropertyName("invoiceTemplate")]
    public int InvoiceTemplate { get; set; }

    [JsonPropertyName("pairedDevice")]
    public int PairedDevice { get; set; }
}
