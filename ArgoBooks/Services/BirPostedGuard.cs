using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.Philippines;
using ArgoBooks.Localization;

namespace ArgoBooks.Services;

/// <summary>Reverses any step that changes or removes a posted BIR invoice or expense other than through a void, and any undo or redo that removes or un-voids a record saved in the file.</summary>
public sealed class BirPostedGuard : IDisposable
{
    private readonly UndoRedoManager _undo;
    private readonly Func<CompanyData?> _company;
    private readonly Action<string> _notify;
    private readonly Action<Exception>? _log;
    private Dictionary<string, string> _baseline = [];
    private Dictionary<string, string> _saved = [];
    private HashSet<string> _savedVoids = [];
    private bool _reverting;

    public BirPostedGuard(UndoRedoManager undo, Func<CompanyData?> company, Action<string> notify, Action<Exception>? log = null)
    {
        _undo = undo;
        _company = company;
        _notify = notify;
        _log = log;
        Rebaseline();
        _undo.ChangeCompleted += OnChangeCompleted;
    }

    public void Dispose() => _undo.ChangeCompleted -= OnChangeCompleted;

    /// <summary>Takes the posted records as they are now as the state to protect, and as the state last saved.</summary>
    public void Rebaseline()
    {
        _baseline = BirVoids.Fingerprints(_company());
        MarkSaved();
    }

    /// <summary>Takes the records as they are now as the ones the file holds, which undo and redo may no longer remove or un-void.</summary>
    public void MarkSaved()
    {
        _saved = BirVoids.Fingerprints(_company());
        _savedVoids = BirVoids.VoidKeys(_company());
    }

    /// <summary>True when the records now lack one the file holds, or a void it holds, other than through a void made since.</summary>
    private bool LosesSaved(Dictionary<string, string> now)
    {
        var data = _company();
        var voids = BirVoids.VoidKeys(data);
        return _savedVoids.Any(v => !voids.Contains(v)) || _saved.Keys.Any(key => !now.ContainsKey(key) && !BirVoids.MayLeave(data, key));
    }

    /// <summary>The keys of posted records the change altered, or removed without a void.</summary>
    private List<string> Broken(Dictionary<string, string> now)
    {
        var data = _company();
        return [.. _baseline.Where(p => now.TryGetValue(p.Key, out var value) ? value != p.Value : !BirVoids.MayLeave(data, p.Key)).Select(p => p.Key)];
    }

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
            // A failure leaves the step in place, so the baseline follows the data to avoid reversing the next step for it.
            _log?.Invoke(ex);
            try { Rebaseline(); } catch (Exception inner) { _log?.Invoke(inner); }
        }
        finally
        {
            _reverting = false;
        }
    }

    private void Check(ChangeCompletedEventArgs e)
    {
        var now = BirVoids.Fingerprints(_company());
        if (!BirVoids.Applies(_company()))
        {
            _baseline = now;
            return;
        }

        if (e.Kind is ChangeKind.Undone or ChangeKind.Redone)
        {
            if (LosesSaved(now) && (e.Kind == ChangeKind.Undone ? _undo.Redo() : _undo.Undo()))
            {
                _undo.Forget(e.Action);
                now = BirVoids.Fingerprints(_company());
                _notify("This step can't be undone, because the record is saved in your BIR books. Void it with a reason instead.".Translate());
            }
            _baseline = now;
            return;
        }

        var broken = Broken(now);
        if (broken.Count == 0 || !_undo.Undo())
        {
            _baseline = now;
            return;
        }

        var reverted = BirVoids.Fingerprints(_company());
        if (broken.All(key => reverted.GetValueOrDefault(key) == now.GetValueOrDefault(key)))
        {
            // The difference came from outside the undo history, so the step stays.
            if (!_undo.Redo())
                _log?.Invoke(new InvalidOperationException("A step was reversed while checking posted BIR records and could not be re-applied."));
            _baseline = now;
            return;
        }

        _undo.Forget(e.Action);
        _baseline = reverted;
        _notify(broken.Any(BirVoids.IsInvoiceKey)
            ? "This invoice is posted in your BIR books, so it can't be changed or deleted. Void it with a reason instead, and issue a new one if you need to.".Translate()
            : "This expense is posted in your BIR books, so it can't be changed or deleted. Void it with a reason instead, and enter it again if you need to.".Translate());
    }
}
