using System.Globalization;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Services.Accountant;
using ArgoBooks.Localization;
using ArgoBooks.ViewModels;

namespace ArgoBooks.Services;

/// <summary>Turns an accountant's change steps into the words the review window shows: what each record is, its date, and each field before and after.</summary>
public sealed class AccountantChangeText
{
    /// <summary>Changed records that share the same field change are shown as one row once there are at least this many.</summary>
    public const int GroupFrom = 3;

    private readonly CompanyData? _data;
    private readonly Dictionary<string, Dictionary<string, JsonObject>> _added = new(StringComparer.Ordinal);

    /// <param name="data">The books names are looked up in, such as a supplier's name for its ID.</param>
    /// <param name="steps">Every step being shown, so a record the accountant added can be named by the steps that use it.</param>
    public AccountantChangeText(CompanyData? data, IEnumerable<ChangeStep> steps)
    {
        _data = data;
        foreach (var step in steps.Where(s => s is { Kind: not StepKind.Removed, Record: not null }))
        {
            if (!_added.TryGetValue(step.Collection, out var records))
                _added[step.Collection] = records = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
            records[step.Key] = step.Record!;
        }
    }

    /// <summary>The rows for the accountant's changed records, with records that share the same change folded into one row.</summary>
    public List<AccountantChangeRow> ChangedRows(IEnumerable<ChangeStep> changed)
    {
        var rows = new List<AccountantChangeRow>();
        foreach (var group in changed.GroupBy(Signature))
        {
            var steps = group.ToList();
            if (steps.Count < GroupFrom)
            {
                rows.AddRange(steps.Select(ChangedRow));
                continue;
            }
            rows.Add(FoldedRow(steps));
        }
        return rows;
    }

    public AccountantChangeRow ChangedRow(ChangeStep step) => new()
    {
        Kind = KindOf(step.Collection),
        Date = DateText(step.Collection, step.Record),
        What = What(step.Collection, step.Record, step.Key),
        Note = step.Note ?? string.Empty,
        Fields = [.. step.Fields.Select(FieldRow)]
    };

    public AccountantChangeRow AddedRow(ChangeStep step) => RecordRow(step.Collection, step.Record, step.Key, step.Note);

    public AccountantChangeRow RemovedRow(ChangeStep step) => RecordRow(step.Collection, step.Record, step.Key, step.Note, withAmount: false);

    /// <summary>A record the client added while the books were out, named collection/key.</summary>
    public AccountantChangeRow? ClientRecordRow(string recordKey)
    {
        var (collectionName, key) = BookCollections.SplitKey(recordKey);
        if (_data == null || BookCollections.Find(collectionName) is not { } collection
            || !BooksSnapshot.Records(_data, collection).TryGetValue(key, out var record))
            return null;
        return RecordRow(collectionName, record, key, null);
    }

    private AccountantChangeRow RecordRow(string collection, JsonObject? record, string key, string? note, bool withAmount = true) => new()
    {
        Kind = KindOf(collection),
        Date = DateText(collection, record),
        What = What(collection, record, key),
        Note = note ?? string.Empty,
        Fields = withAmount && Amount(record) is { Length: > 0 } amount ? [new AccountantFieldChange(string.Empty, string.Empty, amount)] : []
    };

    private AccountantChangeRow FoldedRow(List<ChangeStep> steps)
    {
        var first = steps[0];
        var book = BookCollections.Find(first.Collection);
        var dates = steps.Select(s => s.Record != null ? book?.DateOf(s.Record) : null).OfType<DateTime>().OrderBy(d => d).ToList();
        var names = steps.Select(s => What(s.Collection, s.Record, s.Key)).Distinct().ToList();
        var notes = steps.Select(s => s.Note).Distinct().ToList();
        var children = steps.Select(ChangedRow).ToList();
        return new AccountantChangeRow
        {
            Kind = "{0} ({1})".TranslateFormat(KindOf(first.Collection), steps.Count),
            Date = dates.Count == 0 ? string.Empty
                : dates[0] == dates[^1] ? DateFormatService.Format(dates[0])
                : "{0} to {1}".TranslateFormat(DateFormatService.Format(dates[0]), DateFormatService.Format(dates[^1])),
            What = names.Count <= 2 ? string.Join(", ", names) : "{0}, {1} and {2} more".TranslateFormat(names[0], names[1], names.Count - 2),
            Note = notes.Count == 1 ? notes[0] ?? string.Empty : string.Empty,
            Fields = [.. first.Fields.Select(FieldRow)],
            MoreText = "Show all {0}".TranslateFormat(steps.Count),
            Children = children
        };
    }

    // Records fold together when the same fields went from the same values to the same values.
    private static string Signature(ChangeStep step) =>
        step.Collection + "|" + string.Join("|", step.Fields.Select(f => f.Name + "=" + f.Before?.ToJsonString() + ">" + f.After?.ToJsonString()));

    private AccountantFieldChange FieldRow(FieldStep field)
    {
        var before = ValueText(field.Name, field.Before);
        var after = ValueText(field.Name, field.After);
        return new AccountantFieldChange(FieldLabel(field.Name), before, after.Length > 0 ? after : "None".Translate());
    }

    /// <summary>The kind of record in words, such as Expense.</summary>
    public static string KindOf(string collection) => (BookCollections.Find(collection)?.EntityType ?? collection) switch
    {
        "Expense" => "Expense".Translate(),
        "Revenue" => "Revenue".Translate(),
        "Payment" => "Payment".Translate(),
        "Invoice" => "Invoice".Translate(),
        "Quote" => "Quote".Translate(),
        "Customer" => "Customer".Translate(),
        "Supplier" => "Supplier".Translate(),
        "Product" => "Product".Translate(),
        "Category" => "Category".Translate(),
        "Asset" => "Fixed asset".Translate(),
        "Owner money" => "Owner money".Translate(),
        "Loan" => "Loan".Translate(),
        "Loan entry" => "Loan entry".Translate(),
        "Trip" => "Trip".Translate(),
        "Receipt" => "Receipt".Translate(),
        "Car" => "Car".Translate(),
        "TaxCode" => "Tax code".Translate(),
        "Sales tax return" => "Sales tax return".Translate(),
        "GST return" => "GST return".Translate(),
        "Company" => "Company details".Translate(),
        var other => other.Translate()
    };

    private string DateText(string collection, JsonObject? record) =>
        record != null && BookCollections.Find(collection)?.DateOf(record) is { } date ? DateFormatService.Format(date) : string.Empty;

    /// <summary>A short name for the record: who it was with, what it was and its amount.</summary>
    public string What(string collection, JsonObject? record, string key)
    {
        if (record == null)
            return key;

        var parts = new List<string>();
        if (Text(record["supplierId"]) is { } supplierId)
            parts.Add(NameOf("suppliers", supplierId));
        else if (Text(record["customerId"]) is { } customerId)
            parts.Add(NameOf("customers", customerId));

        if (collection == "invoices" && Text(record["invoiceNumber"]) is { } number)
            parts.Add("invoice {0}".TranslateFormat(number.TrimStart('#')));
        else if (collection == "quotes" && Text(record["quoteNumber"]) is { } quote)
            parts.Add("quote {0}".TranslateFormat(quote.TrimStart('#')));

        if ((Text(record["description"]) ?? Text(record["name"]) ?? Text(record["title"])) is { } named)
            parts.Add(named);

        if (Amount(record) is { Length: > 0 } amount && BookCollections.Find(collection)?.Policy is CopyPolicy.Dated or CopyPolicy.Invoice or CopyPolicy.Quote)
            parts.Add(amount);

        return parts.Count > 0 ? string.Join(", ", parts) : key;
    }

    private static string? Amount(JsonObject? record)
    {
        if (record == null)
            return null;
        foreach (var field in new[] { "total", "amount", "purchasePrice", "cost" })
        {
            if (record[field] is JsonValue value && value.TryGetValue(out decimal amount))
                return Money(amount, Text(record["originalCurrency"]) ?? Text(record["currency"]));
        }
        return null;
    }

    private static string Money(decimal amount, string? currency) =>
        currency is { Length: 3 } ? CurrencyInfo.GetByCode(currency).Format(amount) : CurrencyService.Format(amount);

    private string NameOf(string collection, string id)
    {
        if (_added.TryGetValue(collection, out var records) && records.TryGetValue(id, out var added) && Text(added["name"]) is { } addedName)
            return addedName;
        if (_data != null && BookCollections.Find(collection) is { } book
            && BooksSnapshot.Records(_data, book).TryGetValue(id, out var record) && Text(record["name"]) is { } name)
            return name;
        return id;
    }

    /// <summary>A field's value in words: a name for an ID, a date, an amount, or the text itself.</summary>
    public string ValueText(string field, JsonNode? value)
    {
        switch (value)
        {
            case null:
                return string.Empty;
            case JsonArray array:
                return field == "lineItems" ? LinesText(array) : "{0} items".TranslateFormat(array.Count);
            case JsonObject:
                return "Changed".Translate();
        }

        var text = Text(value);
        if (text == null)
        {
            if (value is JsonValue v && v.TryGetValue(out bool flag))
                return flag ? "Yes".Translate() : "No".Translate();
            if (value is JsonValue n && n.TryGetValue(out decimal number))
                return MoneyFields.Contains(field) ? Money(number, null) : number.ToString("0.##", CultureInfo.CurrentCulture);
            return value.ToJsonString();
        }

        if (IdFields.TryGetValue(field, out var collection))
            return NameOf(collection, text);
        if (field.EndsWith("Date", StringComparison.Ordinal) || field == "date")
        {
            if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var date))
                return DateFormatService.Format(date);
        }
        return text;
    }

    private string LinesText(JsonArray lines)
    {
        var names = lines.OfType<JsonObject>()
            .Select(l => Text(l["productId"]) is { } productId ? NameOf("products", productId) : Text(l["description"]))
            .OfType<string>()
            .Distinct()
            .ToList();
        return names.Count switch
        {
            0 => "{0} items".TranslateFormat(lines.Count),
            <= 3 => string.Join(", ", names),
            _ => "{0}, {1} and {2} more".TranslateFormat(names[0], names[1], names.Count - 2)
        };
    }

    /// <summary>The field's name in words, such as Sales tax for taxCodeId.</summary>
    public static string FieldLabel(string field) => field switch
    {
        "description" => "Description".Translate(),
        "date" => "Date".Translate(),
        "total" => "Total".Translate(),
        "amount" => "Amount".Translate(),
        "supplierId" => "Supplier".Translate(),
        "customerId" => "Customer".Translate(),
        "categoryId" => "Category".Translate(),
        "productId" => "Product".Translate(),
        "taxCodeId" => "Sales tax".Translate(),
        "taxRate" => "Tax rate".Translate(),
        "taxAmount" => "Tax".Translate(),
        "lineItems" => "Items".Translate(),
        "notes" => "Notes".Translate(),
        "paymentMethod" => "Payment method".Translate(),
        "referenceNumber" => "Reference".Translate(),
        "name" => "Name".Translate(),
        "dueDate" => "Due date".Translate(),
        "paidDate" => "Paid date".Translate(),
        "purchaseDate" => "Purchase date".Translate(),
        "status" => "Status".Translate(),
        "email" => "Email".Translate(),
        "phone" => "Phone".Translate(),
        "address" => "Address".Translate(),
        "type" => "Type".Translate(),
        _ => Humanize(field)
    };

    // A field with no label of its own reads as its name split into words, such as "Shipping cost".
    private static string Humanize(string field)
    {
        var words = new System.Text.StringBuilder();
        foreach (var c in field)
        {
            if (char.IsUpper(c) && words.Length > 0)
                words.Append(' ');
            words.Append(words.Length == 0 ? char.ToUpperInvariant(c) : char.ToLowerInvariant(c));
        }
        return words.ToString();
    }

    private static readonly Dictionary<string, string> IdFields = new(StringComparer.Ordinal)
    {
        ["supplierId"] = "suppliers",
        ["customerId"] = "customers",
        ["categoryId"] = "categories",
        ["productId"] = "products",
        ["taxCodeId"] = "taxCodes",
        ["carId"] = "cars",
        ["loanId"] = "loans",
        ["invoiceId"] = "invoices"
    };

    private static readonly HashSet<string> MoneyFields = new(StringComparer.Ordinal)
    {
        "total", "amount", "subtotal", "taxAmount", "shippingCost", "discount", "fee", "unitPrice", "purchasePrice", "cost", "balance"
    };

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue(out string? text) && !string.IsNullOrWhiteSpace(text) ? text : null;
}
