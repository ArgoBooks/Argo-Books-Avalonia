using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.Services;

/// <summary>
/// Common interface for undo/redo managers.
/// </summary>
public interface IUndoRedoManager
{
    /// <summary>
    /// Gets whether undo is available.
    /// </summary>
    bool CanUndo { get; }

    /// <summary>
    /// Gets whether redo is available.
    /// </summary>
    bool CanRedo { get; }

    /// <summary>
    /// Gets the description of the next undo action.
    /// </summary>
    string? UndoDescription { get; }

    /// <summary>
    /// Gets the description of the next redo action.
    /// </summary>
    string? RedoDescription { get; }

    /// <summary>
    /// Gets the undo history descriptions.
    /// </summary>
    IEnumerable<string> GetUndoHistory();

    /// <summary>
    /// Gets the redo history descriptions.
    /// </summary>
    IEnumerable<string> GetRedoHistory();

    /// <summary>
    /// Performs undo operation.
    /// </summary>
    void Undo();

    /// <summary>
    /// Performs redo operation.
    /// </summary>
    void Redo();

    /// <summary>
    /// Event raised when the undo/redo state changes.
    /// </summary>
    event EventHandler? StateChanged;
}

/// <summary>
/// Interface for undoable actions.
/// </summary>
public interface IUndoableAction
{
    /// <summary>
    /// Gets the description of the action.
    /// </summary>
    string Description { get; }

    /// <summary>
    /// Undoes the action.
    /// </summary>
    void Undo();

    /// <summary>
    /// Redoes the action.
    /// </summary>
    void Redo();
}

/// <summary>
/// Interface for actions that can be coalesced with subsequent actions of the same kind.
/// When rapid sequential changes occur (e.g., color picker dragging), the undo manager
/// merges them into a single undo entry instead of creating separate entries.
/// </summary>
public interface ICoalescingUndoableAction : IUndoableAction
{
    /// <summary>
    /// Key identifying actions that can be coalesced together.
    /// Actions with the same key within the time window will be merged.
    /// </summary>
    string CoalescingKey { get; }

    /// <summary>
    /// Updates this action's "new state" to match the newer action's state.
    /// The original "old state" is preserved so undo returns to the initial state.
    /// </summary>
    void UpdateToNewState(ICoalescingUndoableAction newerAction);
}

/// <summary>
/// Manages undo and redo operations with history tracking. The company has one instance and the
/// report designer another.
/// </summary>
public class UndoRedoManager : ObservableObject, IUndoRedoManager
{
    private readonly Stack<IUndoableAction> _undoStack = new();
    private readonly Stack<IUndoableAction> _redoStack = new();
    private readonly int _maxHistorySize;

    /// <summary>The newest action when last saved; null for an empty history, <see cref="NoSavedState"/> for none reachable.</summary>
    private IUndoableAction? _savedState;
    private bool _isExecutingUndoRedo;
    private DateTime _lastRecordTime;
    private const int CoalesceThresholdMs = 500;

    /// <summary>
    /// When true, RecordAction calls are ignored. The report designer sets it during a drag or
    /// resize, so property change notifications don't record duplicate entries.
    /// </summary>
    public bool SuppressRecording { get; set; }

    /// <summary>
    /// Event raised when the undo/redo state changes.
    /// </summary>
    public event EventHandler? StateChanged;

    /// <summary>
    /// Event raised when a new action is recorded.
    /// The EventLogService subscribes to this to create audit events automatically.
    /// </summary>
    public event EventHandler<ActionRecordedEventArgs>? ActionRecorded;

    /// <summary>
    /// Event raised after a linear undo is performed (Ctrl+Z).
    /// The EventLogService subscribes to sync the audit trail.
    /// </summary>
    public event EventHandler<ActionRecordedEventArgs>? ActionUndone;

    /// <summary>
    /// Event raised after a linear redo is performed (Ctrl+Y).
    /// The EventLogService subscribes to sync the audit trail.
    /// </summary>
    public event EventHandler<ActionRecordedEventArgs>? ActionRedone;

    /// <summary>
    /// Raised after a step is recorded, coalesced, undone or redone, once the manager is free again so a
    /// handler may call <see cref="Undo"/> or <see cref="Redo"/>.
    /// </summary>
    public event EventHandler<ChangeCompletedEventArgs>? ChangeCompleted;

    /// <summary>
    /// Initializes a new instance of the UndoRedoManager.
    /// </summary>
    /// <param name="maxHistorySize">Maximum number of actions to keep in history.</param>
    public UndoRedoManager(int maxHistorySize = 100)
    {
        _maxHistorySize = maxHistorySize;
    }

    /// <summary>
    /// Gets the number of actions that can be undone.
    /// </summary>
    public int UndoCount => _undoStack.Count;

    /// <summary>
    /// Gets the number of actions that can be redone.
    /// </summary>
    public int RedoCount => _redoStack.Count;

    /// <summary>
    /// Gets whether there are actions that can be undone.
    /// </summary>
    public bool CanUndo => _undoStack.Count > 0;

    /// <summary>
    /// Gets whether there are actions that can be redone.
    /// </summary>
    public bool CanRedo => _redoStack.Count > 0;

    /// <summary>
    /// Gets the description of the next action to undo.
    /// </summary>
    public string? UndoDescription => _undoStack.Count > 0 ? _undoStack.Peek().Description : null;

    /// <summary>
    /// Gets the description of the next action to redo.
    /// </summary>
    public string? RedoDescription => _redoStack.Count > 0 ? _redoStack.Peek().Description : null;

    /// <summary>
    /// Gets whether the current state is the saved state.
    /// </summary>
    public bool IsAtSavedState => (_undoStack.Count == 0 && _savedState == null) ||
                                   (_undoStack.Count > 0 && _undoStack.Peek() == _savedState);

    /// <summary>
    /// Gets whether anything has changed since the last save.
    /// </summary>
    public bool HasUnsavedChanges => !IsAtSavedState;

    /// <summary>
    /// Gets the undo history as a read-only collection.
    /// </summary>
    public IReadOnlyList<IUndoableAction> UndoHistory => _undoStack.ToList();

    /// <summary>
    /// Gets the redo history as a read-only collection.
    /// </summary>
    public IReadOnlyList<IUndoableAction> RedoHistory => _redoStack.ToList();

    /// <summary>
    /// Gets the descriptions of all undo actions.
    /// </summary>
    public List<string> GetUndoDescriptions() => _undoStack.Select(a => a.Description).ToList();

    /// <summary>
    /// Gets the descriptions of all redo actions.
    /// </summary>
    public List<string> GetRedoDescriptions() => _redoStack.Select(a => a.Description).ToList();

    /// <inheritdoc />
    IEnumerable<string> IUndoRedoManager.GetUndoHistory() => GetUndoDescriptions();

    /// <inheritdoc />
    IEnumerable<string> IUndoRedoManager.GetRedoHistory() => GetRedoDescriptions();

    /// <inheritdoc />
    void IUndoRedoManager.Undo() => Undo();

    /// <inheritdoc />
    void IUndoRedoManager.Redo() => Redo();

    /// <summary>
    /// Records an action for undo/redo.
    /// Also emits the <see cref="ActionRecorded"/> event so the EventLogService
    /// can create an audit trail entry automatically.
    /// </summary>
    /// <param name="action">The action to record.</param>
    public void RecordAction(IUndoableAction action)
    {
        if (_isExecutingUndoRedo || SuppressRecording)
            return;

        var now = DateTime.UtcNow;

        // Coalesce with the most recent action if it's the same kind of operation
        // within a short time window. This prevents flooding the undo stack when
        // using color pickers or other rapid-change controls.
        if (action is ICoalescingUndoableAction newCoalescing &&
            _undoStack.Count > 0 &&
            _undoStack.Peek() is ICoalescingUndoableAction topCoalescing &&
            newCoalescing.CoalescingKey == topCoalescing.CoalescingKey &&
            (now - _lastRecordTime).TotalMilliseconds < CoalesceThresholdMs)
        {
            topCoalescing.UpdateToNewState(newCoalescing);
            // The saved action now holds a newer state, so no action is the saved one any more.
            if (ReferenceEquals(topCoalescing, _savedState))
                _savedState = NoSavedState.Instance;
            _lastRecordTime = now;
            _redoStack.Clear();
            OnStateChanged();
            ChangeCompleted?.Invoke(this, new ChangeCompletedEventArgs(topCoalescing, ChangeKind.Coalesced));
            return;
        }

        _undoStack.Push(action);
        _lastRecordTime = now;
        _redoStack.Clear();

        if (_undoStack.Count > _maxHistorySize)
            TrimOldest();

        // Notify the EventLogService to create an audit event
        ActionRecorded?.Invoke(this, new ActionRecordedEventArgs(action));

        OnStateChanged();
        ChangeCompleted?.Invoke(this, new ChangeCompletedEventArgs(action, ChangeKind.Recorded));
    }

    /// <summary>
    /// Undoes the last action.
    /// </summary>
    /// <returns>True if an action was undone.</returns>
    public bool Undo()
    {
        if (!CanUndo || _isExecutingUndoRedo)
            return false;

        IUndoableAction? done = null;
        _isExecutingUndoRedo = true;
        try
        {
            var action = _undoStack.Pop();
            if (action is IGuardedUndoableAction guarded)
            {
                if (!guarded.TryUndo())
                {
                    DropRefusedUndo(action);
                    return false;
                }
            }
            else
            {
                action.Undo();
            }
            _redoStack.Push(action);
            OnStateChanged();
            ActionUndone?.Invoke(this, new ActionRecordedEventArgs(action));
            done = action;
        }
        finally
        {
            _isExecutingUndoRedo = false;
        }
        ChangeCompleted?.Invoke(this, new ChangeCompletedEventArgs(done!, ChangeKind.Undone));
        return true;
    }

    /// <summary>
    /// Redoes the last undone action.
    /// </summary>
    /// <returns>True if an action was redone.</returns>
    public bool Redo()
    {
        if (!CanRedo || _isExecutingUndoRedo)
            return false;

        IUndoableAction? done = null;
        _isExecutingUndoRedo = true;
        try
        {
            var action = _redoStack.Pop();
            if (action is IGuardedUndoableAction guarded)
            {
                if (!guarded.TryRedo())
                {
                    DropRefusedRedo();
                    return false;
                }
            }
            else
            {
                action.Redo();
            }
            _undoStack.Push(action);
            OnStateChanged();
            ActionRedone?.Invoke(this, new ActionRecordedEventArgs(action));
            done = action;
        }
        finally
        {
            _isExecutingUndoRedo = false;
        }
        ChangeCompleted?.Invoke(this, new ChangeCompletedEventArgs(done!, ChangeKind.Redone));
        return true;
    }

    /// <summary>
    /// Forgets a step that turned out to be no longer possible. It changed nothing, so it leaves
    /// both stacks and no "Undo:" entry is logged for it. Left on a stack, it would be moved to
    /// the other one and reported as done.
    /// </summary>
    private void DropRefusedUndo(IUndoableAction action)
    {
        // The step stays done: if the save included it the stack is still the saved company, and if not its change sits unsaved above every earlier point.
        if (ReferenceEquals(_savedState, action))
            _savedState = SavePoint;
        else if (_savedState == null || !_redoStack.Contains(_savedState))
            _savedState = NoSavedState.Instance;
        OnStateChanged();
    }

    /// <summary>
    /// As <see cref="DropRefusedUndo"/>, for a redo. The step stays undone, so a save that
    /// included it, or any step after it, can no longer be reached.
    /// </summary>
    private void DropRefusedRedo()
    {
        if (_savedState != null && !_undoStack.Contains(_savedState))
            _savedState = NoSavedState.Instance;
        OnStateChanged();
    }

    /// <summary>
    /// Removes a step that was just reversed so it can't be undone or redone again. Only the top of
    /// either stack can go, and the saved-state rules are those of a refused undo or redo.
    /// </summary>
    public void Forget(IUndoableAction action)
    {
        if (_undoStack.Count > 0 && ReferenceEquals(_undoStack.Peek(), action))
        {
            _undoStack.Pop();
            DropRefusedUndo(action);
        }
        else if (_redoStack.Count > 0 && ReferenceEquals(_redoStack.Peek(), action))
        {
            _redoStack.Pop();
            DropRefusedRedo();
        }
    }

    /// <summary>
    /// The state a save starting now writes: the newest action, or null when there is none.
    /// Pass it to <see cref="MarkSaved(IUndoableAction?)"/> once that save has finished.
    /// </summary>
    public IUndoableAction? SavePoint => _undoStack.Count > 0 ? _undoStack.Peek() : null;

    /// <summary>
    /// Marks the current state as saved.
    /// </summary>
    public void MarkSaved() => MarkSaved(SavePoint);

    /// <summary>
    /// Marks the state captured by <see cref="SavePoint"/> as saved, so an action recorded
    /// while the save was writing still counts as unsaved.
    /// </summary>
    public void MarkSaved(IUndoableAction? savePoint)
    {
        _savedState = savePoint;
        OnStateChanged();
    }

    /// <summary>
    /// Clears all history.
    /// </summary>
    public void Clear()
    {
        _undoStack.Clear();
        _redoStack.Clear();
        _savedState = null;
        OnStateChanged();
    }

    private void TrimOldest()
    {
        // A stack enumerates newest first.
        var kept = _undoStack.Take(_maxHistorySize).Reverse().ToList();
        var trimmed = _undoStack.Skip(_maxHistorySize).ToList();
        _undoStack.Clear();
        foreach (var action in kept)
            _undoStack.Push(action);

        // Undoing everything now stops just after the newest trimmed action; any state before it is gone.
        if (ReferenceEquals(_savedState, trimmed[0]))
            _savedState = null;
        else if (_savedState == null || trimmed.Contains(_savedState))
            _savedState = NoSavedState.Instance;
    }

    private void OnStateChanged()
    {
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        OnPropertyChanged(nameof(UndoCount));
        OnPropertyChanged(nameof(RedoCount));
        OnPropertyChanged(nameof(UndoDescription));
        OnPropertyChanged(nameof(RedoDescription));
        OnPropertyChanged(nameof(IsAtSavedState));
        OnPropertyChanged(nameof(HasUnsavedChanges));
        OnPropertyChanged(nameof(UndoHistory));
        OnPropertyChanged(nameof(RedoHistory));
        StateChanged?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>Stands for a saved state that no undo or redo can get back to.</summary>
internal sealed class NoSavedState : IUndoableAction
{
    public static readonly NoSavedState Instance = new();
    public string Description => string.Empty;
    public void Undo() { }
    public void Redo() { }
}

/// <summary>
/// A generic property change action that supports coalescing rapid changes.
/// </summary>
/// <typeparam name="T">Type of the property value.</typeparam>
public class CoalescingPropertyChangeAction<T>(
    string description,
    string coalescingKey,
    Action<T> setter,
    T oldValue,
    T newValue)
    : ICoalescingUndoableAction
{
    private T _newValue = newValue;

    /// <summary>
    /// Gets the description of the property change.
    /// </summary>
    public string Description { get; } = description;

    /// <summary>
    /// Gets the coalescing key for this action.
    /// </summary>
    public string CoalescingKey { get; } = coalescingKey;

    /// <inheritdoc />
    public void UpdateToNewState(ICoalescingUndoableAction newerAction)
    {
        if (newerAction is CoalescingPropertyChangeAction<T> newer)
            _newValue = newer._newValue;
    }

    /// <summary>
    /// Undoes the property change.
    /// </summary>
    public void Undo() => setter(oldValue);

    /// <summary>
    /// Redoes the property change.
    /// </summary>
    public void Redo() => setter(_newValue);
}

/// <summary>
/// A simple undoable action that uses delegate functions for undo and redo.
/// </summary>
public class DelegateAction : IUndoableAction
{
    private readonly Action _undoAction;
    private readonly Action _redoAction;

    /// <summary>
    /// Gets the description of the action.
    /// </summary>
    public string Description { get; }

    /// <summary>
    /// Initializes a new delegate-based action.
    /// </summary>
    /// <param name="description">Description of the action.</param>
    /// <param name="undoAction">Action to perform on undo.</param>
    /// <param name="redoAction">Action to perform on redo.</param>
    public DelegateAction(string description, Action undoAction, Action redoAction)
    {
        Description = description;
        _undoAction = undoAction;
        _redoAction = redoAction;
    }

    /// <summary>
    /// Undoes the action.
    /// </summary>
    public void Undo() => _undoAction();

    /// <summary>
    /// Redoes the action.
    /// </summary>
    public void Redo() => _redoAction();
}

/// <summary>
/// A step that may no longer be possible by the time it is undone or redone, because something
/// that records no step of its own has happened since: an invoice sent, a rental returned.
/// </summary>
public interface IGuardedUndoableAction : IUndoableAction
{
    /// <summary>Undoes the step, or returns false having changed nothing.</summary>
    bool TryUndo();

    /// <summary>Redoes the step, or returns false having changed nothing.</summary>
    bool TryRedo();
}

/// <summary>A <see cref="DelegateAction"/> whose delegates say whether they ran.</summary>
public class GuardedDelegateAction(string description, Func<bool> undo, Func<bool> redo) : IGuardedUndoableAction
{
    public string Description { get; } = description;

    public bool TryUndo() => undo();

    public bool TryRedo() => redo();

    public void Undo() => undo();

    public void Redo() => redo();
}

/// <summary>How a step reached the undo history.</summary>
public enum ChangeKind { Recorded, Coalesced, Undone, Redone }

/// <summary>A step that was recorded, coalesced, undone or redone.</summary>
public class ChangeCompletedEventArgs(IUndoableAction action, ChangeKind kind) : EventArgs
{
    public IUndoableAction Action { get; } = action;
    public ChangeKind Kind { get; } = kind;
}

/// <summary>
/// Event args for when an action is recorded in the UndoRedoManager.
/// </summary>
public class ActionRecordedEventArgs(IUndoableAction action) : EventArgs
{
    /// <summary>
    /// The action that was recorded.
    /// </summary>
    public IUndoableAction Action { get; } = action;
}
