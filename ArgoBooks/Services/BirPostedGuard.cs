using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.Philippines;
using ArgoBooks.Localization;

namespace ArgoBooks.Services;

/// <summary>
/// Reverses any new step that changed or removed a posted invoice or expense of a company whose books are registered with the BIR,
/// other than through a void. Undo and redo are let through, as taking a step back does not change a record posted before it.
/// </summary>
public sealed class BirPostedGuard : IDisposable
{
    private readonly UndoRedoManager _undo;
    private readonly Func<CompanyData?> _company;
    private readonly Action<string> _notify;
    private readonly Action<Exception>? _log;
    private Dictionary<string, string> _baseline = [];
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

    /// <summary>Takes the posted records as they are now as the state to protect.</summary>
    public void Rebaseline() => _baseline = BirVoids.Fingerprints(_company());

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
        if (e.Kind is ChangeKind.Undone or ChangeKind.Redone || !BirPack.IsOn(_company()))
        {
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
