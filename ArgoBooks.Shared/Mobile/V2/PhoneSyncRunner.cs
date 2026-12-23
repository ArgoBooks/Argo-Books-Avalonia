namespace ArgoBooks.Shared.Mobile.V2;

// What one background run left behind, so a scheduler can decide when to run again.
public sealed record PhoneSyncRunResult(int Companies, int WaitingToSend, int WaitingForComputer, bool AllReached);

// One pass over every paired company with no UI: refresh, send and match results, for a background job to call.
public sealed class PhoneSyncRunner(IBooksHub hub)
{
    public async Task<PhoneSyncRunResult> RunOnceAsync(CancellationToken ct = default)
    {
        await hub.InitializeAsync(ct).ConfigureAwait(false);

        var companies = hub.Companies.ToList();
        var allReached = true;
        foreach (var books in companies)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await books.LoadAsync(ct).ConfigureAwait(false);
                await books.RefreshAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                // One company's trouble must not stop the others from sending.
                allReached = false;
            }

            if (!books.Status.Online)
                allReached = false;
        }

        var waitingToSend = companies.Sum(b => b.Pending.Count(p =>
            p.State is PendingState.Ready or PendingState.Sending && !p.WaitingForComputerUpdate));
        var waitingForComputer = companies.Sum(b => b.Pending.Count(p => p.State == PendingState.Sent));
        return new PhoneSyncRunResult(companies.Count, waitingToSend, waitingForComputer, allReached);
    }
}
