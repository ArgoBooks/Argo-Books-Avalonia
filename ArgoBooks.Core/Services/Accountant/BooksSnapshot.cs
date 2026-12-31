using System.Collections;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Tracking;

namespace ArgoBooks.Core.Services.Accountant;

/// <summary>The records of a copy as the client made it, which the accountant's changes are found against. Kept inside the copy.</summary>
public sealed class CopyBaseline
{
    /// <summary>Each tracked collection's records as JSON, keyed by collection and then by record key.</summary>
    [JsonPropertyName("records")]
    public Dictionary<string, Dictionary<string, JsonObject>> Records { get; set; } = [];
}

/// <summary>Writes a company's records as JSON in the save format, one object per record, for finding what changed between two moments.</summary>
public static class BooksSnapshot
{
    private const string DataMarkerPrefix = "sha256:";

    // A receipt's picture can run to megabytes, so it is compared by a hash worked out once per picture.
    private static readonly ConditionalWeakTable<string, string> DataHashes = new();

    /// <summary>The save format written on one line, with each receipt's picture replaced by its hash.</summary>
    internal static readonly JsonSerializerOptions Options = MakeOptions();

    private static JsonSerializerOptions MakeOptions()
    {
        var options = new JsonSerializerOptions(FileService.JsonOptions)
        {
            WriteIndented = false,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { HashReceiptPictures } }
        };
        options.MakeReadOnly();
        return options;
    }

    private static void HashReceiptPictures(JsonTypeInfo info)
    {
        if (info.Type != typeof(Receipt))
            return;
        foreach (var property in info.Properties)
        {
            if (property.Name == "fileData")
                property.Get = receipt => DataMarker(((Receipt)receipt).FileData);
        }
    }

    /// <summary>The hash a receipt's picture is compared by, or null when it has none.</summary>
    public static string? DataMarker(string? data) =>
        data == null ? null : DataHashes.GetValue(data, d => DataMarkerPrefix + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(d))));

    /// <summary>Whether a value is a picture's hash rather than the picture.</summary>
    public static bool IsDataMarker(JsonNode? node) =>
        BookCollection.Text(node) is { } text && text.StartsWith(DataMarkerPrefix, StringComparison.Ordinal);

    /// <summary>The records of every collection a copy lets the accountant change, as a copy keeps them.</summary>
    public static CopyBaseline Baseline(CompanyData data) => new()
    {
        Records = BookCollections.All.Where(c => c.IsTracked).ToDictionary(c => c.Name, c => Records(data, c))
    };

    /// <summary>A collection's records keyed by their key, in the order the company holds them. A key used twice gets #2 after it the second time.</summary>
    public static Dictionary<string, JsonObject> Records(CompanyData data, BookCollection collection)
    {
        var records = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        if (collection.IsCompany)
        {
            var company = (JsonObject)JsonSerializer.SerializeToNode(data.Settings.Company, Options)!;
            var kept = new JsonObject();
            foreach (var field in BookCollections.CompanyFields)
            {
                if (company[field] is { } value)
                    kept[field] = value.DeepClone();
            }
            records[BookCollections.CompanyKey] = kept;
            return records;
        }

        if (collection.IsSingle)
        {
            if (collection.Single(data) is { } single && JsonSerializer.SerializeToNode(single, collection.ElementType, Options) is JsonObject one)
                records["*"] = one;
            return records;
        }

        if (collection.List(data) is not { } list)
            return records;

        for (var i = 0; i < list.Count; i++)
        {
            if (list[i] is not { } item || JsonSerializer.SerializeToNode(item, collection.ElementType, Options) is not JsonObject json)
                continue;
            records[UniqueKey(records, collection.KeyOf(json), i)] = json;
        }
        return records;
    }

    /// <summary>Each record of the collections chosen, as one line of JSON keyed collection/key, for telling whether a step changed any.</summary>
    public static Dictionary<string, string> Texts(CompanyData data, IEnumerable<BookCollection> collections)
    {
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var collection in collections)
        {
            foreach (var (key, record) in Records(data, collection))
                texts[BookCollections.RecordKey(collection.Name, key)] = record.ToJsonString();
        }
        return texts;
    }

    /// <summary>Where each record of a list sits, keyed the way <see cref="Records"/> keys them.</summary>
    public static Dictionary<string, int> Positions(IList list, BookCollection collection)
    {
        var positions = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i] is not { } item || JsonSerializer.SerializeToNode(item, collection.ElementType, Options) is not JsonObject json)
                continue;
            positions[UniqueKey(positions, collection.KeyOf(json), i)] = i;
        }
        return positions;
    }

    private static string UniqueKey<T>(Dictionary<string, T> taken, string? key, int index)
    {
        var baseKey = string.IsNullOrEmpty(key) ? $"#{index + 1}" : key;
        var unique = baseKey;
        for (var n = 2; taken.ContainsKey(unique); n++)
            unique = $"{baseKey}#{n}";
        return unique;
    }

    /// <summary>A record's JSON with the fields named left out at any depth, for comparing what is left.</summary>
    public static JsonNode? Without(JsonNode? node, IReadOnlyCollection<string> fields)
    {
        switch (node)
        {
            case JsonObject obj:
                var copy = new JsonObject();
                foreach (var (name, value) in obj)
                {
                    if (!fields.Contains(name))
                        copy[name] = Without(value, fields);
                }
                return copy;
            case JsonArray array:
                var items = new JsonArray();
                foreach (var item in array)
                    items.Add(Without(item, fields));
                return items;
            default:
                return node?.DeepClone();
        }
    }

    /// <summary>Whether two values read the same. A field one side leaves out matches an empty or zero value on the other, since a newer app writes fields an older one had no name for.</summary>
    public static bool Same(JsonNode? a, JsonNode? b) =>
        (IsEmpty(a) && IsEmpty(b)) || (a?.ToJsonString() ?? "null") == (b?.ToJsonString() ?? "null");

    private static bool IsEmpty(JsonNode? node) => node switch
    {
        null => true,
        JsonArray array => array.Count == 0,
        JsonObject obj => obj.Count == 0,
        JsonValue value => value.GetValueKind() switch
        {
            JsonValueKind.Null or JsonValueKind.False => true,
            JsonValueKind.String => value.GetValue<string>().Length == 0,
            JsonValueKind.Number => decimal.TryParse(value.ToJsonString(), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var number) && number == 0,
            _ => false
        },
        _ => false
    };

    /// <summary>The names of the fields that read differently in two versions of a record, leaving out the ones named.</summary>
    public static List<string> ChangedFields(JsonObject before, JsonObject after, IReadOnlyCollection<string> ignore)
    {
        var names = before.Select(p => p.Key).Concat(after.Select(p => p.Key)).Distinct().Where(n => !ignore.Contains(n));
        return [.. names.Where(n => !Same(before[n], after[n]))];
    }
}
