using ArgoBooks.Mobile.iOS.Services;
using ArgoBooks.Shared.Mobile.V2;
using BackgroundTasks;
using Foundation;
using UIKit;

namespace ArgoBooks.Mobile.iOS.Background;

/// <summary>Sends items saved on the phone once there is a connection, within the time iOS gives an app that is not on screen.</summary>
public sealed class SendScheduler(BooksHub hub)
{
    public const string RefreshTask = "com.argorobots.argobooks.send";
    public const string LongTask = "com.argorobots.argobooks.send-long";

    // iOS ends a quick refresh after about 30 seconds and a background finish after about the same, so each run stops a little before.
    private static readonly TimeSpan ShortRun = TimeSpan.FromSeconds(25);
    private static readonly TimeSpan LongRun = TimeSpan.FromMinutes(8);

    private readonly HashSet<IBooks> _watched = [];
    private readonly object _gate = new();
    private int _sendingNow;

    /// <summary>Tells iOS which code runs each background task; it must happen before the app finishes launching.</summary>
    public void Register()
    {
        BGTaskScheduler.Shared.Register(RefreshTask, null, task => Run(task, ShortRun));
        BGTaskScheduler.Shared.Register(LongTask, null, task => Run(task, LongRun));
    }

    public void Start()
    {
        hub.Changed += (_, _) => WatchCompanies();
        WatchCompanies();
    }

    /// <summary>Called when the app leaves the screen: it keeps sending for the half minute iOS allows, then leaves the rest to a background task.</summary>
    public void OnAppHidden()
    {
        if (!AnythingWaiting(requireTrouble: false))
            return;
        Schedule();
        FinishInBackground();
    }

    private void WatchCompanies()
    {
        lock (_gate)
        {
            foreach (var books in hub.Companies)
            {
                if (_watched.Add(books))
                    books.Changed += OnBooksChanged;
            }
        }
        OnBooksChanged(null, EventArgs.Empty);
    }

    // Items saved while offline, or whose sending ran into trouble, go to a background task, which waits for a connection.
    private void OnBooksChanged(object? sender, EventArgs e)
    {
        if (AnythingWaiting(requireTrouble: IosApp.IsInFront))
            Schedule();
    }

    private bool AnythingWaiting(bool requireTrouble) =>
        hub.Companies.Any(books =>
            books.Pending.Any(p => p.State is PendingState.Ready or PendingState.Sending && !p.WaitingForComputerUpdate)
            && (!requireTrouble || !books.Status.Online || books.Status.Problem is not null));

    private static void Schedule()
    {
        try
        {
            var refresh = new BGAppRefreshTaskRequest(RefreshTask) { EarliestBeginDate = NSDate.FromTimeIntervalSinceNow(15 * 60) };
            if (!BGTaskScheduler.Shared.Submit(refresh, out var refreshError))
                Log.Warn($"Background sending could not be queued: {refreshError?.LocalizedDescription}");
            var longer = new BGProcessingTaskRequest(LongTask) { RequiresNetworkConnectivity = true, RequiresExternalPower = false };
            if (!BGTaskScheduler.Shared.Submit(longer, out var longError))
                Log.Warn($"Background sending could not be queued: {longError?.LocalizedDescription}");
        }
        catch (Exception ex)
        {
            Log.Warn($"Background sending could not be queued: {ex.Message}");
        }
    }

    private void FinishInBackground()
    {
        if (Interlocked.Exchange(ref _sendingNow, 1) == 1)
            return;
        var cancel = new CancellationTokenSource(ShortRun);
        nint id = 0;
        id = UIApplication.SharedApplication.BeginBackgroundTask("argo-send", () =>
        {
            cancel.Cancel();
            UIApplication.SharedApplication.EndBackgroundTask(id);
        });
        Task.Run(async () =>
        {
            try
            {
                await SendAsync(cancel.Token);
            }
            finally
            {
                Interlocked.Exchange(ref _sendingNow, 0);
                cancel.Dispose();
                MainThread.Run(() => UIApplication.SharedApplication.EndBackgroundTask(id));
            }
        });
    }

    private void Run(BGTask task, TimeSpan limit)
    {
        var cancel = new CancellationTokenSource(limit);
        task.ExpirationHandler = () => cancel.Cancel();
        Task.Run(async () =>
        {
            var waiting = await SendAsync(cancel.Token);
            if (waiting > 0)
                Schedule();
            task.SetTaskCompleted(waiting == 0);
            cancel.Dispose();
        });
    }

    // Returns how many items are still waiting, or one when the run stopped before it could tell.
    private async Task<int> SendAsync(CancellationToken ct)
    {
        try
        {
            await hub.InitializeAsync(ct);
            // The engine assumes it is on screen; with no screen open it must not keep its once-a-minute refresh going.
            if (!IosApp.IsInFront)
                hub.OnBackgrounded();
            var outcome = await new PhoneSyncRunner(hub).RunOnceAsync(ct);
            Log.Info($"Background send: {outcome.WaitingToSend} waiting, all reached {outcome.AllReached}.");
            return outcome.WaitingToSend;
        }
        catch (Exception ex)
        {
            Log.Warn($"Background send stopped: {ex.Message}");
            return 1;
        }
    }
}
