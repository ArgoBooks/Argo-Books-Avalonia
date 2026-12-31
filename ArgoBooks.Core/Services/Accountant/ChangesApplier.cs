using System.Collections;
using System.Reflection;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Accountant;

/// <summary>How the two sides came to differ on one record.</summary>
public enum ClashKind
{
    /// <summary>Both changed the same field of a record, such as a customer's address.</summary>
    BothChanged,

    /// <summary>The accountant changed a record the client removed meanwhile.</summary>
    ClientRemoved,

    /// <summary>Both added a record with the same name where names are not renumbered, such as the same tax year.</summary>
    BothAdded
}

/// <summary>Whose version of a clashing value is kept.</summary>
public enum ClashChoice
{
    Accountant,
    Client
}

/// <summary>A value the accountant and the client both changed, which the client picks between before the changes are accepted.</summary>
public sealed class ChangeClash
{
    /// <summary>Names the clash in the choices passed to accept: collection/key, then a bar and the field for a field clash.</summary>
    public required string Id { get; init; }

    public required ClashKind Kind { get; init; }

    public required ChangeStep Step { get; init; }

    /// <summary>The field both changed, for <see cref="ClashKind.BothChanged"/>.</summary>
    public string? Field { get; init; }

    /// <summary>The value when the copy was made.</summary>
    public JsonNode? CopyValue { get; init; }

    /// <summary>The value the accountant left.</summary>
    public JsonNode? AccountantValue { get; init; }

    /// <summary>The value in the client's books now.</summary>
    public JsonNode? ClientValue { get; init; }

    public string EntityType => Step.EntityType;
}

/// <summary>A step outside what a copy allows, and why.</summary>
public sealed record NotAllowedStep(ChangeStep Step, CopyViolation Violation);

/// <summary>What a changes file would do to the client's books, worked out without changing them, for the review window.</summary>
public sealed class ChangesReview
{
    public required ChangesPayload Changes { get; init; }

    public IReadOnlyList<ChangeStep> Changed => [.. Changes.Steps.Where(s => s.Kind == StepKind.Changed)];

    public IReadOnlyList<ChangeStep> Added => [.. Changes.Steps.Where(s => s.Kind == StepKind.Added)];

    public IReadOnlyList<ChangeStep> Removed => [.. Changes.Steps.Where(s => s.Kind == StepKind.Removed)];

    public IReadOnlyList<ChangeCount> Counts => ChangeTracker.Count(Changes.Steps);

    public required IReadOnlyList<ChangeClash> Clashes { get; init; }

    /// <summary>Steps a copy does not allow. Any one of them stops the whole file from being accepted.</summary>
    public required IReadOnlyList<NotAllowedStep> NotAllowed { get; init; }

    /// <summary>Records the client added on or before the dividing date while the books were out, each as collection/key.</summary>
    public required IReadOnlyList<string> AddedByClientWhileOut { get; init; }

    public bool CanAccept => NotAllowed.Count == 0;
}

/// <summary>What applying the changes did.</summary>
public sealed class AppliedChanges
{
    /// <summary>The version history entries, one per record, each made by the accountant.</summary>
    public List<AuditEvent> Events { get; } = [];

    /// <summary>The fresh id each record the accountant added was given, keyed by the id it had in the copy.</summary>
    public Dictionary<string, string> NewIds { get; } = new(StringComparer.Ordinal);
}

/// <summary>Works out and applies an accountant's changes to the client's books, all of them or none.</summary>
public static class ChangesApplier
{
    /// <summary>Checks every step against what a copy allows and finds the clashes, changing nothing.</summary>
    public static ChangesReview Review(CompanyData data, ChangesPayload changes, OutstandingCopy copy)
    {
        var locked = copy.LockedRecords.ToHashSet(StringComparer.Ordinal);
        var notAllowed = new List<NotAllowedStep>();
        var clashes = new List<ChangeClash>();
        var current = new Dictionary<string, Dictionary<string, JsonObject>>(StringComparer.Ordinal);

        foreach (var step in changes.Steps)
        {
            if (BookCollections.Find(step.Collection) is not { IsTracked: true } collection || step.Record == null)
            {
                notAllowed.Add(new NotAllowedStep(step, CopyViolation.LeftAsClientHasIt));
                continue;
            }

            var violation = Violation(collection, step, copy.DividingDate, locked);
            if (violation != CopyViolation.None)
            {
                notAllowed.Add(new NotAllowedStep(step, violation));
                continue;
            }

            if (!current.TryGetValue(collection.Name, out var records))
                current[collection.Name] = records = BooksSnapshot.Records(data, collection);
            clashes.AddRange(ClashesOf(collection, step, records.GetValueOrDefault(step.Key)));
        }

        return new ChangesReview
        {
            Changes = changes,
            Clashes = clashes,
            NotAllowed = notAllowed,
            AddedByClientWhileOut = AccountantLock.AddedWhileOut(data)
        };
    }

    private static CopyViolation Violation(BookCollection collection, ChangeStep step, DateTime dividingDate, HashSet<string> locked)
    {
        if (step.Kind == StepKind.Changed && step.Fields.Any(f => collection.KeyFields.Contains(f.Name)))
            return CopyViolation.LeftAsClientHasIt;

        var before = step.Kind switch
        {
            StepKind.Added => null,
            StepKind.Removed => step.Record,
            _ => BeforeOf(step)
        };
        var after = step.Kind == StepKind.Removed ? null : step.Record;
        var violation = CopyRules.Check(collection, step.Kind, before, after, dividingDate);
        if (violation != CopyViolation.None)
            return violation;

        // A record the copy did not lock could have been changed by the client meanwhile, so the accountant's version of it is refused.
        var needsLock = step.Kind != StepKind.Added && collection.Policy is not (CopyPolicy.Shared or CopyPolicy.Company);
        return needsLock && !locked.Contains(step.RecordKey) ? CopyViolation.AfterDividingDate : CopyViolation.None;
    }

    // The record as it was in the copy, put back together from the accountant's version and each field's value before.
    internal static JsonObject BeforeOf(ChangeStep step)
    {
        var before = (JsonObject)step.Record!.DeepClone();
        foreach (var field in step.Fields)
        {
            if (field.Before == null)
                before.Remove(field.Name);
            else
                before[field.Name] = field.Before.DeepClone();
        }
        return before;
    }

    private static IEnumerable<ChangeClash> ClashesOf(BookCollection collection, ChangeStep step, JsonObject? client)
    {
        switch (step.Kind)
        {
            case StepKind.Changed when client == null && !collection.IsCompany:
                yield return new ChangeClash { Id = step.RecordKey, Kind = ClashKind.ClientRemoved, Step = step };
                break;
            case StepKind.Changed when client != null:
                foreach (var field in step.Fields)
                {
                    var now = client[field.Name];
                    if (!BooksSnapshot.Same(now, field.Before) && !BooksSnapshot.Same(now, field.After))
                        yield return new ChangeClash
                        {
                            Id = step.RecordKey + "|" + field.Name,
                            Kind = ClashKind.BothChanged,
                            Step = step,
                            Field = field.Name,
                            CopyValue = field.Before?.DeepClone(),
                            AccountantValue = field.After?.DeepClone(),
                            ClientValue = now?.DeepClone()
                        };
                }
                break;
            case StepKind.Added when client != null && collection.Renumber == null
                                     && BooksSnapshot.ChangedFields(client, step.Record!, collection.Derived).Count > 0:
                yield return new ChangeClash
                {
                    Id = step.RecordKey,
                    Kind = ClashKind.BothAdded,
                    Step = step,
                    AccountantValue = step.Record!.DeepClone(),
                    ClientValue = client.DeepClone()
                };
                break;
        }
    }

    /// <summary>Applies every step to <paramref name="data"/>, or on any failure puts the books back as they were and throws.</summary>
    /// <exception cref="AccountantFileException">With <see cref="AccountantFileError.ApplyFailed"/>; nothing was changed.</exception>
    public static AppliedChanges Apply(CompanyData data, ChangesReview review, IReadOnlyDictionary<string, ClashChoice> choices, string byName, DateTime now)
    {
        var rollback = new Rollback(data);
        try
        {
            var result = ApplyCore(data, review, choices, byName, now);
            data.InvalidateLookupCaches();
            return result;
        }
        catch (Exception ex)
        {
            rollback.Restore();
            throw new AccountantFileException(AccountantFileError.ApplyFailed, "The changes could not be applied, so none of them were.", ex);
        }
    }

    private static AppliedChanges ApplyCore(CompanyData data, ChangesReview review, IReadOnlyDictionary<string, ClashChoice> choices, string byName, DateTime now)
    {
        var result = new AppliedChanges();
        var steps = review.Changes.Steps.Select(s => s.Clone()).ToList();
        var clashes = review.Clashes.ToDictionary(c => c.Id, StringComparer.Ordinal);
        var ids = new IdGenerator(data);

        // Fresh ids first, so every step that points at an added record can be pointed at its new id before anything is applied.
        var taken = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var step in steps.Where(s => s.Kind == StepKind.Added))
        {
            var collection = BookCollections.Find(step.Collection)!;
            if (collection.Renumber == null || step.Record == null)
                continue;
            if (!taken.TryGetValue(collection.Name, out var set))
                taken[collection.Name] = set = TakenIn(data, collection);

            var oldId = BookCollection.Text(step.Record["id"]);
            var (newId, newNumber) = collection.Renumber(ids, step.Record, set);
            step.Record["id"] = newId;
            if (collection.NumberField != null)
            {
                step.Record[collection.NumberField] = newNumber;
                if (collection.Name == "invoices")
                    step.Record["series"] = ids.LastInvoiceSeries == null ? null : JsonSerializer.SerializeToNode(ids.LastInvoiceSeries, FileService.JsonOptions);
            }
            if (!string.IsNullOrEmpty(oldId))
                result.NewIds[oldId] = newId;
            step.Key = newId;
        }

        foreach (var step in steps)
        {
            Repoint(step.Record, result.NewIds, null, skipOwnId: step.Kind == StepKind.Added);
            foreach (var field in step.Fields)
                field.After = Repointed(field.After, result.NewIds, field.Name);
            if (step.Kind == StepKind.Added && step.Record != null && BookCollections.Find(step.Collection) is { Renumber: null } keyed
                && keyed.KeyOf(step.Record) is { } key)
                step.Key = key;
        }

        var lists = new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal);
        var touchedInvoices = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            var clashKey = review.Changes.Steps[i].RecordKey;
            var collection = BookCollections.Find(step.Collection)!;
            if (collection.IsCompany)
            {
                if (ApplyCompany(data, step, clashKey, clashes, choices) is { Count: > 0 } companyFields)
                    result.Events.Add(Event(step, AuditAction.Modified, byName, now, companyFields));
                continue;
            }

            if (!lists.TryGetValue(collection.Name, out var items))
                lists[collection.Name] = items = Items(data, collection);
            items.TryGetValue(step.Key, out var existing);

            switch (step.Kind)
            {
                case StepKind.Added:
                {
                    if (existing != null && (!clashes.ContainsKey(clashKey) || Choice(choices, clashKey) == ClashChoice.Client))
                        continue;
                    var added = Read(collection, step.Record!);
                    var list = collection.ListOrNew(data);
                    if (existing != null)
                        list[list.IndexOf(existing)] = added;
                    else
                        list.Add(added);
                    items[step.Key] = added;
                    result.Events.Add(Event(step, AuditAction.Added, byName, now));
                    break;
                }

                case StepKind.Changed when existing == null:
                {
                    if (Choice(choices, clashKey) == ClashChoice.Client)
                        continue;
                    var restored = Read(collection, step.Record!);
                    collection.ListOrNew(data).Add(restored);
                    items[step.Key] = restored;
                    result.Events.Add(Event(step, AuditAction.Added, byName, now));
                    break;
                }

                case StepKind.Changed:
                {
                    var json = (JsonObject)JsonSerializer.SerializeToNode(existing, collection.ElementType, FileService.JsonOptions)!;
                    var applied = new List<FieldStep>();
                    foreach (var field in step.Fields)
                    {
                        var clashId = clashKey + "|" + field.Name;
                        if (clashes.ContainsKey(clashId) && Choice(choices, clashId) == ClashChoice.Client)
                            continue;
                        Set(json, field.Name, field.After);
                        applied.Add(field);
                    }
                    if (applied.Count == 0)
                        continue;
                    var changed = Read(collection, json);
                    var list = collection.List(data)!;
                    list[list.IndexOf(existing)] = changed;
                    items[step.Key] = changed;
                    result.Events.Add(Event(step, AuditAction.Modified, byName, now, applied));
                    break;
                }

                case StepKind.Removed:
                    if (existing == null)
                        continue;
                    collection.List(data)!.Remove(existing);
                    items.Remove(step.Key);
                    result.Events.Add(Event(step, AuditAction.Deleted, byName, now));
                    break;
            }

            if (collection.Name == "invoices")
                touchedInvoices.Add(step.Key);
            else if (collection.Name == "payments")
            {
                foreach (var record in new[] { step.Record, step.Kind == StepKind.Changed ? BeforeOf(step) : null })
                {
                    if (record != null && BookCollection.Text(record["invoiceId"]) is { Length: > 0 } invoiceId)
                        touchedInvoices.Add(invoiceId);
                }
            }
        }

        Recalculate(data, touchedInvoices);
        return result;
    }

    private static ClashChoice Choice(IReadOnlyDictionary<string, ClashChoice> choices, string id) =>
        choices.TryGetValue(id, out var choice) ? choice : throw new InvalidOperationException($"No choice was made for the clash {id}.");

    private static HashSet<string> TakenIn(CompanyData data, BookCollection collection)
    {
        var values = new List<string?>();
        if (collection.List(data) is { } list)
        {
            foreach (var item in list)
            {
                if (item == null || JsonSerializer.SerializeToNode(item, collection.ElementType, BooksSnapshot.Options) is not JsonObject json)
                    continue;
                values.Add(BookCollection.Text(json["id"]));
                if (collection.NumberField != null)
                    values.Add(BookCollection.Text(json[collection.NumberField]));
            }
        }
        return IdGenerator.TakenSet(values);
    }

    private static Dictionary<string, object> Items(CompanyData data, BookCollection collection)
    {
        var items = new Dictionary<string, object>(StringComparer.Ordinal);
        if (collection.List(data) is not { } list)
            return items;
        var positions = BooksSnapshot.Positions(list, collection);
        foreach (var (key, index) in positions)
            items[key] = list[index]!;
        return items;
    }

    private static object Read(BookCollection collection, JsonObject record) =>
        record.Deserialize(collection.ElementType, FileService.JsonOptions)
        ?? throw new InvalidDataException($"A {collection.EntityType} in the changes could not be read.");

    private static void Set(JsonObject record, string field, JsonNode? value)
    {
        if (value == null)
            record.Remove(field);
        else
            record[field] = value.DeepClone();
    }

    private static readonly Dictionary<string, PropertyInfo> CompanyProperties = typeof(CompanyInfo)
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.CanWrite && p.GetCustomAttribute<JsonPropertyNameAttribute>() != null)
        .ToDictionary(p => p.GetCustomAttribute<JsonPropertyNameAttribute>()!.Name, StringComparer.Ordinal);

    private static List<FieldStep> ApplyCompany(CompanyData data, ChangeStep step, string clashKey, Dictionary<string, ChangeClash> clashes,
        IReadOnlyDictionary<string, ClashChoice> choices)
    {
        var applied = new List<FieldStep>();
        foreach (var field in step.Fields)
        {
            var clashId = clashKey + "|" + field.Name;
            if (clashes.ContainsKey(clashId) && Choice(choices, clashId) == ClashChoice.Client)
                continue;
            if (!BookCollections.CompanyFields.Contains(field.Name) || !CompanyProperties.TryGetValue(field.Name, out var property))
                throw new InvalidDataException($"The company detail {field.Name} cannot be changed from a copy.");
            property.SetValue(data.Settings.Company, field.After?.Deserialize(property.PropertyType, FileService.JsonOptions)
                ?? (property.PropertyType.IsValueType ? Activator.CreateInstance(property.PropertyType) : null));
            applied.Add(field);
        }
        return applied;
    }

    // Points every id field at the fresh id of a record the accountant added. An id field is one named id or ending in Id or Ids.
    private static void Repoint(JsonNode? node, IReadOnlyDictionary<string, string> ids, string? name, bool skipOwnId = false)
    {
        if (ids.Count == 0 || node == null)
            return;
        switch (node)
        {
            case JsonObject obj:
                foreach (var (field, value) in obj.ToList())
                {
                    if (skipOwnId && field == "id")
                        continue;
                    obj[field] = Repointed(value, ids, field);
                }
                break;
            case JsonArray array:
                for (var i = 0; i < array.Count; i++)
                    array[i] = Repointed(array[i], ids, name);
                break;
        }
    }

    private static JsonNode? Repointed(JsonNode? value, IReadOnlyDictionary<string, string> ids, string? name)
    {
        if (value is JsonValue && IsIdField(name) && BookCollection.Text(value) is { } text && ids.TryGetValue(text, out var fresh))
            return JsonValue.Create(fresh);
        if (value is JsonObject or JsonArray)
        {
            var copy = value.DeepClone();
            Repoint(copy, ids, name);
            return copy;
        }
        return value?.DeepClone();
    }

    private static bool IsIdField(string? name) =>
        name != null && (name == "id" || name.EndsWith("Id", StringComparison.Ordinal) || name.EndsWith("Ids", StringComparison.Ordinal));

    private static void Recalculate(CompanyData data, HashSet<string> invoiceIds)
    {
        foreach (var id in invoiceIds)
        {
            var index = data.Invoices.FindIndex(i => i.Id == id);
            if (index < 0)
                continue;
            // Worked out on a copy, so putting the list back on failure also puts back what was paid.
            var invoice = JsonClone.Of(data.Invoices[index]);
            data.Invoices[index] = invoice;
            InvoiceTotalsService.Recalculate(invoice, data.Payments);
            for (var r = 0; r < data.Revenues.Count; r++)
            {
                if (data.Revenues[r].InvoiceId == id)
                    data.Revenues[r] = JsonClone.Of(data.Revenues[r]);
            }
            InvoiceTotalsService.SyncLinkedRevenueStatus(invoice, data.Revenues);
        }
    }

    private static AuditEvent Event(ChangeStep step, AuditAction action, string byName, DateTime now, List<FieldStep>? fields = null)
    {
        var entityType = step.EntityType;
        var name = DisplayName(step);
        var verb = action switch { AuditAction.Added => "Add", AuditAction.Deleted => "Delete", _ => "Edit" };
        return new AuditEvent
        {
            Id = $"evt_{Guid.NewGuid():N}",
            Timestamp = now,
            Action = action,
            EntityType = entityType,
            EntityName = name,
            Description = $"{verb} {entityType.ToLowerInvariant()} '{name}'",
            Changes = fields?.Where(f => !BooksSnapshot.IsDataMarker(f.Before) && !BooksSnapshot.IsDataMarker(f.After) && f.Name != "fileData")
                .ToDictionary(f => f.Name, f => new FieldChange { OldValue = Display(f.Before), NewValue = Display(f.After) }),
            Note = step.Note,
            By = byName
        };
    }

    private static string DisplayName(ChangeStep step)
    {
        if (step.Record != null)
        {
            foreach (var field in new[] { "name", "invoiceNumber", "quoteNumber", "description", "whereTo", "supplier" })
            {
                if (BookCollection.Text(step.Record[field]) is { Length: > 0 } text)
                    return text;
            }
        }
        return step.Key;
    }

    private static string? Display(JsonNode? value) => value switch
    {
        null => null,
        JsonValue v when v.TryGetValue<string>(out var text) => text,
        _ => value.ToJsonString()
    };

    /// <summary>The books as they were before the changes, put back whole when applying them fails.</summary>
    private sealed class Rollback
    {
        private readonly CompanyData _data;
        private readonly IdCounters _counters;
        private readonly Models.Invoices.DocumentSeriesSettings? _series;
        private readonly List<(BookCollection Collection, object? Raw, List<object?>? Items)> _lists = [];
        private readonly List<(PropertyInfo Property, object? Value)> _company = [];

        public Rollback(CompanyData data)
        {
            _data = data;
            _counters = data.IdCounters.Clone();
            _series = data.Settings.DocumentSeries == null ? null : JsonClone.Of(data.Settings.DocumentSeries);
            foreach (var collection in BookCollections.All.Where(c => !c.IsCompany && !c.IsSingle))
            {
                var raw = collection.Raw(data);
                _lists.Add((collection, raw, (raw as IList)?.Cast<object?>().ToList()));
            }
            foreach (var field in BookCollections.CompanyFields)
            {
                if (CompanyProperties.TryGetValue(field, out var property))
                    _company.Add((property, CloneValue(property.GetValue(data.Settings.Company), property.PropertyType)));
            }
        }

        public void Restore()
        {
            foreach (var (collection, raw, items) in _lists)
            {
                collection.SetRaw(_data, raw);
                if (raw is IList list && items != null)
                {
                    list.Clear();
                    foreach (var item in items)
                        list.Add(item);
                }
            }
            foreach (var (property, value) in _company)
                property.SetValue(_data.Settings.Company, value);
            _data.IdCounters.CopyFrom(_counters);
            _data.Settings.DocumentSeries = _series;
            _data.InvalidateLookupCaches();
        }

        private static object? CloneValue(object? value, Type type) =>
            value == null ? null : JsonSerializer.Deserialize(JsonSerializer.SerializeToUtf8Bytes(value, type, FileService.JsonOptions), type, FileService.JsonOptions);
    }
}
