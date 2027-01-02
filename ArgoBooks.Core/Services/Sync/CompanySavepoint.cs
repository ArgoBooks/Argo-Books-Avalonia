using System.Collections;
using System.Reflection;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Tracking;

namespace ArgoBooks.Core.Services.Sync;

/// <summary>The company as it was before a phone item was booked, so a booking that fails part way is taken back out whole.</summary>
internal sealed class CompanySavepoint
{
    private static readonly PropertyInfo[] ListProperties = typeof(CompanyData)
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.GetIndexParameters().Length == 0 && typeof(IList).IsAssignableFrom(p.PropertyType)
                    && p.Name is not (nameof(CompanyData.PendingConversions) or nameof(CompanyData.IngestedScanUids)))
        .ToArray();

    private readonly CompanyData _data;
    private readonly IdCounters _counters;
    private readonly List<(IList List, int Count)> _counts;
    private readonly List<PendingConversion> _pending;
    private readonly List<string> _scanUids;
    private readonly List<Action> _undo = [];

    public CompanySavepoint(CompanyData data)
    {
        _data = data;
        _counters = data.IdCounters.Clone();
        _counts = ListProperties
            .Select(p => p.GetValue(data) as IList)
            .Where(list => list != null)
            .Select(list => (list!, list!.Count))
            .ToList();
        _pending = data.PendingConversions.ToList();
        _scanUids = data.IngestedScanUids.ToList();
    }

    /// <summary>Registers how to put back a change made to a record that was already in the books.</summary>
    public void OnRollback(Action undo) => _undo.Add(undo);

    public void Rollback()
    {
        foreach (var (list, count) in _counts)
        {
            while (list.Count > count)
                list.RemoveAt(list.Count - 1);
        }

        var touched = _data.PendingConversions.Select(p => p.Key).Concat(_pending.Select(p => p.Key)).ToHashSet();
        _data.PendingConversions.Clear();
        _data.PendingConversions.AddRange(_pending);
        UsdConversion.Mirror(_data, touched);

        _data.IngestedScanUids = _scanUids;
        _data.IdCounters.CopyFrom(_counters);
        _data.InvalidateLookupCaches();

        // These run after the added records are gone, so totals worked out again no longer count them.
        for (var i = _undo.Count - 1; i >= 0; i--)
            _undo[i]();
    }
}
