using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Services;

/// <summary>Reverses any undoable step that changed a record locked by a filed sales tax return.</summary>
public sealed class FiledPeriodGuard : IDisposable
{
    private readonly UndoRedoManager _undo;
    private readonly Func<CompanyData?> _company;
    private readonly Action<string> _notify;
    private readonly Action<Exception>? _log;
    private Dictionary<string, string> _baseline = [];
    private bool _reverting;

    public FiledPeriodGuard(UndoRedoManager undo, Func<CompanyData?> company, Action<string> notify, Action<Exception>? log = null)
    {
        _log = log;
        _undo = undo;
        _company = company;
        _notify = notify;
        Rebaseline();
        _undo.ChangeCompleted += OnChangeCompleted;
    }

    /// <summary>Stops watching the undo manager.</summary>
    public void Dispose() => _undo.ChangeCompleted -= OnChangeCompleted;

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
            Check(e);
        }
        catch (Exception ex)
        {
            // A failure here leaves the step in place, so the baseline follows the data to avoid reversing the next step for it.
            _log?.Invoke(ex);
            try { _baseline = Current(); } catch (Exception inner) { _log?.Invoke(inner); }
        }
        finally
        {
            _reverting = false;
        }
    }

    private void Check(ChangeCompletedEventArgs e)
    {
        var now = Current();
        if (Same(now, _baseline))
            return;

        // A registration decides which records a filing covers, so changing one moves the fingerprints without touching a filed record.
        if (e.Action is RegistrationChangeAction)
        {
            _baseline = now;
            return;
        }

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
            if (!Reapply(e.Kind))
                _log?.Invoke(new InvalidOperationException("A change to a filed period could not be re-applied after it was checked."));
            _baseline = now;
            return;
        }

        _undo.Forget(e.Action);
        _baseline = reverted;
        var data = _company();
        var filing = now.Where(p => !reverted.TryGetValue(p.Key, out var v) || v != p.Value)
            .Select(p => data?.SalesTaxFilings.FirstOrDefault(f => f.Id == p.Key))
            .Where(f => f != null)
            .OrderByDescending(f => f!.PeriodEnd)
            .FirstOrDefault();
        if (filing != null)
            _notify(FiledPeriodText.GuardMessage(filing));
    }
}

/// <summary>A step that adds, removes or edits a sales tax registration, which decides which records a filing locks while every filed record stays as it was.</summary>
public sealed class RegistrationChangeAction(string description, Action undo, Action redo) : DelegateAction(description, undo, redo);
