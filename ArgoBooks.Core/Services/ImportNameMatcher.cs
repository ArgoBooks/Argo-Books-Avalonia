using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;

namespace ArgoBooks.Core.Services;

/// <summary>Finds the customer, supplier or employee an imported row stands for by its name, as exports from other software carry no Argo Books ids.</summary>
internal sealed class ImportNameMatcher
{
    private readonly Dictionary<SpreadsheetSheetType, Dictionary<string, List<string>>> _idsByName = [];
    private readonly Dictionary<SpreadsheetSheetType, Dictionary<string, int>> _rowsByName = [];
    private readonly Dictionary<SpreadsheetSheetType, Dictionary<string, string>> _matchedIds = [];

    /// <summary>Takes the names the company's records have before the import adds any.</summary>
    public ImportNameMatcher(CompanyData data)
    {
        Index(SpreadsheetSheetType.Customers, data.Customers.Select(c => (c.Id, c.Name)));
        Index(SpreadsheetSheetType.Suppliers, data.Suppliers.Select(s => (s.Id, s.Name)));
        Index(SpreadsheetSheetType.Employees, data.Employees.Select(e => (e.Id, e.Name)));
    }

    /// <summary>True for the record types matched by name.</summary>
    public static bool Covers(SpreadsheetSheetType type) =>
        type is SpreadsheetSheetType.Customers or SpreadsheetSheetType.Suppliers or SpreadsheetSheetType.Employees;

    /// <summary>Counts one row of the import under its name. Every row is counted before any is matched.</summary>
    public void CountRow(SpreadsheetSheetType type, string? name)
    {
        var key = Normalize(name);
        if (key.Length > 0 && _rowsByName.TryGetValue(type, out var rows))
            rows[key] = rows.GetValueOrDefault(key) + 1;
    }

    /// <summary>The record with the row's id, else the one record that had the row's name before the import, when no other row has that name.</summary>
    public T? Existing<T>(IEnumerable<T> records, SpreadsheetSheetType type, string? rowId, string? name) where T : class, IRecord
    {
        if (!string.IsNullOrWhiteSpace(rowId) && records.FirstOrDefault(r => r.Id == rowId) is { } byId)
            return byId;

        // Two records or two rows with one name could be two people, so neither is matched on a guess.
        var key = Normalize(name);
        if (key.Length == 0
            || !_idsByName.TryGetValue(type, out var byName)
            || !byName.TryGetValue(key, out var ids) || ids.Count != 1
            || _rowsByName[type].GetValueOrDefault(key) > 1
            || records.FirstOrDefault(r => r.Id == ids[0]) is not { } matched)
            return null;

        // Other sheets of the import may refer to the row by its own id.
        if (!string.IsNullOrWhiteSpace(rowId))
            _matchedIds[type][rowId] = matched.Id;
        return matched;
    }

    /// <summary>The id of the record a row was matched to by name, when the reference is that row's own id; otherwise null.</summary>
    public string? Resolve(SpreadsheetSheetType type, string? reference) =>
        reference != null && _matchedIds.TryGetValue(type, out var ids) && ids.TryGetValue(reference, out var id) ? id : null;

    /// <summary>A name as it is compared: trimmed, in lower case, with each run of spaces as one.</summary>
    private static string Normalize(string? name) =>
        string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

    private void Index(SpreadsheetSheetType type, IEnumerable<(string Id, string Name)> records)
    {
        var byName = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var (id, name) in records)
        {
            var key = Normalize(name);
            if (key.Length == 0)
                continue;
            if (!byName.TryGetValue(key, out var ids))
                byName[key] = ids = [];
            ids.Add(id);
        }

        _idsByName[type] = byName;
        _rowsByName[type] = new Dictionary<string, int>(StringComparer.Ordinal);
        _matchedIds[type] = new Dictionary<string, string>(StringComparer.Ordinal);
    }
}
