using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Franchise;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Franchise;

/// <summary>The records a franchise step can touch, as they stood before it, so the step's own changes can be found afterwards.</summary>
public sealed class FranchiseSnapshot
{
    private static readonly IReadOnlyList<ITrackedList> Lists =
    [
        new TrackedList<Invoice>(d => d.Invoices, r => r.Id),
        new TrackedList<Revenue>(d => d.Revenues, r => r.Id),
        new TrackedList<Payment>(d => d.Payments, r => r.Id),
        new TrackedList<Expense>(d => d.Expenses, r => r.Id),
        new TrackedList<Customer>(d => d.Customers, r => r.Id),
        new TrackedList<Supplier>(d => d.Suppliers, r => r.Id),
        new TrackedList<Category>(d => d.Categories, r => r.Id),
        new TrackedList<Product>(d => d.Products, r => r.Id)
    ];

    private readonly List<List<(string Id, string Json)>> _records;
    private readonly string? _books;
    private readonly string? _link;

    private FranchiseSnapshot(CompanyData data)
    {
        _records = Lists.Select(l => l.Capture(data)).ToList();
        _books = data.Franchise == null ? null : Json(data.Franchise);
        _link = data.Settings.Company.Franchise == null ? null : Json(data.Settings.Company.Franchise);
    }

    public static FranchiseSnapshot Take(CompanyData data) => new(data);

    /// <summary>What changed between this snapshot and the books as they are now, record by record.</summary>
    public FranchiseChange ChangesTo(CompanyData data)
    {
        var after = Take(data);
        var lists = Lists.Select((list, i) => list.Compare(_records[i], after._records[i])).ToList();
        return new FranchiseChange(lists, _books, after._books, _link, after._link);
    }

    internal static string Json<T>(T value) => JsonSerializer.Serialize(value, FileService.JsonOptions);

    internal static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, FileService.JsonOptions)!;
}

/// <summary>Exactly the records a franchise step added, removed or changed, so undo and redo touch only those and leave alone anything added since, such as a sale a till or phone sync brought in.</summary>
public sealed class FranchiseChange
{
    private readonly List<IListChange> _lists;
    private readonly string? _booksBefore, _booksAfter, _linkBefore, _linkAfter;

    internal FranchiseChange(List<IListChange> lists, string? booksBefore, string? booksAfter, string? linkBefore, string? linkAfter)
    {
        _lists = lists;
        _booksBefore = booksBefore;
        _booksAfter = booksAfter;
        _linkBefore = linkBefore;
        _linkAfter = linkAfter;
    }

    public bool IsEmpty => _lists.All(l => l.IsEmpty) && _booksBefore == _booksAfter && _linkBefore == _linkAfter;

    public void Undo(CompanyData data) => Apply(data, backwards: true);

    public void Redo(CompanyData data) => Apply(data, backwards: false);

    private void Apply(CompanyData data, bool backwards)
    {
        foreach (var list in _lists)
            list.Apply(data, backwards);
        var books = backwards ? _booksBefore : _booksAfter;
        var link = backwards ? _linkBefore : _linkAfter;
        if (_booksBefore != _booksAfter)
        {
            // Transfers already looked at stay remembered through undo, so undoing a step never downloads them again.
            var handled = data.Franchise?.HandledTransfers;
            data.Franchise = books == null ? null : FranchiseSnapshot.Read<FranchiseBooks>(books);
            if (data.Franchise != null && handled != null)
                data.Franchise.HandledTransfers = handled;
        }
        if (_linkBefore != _linkAfter)
            data.Settings.Company.Franchise = link == null ? null : FranchiseSnapshot.Read<FranchiseLink>(link);
        data.InvalidateLookupCaches();
        data.MarkAsModified();
    }
}

internal interface ITrackedList
{
    List<(string Id, string Json)> Capture(CompanyData data);

    IListChange Compare(List<(string Id, string Json)> before, List<(string Id, string Json)> after);
}

internal interface IListChange
{
    bool IsEmpty { get; }

    void Apply(CompanyData data, bool backwards);
}

internal sealed class TrackedList<T>(Func<CompanyData, List<T>> list, Func<T, string> id) : ITrackedList
{
    public List<(string Id, string Json)> Capture(CompanyData data) => list(data).Select(r => (id(r), FranchiseSnapshot.Json(r))).ToList();

    public IListChange Compare(List<(string Id, string Json)> before, List<(string Id, string Json)> after)
    {
        var was = before.Select((r, i) => (r.Id, r.Json, Index: i)).GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First());
        var now = after.Select((r, i) => (r.Id, r.Json, Index: i)).GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First());
        return new Change(list, id,
            now.Values.Where(r => !was.ContainsKey(r.Id)).Select(r => (r.Id, r.Json, r.Index)).ToList(),
            was.Values.Where(r => !now.ContainsKey(r.Id)).Select(r => (r.Id, r.Json, r.Index)).ToList(),
            now.Values.Where(r => was.TryGetValue(r.Id, out var old) && old.Json != r.Json).Select(r => (r.Id, was[r.Id].Json, r.Json)).ToList());
    }

    private sealed class Change(Func<CompanyData, List<T>> listOf, Func<T, string> keyOf, List<(string Id, string Json, int Index)> added,
        List<(string Id, string Json, int Index)> removed, List<(string Id, string Before, string After)> changed) : IListChange
    {
        public bool IsEmpty => added.Count == 0 && removed.Count == 0 && changed.Count == 0;

        public void Apply(CompanyData data, bool backwards)
        {
            var records = listOf(data);
            var (take, put) = backwards ? (added, removed) : (removed, added);
            var gone = take.Select(r => r.Id).ToHashSet();
            records.RemoveAll(r => gone.Contains(keyOf(r)));
            foreach (var (recordId, before, after) in changed)
            {
                var index = records.FindIndex(r => keyOf(r) == recordId);
                if (index >= 0)
                    records[index] = FranchiseSnapshot.Read<T>(backwards ? before : after);
            }
            foreach (var (recordId, json, index) in put.OrderBy(r => r.Index))
            {
                if (records.Any(r => keyOf(r) == recordId))
                    continue;
                records.Insert(Math.Min(index, records.Count), FranchiseSnapshot.Read<T>(json));
            }
        }
    }
}
