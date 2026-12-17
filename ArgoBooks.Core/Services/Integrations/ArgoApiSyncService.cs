using ArgoBooks.Core.Data;

namespace ArgoBooks.Core.Services.Integrations;

/// <summary>
/// An object referenced by something in this preview but imported on an earlier
/// occasion, so no longer pending and therefore absent from the preview itself.
/// <see cref="LocalRef"/> is the id the desktop gave it at that time.
/// </summary>
public record ArgoExternalRef(string Id, string? LocalRef, string? Name, string? Email);

/// <summary>
/// Everything currently waiting in the merchant's Argo Books API queue.
/// Read-only: building a preview never changes the books or the server.
/// </summary>
public record ArgoApiSyncPreview(
    IReadOnlyList<ArgoCustomer> Customers,
    IReadOnlyList<ArgoSupplier> Suppliers,
    IReadOnlyList<ArgoCategory> Categories,
    IReadOnlyList<ArgoProduct> Products,
    IReadOnlyList<ArgoExpense> Expenses,
    IReadOnlyList<ArgoRevenue> Revenue,
    IReadOnlyList<ArgoRefund> Refunds,
    IReadOnlyDictionary<string, ArgoExternalRef> ExternalRefs)
{
    public int TotalObjects =>
        Customers.Count + Suppliers.Count + Categories.Count +
        Products.Count + Expenses.Count + Revenue.Count + Refunds.Count;

    public bool HasActivity => TotalObjects > 0;

    /// <summary>Each sale waiting, in its own currency, as the import records it.</summary>
    public IReadOnlyList<IncomingAmount> Sales => Revenue.Select(r => Incoming(r.Amount, r.Currency, r.OccurredOn)).ToList();

    /// <summary>Each expense waiting, likewise.</summary>
    public IReadOnlyList<IncomingAmount> ExpenseAmounts => Expenses.Select(e => Incoming(e.Amount, e.Currency, e.OccurredOn)).ToList();

    /// <summary>Every dated amount the import converts: sales, expenses and refunds.</summary>
    public IEnumerable<IncomingAmount> RateAmounts =>
        Sales.Concat(ExpenseAmounts).Concat(Refunds.Select(r => Incoming(r.Amount, r.Currency, r.OccurredOn)));

    /// <summary>The preview without the sales, expenses and refunds dated in a filed sales tax period, and how many were left out.</summary>
    public ArgoApiSyncPreview WithoutFiledPeriods(CompanyData data, out int leftOut)
    {
        bool Open(string occurredOn) => !FiledPeriodLock.IsLocked(data, ArgoApiImporter.ParseDate(occurredOn));

        var expenses = Expenses.Where(e => Open(e.OccurredOn)).ToList();
        var revenue = Revenue.Where(r => Open(r.OccurredOn)).ToList();
        var refunds = Refunds.Where(r => Open(r.OccurredOn)).ToList();

        leftOut = Expenses.Count - expenses.Count + Revenue.Count - revenue.Count + Refunds.Count - refunds.Count;
        return leftOut == 0 ? this : this with { Expenses = expenses, Revenue = revenue, Refunds = refunds };
    }

    private static IncomingAmount Incoming(long minorUnits, string? currency, string occurredOn)
    {
        var code = ImportLookup.NormalizeCurrency(currency);
        return new IncomingAmount(ArgoMoney.ToDecimal(minorUnits, code), code, ArgoApiImporter.ParseDate(occurredOn));
    }

    public static ArgoApiSyncPreview Empty() =>
        new([], [], [], [], [], [], [], new Dictionary<string, ArgoExternalRef>());
}

/// <summary>
/// Orchestrates an Argo Books API sync: pull what developers have pushed, let the
/// merchant look at it, then import the approved objects into the books and tell
/// the server they were taken.
///
/// The claim happens after the local write, not before. Both orders can fail
/// somewhere, and this is the order whose failure is recoverable: a local write
/// with no claim can be undone precisely from memory, whereas a claim with no
/// local write would have told the developer their data landed in books that
/// never received it.
/// </summary>
public class ArgoApiSyncService
{
    private readonly ArgoApiClient _client;

    public ArgoApiSyncService(ArgoApiClient client) => _client = client;

    public async Task<ArgoApiSyncPreview> PreviewAsync(CompanyData data, CancellationToken ct = default)
    {
        var api = data.Settings.Integrations.ArgoApi;
        if (!api.Enabled || string.IsNullOrWhiteSpace(api.DesktopKey))
            return ArgoApiSyncPreview.Empty();

        var key = api.DesktopKey!;

        // Objects an undo took out of the books offline are still claimed, so they are handed back before the queue is read.
        foreach (var batchId in api.UnreleasedBatches.ToList())
            await TryReleaseBatchAsync(data, batchId, ct);

        // Sequential rather than concurrent: the server rate-limits per key, and
        // seven parallel paginated drains is the one client most likely to trip it.
        var categories = await _client.ListPendingAsync<ArgoCategory>(key, "categories", ct: ct);
        var customers = await _client.ListPendingAsync<ArgoCustomer>(key, "customers", ct: ct);
        var suppliers = await _client.ListPendingAsync<ArgoSupplier>(key, "suppliers", ct: ct);
        var products = await _client.ListPendingAsync<ArgoProduct>(key, "products", ct: ct);
        var expenses = await _client.ListPendingAsync<ArgoExpense>(key, "expenses", expandLineItems: true, ct: ct);
        var revenue = await _client.ListPendingAsync<ArgoRevenue>(key, "revenue", expandLineItems: true, ct: ct);
        var refunds = await _client.ListPendingAsync<ArgoRefund>(key, "refunds", ct: ct);

        var preview = new ArgoApiSyncPreview(
            customers, suppliers, categories, products, expenses, revenue, refunds,
            new Dictionary<string, ArgoExternalRef>());

        var external = await ResolveExternalRefsAsync(key, preview, ct);

        // Appended rather than prepended, because Import() walks categories, customers, suppliers and products before anything pointing at them.
        return preview with
        {
            ExternalRefs = external.Refs,
            Products   = [.. preview.Products,   .. external.Products],
            Categories = [.. preview.Categories, .. external.Categories],
            Customers  = [.. preview.Customers,  .. external.Customers],
            Suppliers  = [.. preview.Suppliers,  .. external.Suppliers],
        };
    }

    /// <summary>
    /// Look up every referenced object that is not itself in this preview.
    ///
    /// A developer creates a customer once and then points a year of orders at
    /// it. That customer is imported with the first batch and is no longer
    /// pending, so nothing after the first batch would find it, and every later
    /// order would import with no customer attached and no error to show for it.
    ///
    /// Only distinct missing ids are fetched, so this is a handful of requests
    /// per import rather than one per row.
    /// </summary>
    /// <summary>
    /// Everything a preview references but does not itself contain.
    ///
    /// <see cref="Refs"/> is the lookup used to match against records the merchant
    /// already has. The typed lists are the supporting objects that exist server-side,
    /// have never been imported, and match nothing locally: without them a revenue line
    /// would import with an empty product link and the product would never appear at all.
    /// </summary>
    private sealed record ExternalResolution(
        Dictionary<string, ArgoExternalRef> Refs,
        List<ArgoProduct> Products,
        List<ArgoCategory> Categories,
        List<ArgoCustomer> Customers,
        List<ArgoSupplier> Suppliers);

    private async Task<ExternalResolution> ResolveExternalRefsAsync(
        string key, ArgoApiSyncPreview preview, CancellationToken ct)
    {
        var extraProducts = new List<ArgoProduct>();
        var extraCategories = new List<ArgoCategory>();
        var extraCustomers = new List<ArgoCustomer>();
        var extraSuppliers = new List<ArgoSupplier>();
        var known = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in preview.Customers) known.Add(c.Id);
        foreach (var x in preview.Suppliers) known.Add(x.Id);
        foreach (var x in preview.Categories) known.Add(x.Id);
        foreach (var x in preview.Products) known.Add(x.Id);
        foreach (var x in preview.Revenue) known.Add(x.Id);

        var wanted = new HashSet<string>(StringComparer.Ordinal);
        void Want(string? id)
        {
            if (!string.IsNullOrEmpty(id) && !known.Contains(id)) wanted.Add(id);
        }

        foreach (var p in preview.Products) Want(p.Category);
        foreach (var e in preview.Expenses)
        {
            Want(e.Supplier);
            Want(e.Category);
            foreach (var li in e.LineItems ?? []) Want(li.Product);
        }
        foreach (var r in preview.Revenue)
        {
            Want(r.Customer);
            Want(r.Category);
            foreach (var li in r.LineItems ?? []) Want(li.Product);
        }
        foreach (var r in preview.Refunds) Want(r.Revenue);

        var resolved = new Dictionary<string, ArgoExternalRef>(StringComparer.Ordinal);
        foreach (var id in wanted)
        {
            var resource = ArgoApiClient.ResourceForId(id);
            if (resource == null) continue;

            var obj = await _client.GetRawObjectAsync(key, resource, id, ct);
            if (obj == null) continue;

            string? Read(string prop) =>
                obj.Value.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String
                    ? v.GetString()
                    : null;

            string? localRef = null;
            if (obj.Value.TryGetProperty("import", out var imp)
                && imp.TryGetProperty("local_ref", out var lr)
                && lr.ValueKind == JsonValueKind.String)
            {
                localRef = lr.GetString();
            }

            resolved[id] = new ArgoExternalRef(id, localRef, Read("name"), Read("email"));

            // An object never imported and with no local record is one the merchant cannot reach, so it is neither pending nor recoverable.
            var status = obj.Value.TryGetProperty("import", out var st)
                         && st.TryGetProperty("status", out var sv)
                         && sv.ValueKind == JsonValueKind.String
                ? sv.GetString()
                : null;

            if (localRef != null || status != "pending")
            {
                continue;
            }

            switch (resource)
            {
                case "products":
                    Add(extraProducts, obj.Value);
                    break;
                case "categories":
                    Add(extraCategories, obj.Value);
                    break;
                case "customers":
                    Add(extraCustomers, obj.Value);
                    break;
                case "suppliers":
                    Add(extraSuppliers, obj.Value);
                    break;
            }
        }

        static void Add<T>(List<T> into, JsonElement raw)
        {
            // A shape this build cannot read is skipped rather than thrown: the reference
            // still resolves to nothing, which is exactly where it stood before.
            try
            {
                var parsed = raw.Deserialize<T>();
                if (parsed != null) into.Add(parsed);
            }
            catch (JsonException)
            {
            }
        }

        return new ExternalResolution(
            resolved, extraProducts, extraCategories, extraCustomers, extraSuppliers);
    }

    /// <summary>
    /// Import the preview and claim it server-side. Returns a record of everything
    /// created so the caller can register one undo/redo for the whole import.
    ///
    /// If the claim fails, the local changes are rolled back and the exception is
    /// rethrown, so the merchant is never left with books the server disagrees with.
    /// </summary>
    public async Task<ArgoApiImportCreation> ImportPreviewAsync(
        CompanyData data, ArgoApiSyncPreview preview,
        IProgress<int>? rateProgress = null, CancellationToken ct = default)
    {
        var api = data.Settings.Integrations.ArgoApi;
        var creation = new ArgoApiImportCreation
        {
            PreviousSyncTime = api.LastSyncTime,
            Pre = data.IdCounters.Clone()
        };

        if (!preview.HasActivity || string.IsNullOrWhiteSpace(api.DesktopKey))
        {
            creation.Post = creation.Pre;
            return creation;
        }

        // Rates for the dates about to land are cached first, or every row on an uncached day shows Pending and never recovers.
        await IntegrationRates.EnsureAsync(
            preview.RateAmounts,
            data.Settings.Localization.Currency,
            rateProgress,
            ct: ct);

        try
        {
            new ArgoApiImporter().Import(data, preview, creation);
            creation.ApplyStock(data);
        }
        catch
        {
            // Nothing is claimed yet, so any rows left behind would be offered again on the next
            // sync and imported a second time.
            creation.Post = data.IdCounters.Clone();
            creation.Undo(data);
            throw;
        }

        // Taken before the claim is awaited, so a record something else creates meanwhile is not
        // counted as the import's and its id is not handed back by an undo.
        creation.Post = data.IdCounters.Clone();

        try
        {
            var batch = await _client.CreateImportBatchAsync(
                api.DesktopKey!, creation.ClaimedObjectIds, creation.LocalRefs, NewClaimKey(), ct);

            creation.BatchId = batch?.Id;
        }
        catch
        {
            // The claim may have committed with only the response lost, so rolling back would leave objects imported on the server and nothing in the books.
            if (await TryAdoptCommittedClaimAsync(data, creation, ct))
                return await FinishImportAsync(data, creation);

            // Undo restores the id counters too, so a retry produces the same ids
            // rather than leaving a gap in the sequence.
            creation.Undo(data);
            throw;
        }

        return await FinishImportAsync(data, creation);
    }

    /// <summary>Record the claim and stamp the sync. Shared by the normal path and the recovery one.</summary>
    private static Task<ArgoApiImportCreation> FinishImportAsync(CompanyData data, ArgoApiImportCreation creation)
    {
        var api = data.Settings.Integrations.ArgoApi;

        if (creation.BatchId != null && !api.ImportedBatches.Contains(creation.BatchId))
            api.ImportedBatches.Add(creation.BatchId);

        api.LastSyncTime = DateTime.Now;
        creation.NewSyncTime = api.LastSyncTime;
        data.MarkAsModified();

        return Task.FromResult(creation);
    }

    /// <summary>
    /// The idempotency key for one claim: new every time.
    ///
    /// Not worked out from the object ids: the server keeps its answer for a day, and the same
    /// objects are claimed again whenever an import is undone and run again, so the second claim
    /// would be answered with the first one's batch, which the undo had already released. A
    /// stored refusal was replayed the same way, so one failed claim blocked the import for a day.
    ///
    /// Nothing here sends a claim twice. A claim whose answer goes missing is settled by asking
    /// the server what happened (<see cref="TryAdoptCommittedClaimAsync"/>), not by repeating it.
    /// </summary>
    private static string NewClaimKey() => Guid.NewGuid().ToString("N");

    /// <summary>
    /// Did the claim actually land before the response went missing?
    ///
    /// Asked only after the claim threw. If the objects are imported and carry a
    /// batch, the server did the work and only the answer was lost, so the local
    /// rows are correct and keeping them is right. Undoing instead would strand the
    /// developer's data: imported on the server, absent from the books, and invisible
    /// to the next sync because it is no longer pending.
    ///
    /// Any doubt at all reports false, so the caller rolls back as before. A wrong
    /// "yes" would leave books the server disagrees with, which is the worse error.
    /// </summary>
    private async Task<bool> TryAdoptCommittedClaimAsync(
        CompanyData data, ArgoApiImportCreation creation, CancellationToken ct)
    {
        var api = data.Settings.Integrations.ArgoApi;
        if (string.IsNullOrWhiteSpace(api.DesktopKey) || creation.ClaimedObjectIds.Count == 0)
            return false;

        try
        {
            var probe = creation.ClaimedObjectIds[0];
            var resource = ArgoApiClient.ResourceForId(probe);
            if (resource == null) return false;

            var obj = await _client.GetRawObjectAsync(api.DesktopKey!, resource, probe, ct);
            if (obj == null || !obj.Value.TryGetProperty("import", out var import))
                return false;

            var status = import.TryGetProperty("status", out var st) ? st.GetString() : null;
            var batch = import.TryGetProperty("batch", out var b) && b.ValueKind == JsonValueKind.String
                ? b.GetString()
                : null;

            if (status != "imported" || string.IsNullOrEmpty(batch))
                return false;

            creation.BatchId = batch;
            return true;
        }
        catch
        {
            // Still unreachable. Roll back, which is the safe direction.
            return false;
        }
    }

    /// <summary>
    /// Release a batch the merchant has undone, so the objects return to the queue.
    ///
    /// Deliberately swallows failures: the local undo has already happened and must
    /// not be blocked by the network. The batch id stays in the company file, so a
    /// later sync can notice the disagreement and retry.
    /// </summary>
    /// <summary>
    /// Claim the import's objects again after a redo.
    ///
    /// Undo hands them back to the queue, so without this a redo leaves the books
    /// holding rows the server still reports as pending, and the next sync imports
    /// every one of them a second time.
    ///
    /// There is no "unrevert" on the server, so this is a fresh batch under a new
    /// id, and the old id is dropped from everywhere it was recorded.
    /// </summary>
    public async Task<bool> TryReclaimBatchAsync(
        CompanyData data, ArgoApiImportCreation creation, CancellationToken ct = default)
    {
        var api = data.Settings.Integrations.ArgoApi;
        if (string.IsNullOrWhiteSpace(api.DesktopKey) || creation.ClaimedObjectIds.Count == 0)
            return false;

        try
        {
            var batch = await _client.CreateImportBatchAsync(
                api.DesktopKey!, creation.ClaimedObjectIds, creation.LocalRefs, NewClaimKey(), ct);

            if (batch?.Id == null) return false;

            if (creation.BatchId != null) api.ImportedBatches.Remove(creation.BatchId);
            creation.BatchId = batch.Id;
            if (!api.ImportedBatches.Contains(batch.Id)) api.ImportedBatches.Add(batch.Id);

            data.MarkAsModified();
            return true;
        }
        catch (ArgoApiException)
        {
            return false;
        }
    }

    /// <summary>
    /// Decline everything in a preview, so the queue empties and the apps that sent it are
    /// told they were refused.
    ///
    /// Declining is the missing third answer. Without it the only options are "take it" and
    /// "not now", so an object nobody wants is re-offered on every sync forever and the
    /// developer who pushed it can never tell refusal from inattention.
    ///
    /// Each object is rejected on its own because that is the shape of the endpoint, and a
    /// failure on one is swallowed: leaving the rest queued because a single id had already
    /// been actioned elsewhere would be a worse outcome than a partial clear.
    /// </summary>
    /// <returns>How many objects the server accepted a rejection for.</returns>
    public async Task<int> RejectPreviewAsync(
        CompanyData data,
        ArgoApiSyncPreview preview,
        CancellationToken ct = default)
    {
        var api = data.Settings.Integrations.ArgoApi;
        if (!api.Enabled || string.IsNullOrWhiteSpace(api.DesktopKey))
            return 0;

        var key = api.DesktopKey!;

        var targets = new List<(string Resource, string Id)>();
        foreach (var c in preview.Categories) targets.Add(("categories", c.Id));
        foreach (var c in preview.Customers) targets.Add(("customers", c.Id));
        foreach (var x in preview.Suppliers) targets.Add(("suppliers", x.Id));
        foreach (var x in preview.Products) targets.Add(("products", x.Id));
        foreach (var x in preview.Expenses) targets.Add(("expenses", x.Id));
        foreach (var x in preview.Revenue) targets.Add(("revenue", x.Id));
        foreach (var x in preview.Refunds) targets.Add(("refunds", x.Id));

        var rejected = 0;
        foreach (var (resource, id) in targets)
        {
            ct.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(id))
                continue;

            try
            {
                await _client.RejectAsync(key, resource, id, ct);
                rejected++;
            }
            catch (ArgoApiException)
            {
                // Already imported or already rejected by another client. Nothing to undo
                // and nothing to report: the object is out of the queue either way.
            }
        }

        return rejected;
    }

    public async Task<bool> TryReleaseBatchAsync(CompanyData data, string batchId, CancellationToken ct = default)
    {
        var api = data.Settings.Integrations.ArgoApi;
        if (string.IsNullOrWhiteSpace(api.DesktopKey))
            return false;

        try
        {
            await _client.RevertImportBatchAsync(api.DesktopKey!, batchId, ct);
            api.UnreleasedBatches.Remove(batchId);
            return true;
        }
        catch (ArgoApiException ex) when (ex.Code != "resource_missing")
        {
            // The undo has already taken the objects out of the books, so the server is told on a later sync.
            if (!api.UnreleasedBatches.Contains(batchId))
                api.UnreleasedBatches.Add(batchId);
            return false;
        }
        catch (ArgoApiException)
        {
            api.UnreleasedBatches.Remove(batchId);
            return false;
        }
    }
}
