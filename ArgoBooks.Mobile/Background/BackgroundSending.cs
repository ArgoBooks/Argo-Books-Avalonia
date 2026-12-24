using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Android.Content;
using Android.Runtime;
using AndroidX.Work;
using ArgoBooks.Mobile.UI;
using ArgoBooks.Shared.Mobile.V2;

namespace ArgoBooks.Mobile.Background;

/// <summary>Sends items saved on the phone once there is a connection, even when the app is closed, through one background job.</summary>
[Register("com/argorobots/argobooks/SendWorker")]
public sealed class SendWorker(Context context, WorkerParameters workerParams) : Worker(context, workerParams)
{
    // Android stops a job after ten minutes, so the run gives up a little before that and tries again later.
    private static readonly TimeSpan RunLimit = TimeSpan.FromMinutes(8);

    public override Result DoWork()
    {
        if (MobileApp.Hub is not { } hub)
            return Result.InvokeSuccess()!;
        try
        {
            using var cancel = new CancellationTokenSource(RunLimit);
            var outcome = Task.Run(async () =>
            {
                await hub.InitializeAsync(cancel.Token);
                // The engine assumes it is on screen; with no screen open it must not keep its once-a-minute refresh going.
                if (!MainActivity.IsInFront)
                    hub.OnBackgrounded();
                return await new PhoneSyncRunner(hub).RunOnceAsync(cancel.Token);
            }).GetAwaiter().GetResult();
            Android.Util.Log.Info("ArgoBooks", $"Background send: {outcome.WaitingToSend} waiting, all reached {outcome.AllReached}.");
            return outcome.WaitingToSend > 0 && RunAttemptCount < 30 ? Result.InvokeRetry()! : Result.InvokeSuccess()!;
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("ArgoBooks", $"Background send stopped: {ex.Message}");
            return RunAttemptCount < 30 ? Result.InvokeRetry()! : Result.InvokeSuccess()!;
        }
    }
}

/// <summary>Queues the background job whenever something saved on the phone is waiting to go and the app may not be able to send it itself.</summary>
public sealed class SendScheduler
{
    private const string WorkName = "argo-send";

    private readonly Context _context;
    private readonly IBooksHub _hub;
    private readonly HashSet<IBooks> _watched = [];
    private readonly object _gate = new();

    public SendScheduler(Context context, IBooksHub hub)
    {
        _context = context;
        _hub = hub;
    }

    public void Start()
    {
        _hub.Changed += (_, _) => WatchCompanies();
        WatchCompanies();
    }

    /// <summary>Called when the app leaves the screen, because the app's own sending stops then.</summary>
    public void OnAppHidden()
    {
        if (AnythingWaiting(requireTrouble: false))
            Enqueue();
    }

    private void WatchCompanies()
    {
        lock (_gate)
        {
            foreach (var books in _hub.Companies)
            {
                if (_watched.Add(books))
                    books.Changed += OnBooksChanged;
            }
        }
        OnBooksChanged(null, EventArgs.Empty);
    }

    // Items saved while offline, or whose sending ran into trouble, go to the job, which waits for a connection.
    private void OnBooksChanged(object? sender, EventArgs e)
    {
        if (AnythingWaiting(requireTrouble: MainActivity.IsInFront))
            Enqueue();
    }

    private bool AnythingWaiting(bool requireTrouble) =>
        _hub.Companies.Any(books =>
            books.Pending.Any(p => p.State is PendingState.Ready or PendingState.Sending && !p.WaitingForComputerUpdate)
            && (!requireTrouble || !books.Status.Online || books.Status.Problem is not null));

    private void Enqueue()
    {
        try
        {
            var constraints = new Constraints.Builder().SetRequiredNetworkType(NetworkType.Connected!).Build();
            var request = (OneTimeWorkRequest)OneTimeWorkRequest.Builder.From<SendWorker>()
                .SetConstraints(constraints)
                .SetBackoffCriteria(BackoffPolicy.Exponential!, TimeSpan.FromMinutes(1))
                .Build();
            WorkManager.GetInstance(_context).EnqueueUniqueWork(WorkName, ExistingWorkPolicy.Keep!, request);
        }
        catch (Java.Lang.Exception ex)
        {
            Android.Util.Log.Warn("ArgoBooks", $"Background sending could not be queued: {ex.Message}");
        }
    }
}
