using ArgoBooks.Shared.Mobile;

namespace ArgoBooks.Mobile.UI.Features.More;

/// <summary>Covers the app with the lock screen on a cold start and when it comes back after the chosen time away, while a company is paired.</summary>
public sealed class AppLock
{
    private readonly PhoneSettings _settings;
    private readonly Func<DateTime> _utcNow;
    private readonly Func<bool> _isPaired;
    private readonly Func<bool> _isLocked;
    private readonly Action _lock;
    private DateTime? _lastBackgroundedUtc;
    private int _suspended;

    public AppLock(PhoneSettings settings, Func<DateTime> utcNow, Func<bool> isPaired, Func<bool> isLocked, Action lockNow)
    {
        _settings = settings;
        _utcNow = utcNow;
        _isPaired = isPaired;
        _isLocked = isLocked;
        _lock = lockNow;
    }

    /// <summary>The lock the app runs with, once Start has been called.</summary>
    public static AppLock? Current { get; private set; }

    /// <summary>Call once when the app starts, after the books are open and before any pairing: it locks a cold start and follows the app going away and coming back.</summary>
    public static void Start()
    {
        if (Current is not null)
            return;
        var appLock = new AppLock(
            PhoneSettings.Current,
            () => MobileApp.Clock.Now.UtcDateTime,
            () => MobileApp.Hub?.Companies.Count > 0,
            () => MobileApp.HasRoot && MobileApp.Navigator.IsLocked,
            () => MobileApp.Navigator.Lock());
        Current = appLock;
        MobileApp.Backgrounded += appLock.Backgrounded;
        MobileApp.Foregrounded += appLock.Foregrounded;
        appLock.LockIfDue();
    }

    // Tests start the app more than once, so the lock lets go of the app's events between them.
    internal static void Stop()
    {
        if (Current is not { } appLock)
            return;
        MobileApp.Backgrounded -= appLock.Backgrounded;
        MobileApp.Foregrounded -= appLock.Foregrounded;
        Current = null;
    }

    private void Backgrounded(object? sender, EventArgs e) => OnBackgrounded();

    private void Foregrounded(object? sender, EventArgs e) => OnForegrounded();

    public void OnBackgrounded()
    {
        if (_suspended == 0 && !_isLocked())
            _lastBackgroundedUtc = _utcNow();
    }

    public void OnForegrounded()
    {
        if (_suspended == 0)
            LockIfDue();
    }

    /// <summary>Shows the lock screen when the rules say so; true when it did.</summary>
    public bool LockIfDue()
    {
        if (_isLocked() || !AppLockPolicy.ShouldLock(_settings.LockEnabled, _isPaired(), _lastBackgroundedUtc, _utcNow(), _settings.LockAfter))
            return false;
        _lock();
        return true;
    }

    /// <summary>Starts a fresh wait after an unlock, so a quick trip away doesn't ask again.</summary>
    public void RecordUnlocked() => _lastBackgroundedUtc = _utcNow();

    /// <summary>Keeps the lock away while the phone's own scanner covers the app, since that sends the app to the background.</summary>
    public IDisposable Suspend()
    {
        Interlocked.Increment(ref _suspended);
        return new Resumer(this);
    }

    /// <summary>Runs work that opens another app's screen, such as the scanner or a file picker, with the lock held off.</summary>
    public static async Task<T> WhileAway<T>(Func<Task<T>> work)
    {
        using (Current?.Suspend())
            return await work();
    }

    private sealed class Resumer(AppLock owner) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0)
                Interlocked.Decrement(ref owner._suspended);
        }
    }
}
