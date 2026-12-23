using ArgoBooks.Shared.Mobile.V2;
using Avalonia.Threading;

namespace ArgoBooks.Mobile.UI.ViewModels;

/// <summary>Runs work on the UI thread; tests swap it for one that runs the work at once.</summary>
public static class UiThread
{
    public static Action<Action> Post { get; set; } = action => Dispatcher.UIThread.Post(action);
}

/// <summary>Follows the hub's current company and reports every change on the UI thread, a burst of engine events arriving as one call.</summary>
public sealed class BooksObserver : IDisposable
{
    private readonly Action _changed;
    private readonly Relay _relay;
    private int _queued;
    private bool _disposed;

    /// <summary>Starts watching at once; changed runs on the UI thread after the books, their pending items, their status or the current company change.</summary>
    public BooksObserver(Action changed, IBooksHub? hub = null)
    {
        ArgumentNullException.ThrowIfNull(changed);
        _changed = changed;
        _relay = new Relay(new WeakReference<BooksObserver>(this)) { Hub = hub ?? MobileApp.Hub };
        if (_relay.Hub is { } watched)
            watched.Changed += _relay.OnChanged;
        Follow();
    }

    public IBooksHub? Hub => _relay.Hub;

    /// <summary>The company shown, or null before pairing.</summary>
    public IBooks? Books => _relay.Books;

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _relay.Detach();
    }

    private void Queue()
    {
        if (Interlocked.Exchange(ref _queued, 1) == 0)
            UiThread.Post(Deliver);
    }

    private void Deliver()
    {
        Interlocked.Exchange(ref _queued, 0);
        if (_disposed)
            return;
        Follow();
        _changed();
    }

    private void Follow()
    {
        var current = _relay.Hub?.Current;
        if (ReferenceEquals(current, _relay.Books))
            return;
        if (_relay.Books is { } old)
            old.Changed -= _relay.OnChanged;
        _relay.Books = current;
        if (current is not null)
            current.Changed += _relay.OnChanged;
    }

    // The engine lives as long as the app, so it holds this relay rather than the observer, and a page nobody closed can still be collected.
    private sealed class Relay(WeakReference<BooksObserver> owner)
    {
        public IBooksHub? Hub { get; set; }

        public IBooks? Books { get; set; }

        public void OnChanged(object? sender, EventArgs e)
        {
            if (owner.TryGetTarget(out var observer))
                observer.Queue();
            else
                Detach();
        }

        public void Detach()
        {
            if (Hub is { } hub)
                hub.Changed -= OnChanged;
            if (Books is { } books)
                books.Changed -= OnChanged;
            Hub = null;
            Books = null;
        }
    }
}
