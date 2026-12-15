using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Services;

/// <summary>
/// Reverses any undoable step that changed a record locked by a filed sales tax return, so the filed
/// period can only change once the owner unlocks it.
/// </summary>
public sealed class FiledPeriodGuard
{
    private readonly UndoRedoManager _undo;
    private readonly Func<CompanyData?> _company;
    private readonly Action<string> _notify;
    private Dictionary<string, string> _baseline = [];
    private bool _reverting;

    public FiledPeriodGuard(UndoRedoManager undo, Func<CompanyData?> company, Action<string> notify)
    {
        _undo = undo;
        _company = company;
        _notify = notify;
        Rebaseline();
        _undo.ChangeCompleted += OnChangeCompleted;
    }

    /// <summary>Takes the locked records as they are now as the state to protect.</summary>
    public void Rebaseline() => _baseline = Current();

    private Dictionary<string, string> Current() =>
        _company() is { } data ? FiledPeriodLock.Fingerprints(data) : [];

    private static bool Same(Dictionary<string, string> a, Dictionary<string, string> b) =>
        a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out var v) && v == p.Value);

    private bool Reverse(ChangeKind kind) => kind == ChangeKind.Undone ? _undo.Redo() : _undo.Undo();

    private bool Reapply(ChangeKind kind) => kind == ChangeKind.Undone ? _undo.Undo() : _undo.Redo();

    private void OnChangeCompleted(object? sender, ChangeCompletedEventArgs e)
    {
        if (_reverting)
            return;
        _reverting = true;
        try
        {
            var now = Current();
            if (Same(now, _baseline))
                return;

            // A different set of filings means the step filed, unfiled, locked or unlocked a return, which is allowed.
            if (!now.Keys.OrderBy(k => k).SequenceEqual(_baseline.Keys.OrderBy(k => k)))
            {
                _baseline = now;
                return;
            }

            if (!Reverse(e.Kind))
            {
                _baseline = now;
                return;
            }

            var reverted = Current();
            if (Same(reverted, now))
            {
                // The difference came from outside the undo history, so the step stays.
                Reapply(e.Kind);
                _baseline = now;
                return;
            }

            _undo.Forget(e.Action);
            _baseline = reverted;
            var data = _company();
            var filing = now.Where(p => !reverted.TryGetValue(p.Key, out var v) || v != p.Value)
                .Select(p => data?.SalesTaxFilings.FirstOrDefault(f => f.Id == p.Key))
                .FirstOrDefault(f => f != null);
            if (filing != null)
                _notify(FiledPeriodText.GuardMessage(filing));
        }
        finally
        {
            _reverting = false;
        }
    }
}
