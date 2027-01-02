using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.Franchise;

namespace ArgoBooks.Services;

/// <summary>Runs each franchise change as one step the owner can undo and redo, with the records it touched put back exactly.</summary>
public static class FranchiseSteps
{
    /// <summary>Set by the app to reload the franchise pages after a step, an undo or a redo.</summary>
    public static Action? Refresh { get; set; }

    public static T Run<T>(CompanyData data, string description, Func<CompanyData, T> change)
    {
        var before = FranchiseSnapshot.Take(data);
        T result;
        try
        {
            result = change(data);
        }
        catch
        {
            before.ChangesTo(data).Undo(data);
            throw;
        }

        var made = before.ChangesTo(data);
        if (made.IsEmpty)
            return result;
        data.MarkAsModified();
        App.UndoRedoManager.RecordAction(new DelegateAction(description,
            () => { made.Undo(data); Refresh?.Invoke(); },
            () => { made.Redo(data); Refresh?.Invoke(); }));
        Refresh?.Invoke();
        return result;
    }

    public static void Run(CompanyData data, string description, Action<CompanyData> change) =>
        Run(data, description, d => { change(d); return true; });
}

/// <summary>Puts back any step that changed the records of a month whose report has gone to head office, until the month is opened for a correction.</summary>
public sealed class FranchiseMonthGuard : IDisposable
{
    private readonly UndoRedoManager _undo;
    private readonly Func<CompanyData?> _company;
    private readonly Action<DateTime> _notify;
    private readonly Action<Exception>? _log;
    private Dictionary<DateTime, string> _baseline = [];
    private bool _reverting;

    public FranchiseMonthGuard(UndoRedoManager undo, Func<CompanyData?> company, Action<DateTime> notify, Action<Exception>? log = null)
    {
        _undo = undo;
        _company = company;
        _notify = notify;
        _log = log;
        Rebaseline();
        _undo.ChangeCompleted += OnChangeCompleted;
    }

    public void Dispose() => _undo.ChangeCompleted -= OnChangeCompleted;

    public void Rebaseline() => _baseline = Current();

    private Dictionary<DateTime, string> Current() =>
        FranchiseRelease.Ready && _company() is { } data ? FranchiseLocationBooks.LockedFingerprints(data) : [];

    private void OnChangeCompleted(object? sender, ChangeCompletedEventArgs e)
    {
        if (_reverting)
            return;
        _reverting = true;
        try
        {
            var now = Current();
            // A step that sends, reopens or corrects a month changes which months are locked, which is allowed.
            if (!now.Keys.OrderBy(k => k).SequenceEqual(_baseline.Keys.OrderBy(k => k)))
            {
                _baseline = now;
                return;
            }
            var changed = now.Where(p => _baseline[p.Key] != p.Value).Select(p => p.Key).OrderBy(m => m).ToList();
            if (changed.Count == 0)
                return;
            if (!(e.Kind == ChangeKind.Undone ? _undo.Redo() : _undo.Undo()))
            {
                _baseline = now;
                return;
            }
            _undo.Forget(e.Action);
            _baseline = Current();
            _notify(changed[0]);
        }
        catch (Exception ex)
        {
            _log?.Invoke(ex);
            try { _baseline = Current(); } catch (Exception inner) { _log?.Invoke(inner); }
        }
        finally
        {
            _reverting = false;
        }
    }
}
