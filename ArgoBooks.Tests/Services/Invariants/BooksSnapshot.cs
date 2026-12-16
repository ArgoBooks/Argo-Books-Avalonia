using System.Reflection;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Tests.Services.Invariants;

/// <summary>
/// Every list in a company, and its settings and id counters, written out as text with the serializer the company
/// file uses, so two states of the books can be compared record by record. A list is compared as a set of
/// records, since a record put back by an undo goes to the end of its list and no report reads the order.
/// </summary>
internal static class BooksSnapshot
{
    private static readonly List<PropertyInfo> Lists = typeof(CompanyData)
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.PropertyType.IsGenericType && p.PropertyType.GetGenericTypeDefinition() == typeof(List<>))
        .OrderBy(p => p.Name, StringComparer.Ordinal)
        .ToList();

    public static SortedDictionary<string, string> Of(CompanyData data)
    {
        var snapshot = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            [nameof(CompanyData.Settings)] = JsonSerializer.Serialize(data.Settings, FileService.JsonOptions),
            [nameof(CompanyData.IdCounters)] = JsonSerializer.Serialize(data.IdCounters, FileService.JsonOptions)
        };
        foreach (var list in Lists)
            snapshot[list.Name] = JsonSerializer.Serialize(list.GetValue(data), list.PropertyType, FileService.JsonOptions);
        return snapshot;
    }

    /// <summary>What differs between two snapshots, naming the list, the record and the fields that are not the same.</summary>
    public static List<string> Differences(IReadOnlyDictionary<string, string> expected, IReadOnlyDictionary<string, string> actual)
    {
        var differences = new List<string>();
        foreach (var (name, before) in expected)
        {
            if (actual.TryGetValue(name, out var after) && after == before)
                continue;
            differences.AddRange(Describe(name, before, after ?? "null"));
        }
        return differences;
    }

    private static IEnumerable<string> Describe(string list, string before, string after)
    {
        using var left = JsonDocument.Parse(before);
        using var right = JsonDocument.Parse(after);
        if (left.RootElement.ValueKind != JsonValueKind.Array || right.RootElement.ValueKind != JsonValueKind.Array)
        {
            foreach (var field in FieldDifferences(left.RootElement, right.RootElement))
                yield return $"{list}: {field}";
            yield break;
        }

        var a = Keyed(left.RootElement);
        var b = Keyed(right.RootElement);
        foreach (var (key, record) in a)
        {
            if (!b.TryGetValue(key, out var other))
            {
                yield return $"{list} {key}: was there before and is missing now";
            }
            else if (record.GetRawText() != other.GetRawText())
            {
                yield return $"{list} {key}: {string.Join("; ", FieldDifferences(record, other))}";
            }
        }
        foreach (var key in b.Keys.Where(k => !a.ContainsKey(k)))
        {
            yield return $"{list} {key}: is there now and was not before";
        }
    }

    private static Dictionary<string, JsonElement> Keyed(JsonElement array)
    {
        var keyed = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        var position = 0;
        foreach (var element in array.EnumerateArray())
        {
            var key = element.ValueKind == JsonValueKind.Object && element.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String
                ? id.GetString()!
                : $"#{element.GetRawText()}";
            while (!keyed.TryAdd(key, element))
                key = $"{key}~{++position}";
        }
        return keyed;
    }

    private static IEnumerable<string> FieldDifferences(JsonElement before, JsonElement after)
    {
        if (before.ValueKind != JsonValueKind.Object || after.ValueKind != JsonValueKind.Object)
        {
            yield return $"{Cut(before.GetRawText())} became {Cut(after.GetRawText())}";
            yield break;
        }

        var fields = before.EnumerateObject().Select(p => p.Name).Union(after.EnumerateObject().Select(p => p.Name));
        foreach (var field in fields)
        {
            var had = before.TryGetProperty(field, out var oldValue) ? oldValue.GetRawText() : "(none)";
            var has = after.TryGetProperty(field, out var newValue) ? newValue.GetRawText() : "(none)";
            if (had != has)
                yield return $"{field} was {Cut(had)}, now {Cut(has)}";
        }
    }

    private static string Cut(string text)
    {
        text = text.Replace("\r", "").Replace("\n", "").Replace("  ", "");
        return text.Length <= 160 ? text : text[..160] + "...";
    }
}
