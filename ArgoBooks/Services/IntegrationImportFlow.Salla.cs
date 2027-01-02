using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;

namespace ArgoBooks.Services;

/// <summary>The Salla sync: the preview of what the store has waiting, then the import, its claim on argorobots.com and its undo.</summary>
public static partial class IntegrationImportFlow
{
    public static async Task<IntegrationImportResult> RunSallaAsync(CompanyData data, HttpClient http, Host host)
    {
        const string title = "Salla";
        host.SetStatus("Checking Salla for new orders...".Translate());
        var svc = SallaSync.Service(http);
        var salla = data.Settings.Integrations.Salla;
        var importing = false;
        try
        {
            if (await SallaSync.PendingAsync(data, http) is not { } offered)
                return await NothingWaitingAsync(title, host);
            var page = SallaSyncService.WithoutFiledPeriods(data, offered, out var leftOut);
            if (page.Orders.Count + page.Refunds.Count == 0)
                return await NothingWaitingAsync(title, host, leftOut);

            await WarmRatesAsync(data, SallaSyncService.Amounts(page), host);
            var rows = SallaSync.Rows(SallaSyncPreview.From(page.Orders, page.Refunds)).ToList();
            if (leftOut > 0)
                rows.Add(new ShopifyPreviewRow(FiledText(leftOut), string.Empty, false));
            if (!await ConfirmSallaAsync(host, rows, SallaSync.SubtitleFor(salla)))
                return new IntegrationImportResult(IntegrationImportOutcome.Cancelled, page.Orders.Count + page.Refunds.Count);

            host.SetStatus("Importing...".Translate());
            importing = true;
            var creation = await svc.ImportAsync(data, page, RateProgress(host));
            importing = false;
            using (App.HoldUnsavedMarker())
            {
                if (creation.AnyCreated || creation.BatchId != null)
                {
                    var release = Task.CompletedTask;
                    App.UndoRedoManager.RecordAction(new DelegateAction(
                        "Import from Salla".Translate(),
                        () =>
                        {
                            var hold = App.HoldUnsavedMarker();
                            creation.Undo(data);
                            Changed(host);
                            release = ReleaseSallaAsync(svc, data, creation.BatchId, host, hold);
                        },
                        () =>
                        {
                            var hold = App.HoldUnsavedMarker();
                            creation.Redo(data);
                            Changed(host);
                            _ = ReclaimSallaAsync(svc, data, creation, host, hold, release);
                        }));
                }
                Changed(host);
                await SaveToMatchServerAsync();
            }

            await host.Inform(title.Translate(), Entries(creation.RevenuesCreated, creation.ExpensesCreated) is { } entries
                ? "Imported {0} from Salla.".TranslateFormat(entries)
                : "Import finished.".Translate());
            if (host.AfterQueueChange != null) await host.AfterQueueChange();
            return new IntegrationImportResult(IntegrationImportOutcome.Imported);
        }
        catch (Exception ex)
        {
            var ended = SallaSync.TryEnd(data, ex);
            if (ended != null)
                App.SettingsModalViewModel?.ShowSallaState(salla);
            // A claim whose answer was lost is kept in the file, so a crash before the next save can't leave its orders hidden on the server.
            if (ended != null || importing)
                await SaveToMatchServerAsync();
            var message = ended ?? (ex as SallaApiException)?.Code switch
            {
                "RATE_LIMITED" => "Salla syncs are coming in too quickly. Please try again in a minute.".Translate(),
                "SALLA_UNAVAILABLE" => "Salla isn't answering right now. Please try again in a few minutes.".Translate(),
                _ => "Sync failed: {0}".TranslateFormat(ErrorText.For(ex))
            };
            return await FailedAsync(title, message, ex);
        }
    }

    private static async Task<bool> ConfirmSallaAsync(Host host, IReadOnlyList<ShopifyPreviewRow> rows, string subtitle)
    {
        // Never import without a review step.
        if (App.ShopifyImportPreview is not { } preview)
            return false;

        host.SetStatus(string.Empty);
        host.SetBusy?.Invoke(false);
        var import = await preview.ShowAsync(rows, subtitle, "Bring in from Salla".Translate());
        host.SetBusy?.Invoke(true);
        return import;
    }

    private static async Task ReleaseSallaAsync(SallaSyncService svc, CompanyData data, string? batchId, Host host, IDisposable hold)
    {
        using (hold)
        {
            if (batchId != null)
            {
                try
                {
                    // Not cancellable, since a release given up part way leaves orders claimed that are no longer in the books.
                    await svc.TryReleaseBatchAsync(data, batchId, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    App.ErrorLogger?.LogError(ex, ErrorCategory.Api, "Handing an undone Salla import back failed");
                }
                // A release the server missed is kept in the file as owed, so the undo is saved either way.
                await SaveToMatchServerAsync();
            }
        }
        if (host.AfterQueueChange != null) await host.AfterQueueChange();
    }

    private static async Task ReclaimSallaAsync(SallaSyncService svc, CompanyData data, SallaImportCreation creation, Host host, IDisposable hold, Task release)
    {
        // Whether the server still holds the claim is known only once the undo's release has finished.
        await release;
        using (hold)
        {
            if (creation.AnyClaimed)
            {
                bool reclaimed;
                try
                {
                    reclaimed = await svc.TryReclaimAsync(data, creation);
                }
                catch (Exception ex)
                {
                    App.ErrorLogger?.LogError(ex, ErrorCategory.Api, "Claiming a redone Salla import again failed");
                    reclaimed = false;
                }
                if (!reclaimed && creation.BatchId is { } batchId)
                {
                    // The next sync offers the orders again and skips those already in the books.
                    data.Settings.Integrations.Salla.ImportedBatches.Remove(batchId);
                    creation.BatchId = null;
                    App.CompanyManager?.MarkAsChanged();
                }
                await SaveToMatchServerAsync();
            }
        }
        if (host.AfterQueueChange != null) await host.AfterQueueChange();
    }
}
