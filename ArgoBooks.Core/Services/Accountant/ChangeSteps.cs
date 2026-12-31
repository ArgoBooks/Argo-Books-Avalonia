using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;

namespace ArgoBooks.Core.Services.Accountant;

/// <summary>Whether a step adds a record, changes one or removes one.</summary>
public enum StepKind
{
    Added,
    Changed,
    Removed
}

/// <summary>One field of a changed record, as it was in the copy and as the accountant left it. A field one side leaves out is null.</summary>
public sealed class FieldStep
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("before")]
    public JsonNode? Before { get; set; }

    [JsonPropertyName("after")]
    public JsonNode? After { get; set; }
}

/// <summary>One thing the accountant did in a copy: a record added, changed or removed.</summary>
public sealed class ChangeStep
{
    [JsonPropertyName("kind")]
    public StepKind Kind { get; set; }

    /// <summary>The collection's name in the company file, such as expenses.</summary>
    [JsonPropertyName("collection")]
    public string Collection { get; set; } = string.Empty;

    /// <summary>The record's key: its id, or the fields it is named by when it has none.</summary>
    [JsonPropertyName("key")]
    public string Key { get; set; } = string.Empty;

    /// <summary>The whole record as the accountant left it, or for a removal as it was in the copy.</summary>
    [JsonPropertyName("record")]
    public JsonObject? Record { get; set; }

    /// <summary>For a change, each field that reads differently, before and after.</summary>
    [JsonPropertyName("fields")]
    public List<FieldStep> Fields { get; set; } = [];

    /// <summary>What the accountant said about the change.</summary>
    [JsonPropertyName("note")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Note { get; set; }

    /// <summary>The record's collection/key name.</summary>
    [JsonIgnore]
    public string RecordKey => BookCollections.RecordKey(Collection, Key);

    /// <summary>The kind of record in words, such as Expense.</summary>
    [JsonIgnore]
    public string EntityType => BookCollections.Find(Collection)?.EntityType ?? Collection;

    internal ChangeStep Clone() => new()
    {
        Kind = Kind,
        Collection = Collection,
        Key = Key,
        Record = (JsonObject?)Record?.DeepClone(),
        Fields = [.. Fields.Select(f => new FieldStep { Name = f.Name, Before = f.Before?.DeepClone(), After = f.After?.DeepClone() })],
        Note = Note
    };
}

/// <summary>Who sent the changes back: the accountant's name, firm, email and licence key.</summary>
public sealed class AccountantIdentity
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("firm")]
    public string? Firm { get; set; }

    [JsonPropertyName("email")]
    public string? Email { get; set; }

    [JsonPropertyName("licence")]
    public string? Licence { get; set; }
}

/// <summary>What a changes file holds once it is opened.</summary>
public sealed class ChangesPayload
{
    public const int CurrentFormat = 1;

    [JsonPropertyName("format")]
    public int Format { get; set; } = CurrentFormat;

    [JsonPropertyName("copyId")]
    public string CopyId { get; set; } = string.Empty;

    [JsonPropertyName("companyId")]
    public string CompanyId { get; set; } = string.Empty;

    [JsonPropertyName("companyName")]
    public string CompanyName { get; set; } = string.Empty;

    [JsonPropertyName("dividingDate")]
    public DateTime DividingDate { get; set; }

    [JsonPropertyName("accountant")]
    public AccountantIdentity Accountant { get; set; } = new();

    [JsonPropertyName("appVersion")]
    public string AppVersion { get; set; } = string.Empty;

    /// <summary>The accountant's note to the client.</summary>
    [JsonPropertyName("note")]
    public string? Note { get; set; }

    [JsonPropertyName("sentAt")]
    public DateTime SentAt { get; set; }

    [JsonPropertyName("steps")]
    public List<ChangeStep> Steps { get; set; } = [];
}

/// <summary>How many records of one kind the accountant changed, added and removed.</summary>
public sealed record ChangeCount(string EntityType, int Changed, int Added, int Removed)
{
    public int Total => Changed + Added + Removed;
}

/// <summary>Finds the steps that take a copy's records from how the client made them to how they are now.</summary>
public static class ChangeTracker
{
    /// <summary>Every record added, changed or removed since <paramref name="baseline"/>, in the order changes are applied.</summary>
    public static List<ChangeStep> Diff(CopyBaseline baseline, CompanyData current)
    {
        var steps = new List<ChangeStep>();
        foreach (var collection in BookCollections.All.Where(c => c.IsTracked))
        {
            var before = baseline.Records.GetValueOrDefault(collection.Name) ?? [];
            var after = BooksSnapshot.Records(current, collection);
            foreach (var (key, was) in before)
            {
                if (!after.TryGetValue(key, out var now))
                {
                    steps.Add(new ChangeStep { Kind = StepKind.Removed, Collection = collection.Name, Key = key, Record = (JsonObject)was.DeepClone() });
                    continue;
                }

                var fields = BooksSnapshot.ChangedFields(was, now, collection.Derived);
                if (fields.Count == 0)
                    continue;
                steps.Add(new ChangeStep
                {
                    Kind = StepKind.Changed,
                    Collection = collection.Name,
                    Key = key,
                    Record = (JsonObject)now.DeepClone(),
                    Fields = [.. fields.Select(f => new FieldStep { Name = f, Before = was[f]?.DeepClone(), After = now[f]?.DeepClone() })]
                });
            }

            foreach (var (key, now) in after)
            {
                if (!before.ContainsKey(key))
                    steps.Add(new ChangeStep { Kind = StepKind.Added, Collection = collection.Name, Key = key, Record = (JsonObject)now.DeepClone() });
            }
        }
        return steps;
    }

    /// <summary>The steps counted by kind of record, most changed kind first.</summary>
    public static List<ChangeCount> Count(IEnumerable<ChangeStep> steps) =>
    [
        .. steps.GroupBy(s => s.EntityType)
            .Select(g => new ChangeCount(g.Key,
                g.Count(s => s.Kind == StepKind.Changed),
                g.Count(s => s.Kind == StepKind.Added),
                g.Count(s => s.Kind == StepKind.Removed)))
            .OrderByDescending(c => c.Total)
            .ThenBy(c => c.EntityType, StringComparer.Ordinal)
    ];
}
