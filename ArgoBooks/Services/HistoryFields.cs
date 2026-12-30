using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Services;

/// <summary>The fields of one kind of record that the version history lists when an edit changes them, each under its edit form's label.</summary>
public sealed class HistoryFields<T>
{
    private readonly Func<T, string>? _currency;
    private readonly List<(string Label, Func<T, string, string> Show)> _fields = [];
    private readonly List<(string Label, Func<T, string, List<HistoryValues.Line>> Read)> _lineLists = [];

    /// <param name="currency">The currency the record's amounts are in. The company's own when left out.</param>
    public HistoryFields(Func<T, string>? currency = null) => _currency = currency;

    /// <summary>A field written by <paramref name="show"/>, which is handed the record's currency.</summary>
    public HistoryFields<T> Field(string label, Func<T, string, string?> show)
    {
        _fields.Add((label, (record, currency) => show(record, currency)?.Trim() ?? string.Empty));
        return this;
    }

    public HistoryFields<T> Text(string label, Func<T, string?> value) => Field(label, (r, _) => value(r));

    public HistoryFields<T> Money(string label, Func<T, decimal> value) => Field(label, (r, c) => HistoryFields.Money(value(r), c));

    public HistoryFields<T> Number(string label, Func<T, decimal?> value) => Field(label, (r, _) => HistoryFields.Number(value(r)));

    /// <summary>A rate held as a percentage, so 8 is written 8%.</summary>
    public HistoryFields<T> Percent(string label, Func<T, decimal> value) => Field(label, (r, _) => HistoryFields.Percent(value(r)));

    public HistoryFields<T> Date(string label, Func<T, DateTime?> value) => Field(label, (r, _) => DateFormatService.Format(value(r)));

    public HistoryFields<T> YesNo(string label, Func<T, bool> value) => Field(label, (r, _) => value(r) ? "Yes" : "No");

    /// <summary>The record's lines, each named by <paramref name="name"/> and compared by the fields of <paramref name="fields"/>, in the record's currency.</summary>
    public HistoryFields<T> Lines<TLine>(string label, Func<T, IEnumerable<TLine>> lines, Func<TLine, string?> name, HistoryFields<TLine> fields)
    {
        _lineLists.Add((label, (record, currency) => lines(record)
            .Select((line, i) => new HistoryValues.Line(i + 1, name(line)?.Trim() ?? string.Empty, fields.Read(line, currency)))
            .ToList()));
        return this;
    }

    /// <summary>The record's fields as they stand, taken before an edit to compare with after it.</summary>
    public HistoryValues Capture(T record)
    {
        var currency = _currency?.Invoke(record) ?? CurrencyService.CurrentCurrencyCode;
        return new HistoryValues(Read(record, currency), [.. _lineLists.Select(l => (l.Label, l.Read(record, currency)))]);
    }

    public Dictionary<string, FieldChange> Changes(HistoryValues before, T after) => before.ChangesTo(Capture(after));

    public Dictionary<string, FieldChange> Changes(T before, T after) => Capture(before).ChangesTo(Capture(after));

    /// <summary>Hands the version history what the edit changed, for the undo step recorded next.</summary>
    public void Note(HistoryValues before, T after) => HistoryFields.Note(Changes(before, after));

    /// <inheritdoc cref="Note(HistoryValues, T)"/>
    public void Note(T before, T after) => HistoryFields.Note(Changes(before, after));

    private List<(string Label, string Value)> Read(T record, string currency) =>
        [.. _fields.Select(f => (f.Label, f.Show(record, currency)))];
}

/// <summary>A record's fields written out as the version history shows them, taken before or after an edit.</summary>
public sealed class HistoryValues
{
    internal sealed record Line(int Number, string Name, List<(string Label, string Value)> Values)
    {
        public string Shown => Name.Length > 0 ? Name : $"line {Number}";

        public bool Same(Line other) => Name == other.Name && Values.SequenceEqual(other.Values);
    }

    private readonly List<(string Label, string Value)> _fields;
    private readonly List<(string Label, List<Line> Lines)> _lineLists;

    internal HistoryValues(List<(string Label, string Value)> fields, List<(string Label, List<Line> Lines)> lineLists)
    {
        _fields = fields;
        _lineLists = lineLists;
    }

    /// <summary>Each field that reads differently in <paramref name="after"/>, under its label, and the lines changed, added or removed.</summary>
    public Dictionary<string, FieldChange> ChangesTo(HistoryValues after)
    {
        var changes = new Dictionary<string, FieldChange>();
        for (var i = 0; i < _fields.Count; i++)
        {
            if (_fields[i].Value != after._fields[i].Value)
                Put(changes, _fields[i].Label, _fields[i].Value, after._fields[i].Value);
        }

        for (var i = 0; i < _lineLists.Count; i++)
            CompareLines(_lineLists[i].Label, _lineLists[i].Lines, after._lineLists[i].Lines, changes);

        return changes;
    }

    private static void CompareLines(string label, List<Line> before, List<Line> after, Dictionary<string, FieldChange> changes)
    {
        var removed = new List<Line>(before);
        var added = new List<Line>();
        foreach (var line in after)
        {
            var same = removed.FindIndex(b => b.Same(line));
            if (same >= 0)
                removed.RemoveAt(same);
            else
                added.Add(line);
        }

        // A line usually keeps its name through an edit, so lines pair up by name first and by order after that.
        var pairs = new List<(Line Before, Line After)>();
        foreach (var line in added.ToList())
        {
            var named = removed.FindIndex(b => b.Name == line.Name);
            if (named < 0) continue;
            pairs.Add((removed[named], line));
            removed.RemoveAt(named);
            added.Remove(line);
        }
        while (removed.Count > 0 && added.Count > 0)
        {
            pairs.Add((removed[0], added[0]));
            removed.RemoveAt(0);
            added.RemoveAt(0);
        }

        foreach (var (old, now) in pairs)
        {
            for (var i = 0; i < old.Values.Count; i++)
            {
                if (old.Values[i].Value != now.Values[i].Value)
                    Put(changes, $"{old.Values[i].Label} ({now.Shown})", old.Values[i].Value, now.Values[i].Value);
            }
        }

        // With no old value the history shows the names alone.
        if (added.Count > 0)
            Put(changes, $"{label} added", null, string.Join(", ", added.Select(l => l.Shown)));
        if (removed.Count > 0)
            Put(changes, $"{label} removed", null, string.Join(", ", removed.Select(l => l.Shown)));
    }

    private static void Put(Dictionary<string, FieldChange> changes, string label, string? oldValue, string newValue)
    {
        var key = label;
        for (var n = 2; changes.ContainsKey(key); n++)
            key = $"{label} {n}";
        changes[key] = new FieldChange { OldValue = oldValue, NewValue = newValue };
    }
}

/// <summary>The fields the version history lists for each kind of record, and the formatting and name lookups they share.</summary>
public static partial class HistoryFields
{
    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    /// <summary>Hands the version history the changes, for the undo step recorded next.</summary>
    public static void Note(Dictionary<string, FieldChange> changes)
    {
        // While recording is off no step follows, and the changes would land on a later, unrelated edit.
        if (changes.Count > 0 && !App.UndoRedoManager.SuppressRecording)
            App.EventLogService?.SetPendingChanges(changes);
    }

    /// <summary>The changes of one step that edits several records, each label led by the record it belongs to.</summary>
    public static Dictionary<string, FieldChange> ForEach(IEnumerable<(string Record, Dictionary<string, FieldChange> Changes)> records)
    {
        var all = new Dictionary<string, FieldChange>();
        foreach (var (record, changes) in records)
        {
            foreach (var (label, change) in changes)
                all[$"{record}, {label}"] = change;
        }
        return all;
    }

    public static string Money(decimal amount, string currency) => CurrencyInfo.FormatAmount(amount, currency);

    public static string Number(decimal? value) => value?.ToString("0.###", CultureInfo.CurrentCulture) ?? string.Empty;

    public static string Percent(decimal value) => Number(value) + "%";

    /// <summary>An enum value as words, such as "On Order" for OnOrder.</summary>
    public static string Words(Enum value)
    {
        var name = value.ToString();
        var words = new System.Text.StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i]) && !char.IsUpper(name[i - 1]))
                words.Append(' ');
            words.Append(name[i]);
        }
        return words.ToString();
    }

    public static string Customer(string? id) => NameOf(id, i => Data?.GetCustomer(i)?.Name);

    public static string Supplier(string? id) => NameOf(id, i => Data?.GetSupplier(i)?.Name);

    public static string Product(string? id) => NameOf(id, i => Data?.GetProduct(i)?.Name);

    public static string Category(string? id) => NameOf(id, i => Data?.GetCategory(i)?.Name);

    public static string Location(string? id) => NameOf(id, i => Data?.GetLocation(i)?.Name);

    public static string Template(string? id) => NameOf(id, i => Data?.GetInvoiceTemplate(i)?.Name);

    public static string RentalItem(string? id) => NameOf(id, i => RentalBookings.ItemName(Data, i));

    public static string TaxCode(string? id) => NameOf(id, i => Data is { } data
        ? new TaxCodeCatalog(data, SalesTaxRulesService.Shared).Resolve(i, DateTime.Today)?.Name
        : null);

    private static string NameOf(string? id, Func<string, string?> find) =>
        string.IsNullOrEmpty(id) ? string.Empty : find(id) ?? id;
}
