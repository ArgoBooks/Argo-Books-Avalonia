using System.Net;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.ViewModels;

namespace ArgoBooks.Services;

/// <summary>What happened to a Stripe, Shopify, Steam or Argo Books API sync.</summary>
public enum IntegrationImportOutcome
{
    NothingWaiting,
    Cancelled,
    Discarded,
    Imported,
    Failed
}

/// <summary>The outcome, how many items the preview held, and the failure's message if it failed.</summary>
public sealed record IntegrationImportResult(IntegrationImportOutcome Outcome, int Waiting = 0, string? Error = null);

/// <summary>
/// The one preview-and-confirm flow for the Stripe, Shopify, Steam and Argo Books API imports, run from the Revenue
/// page's banners and from Settings. Only how each entry point shows progress and messages, and
/// what it refreshes afterwards, differs (<see cref="Host"/>).
/// </summary>
public static partial class IntegrationImportFlow
{
    public sealed class Host
    {
        /// <summary>The status line beside the button or banner.</summary>
        public required Action<string> SetStatus { get; init; }

        /// <summary>Tells the user something (title, message): a notification, or a message box in a modal.</summary>
        public required Func<string, string, Task> Inform { get; init; }

        /// <summary>After the books change, including an undo or redo of the import.</summary>
        public Action? AfterChange { get; init; }

        /// <summary>After what is waiting to be imported may have changed.</summary>
        public Func<Task>? AfterQueueChange { get; init; }

        /// <summary>Shows or hides the busy spinner, which is hidden while the user is being asked rather than waited on.</summary>
        public Action<bool>? SetBusy { get; init; }
    }

    public static async Task<IntegrationImportResult> RunStripeAsync(CompanyData data, HttpClient http, Host host)
    {
        const string title = "Stripe";
        host.SetStatus("Checking Stripe for new activity...".Translate());
        try
        {
            var svc = new StripeSyncService(new StripeApiClient(http));
            var preview = (await svc.PreviewAsync(data)).WithoutFiledPeriods(data, out var leftOut);
            if (!preview.HasActivity)
                return await NothingWaitingAsync(title, host, leftOut);

            await WarmRatesAsync(data, preview.Sales.Concat(preview.Fees), host);
            var confirmed = await ConfirmAsync(host, new ConfirmationDialogOptions
            {
                Title = "Import from Stripe".Translate(),
                Message = (Amounts(preview.Sales, preview.Fees, costsAreFees: true) is { } amounts
                        ? "Import your Stripe activity: {0}?".TranslateFormat(amounts)
                        : "Import your Stripe activity?".Translate())
                    + (preview.LaterRefunds.Count > 0
                        ? "\n\n" + "Refunds on earlier sales to record: {0}".TranslateFormat(preview.LaterRefunds.Count)
                        : string.Empty)
                    + FiledNote(leftOut),
                PrimaryButtonText = "Import".Translate(),
                CancelButtonText = "Cancel".Translate()
            });
            if (confirmed != ConfirmationResult.Primary)
                return new IntegrationImportResult(IntegrationImportOutcome.Cancelled, preview.Charges.Count);

            host.SetStatus("Importing...".Translate());
            var creation = await svc.ImportPreviewAsync(data, preview, RateProgress(host));
            if (creation.AnyCreated)
                App.UndoRedoManager.RecordAction(new DelegateAction(
                    "Import from Stripe".Translate(),
                    () => { creation.Undo(data); Changed(host); },
                    () => { creation.Redo(data); Changed(host); }));
            Changed(host);

            await host.Inform(title.Translate(), Entries(creation.RevenuesCreated, creation.ExpensesCreated) is { } stripeEntries
                ? "Imported {0} from Stripe.".TranslateFormat(stripeEntries)
                : "Import finished.".Translate());
            if (host.AfterQueueChange != null) await host.AfterQueueChange();
            return new IntegrationImportResult(IntegrationImportOutcome.Imported);
        }
        catch (Exception ex)
        {
            return await FailedAsync(title, "Sync failed: {0}".TranslateFormat(ErrorText.For(ex)), ex);
        }
    }

    public static async Task<IntegrationImportResult> RunArgoApiAsync(CompanyData data, HttpClient http, Host host)
    {
        const string title = "Argo Books API";
        host.SetStatus("Checking for new data...".Translate());
        try
        {
            var svc = new ArgoApiSyncService(new ArgoApiClient(http));
            var preview = (await svc.PreviewAsync(data)).WithoutFiledPeriods(data, out var leftOut);
            if (!preview.HasActivity)
                return await NothingWaitingAsync(title, host, leftOut);

            await WarmRatesAsync(data, preview.RateAmounts, host);

            // Three answers, not two: without Discard an unwanted object is offered again on every sync, where Cancel only means not now.
            var choice = await ConfirmAsync(host, new ConfirmationDialogOptions
            {
                Title = "Import from the Argo Books API".Translate(),
                Message = ArgoApiQuestion(preview.TotalObjects, Amounts(preview.Sales, preview.ExpenseAmounts, costsAreFees: false)) + FiledNote(leftOut),
                PrimaryButtonText = "Import".Translate(),
                SecondaryButtonText = "Discard".Translate(),
                IsSecondaryDestructive = true,
                CancelButtonText = "Cancel".Translate()
            });

            if (choice == ConfirmationResult.Secondary)
            {
                host.SetStatus("Discarding...".Translate());
                var discarded = await svc.RejectPreviewAsync(data, preview);
                await host.Inform(title.Translate(),
                    "Discarded {0} items. They will not be offered again.".TranslateFormat(discarded));
                if (host.AfterQueueChange != null) await host.AfterQueueChange();
                return new IntegrationImportResult(IntegrationImportOutcome.Discarded);
            }

            if (choice != ConfirmationResult.Primary)
                return new IntegrationImportResult(IntegrationImportOutcome.Cancelled, preview.TotalObjects);

            host.SetStatus("Importing...".Translate());
            var creation = await svc.ImportPreviewAsync(data, preview, RateProgress(host));
            using (App.HoldUnsavedMarker())
            {
                if (creation.AnyCreated)
                {
                    var release = Task.CompletedTask;
                    App.UndoRedoManager.RecordAction(new DelegateAction(
                        "Import from the Argo Books API".Translate(),
                        () =>
                        {
                            var hold = App.HoldUnsavedMarker();
                            creation.Undo(data);
                            Changed(host);
                            // Hand the objects back on the server too, or the queue keeps reporting as
                            // imported what is no longer in the books.
                            release = ReleaseAsync(svc, data, creation.BatchId, host, hold);
                        },
                        () =>
                        {
                            var hold = App.HoldUnsavedMarker();
                            creation.Redo(data);
                            Changed(host);
                            _ = ReclaimAsync(svc, data, creation, host, hold, release);
                        }));
                }
                Changed(host);
                await SaveToMatchServerAsync();
            }

            await host.Inform(title.Translate(), Entries(creation.RevenuesCreated, creation.ExpensesCreated) is { } apiEntries
                ? "Imported {0}.".TranslateFormat(apiEntries)
                : "Import finished.".Translate());
            if (host.AfterQueueChange != null) await host.AfterQueueChange();
            return new IntegrationImportResult(IntegrationImportOutcome.Imported);
        }
        catch (Exception ex)
        {
            return await FailedAsync(title, "Import failed: {0}".TranslateFormat(ErrorText.For(ex)), ex);
        }
    }

    public static async Task<IntegrationImportResult> RunShopifyAsync(CompanyData data, HttpClient http, Host host)
    {
        const string title = "Shopify";
        host.SetStatus("Checking Shopify for new orders...".Translate());
        var svc = new ShopifySyncService(new ShopifyApiClient(http));
        var shopify = data.Settings.Integrations.Shopify;
        var importing = false;
        try
        {
            var subtitle = ShopifyImportPreviewViewModel.SubtitleFor(shopify);
            var offered = await svc.PreviewAsync(data);
            await AdoptShopifyPlanAsync(data, offered);

            var preview = offered.WithoutFiledPeriods(data, out var leftOut);
            if (!preview.HasActivity)
            {
                if (preview.StillReading && preview.HeldForPlan == 0 && leftOut == 0)
                {
                    await host.Inform(title.Translate(),
                        "Argo Books is still reading your store's orders from Shopify. Try again in a few minutes.".Translate());
                    return new IntegrationImportResult(IntegrationImportOutcome.NothingWaiting);
                }
                if (preview.HeldForPlan == 0 || leftOut > 0)
                    return await NothingWaitingAsync(title, host, leftOut);

                await host.Inform(title.Translate(), preview.HeldForPlan == 1
                    ? "1 order this month waits for a paid plan.".Translate()
                    : "{0} orders this month wait for a paid plan.".TranslateFormat(preview.HeldForPlan));
                if (host.AfterQueueChange != null) await host.AfterQueueChange();
                return new IntegrationImportResult(IntegrationImportOutcome.NothingWaiting);
            }

            await WarmRatesAsync(data,
                preview.Sales.Concat(preview.Fees).Concat(preview.RefundAmounts).Concat(ShopifyPreviewRows.PayoutAmounts(preview)), host);
            var rows = ShopifyPreviewRows.Build(preview, data, leftOut);
            if (!await ConfirmShopifyAsync(host, rows, subtitle))
                return new IntegrationImportResult(IntegrationImportOutcome.Cancelled,
                    preview.Orders.Count + preview.Refunds.Count + preview.Payouts.Count);

            host.SetStatus("Importing...".Translate());
            importing = true;
            var creation = await svc.ImportPreviewAsync(data, preview, RateProgress(host));
            importing = false;
            using (App.HoldUnsavedMarker())
            {
                // A sync that only skipped orders already in the books still holds their claim, so its undo hands the claim back too.
                if (creation.AnyCreated || creation.BatchId != null)
                {
                    var release = Task.CompletedTask;
                    App.UndoRedoManager.RecordAction(new DelegateAction(
                        "Import from Shopify".Translate(),
                        () =>
                        {
                            var hold = App.HoldUnsavedMarker();
                            creation.Undo(data);
                            Changed(host);
                            release = ReleaseShopifyAsync(svc, data, creation.BatchId, host, hold);
                        },
                        () =>
                        {
                            var hold = App.HoldUnsavedMarker();
                            creation.Redo(data);
                            Changed(host);
                            _ = ReclaimShopifyAsync(svc, data, creation, host, hold, release);
                        }));
                }
                Changed(host);
                await SaveToMatchServerAsync();
            }
            App.ScheduleShopifySummary();

            await host.Inform(title.Translate(), (Entries(creation.RevenuesCreated, creation.ExpensesCreated) is { } shopifyEntries
                ? "Imported {0} from Shopify.".TranslateFormat(shopifyEntries)
                : "Import finished.".Translate())
                + (ShopifyPreviewRows.FeesLeftOutText(preview) is { } feesLeftOut ? "\n\n" + feesLeftOut : string.Empty));
            if (host.AfterQueueChange != null) await host.AfterQueueChange();
            return new IntegrationImportResult(IntegrationImportOutcome.Imported);
        }
        catch (Exception ex)
        {
            return await ShopifyFailedAsync(data, ex, importing);
        }
    }

    public static async Task<IntegrationImportResult> RunSteamAsync(CompanyData data, HttpClient http, Host host)
    {
        const string title = "Steam";
        host.SetStatus("Checking Steam for new sales...".Translate());
        SteamPendingCheck.Resume();
        try
        {
            var svc = new SteamSyncService(new SteamApiClient(http));
            var reading = new Progress<(int Done, int Total)>(p =>
                host.SetStatus("Reading Steam sales... {0} of {1} days".TranslateFormat(p.Done, p.Total)));
            var preview = (await svc.PreviewAsync(data, reading)).WithoutFiledPeriods(data, out var leftOut);
            if (!preview.HasActivity)
            {
                // Changed days with no money still move the watermark, or the banner keeps counting them as waiting.
                if (preview.StoresWatermark && preview.Highwatermark != data.Settings.Integrations.Steam.Highwatermark)
                {
                    svc.ImportPreview(data, preview);
                    Changed(host);
                }
                return await NothingWaitingAsync(title, host, leftOut);
            }

            await WarmRatesAsync(data, preview.Sales.Concat(preview.Fees).Concat(preview.Refunds), host);
            var steamTax = preview.SteamTax != 0
                ? Total(preview.Days.Select(d => new IncomingAmount(d.Games.Sum(g => g.SteamTax), "USD", d.Date)))
                : null;
            var confirmed = await ConfirmAsync(host, new ConfirmationDialogOptions
            {
                Title = "Import from Steam".Translate(),
                Message = SteamQuestion(
                        SteamAmounts(preview),
                        preview.Refunds.Count > 0 ? Total(preview.Refunds) : null,
                        preview.UpdatedDays,
                        steamTax)
                    + FiledNote(leftOut),
                PrimaryButtonText = "Import".Translate(),
                CancelButtonText = "Cancel".Translate()
            });
            if (confirmed != ConfirmationResult.Primary)
                return new IntegrationImportResult(IntegrationImportOutcome.Cancelled, preview.Days.Count);

            host.SetStatus("Importing...".Translate());
            var creation = await svc.ImportPreviewAsync(data, preview, RateProgress(host));
            if (creation.AnyCreated)
                App.UndoRedoManager.RecordAction(new DelegateAction(
                    "Import from Steam".Translate(),
                    () => { creation.Undo(data); Changed(host); },
                    () => { creation.Redo(data); Changed(host); }));
            Changed(host);

            await host.Inform(title.Translate(), Entries(creation.RevenuesCreated, creation.ExpensesCreated) is { } steamEntries
                ? "Imported {0} from Steam.".TranslateFormat(steamEntries)
                : "Import finished.".Translate());
            if (host.AfterQueueChange != null) await host.AfterQueueChange();
            return new IntegrationImportResult(IntegrationImportOutcome.Imported);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.Forbidden)
        {
            SteamPendingCheck.Refused(data);
            return await FailedAsync(title, "Sync failed: {0}".TranslateFormat(SteamApiClient.KeyRejectedMessage.Translate()), ex);
        }
        catch (Exception ex)
        {
            return await FailedAsync(title, "Sync failed: {0}".TranslateFormat(ErrorText.For(ex)), ex);
        }
    }

    /// <summary>Checks Square or takes the hourly check's preview, opens the review and imports what the seller accepts as one undo step.</summary>
    public static async Task<IntegrationImportResult> RunSquareAsync(CompanyData data, FeedApiClient api, Host host, SquareSyncPreview? checkedPreview = null)
    {
        const string title = "Square";
        var square = data.Settings.Integrations.Square;
        if (!FeedsRelease.Ready || !square.Connected)
            return new IntegrationImportResult(IntegrationImportOutcome.NothingWaiting);

        try
        {
            var preview = checkedPreview;
            if (preview == null)
            {
                host.SetStatus("Checking Square for new sales...".Translate());
                preview = await new SquareFeedSync(api).CheckAsync(data, DateTimeOffset.Now);
                if (preview.TaxesAdded > 0)
                    data.MarkAsModified();
            }
            preview = preview.WithoutFiledPeriods(data, out var leftOut);
            if (!preview.HasActivity)
            {
                SquareFeedSync.Record(square, DateTime.Now, "nothing");
                square.LastSyncTime = DateTime.Now;
                await SaveSquareAsync(data);
                SquareFeedSchedule.Forget();
                return await NothingWaitingAsync(title, host, leftOut);
            }

            await WarmRatesAsync(data, preview.RateAmounts, host);
            if (App.SquareImportPreview is not { } review)
                return new IntegrationImportResult(IntegrationImportOutcome.Cancelled, preview.Days.Count);

            // Nothing is running while the review is open, so the status and spinner from fetching the rates go.
            host.SetStatus(string.Empty);
            host.SetBusy?.Invoke(false);
            var import = await review.ShowAsync(preview, data, preview.ClosedDays ?? [], leftOut);
            host.SetBusy?.Invoke(true);
            if (App.CompanyManager?.CompanyData != data)
                return new IntegrationImportResult(IntegrationImportOutcome.Cancelled, preview.Days.Count);
            if (!import)
            {
                SquareFeedSync.Record(square, DateTime.Now, "cancelled");
                await SaveSquareAsync(data);
                return new IntegrationImportResult(IntegrationImportOutcome.Cancelled, preview.Days.Count);
            }

            host.SetStatus("Importing...".Translate());
            var creation = await SquareFeedSync.ImportAsync(data, preview, DateTime.Now, RateProgress(host), App.ErrorLogger);
            if (creation.AnyCreated)
                App.UndoRedoManager.RecordAction(new DelegateAction(
                    "Import from Square".Translate(),
                    () => { creation.Undo(data); Changed(host); },
                    () => { creation.Redo(data); Changed(host); }));
            Changed(host);
            SquareFeedSchedule.Forget();

            await host.Inform(title.Translate(), Entries(creation.RevenuesCreated, creation.ExpensesCreated) is { } squareEntries
                ? "Imported {0} from Square.".TranslateFormat(squareEntries)
                : "Import finished.".Translate());
            if (host.AfterQueueChange != null) await host.AfterQueueChange();
            return new IntegrationImportResult(IntegrationImportOutcome.Imported);
        }
        catch (Exception ex)
        {
            if (FeedConnectionEnd.TryEnd(square, ex, DateTime.Now) is { } ended)
            {
                await SaveSquareAsync(data);
                SquareFeedSchedule.Forget();
                App.ErrorLogger?.LogWarning("Square connection ended", "Square sync failed", ErrorCategory.Api, ended);
                if (ended != "disconnected")
                    await host.Inform(title.Translate(), SquareEndedText(ended));
                return new IntegrationImportResult(IntegrationImportOutcome.Failed, Error: ex.Message);
            }

            SquareFeedSync.Record(square, DateTime.Now, "failed");
            await SaveSquareAsync(data);
            var reason = ex is HttpRequestException or TaskCanceledException
                         || ex is FeedApiException { Code: "PROVIDER_UNAVAILABLE" or "PROVIDER_RATE_LIMITED" or "RATE_LIMITED" }
                ? "Could not reach Square".Translate()
                : ErrorText.For(ex);
            return await FailedAsync(title, "Sync failed: {0}".TranslateFormat(reason), ex);
        }
    }

    /// <summary>What the seller is told when Square stops sharing, which the Square tab then shows in its amber panel.</summary>
    internal static string SquareEndedText(string reason) =>
        reason == "revoked"
            ? "Square stopped sharing your sales, because Argo Books was removed in the Square Dashboard. Everything already brought in stays in your books. Connect again from Settings to keep your sales coming in.".Translate()
            : "Your Square connection ended. Everything already brought in stays in your books. Connect again from Settings to keep your sales coming in.".Translate();

    private static async Task SaveSquareAsync(CompanyData data)
    {
        if (App.CompanyManager?.CompanyData != data)
            return;
        data.MarkAsModified();
        await App.SaveSettingChangeAsync("an integration change");
        App.SettingsModalViewModel?.SquareFeed.Refresh(data, DateTime.Now);
    }

    /// <summary>The preview's sales and fees for the question, leaving out the zero sales Steam reports for a day that only had refunds.</summary>
    internal static string? SteamAmounts(SteamSyncPreview preview) =>
        Amounts(preview.Sales.Where(a => a.Amount != 0).ToList(), preview.Fees, costsAreFees: true);

    internal static string SteamQuestion(string? amounts, string? refunds, int updatedDays, string? steamTax)
    {
        var question = amounts != null
            ? "Import your Steam sales: {0}?".TranslateFormat(amounts)
            : "Import your Steam sales?".Translate();
        if (refunds != null)
            question += "\n\n" + "Refunds to record: {0}".TranslateFormat(refunds);
        if (updatedDays == 1)
            question += "\n\n" + "1 day already in your books is updated with Steam's latest figures.".Translate();
        else if (updatedDays > 1)
            question += "\n\n" + "{0} days already in your books are updated with Steam's latest figures.".TranslateFormat(updatedDays);
        if (steamTax != null)
            question += "\n\n" + "Steam collected {0} in sales tax and VAT and pays it to the tax offices itself, so it is not added to your sales.".TranslateFormat(steamTax);
        return question;
    }

    /// <summary>
    /// "$10.00 in revenue and $4.00 in expenses", leaving out a side with nothing on it, or null when
    /// neither has anything, as when only customers or products were sent.
    /// </summary>
    internal static string? Amounts(IReadOnlyCollection<IncomingAmount> revenue, IReadOnlyCollection<IncomingAmount> costs, bool costsAreFees)
    {
        if (revenue.Count > 0 && costs.Count > 0)
            return (costsAreFees ? "{0} in revenue and {1} in fees" : "{0} in revenue and {1} in expenses")
                .TranslateFormat(Total(revenue), Total(costs));
        if (revenue.Count > 0)
            return "{0} in revenue".TranslateFormat(Total(revenue));
        if (costs.Count > 0)
            return (costsAreFees ? "{0} in fees" : "{0} in expenses").TranslateFormat(Total(costs));
        return null;
    }

    internal static string ArgoApiQuestion(int items, string? amounts)
    {
        var question = (items == 1, amounts) switch
        {
            (true, null) => "Import 1 item sent by your connected apps?".Translate(),
            (true, _) => "Import 1 item sent by your connected apps: {0}?".TranslateFormat(amounts),
            (false, null) => "Import {0} items sent by your connected apps?".TranslateFormat(items),
            (false, _) => "Import {0} items sent by your connected apps: {1}?".TranslateFormat(items, amounts)
        };
        var discard = items == 1
            ? "Discard removes it for good and tells the app that sent it. Cancel leaves it waiting.".Translate()
            : "Discard removes them for good and tells the apps that sent them. Cancel leaves them waiting.".Translate();
        return question + "\n\n" + discard;
    }

    /// <summary>"2 revenue entries and 1 expense entry", leaving out a kind with none, or null when there are neither.</summary>
    internal static string? Entries(int revenues, int expenses)
    {
        var revenuePart = revenues == 1 ? "1 revenue entry".Translate() : "{0} revenue entries".TranslateFormat(revenues);
        var expensePart = expenses == 1 ? "1 expense entry".Translate() : "{0} expense entries".TranslateFormat(expenses);
        return (revenues > 0, expenses > 0) switch
        {
            (true, true) => "{0} and {1}".TranslateFormat(revenuePart, expensePart),
            (true, false) => revenuePart,
            (false, true) => expensePart,
            _ => null
        };
    }

    /// <summary>
    /// The preview's amounts in the display currency, each converted at its own date (Rule 4), or
    /// Pending while a rate is missing. Never a sum of raw amounts, which may be in different currencies.
    /// </summary>
    private static string Total(IEnumerable<IncomingAmount> amounts) =>
        DisplayCurrency.TrySumFromNative(amounts, a => a.Amount, a => a.Currency, a => a.Date,
            CurrencyService.GetDisplayAmountFromNative, out var total)
            ? CurrencyService.Format(total)
            : CurrencyService.PendingMarker;

    /// <summary>
    /// Fetches the rates the preview's totals and the import need, before the totals are shown. The
    /// import would fetch the same rates, so this only moves the wait ahead of the question.
    /// </summary>
    private static Task WarmRatesAsync(CompanyData data, IEnumerable<IncomingAmount> amounts, Host host) =>
        IntegrationRates.EnsureAsync(amounts, data.Settings.Localization.Currency, RateProgress(host), App.ErrorLogger);

    private static IProgress<int> RateProgress(Host host) =>
        new Progress<int>(pct => host.SetStatus("Fetching exchange rates... {0}%".TranslateFormat(pct)));

    private static async Task<ConfirmationResult> ConfirmAsync(Host host, ConfirmationDialogOptions options)
    {
        // Never import without a review step.
        if (App.ConfirmationDialog == null)
            return ConfirmationResult.None;

        // Nothing is running while the question is open, so the status and spinner from fetching the rates go.
        host.SetStatus(string.Empty);
        host.SetBusy?.Invoke(false);
        var answer = await App.ConfirmationDialog.ShowAsync(options);
        host.SetBusy?.Invoke(true);
        return answer;
    }

    private static async Task<bool> ConfirmShopifyAsync(Host host, IReadOnlyList<ShopifyPreviewRow> rows, string subtitle)
    {
        // Never import without a review step.
        if (App.ShopifyImportPreview is not { } preview)
            return false;

        host.SetStatus(string.Empty);
        host.SetBusy?.Invoke(false);
        var import = await preview.ShowAsync(rows, subtitle);
        host.SetBusy?.Invoke(true);
        return import;
    }

    /// <summary>Remembers the store's plan and takes up the Premium key a paid plan carries.</summary>
    private static async Task AdoptShopifyPlanAsync(CompanyData data, ShopifySyncPreview offered)
    {
        var shopify = data.Settings.Integrations.Shopify;
        if (offered.Plan is { } plan && plan != shopify.Plan)
        {
            shopify.Plan = plan;
            data.MarkAsModified();
        }

        try
        {
            await ShopifyLicenseAdoption.ForApp().AdoptAsync(offered.LicenseKey, offered.Plan);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.License, "Adopting the Shopify plan's licence failed");
        }
    }

    /// <summary>Ends a connection the server says is over, saves a claim a rolled-back import left to settle, and tells the user.</summary>
    private static async Task<IntegrationImportResult> ShopifyFailedAsync(CompanyData data, Exception ex, bool importing)
    {
        const string title = "Shopify";
        var ended = ShopifyConnectionEnd.TryEnd(data, ex);
        if (ended != null)
            App.SettingsModalViewModel?.ShowShopifyState(data.Settings.Integrations.Shopify);

        // A claim whose answer was lost is kept in the file, so a crash before the next save can't leave its orders hidden on the server.
        if (ended != null || importing)
            await SaveToMatchServerAsync();

        var message = ended ?? (ex as ShopifyApiException)?.Code switch
        {
            "SYNC_UNFINISHED" => "The last Shopify sync couldn't be finished with argorobots.com. Please try again in a moment.".Translate(),
            "RATE_LIMITED" => "Shopify syncs are coming in too quickly. Please try again in a minute.".Translate(),
            _ => "Sync failed: {0}".TranslateFormat(ErrorText.For(ex))
        };
        return await FailedAsync(title, message, ex);
    }

    private static async Task ReleaseShopifyAsync(ShopifySyncService svc, CompanyData data, string? batchId, Host host, IDisposable hold)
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
                    App.ErrorLogger?.LogError(ex, ErrorCategory.Api, "Handing an undone Shopify import back failed");
                }
                // A release the server missed is kept in the file as owed, so the undo is saved either way.
                await SaveToMatchServerAsync();
            }
        }
        if (host.AfterQueueChange != null) await host.AfterQueueChange();
    }

    private static async Task ReclaimShopifyAsync(
        ShopifySyncService svc, CompanyData data, ShopifyImportCreation creation, Host host, IDisposable hold, Task release)
    {
        // Whether the server still holds the claim is known only once the undo's release has finished.
        await release;

        using (hold)
        {
            // An import that only found its orders claimed by another sync owns no batch to claim again.
            if (creation.BatchId is { } batchId)
            {
                bool reclaimed;
                try
                {
                    reclaimed = await svc.TryReclaimBatchAsync(data, creation);
                }
                catch (Exception ex)
                {
                    App.ErrorLogger?.LogError(ex, ErrorCategory.Api, "Claiming a redone Shopify import again failed");
                    reclaimed = false;
                }

                if (!reclaimed)
                {
                    // Redo put back the id of a batch the server has released; the next sync offers the orders again and skips those already in the books.
                    data.Settings.Integrations.Shopify.ImportedBatches.Remove(batchId);
                    creation.BatchId = null;
                    App.CompanyManager?.MarkAsChanged();
                }
                await SaveToMatchServerAsync();
            }
        }

        if (host.AfterQueueChange != null) await host.AfterQueueChange();
    }

    private static void Changed(Host host)
    {
        App.CompanyManager?.MarkAsChanged();
        host.AfterChange?.Invoke();
    }

    /// <summary>What the confirm says about the items left out for being in a filed period, or nothing when none were.</summary>
    internal static string FiledNote(int leftOut) =>
        leftOut == 0 ? string.Empty : "\n\n" + FiledText(leftOut);

    /// <summary>The sentence about the items left out for being in a filed period.</summary>
    internal static string FiledText(int leftOut) =>
        leftOut == 1
            ? "1 item is dated in a filed sales tax return and is left out.".Translate()
            : "{0} items are dated in a filed sales tax return and are left out.".TranslateFormat(leftOut);

    private static async Task<IntegrationImportResult> NothingWaitingAsync(string title, Host host, int leftOut = 0)
    {
        await host.Inform(title.Translate(), leftOut == 0
            ? "You're already up to date.".Translate()
            : leftOut == 1
                ? "1 item is dated in a filed sales tax return, so it was not imported.".Translate()
                : "{0} items are dated in a filed sales tax return, so none were imported.".TranslateFormat(leftOut));
        if (host.AfterQueueChange != null) await host.AfterQueueChange();
        return new IntegrationImportResult(IntegrationImportOutcome.NothingWaiting);
    }

    private static async Task<IntegrationImportResult> FailedAsync(string title, string message, Exception ex)
    {
        // A Stripe or Steam key the user revoked or limited, or our server turning a request down on purpose, is not a fault in the app.
        var refusal = ex switch
        {
            ShopifyApiException { Code: "RATE_LIMITED" or "SYNC_UNFINISHED" or "INVALID_CONNECTION" or "SHOP_UNINSTALLED" or "CONNECTION_REPLACED" or "DISCONNECTED" } shopify => shopify.Code,
            ShopifyApiException => null,
            SallaApiException { Code: "RATE_LIMITED" or "SALLA_UNAVAILABLE" or "STORE_UNINSTALLED" or "CONNECTION_REPLACED" or "DISCONNECTED" or "INVALID_CONNECTION" } salla => salla.Code,
            SallaApiException => null,
            HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden } when title == "Steam" => "SteamKeyRejected",
            HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden } => "StripeKeyRejected",
            ArgoApiException { Code: "RATE_LIMITED" or "PREMIUM_REQUIRED" or "API_NOT_ENABLED" } argo => argo.Code,
            FeedApiException { Code: "PROVIDER_UNAVAILABLE" or "PROVIDER_RATE_LIMITED" or "RATE_LIMITED" or "PROVIDER_NOT_CONFIGURED" } feed => feed.Code,
            _ => null,
        };
        if (refusal != null)
            App.ErrorLogger?.LogWarning($"{title} sync was refused", $"{title} sync failed", ErrorCategory.Api, refusal);
        else
            App.ErrorLogger?.LogError(ex, ErrorCategory.Api, $"{title} sync failed");
        await App.ShowWarningDialogAsync(title.Translate(), message);
        return new IntegrationImportResult(IntegrationImportOutcome.Failed, Error: ex.Message);
    }

    private static async Task ReleaseAsync(ArgoApiSyncService svc, CompanyData data, string? batchId, Host host, IDisposable hold)
    {
        using (hold)
        {
            // A release the server missed is kept in the file as owed, so the undo is saved either way.
            if (batchId != null)
            {
                await svc.TryReleaseBatchAsync(data, batchId);
                await SaveToMatchServerAsync();
            }
        }
        if (host.AfterQueueChange != null) await host.AfterQueueChange();
    }

    /// <summary>
    /// Saves the company once the server has been told items were taken, or handed back. The
    /// server's answer is permanent and the books were only changed in memory, so closing without
    /// saving left the two disagreeing: items the server would never offer again that were in no
    /// file, or, after an undo, items in the file that the next sync brought in a second time.
    /// </summary>
    private static async Task SaveToMatchServerAsync()
    {
        if (App.CompanyManager is not { IsCompanyOpen: true } manager) return;

        App.SuppressNextSavedFeedback();
        try
        {
            await manager.SaveCompanyAsync();
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "Save after an integration import failed");
            App.AddNotification(
                "Not saved yet".Translate(),
                "The import is in your books but could not be written to the company file. Use Save to try again.".Translate(),
                NotificationType.Warning);
        }
    }

    /// <summary>
    /// Claims a redone import's objects again. Undo handed them back to the queue, so without this
    /// the next sync would import every one of them a second time. A failed claim can't be fixed from
    /// here (usually something else already took them), so the user is told rather than left to find
    /// the duplicates later.
    /// </summary>
    private static async Task ReclaimAsync(ArgoApiSyncService svc, CompanyData data, ArgoApiImportCreation creation, Host host, IDisposable hold, Task release)
    {
        // Whether the server still holds the claim is known only once the undo's release has finished.
        await release;

        // An undo the server never heard about left the objects claimed, so there is nothing to claim again.
        if (creation.BatchId is { } batchId && data.Settings.Integrations.ArgoApi.UnreleasedBatches.Remove(batchId))
        {
            // The undo's save wrote the batch as still owed to the server.
            App.CompanyManager?.MarkAsChanged();
            hold.Dispose();
            return;
        }

        bool reclaimed;
        using (hold)
        {
            reclaimed = await svc.TryReclaimBatchAsync(data, creation) || creation.BatchId == null;
            if (reclaimed)
                await SaveToMatchServerAsync();
        }

        if (!reclaimed && creation.BatchId is { } revertedBatch)
        {
            // Redo re-recorded the old batch id, which names a batch the server has reverted.
            data.Settings.Integrations.ArgoApi.ImportedBatches.Remove(revertedBatch);
            creation.BatchId = null;
            App.CompanyManager?.MarkAsChanged();

            await App.ShowWarningDialogAsync(
                "Argo Books API".Translate(),
                ("The restored items are back in your books, but the server could not be told they were taken. " +
                 "They may still show as waiting on your next sync. Importing them again would create duplicates, " +
                 "so check before you do.").Translate());
        }

        if (host.AfterQueueChange != null) await host.AfterQueueChange();
    }
}
