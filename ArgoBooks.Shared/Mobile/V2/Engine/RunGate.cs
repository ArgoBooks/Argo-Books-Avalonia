namespace ArgoBooks.Shared.Mobile.V2.Engine;

// What a sync run is asked to do; forcing skips the phone's own waits after failures but never a wait the server asked for.
internal readonly record struct RunRequest(bool ForceFetch, bool ForceSend)
{
    // The minute timer: fetch and send only when due.
    public static RunRequest WhenDue => new(false, false);

    // Start, resume, connectivity back and pull-to-refresh.
    public static RunRequest Everything => new(true, true);

    // Right after a save: send now, fetch only when due.
    public static RunRequest SendNow => new(false, true);

    public RunRequest Merge(RunRequest other) => new(ForceFetch || other.ForceFetch, ForceSend || other.ForceSend);
}

// One run at a time per company: asking while one runs folds into a single follow-up run that every such caller waits for.
internal sealed class RunGate(Func<RunRequest, Task> run)
{
    private readonly object _sync = new();
    private bool _busy;
    private TaskCompletionSource? _currentDone;
    private RunRequest? _next;
    private TaskCompletionSource? _nextDone;

    // Completes when the run this request joins has finished; it never faults.
    public Task Request(RunRequest request)
    {
        lock (_sync)
        {
            if (!_busy)
            {
                _busy = true;
                _currentDone = NewSource();
                var done = _currentDone.Task;
                _ = Task.Run(() => LoopAsync(request));
                return done;
            }

            _next = _next is { } queued ? queued.Merge(request) : request;
            _nextDone ??= NewSource();
            return _nextDone.Task;
        }
    }

    // Completes once nothing is running or queued.
    public Task WhenIdle()
    {
        lock (_sync)
            return _nextDone?.Task ?? _currentDone?.Task ?? Task.CompletedTask;
    }

    private async Task LoopAsync(RunRequest request)
    {
        while (true)
        {
            try
            {
                await run(request).ConfigureAwait(false);
            }
            catch
            {
                // A run reports its own problems in the status; one that escapes must not stop the runs after it.
            }

            TaskCompletionSource finished;
            var more = false;
            lock (_sync)
            {
                finished = _currentDone!;
                if (_next is { } next)
                {
                    request = next;
                    _currentDone = _nextDone;
                    _next = null;
                    _nextDone = null;
                    more = true;
                }
                else
                {
                    _busy = false;
                    _currentDone = null;
                }
            }

            finished.TrySetResult();
            if (!more)
                return;
        }
    }

    private static TaskCompletionSource NewSource() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
