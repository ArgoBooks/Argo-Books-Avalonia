using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;

namespace ArgoBooks.Core.Services.Accountant;

/// <summary>What the accountant may do with the records of one collection in a copy.</summary>
public enum CopyPolicy
{
    /// <summary>Stays as the client has it.</summary>
    ReadOnly,

    /// <summary>Added, changed and removed when dated up to the dividing date.</summary>
    Dated,

    /// <summary>Drafts as <see cref="Dated"/>; any other invoice up to the dividing date only has its products and tax codes changed.</summary>
    Invoice,

    /// <summary>Drafts as <see cref="Dated"/>; any other quote stays as it is.</summary>
    Quote,

    /// <summary>Added and changed on both sides, never removed, because the client's newer records may use them.</summary>
    Shared,

    /// <summary>Added, changed and removed with no date to check.</summary>
    Free,

    /// <summary>Added, changed and removed for years up to the dividing date's.</summary>
    ByYear,

    /// <summary>The company details the accountant may change: the financial year and sales tax registrations.</summary>
    Company
}

/// <summary>One collection of the company's records as accountant's copies see it: where it lives, how a record is named and what may be done with it.</summary>
public sealed class BookCollection
{
    private readonly PropertyInfo? _property;

    internal BookCollection(string name, string entityType, PropertyInfo? property, Type elementType, bool isSingle)
    {
        Name = name;
        EntityType = entityType;
        _property = property;
        ElementType = elementType;
        IsSingle = isSingle;
    }

    /// <summary>The collection's name in the company file, such as expenses.</summary>
    public string Name { get; }

    /// <summary>The kind of record in words the version history uses, such as Expense.</summary>
    public string EntityType { get; }

    public Type ElementType { get; }

    /// <summary>A collection that is one object rather than a list, such as the supplier TDS records.</summary>
    public bool IsSingle { get; }

    public CopyPolicy Policy { get; internal set; } = CopyPolicy.ReadOnly;

    /// <summary>The field a record is dated by, for the dated policies.</summary>
    public string? DateField { get; internal set; }

    /// <summary>The field holding a record's year, for <see cref="CopyPolicy.ByYear"/>.</summary>
    public string? YearField { get; internal set; }

    /// <summary>The fields a record is named by when it has no id, joined with a bar.</summary>
    public string[] KeyFields { get; internal set; } = ["id"];

    /// <summary>Fields worked out from other records, such as what is still owed on an invoice, which are never compared or carried.</summary>
    public string[] Derived { get; internal set; } = [];

    /// <summary>Gives an added record a fresh id, and printed number where it has one, from the client's counters.</summary>
    internal Func<IdGenerator, JsonObject, ISet<string>, (string Id, string? Number)>? Renumber { get; set; }

    /// <summary>The field holding a record's printed number, which follows its id when it is renumbered.</summary>
    internal string? NumberField { get; set; }

    public bool IsCompany => Policy == CopyPolicy.Company;

    /// <summary>Whether the accountant may change any record of this collection.</summary>
    public bool IsTracked => Policy != CopyPolicy.ReadOnly;

    /// <summary>The list in <paramref name="data"/>, or null for a single object or a list the company has never made.</summary>
    public IList? List(CompanyData data) => IsSingle || IsCompany ? null : _property?.GetValue(data) as IList;

    /// <summary>The list in <paramref name="data"/>, made empty first when the company has never had one.</summary>
    public IList ListOrNew(CompanyData data)
    {
        if (List(data) is { } list)
            return list;
        var made = (IList)Activator.CreateInstance(_property!.PropertyType)!;
        _property.SetValue(data, made);
        return made;
    }

    /// <summary>The collection's property as it stands, which may be null for a list the company has never made.</summary>
    internal object? Raw(CompanyData data) => _property?.GetValue(data);

    /// <summary>Puts back a value <see cref="Raw"/> returned.</summary>
    internal void SetRaw(CompanyData data, object? value)
    {
        if (_property is { CanWrite: true } && _property.SetMethod is { IsPublic: true } && !ReferenceEquals(_property.GetValue(data), value))
            _property.SetValue(data, value);
    }

    /// <summary>The single object, for a collection that is one.</summary>
    public object? Single(CompanyData data) => IsSingle ? _property?.GetValue(data) : null;

    /// <summary>A record's key from its JSON, or null when it has none.</summary>
    public string? KeyOf(JsonObject record)
    {
        if (IsSingle)
            return "*";
        if (IsCompany)
            return BookCollections.CompanyKey;
        if (KeyFields.Length == 1)
            return Text(record[KeyFields[0]]);
        var parts = KeyFields.Select(f => Text(record[f]) ?? string.Empty).ToArray();
        return parts.All(p => p.Length == 0) ? null : string.Join('|', parts);
    }

    /// <summary>The date a record is dated by, or null when the collection has none or the record leaves it empty.</summary>
    public DateTime? DateOf(JsonObject record) =>
        DateField != null && Text(record[DateField]) is { } text
        && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var date)
            ? date.Date
            : null;

    /// <summary>The year a record is for, or null.</summary>
    public int? YearOf(JsonObject record) =>
        YearField != null && record[YearField] is JsonValue value && value.TryGetValue<int>(out var year) ? year : null;

    internal static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text
        : node is JsonValue number ? number.ToJsonString()
        : null;
}

/// <summary>Every collection of a company's records that an accountant's copy knows about, in the order changes are applied: names and lists first, records that use them after.</summary>
public static class BookCollections
{
    /// <summary>The key of the one record the company details make.</summary>
    public const string CompanyKey = "company";

    /// <summary>The company details the accountant may change, by their names in the company file.</summary>
    public static readonly string[] CompanyFields =
        ["financialYearStartMonth", "financialYearStartDay", "salesTaxRegistrations", "salesTaxFrequency", "salesTaxYearStartMonth"];

    /// <summary>Fields the client may still change on a locked record while its books are out, because they record what happens after the dividing date, such as a bank line clearing.</summary>
    public static readonly string[] ClientMayChangeWhileOut =
        ["bankMatched", "bankMatchedDate", "bankMatchedLineId", "paidDate", "paidByBankLineId"];

    // Collections that hold the app's own bookkeeping rather than the company's records.
    private static readonly HashSet<string> NotRecords =
        ["settings", "idCounters", "eventLog", "pendingConversions", "forecastRecords", "bankImportSessions",
         "ingestedScanUids", "pairedDevices", "phoneSync", "accountantBaseline"];

    private static readonly string[] EveryRecordDerived = ["updatedAt"];

    public static IReadOnlyList<BookCollection> All { get; } = Build();

    private static readonly Dictionary<string, BookCollection> ByName = All.ToDictionary(c => c.Name, StringComparer.Ordinal);

    public static BookCollection? Find(string name) => ByName.GetValueOrDefault(name);

    /// <summary>The collection/key form a record is named by in lock lists, notes and history.</summary>
    public static string RecordKey(string collection, string key) => $"{collection}/{key}";

    /// <summary>Splits a collection/key name back into its parts.</summary>
    public static (string Collection, string Key) SplitKey(string recordKey)
    {
        var at = recordKey.IndexOf('/');
        return at < 0 ? (recordKey, string.Empty) : (recordKey[..at], recordKey[(at + 1)..]);
    }

    /// <summary>How many records the company holds in the collections a copy carries, for the open window.</summary>
    public static int CountRecords(CompanyData data) =>
        All.Where(c => !c.IsCompany && !c.IsSingle).Sum(c => c.List(data)?.Count ?? 0);

    private static List<BookCollection> Build()
    {
        var made = new List<BookCollection>();
        foreach (var property in typeof(CompanyData).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name is not { } name || NotRecords.Contains(name)
                || property.GetCustomAttribute<JsonIgnoreAttribute>() is { Condition: JsonIgnoreCondition.Always })
                continue;

            var type = property.PropertyType;
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
            {
                var element = type.GetGenericArguments()[0];
                // Plain strings carry no record to compare.
                if (element == typeof(string))
                    continue;
                made.Add(new BookCollection(name, EntityTypeOf(element), property, element, isSingle: false));
            }
            else if (type.IsClass && type != typeof(string))
            {
                made.Add(new BookCollection(name, EntityTypeOf(type), property, type, isSingle: true));
            }
        }

        made.Add(new BookCollection("company", "Company", null, typeof(CompanyInfo), isSingle: false) { Policy = CopyPolicy.Company });

        foreach (var c in made)
        {
            c.Derived = EveryRecordDerived;
            Configure(c);
        }

        // Names and lists come first, so a record the accountant added can be found by the records that use it while they are applied.
        string[] first = ["company", "categories", "taxCodes", "products", "customers", "suppliers", "cars", "loans", "assets"];
        return [.. made.OrderBy(c => Array.IndexOf(first, c.Name) is var i and >= 0 ? i : first.Length)];
    }

    private static string EntityTypeOf(Type type) => type.Name switch
    {
        "OwnerMoneyEntry" => "Owner money",
        "FixedAsset" => "Asset",
        "SalesTaxFiling" => "Sales tax return",
        "GstFiledReturn" => "GST return",
        "TaxCategoryLine" => "Tax form line",
        "TaxSummaryYear" => "Tax year",
        "ContractorSlipAmount" => "Contractor slip",
        "MileageYear" => "Odometer reading",
        "LoanEntry" => "Loan entry",
        var other => other
    };

    private static void Configure(BookCollection c)
    {
        switch (c.Name)
        {
            case "expenses":
                Dated(c, "date");
                c.Renumber = (ids, r, taken) => (ids.NextExpenseId(DateOrToday(c, r), taken), null);
                break;
            case "revenues":
                Dated(c, "date");
                c.Derived = [.. c.Derived, "paymentStatus"];
                c.Renumber = (ids, r, taken) => (ids.NextRevenueId(DateOrToday(c, r), taken), null);
                break;
            case "payments":
                Dated(c, "date");
                c.Renumber = (ids, _, taken) => (ids.NextPaymentId(taken), null);
                break;
            case "ownerMoney":
                Dated(c, "date");
                c.Renumber = (ids, _, taken) => (ids.NextOwnerMoneyId(taken), null);
                break;
            case "loanEntries":
                Dated(c, "date");
                c.Renumber = (ids, _, taken) => (ids.NextLoanEntryId(taken), null);
                break;
            case "trips":
                Dated(c, "date");
                c.Renumber = (ids, _, taken) => (ids.NextTripId(taken), null);
                break;
            case "assets":
                Dated(c, "purchaseDate");
                c.Renumber = (ids, _, taken) => (ids.NextAssetId(taken), null);
                break;
            case "salesTaxFilings":
                Dated(c, "periodEnd");
                c.Renumber = (_, _, taken) => (NextByHighest("STX-", 3, taken), null);
                break;
            case "gstFiledReturns":
                Dated(c, "periodEnd");
                c.Renumber = (_, _, taken) => (NextByHighest("GST-", 3, taken), null);
                break;
            case "receipts":
                Dated(c, "date");
                c.Renumber = (ids, _, _) => (ids.NextReceiptId(), null);
                break;
            case "invoices":
                c.Policy = CopyPolicy.Invoice;
                c.DateField = "issueDate";
                c.NumberField = "invoiceNumber";
                // What is paid and owed, and the status that follows from it, are worked out again from the payments once changes are applied.
                c.Derived = [.. c.Derived, "amountPaid", "amountRefunded", "amountCredited", "amountWrittenOff", "balance", "balanceUSD",
                    "status", "statusBeforePayment", "history", "portalUrl"];
                c.Renumber = (ids, r, taken) =>
                {
                    var id = ids.NextInvoiceId(taken, c.DateOf(r));
                    return (id, ids.NextInvoiceNumber());
                };
                break;
            case "quotes":
                c.Policy = CopyPolicy.Quote;
                c.DateField = "issueDate";
                c.NumberField = "quoteNumber";
                c.Derived = [.. c.Derived, "history"];
                c.Renumber = (ids, _, _) => (ids.NextQuoteId(), ids.NextQuoteNumber());
                break;
            case "customers":
                c.Policy = CopyPolicy.Shared;
                c.Renumber = (ids, _, taken) => (ids.NextCustomerId(taken), null);
                break;
            case "suppliers":
                c.Policy = CopyPolicy.Shared;
                c.Renumber = (ids, _, taken) => (ids.NextSupplierId(taken), null);
                break;
            case "products":
                c.Policy = CopyPolicy.Shared;
                c.Renumber = (ids, _, taken) => (ids.NextProductId(taken), null);
                break;
            case "categories":
                c.Policy = CopyPolicy.Shared;
                c.Renumber = (ids, r, taken) => (ids.NextCategoryId(CategoryTypeOf(r), taken), null);
                break;
            case "cars":
                c.Policy = CopyPolicy.Shared;
                c.Renumber = (ids, _, taken) => (ids.NextCarId(taken), null);
                break;
            case "taxCodes":
                // Custom tax codes are named by a GUID, so one added in a copy cannot clash with one the client added.
                c.Policy = CopyPolicy.Shared;
                break;
            case "loans":
                c.Policy = CopyPolicy.Free;
                c.Renumber = (ids, _, taken) => (ids.NextLoanId(taken), null);
                break;
            case "taxCategoryLines":
                c.Policy = CopyPolicy.Free;
                c.KeyFields = ["categoryId", "form"];
                break;
            case "taxSummaryYears":
                c.Policy = CopyPolicy.ByYear;
                c.YearField = "year";
                c.KeyFields = ["year"];
                break;
            case "contractorSlipAmounts":
                c.Policy = CopyPolicy.ByYear;
                c.YearField = "taxYear";
                c.KeyFields = ["supplierId", "taxYear"];
                break;
            case "mileageYears":
                c.Policy = CopyPolicy.ByYear;
                c.YearField = "year";
                c.KeyFields = ["year", "carId"];
                break;
        }
    }

    private static void Dated(BookCollection c, string dateField)
    {
        c.Policy = CopyPolicy.Dated;
        c.DateField = dateField;
    }

    private static DateTime DateOrToday(BookCollection c, JsonObject record) => c.DateOf(record) ?? DateTime.Today;

    private static CategoryType CategoryTypeOf(JsonObject record) =>
        Enum.TryParse<CategoryType>(BookCollection.Text(record["type"]), ignoreCase: true, out var type) ? type : CategoryType.Expense;

    // For ids the app numbers from the highest one in use rather than a counter.
    private static string NextByHighest(string prefix, int digits, ISet<string> taken)
    {
        var next = IdGenerator.HighestNumber(taken, prefix) + 1;
        var id = prefix + next.ToString(new string('0', digits), CultureInfo.InvariantCulture);
        taken.Add(id);
        return id;
    }
}
