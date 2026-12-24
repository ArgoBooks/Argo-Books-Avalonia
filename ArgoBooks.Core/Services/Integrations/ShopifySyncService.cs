using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.Integrations;

/// <summary>What the store has waiting for the books, with the orders this month held for a paid plan, the Premium key a paid plan carries, and whether the server is still reading the store's orders from Shopify.</summary>
public record ShopifySyncPreview(
    IReadOnlyList<ShopifyOrder> Orders,
    IReadOnlyList<ShopifyRefund> Refunds,
    IReadOnlyList<ShopifyPayout> Payouts,
    int HeldForPlan,
    string? Plan,
    string? LicenseKey,
    bool StillReading = false)
{
    public bool HasActivity => Orders.Count > 0 || Refunds.Count > 0 || Payouts.Count > 0;

    /// <summary>The orders as the import books them, without the gift cards they sold and without the orders that sold only gift cards.</summary>
    public IReadOnlyList<ShopifyOrder> Sold => Orders.Select(o => o.WithoutGiftCards()).OfType<ShopifyOrder>().ToList();

    /// <summary>Each booked order's total, in its own currency, on the day the import dates it.</summary>
    public IReadOnlyList<IncomingAmount> Sales => Sold.Select(o => Incoming(o.Total, o.Currency, o.ProcessedOn)).ToList();

    /// <summary>Each order's Shopify Payments fees with their tax, as the import records them.</summary>
    public IReadOnlyList<IncomingAmount> Fees => Orders
        .Select(o => (Order: o, Minor: (o.Fees ?? []).Sum(f => f.Amount + f.Tax)))
        .Where(f => f.Minor > 0)
        .Select(f => Incoming(f.Minor, f.Order.Currency, f.Order.ProcessedOn))
        .ToList();

    /// <summary>Each refund, in its own currency, on the day it was made.</summary>
    public IReadOnlyList<IncomingAmount> RefundAmounts => Refunds.Select(r => Incoming(r.Amount, r.Currency, r.CreatedOn)).ToList();

    /// <summary>The preview without the orders and refunds dated in a filed sales tax period, and how many were left out.</summary>
    public ShopifySyncPreview WithoutFiledPeriods(CompanyData data, out int leftOut)
    {
        bool Open(string day) => !FiledPeriodLock.IsLocked(data, ShopifyImporter.ParseDate(day));

        var orders = Orders.Where(o => Open(o.ProcessedOn)).ToList();
        var dropped = Orders.Except(orders).Select(o => o.Id).ToHashSet(StringComparer.Ordinal);
        // A refund of an order left out comes back with that order, so it is not counted on its own.
        var withOrder = Refunds.Where(r => !dropped.Contains(r.OrderId)).ToList();
        var refunds = withOrder.Where(r => Open(r.CreatedOn)).ToList();

        leftOut = Orders.Count - orders.Count + withOrder.Count - refunds.Count;
        return orders.Count == Orders.Count && refunds.Count == Refunds.Count ? this : this with { Orders = orders, Refunds = refunds };
    }

    public static ShopifySyncPreview Empty() => new([], [], [], 0, null, null);

    private static IncomingAmount Incoming(long minor, string? currency, string day)
    {
        var code = ImportLookup.NormalizeCurrency(currency);
        return new IncomingAmount(ArgoMoney.ToDecimal(minor, code), code, ShopifyImporter.ParseDate(day));
    }
}

/// <summary>Reads what the store has waiting, writes it into the books, then claims it, since a write with no claim undoes exactly while a claim with no write hides the orders for good.</summary>
public class ShopifySyncService(ShopifyApiClient client, SalesTaxRulesService? rules = null)
{
    /// <summary>The most pages one preview reads, 2,500 orders at the server's page size.</summary>
    public const int MaxPages = 50;

    private const int ClaimAttempts = 3;

    private static readonly TimeSpan LongestRetryWait = TimeSpan.FromSeconds(30);

    /// <summary>How long one claim may take, since the user's cancel never stops a claim the server may commit anyway.</summary>
    private static readonly TimeSpan ClaimTimeout = TimeSpan.FromSeconds(60);

    /// <summary>Waits between claim attempts; tests replace it so they don't sleep.</summary>
    internal Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = Task.Delay;

    public async Task<ShopifySyncPreview> PreviewAsync(CompanyData data, CancellationToken ct = default)
    {
        var shopify = data.Settings.Integrations.Shopify;
        if (!shopify.Connected || string.IsNullOrWhiteSpace(shopify.ConnectionToken))
            return ShopifySyncPreview.Empty();

        var token = shopify.ConnectionToken!;

        if (!await SettlePendingClaimAsync(data, ct))
        {
            ct.ThrowIfCancellationRequested();
            throw LastSyncUnfinished();
        }

        // Orders an undo took out of the books while offline are still claimed, so they are handed back before the queue is read.
        foreach (var batchId in shopify.UnreleasedBatches.ToList())
            await TryReleaseBatchAsync(data, batchId, ct);

        var orders = new List<ShopifyOrder>();
        var refunds = new List<ShopifyRefund>();
        var payouts = new List<ShopifyPayout>();
        int held = 0;
        var reading = false;
        string? plan = null, licenseKey = null;
        string? cursor = null;

        for (int page = 0; page < MaxPages; page++)
        {
            var answer = await client.PageAsync(token, cursor, ct);
            orders.AddRange(answer.Orders ?? []);
            refunds.AddRange(answer.Refunds ?? []);
            payouts.AddRange(answer.Payouts ?? []);
            if (answer.Counts != null) held = answer.Counts.HeldForPlan;
            reading |= answer.Reading;
            plan ??= answer.Plan;
            licenseKey ??= answer.LicenseKey;

            if (!answer.HasMore || string.IsNullOrEmpty(answer.NextCursor)) break;
            cursor = answer.NextCursor;
        }

        return new ShopifySyncPreview(
            orders.DistinctBy(o => o.Id).ToList(),
            refunds.DistinctBy(r => r.Id).ToList(),
            payouts.DistinctBy(p => p.Id).ToList(),
            held, plan, licenseKey, reading);
    }

    /// <summary>Imports the preview and claims it; a refused claim rolls the books back and rethrows, unless ALREADY_CLAIMED finds the import added no order or refund.</summary>
    public async Task<ShopifyImportCreation> ImportPreviewAsync(
        CompanyData data, ShopifySyncPreview preview, IProgress<int>? rateProgress = null, CancellationToken ct = default)
    {
        var shopify = data.Settings.Integrations.Shopify;
        if (shopify.PendingClaim != null) throw LastSyncUnfinished();

        var creation = new ShopifyImportCreation
        {
            PreviousSyncTime = shopify.LastSyncTime,
            Pre = data.IdCounters.Clone()
        };

        if (!preview.HasActivity || string.IsNullOrWhiteSpace(shopify.ConnectionToken))
        {
            creation.Post = creation.Pre;
            return creation;
        }

        // Rates for the dates about to land are cached first, or every row on an uncached day shows Pending and never recovers.
        await IntegrationRates.EnsureAsync(
            preview.Sales.Concat(preview.Fees).Concat(preview.RefundAmounts),
            data.Settings.Localization.Currency,
            rateProgress,
            ct: ct);

        try
        {
            new ShopifyImporter(rules).Import(data, preview, creation);
            creation.ApplyStock(data);
        }
        catch
        {
            creation.Post = data.IdCounters.Clone();
            creation.Undo(data);
            throw;
        }

        // Taken before the claim is awaited, so a record made meanwhile is not counted as the import's.
        creation.Post = data.IdCounters.Clone();

        if (creation.AnyClaimed)
        {
            try
            {
                creation.BatchId = await ClaimAsync(data, creation, ct);
            }
            catch (ShopifyApiException ex) when (ex.Code == "ALREADY_CLAIMED" && creation.EveryOrderWasInTheBooks && creation.Returns.Count == 0)
            {
                // Another sync took these orders first, and this one only skipped them.
            }
            catch
            {
                creation.Undo(data);
                throw;
            }
        }

        if (creation.BatchId != null && !shopify.ImportedBatches.Contains(creation.BatchId))
            shopify.ImportedBatches.Add(creation.BatchId);

        shopify.LastSyncTime = DateTime.Now;
        creation.NewSyncTime = shopify.LastSyncTime;
        data.MarkAsModified();
        return creation;
    }

    /// <summary>Hands an undone import's batch back to the server; one it can't reach waits in UnreleasedBatches for the next sync, since the undo has already happened.</summary>
    public async Task<bool> TryReleaseBatchAsync(CompanyData data, string batchId, CancellationToken ct = default)
    {
        var shopify = data.Settings.Integrations.Shopify;
        // The server releases a batch for any connection to the same store, so a batch undone while disconnected waits for a reconnect.
        if (string.IsNullOrWhiteSpace(shopify.ConnectionToken))
        {
            if (!shopify.UnreleasedBatches.Contains(batchId)) shopify.UnreleasedBatches.Add(batchId);
            return false;
        }

        try
        {
            await client.ReleaseAsync(shopify.ConnectionToken!, batchId, ct);
            shopify.UnreleasedBatches.Remove(batchId);
            return true;
        }
        catch (ShopifyApiException ex) when (ex.Code == "NOT_FOUND")
        {
            shopify.UnreleasedBatches.Remove(batchId);
            return false;
        }
        catch (Exception ex) when (ex is ShopifyApiException or HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            if (!shopify.UnreleasedBatches.Contains(batchId))
                shopify.UnreleasedBatches.Add(batchId);
            return false;
        }
    }

    /// <summary>Claims a redone import again under a new key, or keeps its batch when the undo never managed to release it.</summary>
    public async Task<bool> TryReclaimBatchAsync(CompanyData data, ShopifyImportCreation creation, CancellationToken ct = default)
    {
        var shopify = data.Settings.Integrations.Shopify;
        if (creation.BatchId is { } unreleased && shopify.UnreleasedBatches.Remove(unreleased))
        {
            if (!shopify.ImportedBatches.Contains(unreleased)) shopify.ImportedBatches.Add(unreleased);
            data.MarkAsModified();
            return true;
        }

        if (string.IsNullOrWhiteSpace(shopify.ConnectionToken) || !creation.AnyClaimed)
            return false;

        try
        {
            if (!await SettlePendingClaimAsync(data, ct)) return false;

            var batchId = await ClaimAsync(data, creation, ct);
            if (creation.BatchId != null) shopify.ImportedBatches.Remove(creation.BatchId);
            creation.BatchId = batchId;
            if (!shopify.ImportedBatches.Contains(batchId)) shopify.ImportedBatches.Add(batchId);
            data.MarkAsModified();
            return true;
        }
        catch (Exception ex) when (ex is ShopifyApiException or HttpRequestException or OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>Ends the connection on the server when it can be reached, then forgets it here.</summary>
    public async Task DisconnectAsync(CompanyData data, CancellationToken ct = default)
    {
        var token = data.Settings.Integrations.Shopify.ConnectionToken;
        if (!string.IsNullOrWhiteSpace(token))
        {
            try
            {
                await client.DisconnectAsync(token, ct);
            }
            catch (Exception ex) when (ex is ShopifyApiException or HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                // The token is forgotten either way, and the server ends a connection that is replaced or uninstalled on its own.
            }
        }

        Disconnect(data);
    }

    /// <summary>Forgets the connection's token, last sync and claimed batches, and keeps the payouts so their deposits stay ignored in the bank and the batches an undo still owes the server so a reconnect releases them.</summary>
    public static void Disconnect(CompanyData data, string reason = "disconnected")
    {
        var shopify = data.Settings.Integrations.Shopify;
        shopify.Connected = false;
        shopify.ConnectionToken = null;
        shopify.LastSyncTime = null;
        shopify.ImportedBatches.Clear();
        shopify.PendingClaim = null;
        shopify.EndedReason = reason;
    }

    /// <summary>Claims what the import took, asking again under the same key when the answer is lost so the server replays its batch; a claim still unanswered at the end stays in PendingClaim.</summary>
    private async Task<string> ClaimAsync(CompanyData data, ShopifyImportCreation creation, CancellationToken ct)
    {
        var shopify = data.Settings.Integrations.Shopify;
        if (shopify.PendingClaim != null) throw LastSyncUnfinished();

        var token = shopify.ConnectionToken!;
        var claim = new ShopifyPendingClaim
        {
            Key = NewClaimKey(),
            OrderIds = [.. creation.ClaimedOrderIds],
            RefundIds = [.. creation.ClaimedRefundIds],
            PayoutIds = [.. creation.ClaimedPayoutIds]
        };
        shopify.PendingClaim = claim;
        bool lostOne = false;

        for (int attempt = 1; ; attempt++)
        {
            try
            {
                var batchId = await SendClaimAsync(token, claim, ct);
                shopify.PendingClaim = null;
                return batchId;
            }
            catch (ShopifyApiException ex) when (attempt < ClaimAttempts && ex.Code == "BATCH_RELEASED")
            {
                claim.Key = NewClaimKey();
                lostOne = false;
            }
            catch (Exception ex) when (attempt < ClaimAttempts && RetryWait(ex, attempt, ct) is { } wait)
            {
                lostOne |= MayHaveCommitted(ex);
                await Delay(wait, ct);
            }
            // A refusal clears the claim unless an earlier lost answer may have committed it, which only these two codes rule out.
            catch (Exception ex) when (!MayHaveCommitted(ex) && (!lostOne || ex is ShopifyApiException { Code: "ALREADY_CLAIMED" or "BATCH_RELEASED" }))
            {
                shopify.PendingClaim = null;
                throw;
            }
        }
    }

    /// <summary>Sends a claim the user's cancel stops waiting for but never aborts, so a claim the server commits can still be settled under its key.</summary>
    private async Task<string> SendClaimAsync(string token, ShopifyPendingClaim claim, CancellationToken ct)
    {
        var timeout = new CancellationTokenSource(ClaimTimeout);
        var sending = client.ClaimAsync(token, claim.OrderIds, claim.RefundIds, claim.PayoutIds, claim.Key, timeout.Token);
        _ = sending.ContinueWith(t =>
        {
            _ = t.Exception;
            timeout.Dispose();
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return await sending.WaitAsync(ct);
    }

    /// <summary>Sends a lost claim again under its key and releases the batch that comes back, since the books it was for were rolled back; false while the claim is still unsettled.</summary>
    private async Task<bool> SettlePendingClaimAsync(CompanyData data, CancellationToken ct)
    {
        var shopify = data.Settings.Integrations.Shopify;
        if (shopify.PendingClaim is not { } claim) return true;

        string batchId;
        try
        {
            batchId = await SendClaimAsync(shopify.ConnectionToken!, claim, ct);
        }
        catch (ShopifyApiException ex) when (ex.Code is "ALREADY_CLAIMED" or "BATCH_RELEASED" or "NOT_FOUND" or "INVALID_REQUEST")
        {
            // The server looks the key up before anything else, so each of these means the key holds no batch that is still claimed.
            shopify.PendingClaim = null;
            return true;
        }
        // An ended connection reaches the caller as itself, so it is handled like any other call that reports it, and Disconnect clears the claim.
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException
                                   || ex is ShopifyApiException { Code: not ("INVALID_CONNECTION" or "SHOP_UNINSTALLED" or "CONNECTION_REPLACED" or "DISCONNECTED") })
        {
            return false;
        }

        // The batch is listed as unreleased first, so a release that fails or is cancelled is tried again on the next sync.
        shopify.PendingClaim = null;
        if (!shopify.UnreleasedBatches.Contains(batchId)) shopify.UnreleasedBatches.Add(batchId);
        await TryReleaseBatchAsync(data, batchId, ct);
        return true;
    }

    /// <summary>The refusal shown while a claim from an earlier sync is still unsettled, since a new claim would take its place and hide its orders.</summary>
    private static ShopifyApiException LastSyncUnfinished() =>
        new("SYNC_UNFINISHED", "The last Shopify sync couldn't be finished with argorobots.com. Please try again in a moment.");

    /// <summary>Whether the server may have committed a claim whose answer this is, because the answer never arrived or could not be read.</summary>
    private static bool MayHaveCommitted(Exception ex) => ex switch
    {
        HttpRequestException or OperationCanceledException => true,
        ShopifyApiException { Code: "INVALID_RESPONSE" } => true,
        ShopifyApiException { Status: { } status } => (int)status >= 500,
        _ => false
    };

    /// <summary>How long to wait before asking again with the same key, or null when the answer was a real refusal or the user cancelled.</summary>
    private static TimeSpan? RetryWait(Exception ex, int attempt, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return null;
        var backoff = TimeSpan.FromSeconds(attempt * 2);
        return ex switch
        {
            ShopifyApiException { Code: "RATE_LIMITED" } limited =>
                limited.RetryAfter is { } after && after <= LongestRetryWait ? after : null,
            _ when MayHaveCommitted(ex) => backoff,
            _ => null
        };
    }

    private static string NewClaimKey() => Guid.NewGuid().ToString("N");
}
