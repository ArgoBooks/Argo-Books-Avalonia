using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.Accountant;
using ArgoBooks.Localization;

namespace ArgoBooks.Services;

/// <summary>On the client's side, reverses any undoable step that changed or removed a record the copy out with the accountant locks.</summary>
public sealed class AccountantLockGuard : IDisposable
{
    private readonly UndoRedoManager _undo;
    private readonly Func<CompanyData?> _company;
    private readonly Action<string> _notify;
    private readonly Action<Exception>? _log;
    private Dictionary<string, string> _baseline = [];
    private string? _copyId;
    private bool _reverting;

    public AccountantLockGuard(UndoRedoManager undo, Func<CompanyData?> company, Action<string> notify, Action<Exception>? log = null)
    {
        _undo = undo;
        _company = company;
        _notify = notify;
        _log = log;
        Rebaseline();
        _undo.ChangeCompleted += OnChangeCompleted;
    }

    public void Dispose() => _undo.ChangeCompleted -= OnChangeCompleted;

    /// <summary>Takes the locked records as they are now as the state to protect.</summary>
    public void Rebaseline()
    {
        var data = _company();
        _copyId = AccountantLock.CopyOut(data)?.CopyId;
        _baseline = data != null ? AccountantLock.Fingerprints(data) : [];
    }

    private Dictionary<string, string> Current() => _company() is { } data ? AccountantLock.Fingerprints(data) : [];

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
            try { Rebaseline(); } catch (Exception inner) { _log?.Invoke(inner); }
        }
        finally
        {
            _reverting = false;
        }
    }

    private void Check(ChangeCompletedEventArgs e)
    {
        var copy = AccountantLock.CopyOut(_company());
        if (copy == null || copy.CopyId != _copyId)
        {
            Rebaseline();
            return;
        }

        var now = Current();
        if (Same(now, _baseline) || !Reverse(e.Kind))
        {
            _baseline = now;
            return;
        }

        var reverted = Current();
        if (Same(reverted, now))
        {
            // The difference came from outside the undo history, so the step stays.
            if (!Reapply(e.Kind))
                _log?.Invoke(new InvalidOperationException("A change to a record with the accountant could not be re-applied after it was checked."));
            _baseline = now;
            return;
        }

        _undo.Forget(e.Action);
        _baseline = reverted;
        _notify(Message(copy));
    }

    /// <summary>What the client is told when a record the accountant has cannot change.</summary>
    public static string Message(Core.Models.OutstandingCopy copy) =>
        "{0} has your books up to {1}. You can change this record when they come back, or ask {0} to change it."
            .TranslateFormat(copy.Accountant.Name, DateFormatService.Format(copy.DividingDate));
}

/// <summary>In an accountant's copy, reverses any undoable step a copy does not allow: a record after the dividing date, one the client keeps, a deletion of a shared record, or anything once the changes are sent back.</summary>
public sealed class AccountantCopyGuard : IDisposable
{
    private readonly UndoRedoManager _undo;
    private readonly Func<CompanyData?> _company;
    private readonly Func<AccountantCopySession?> _session;
    private readonly Action<string> _notify;
    private readonly Action<Exception>? _log;
    private Dictionary<string, string> _baseline = [];
    private bool _reverting;

    public AccountantCopyGuard(UndoRedoManager undo, Func<CompanyData?> company, Func<AccountantCopySession?> session,
        Action<string> notify, Action<Exception>? log = null)
    {
        _undo = undo;
        _company = company;
        _session = session;
        _notify = notify;
        _log = log;
        Rebaseline();
        _undo.ChangeCompleted += OnChangeCompleted;
    }

    public void Dispose() => _undo.ChangeCompleted -= OnChangeCompleted;

    /// <summary>Takes the copy's records as they are now as the state each step is checked against.</summary>
    public void Rebaseline() => _baseline = Current();

    private Dictionary<string, string> Current() =>
        _session() != null && _company() is { } data ? BooksSnapshot.Texts(data, BookCollections.All) : [];

    private bool Reverse(ChangeKind kind) => kind == ChangeKind.Undone ? _undo.Redo() : _undo.Undo();

    private bool Reapply(ChangeKind kind) => kind == ChangeKind.Undone ? _undo.Undo() : _undo.Redo();

    private void OnChangeCompleted(object? sender, ChangeCompletedEventArgs e)
    {
        if (_reverting || _session() == null)
            return;
        _reverting = true;
        try
        {
            Check(e);
        }
        catch (Exception ex)
        {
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
        var session = _session()!;
        var now = Current();
        var violation = FirstViolation(session, _baseline, now);
        if (violation == CopyViolation.None || !Reverse(e.Kind))
        {
            _baseline = now;
            return;
        }

        var reverted = Current();
        if (FirstViolation(session, reverted, now) == CopyViolation.None)
        {
            // The difference came from outside the undo history, so the step stays.
            if (!Reapply(e.Kind))
                _log?.Invoke(new InvalidOperationException("A change in an accountant's copy could not be re-applied after it was checked."));
            _baseline = now;
            return;
        }

        _undo.Forget(e.Action);
        _baseline = reverted;
        _notify(Message(violation, session.DividingDate));
    }

    // The first change between two moments that the copy does not allow, or None.
    private static CopyViolation FirstViolation(AccountantCopySession session, Dictionary<string, string> before, Dictionary<string, string> after)
    {
        foreach (var key in before.Keys.Union(after.Keys))
        {
            before.TryGetValue(key, out var was);
            after.TryGetValue(key, out var now);
            if (was == now)
                continue;
            var kind = was == null ? StepKind.Added : now == null ? StepKind.Removed : StepKind.Changed;
            var (collection, _) = BookCollections.SplitKey(key);
            var violation = session.Check(collection, kind, Parse(was), Parse(now));
            if (violation != CopyViolation.None && !(kind == StepKind.Changed && OnlyWorkedOutFieldsDiffer(collection, was!, now!)))
                return violation;
        }
        return CopyViolation.None;
    }

    // An edit elsewhere can move a total worked out from other records, such as an invoice's balance after a payment, which is not a change to that record.
    private static bool OnlyWorkedOutFieldsDiffer(string collection, string was, string now) =>
        BookCollections.Find(collection) is { } book && Parse(was) is { } before && Parse(now) is { } after
        && BooksSnapshot.ChangedFields(before, after, book.Derived).Count == 0;

    private static JsonObject? Parse(string? json) => json == null ? null : JsonNode.Parse(json) as JsonObject;

    /// <summary>What the accountant is told when a step is put back.</summary>
    public static string Message(CopyViolation violation, DateTime dividingDate) => violation switch
    {
        CopyViolation.AfterDividingDate => "That change was put back. In this copy you can change records dated up to {0}."
            .TranslateFormat(DateFormatService.Format(dividingDate)),
        CopyViolation.CannotRemove => "That change was put back. Customers, suppliers, products and categories can be changed in a copy but not deleted.".Translate(),
        CopyViolation.SentBack => "That change was put back. Your changes have been sent back, so this copy is read only.".Translate(),
        _ => "That change was put back. Pay runs, employees, stock and the lines of sent invoices stay as the client has them.".Translate()
    };
}
