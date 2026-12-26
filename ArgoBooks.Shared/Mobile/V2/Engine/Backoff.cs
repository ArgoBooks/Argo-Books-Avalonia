namespace ArgoBooks.Shared.Mobile.V2.Engine;

// How long to leave the server alone after a failed request: doubling waits with jitter, and never less than the server asked for.
internal sealed class Backoff(TimeSpan baseDelay, TimeSpan maxDelay)
{
    // A server that asks for a longer wait than this is still tried again after it, so a bad header can't stop syncing for days.
    public static readonly TimeSpan MaxServerWait = TimeSpan.FromHours(1);

    public int Failures { get; private set; }

    // Our own wait, which a forced run skips.
    public DateTime? NotBefore { get; private set; }

    // The wait the server asked for with Retry-After, which every run keeps to.
    public DateTime? ServerNotBefore { get; private set; }

    public bool IsWaiting(DateTime now, bool forced) =>
        (ServerNotBefore is { } server && now < server) || (!forced && NotBefore is { } own && now < own);

    public void Succeeded()
    {
        Failures = 0;
        NotBefore = null;
        ServerNotBefore = null;
    }

    public void Failed(DateTime now, TimeSpan? serverWait, double random01)
    {
        Failures++;
        NotBefore = now + DelayFor(Failures, baseDelay, maxDelay, random01);
        if (serverWait is { } wait && wait > TimeSpan.Zero)
            ServerNotBefore = now + (wait > MaxServerWait ? MaxServerWait : wait);
    }

    // Takes a random half to the whole of the doubled delay, so phones that lost the server together don't come back together.
    public static TimeSpan DelayFor(int failures, TimeSpan baseDelay, TimeSpan maxDelay, double random01)
    {
        var doublings = Math.Clamp(failures - 1, 0, 20);
        var seconds = Math.Min(baseDelay.TotalSeconds * Math.Pow(2, doublings), maxDelay.TotalSeconds);
        var jitter = 0.5 + 0.5 * Math.Clamp(random01, 0, 1);
        return TimeSpan.FromSeconds(seconds * jitter);
    }
}
