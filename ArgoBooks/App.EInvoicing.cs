using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Localization;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.ViewModels;

namespace ArgoBooks;

/// <summary>Runs the e-invoicing outbox while a company is open and tells the owner what came back.</summary>
public partial class App
{
    private static Avalonia.Threading.DispatcherTimer? _eInvoiceOutboxTimer;

    /// <summary>The service that sends e-invoices and fetches supplier invoices for the open company.</summary>
    public static EInvoiceOutboxService EInvoiceOutbox { get; } = new(logError: (ex, context) => ErrorLogger?.LogError(ex, ErrorCategory.Network, context));

    /// <summary>Raised on the UI thread after a pass changed something, so the Invoices page can show new statuses and banners.</summary>
    public static event EventHandler<EInvoiceOutboxPass>? EInvoiceOutboxRan;

    /// <summary>Opens the corrective window for a locked invoice; the window sets this when it is created.</summary>
    public static Action<Invoice>? OpenEInvoiceCorrection { get; set; }

    /// <summary>Opens the corrective window for an invoice the tax system holds, or says how to correct it when there is no window.</summary>
    public static async Task OpenCorrectiveWindowAsync(Invoice invoice)
    {
        if (OpenEInvoiceCorrection is { } open)
        {
            open(invoice);
            return;
        }
        var system = invoice.EInvoice is { } record ? EInvoiceCountries.SystemName(record.Country) : "The tax system".Translate();
        await ShowWarningDialogAsync("Invoice can't be changed".Translate(),
            "{0} has invoice {1}, so it can't be edited, deleted or cancelled. Change it with a corrective invoice or a credit note.".TranslateFormat(system, invoice.InvoiceNumber));
    }

    /// <summary>Saves the company file as soon as a Chilean folio is claimed, so a folio the SII may already hold is never handed out a second time.</summary>
    internal static async Task SaveClaimedFolioAsync(Core.EInvoicing.Issuing.EInvoiceIssue issue)
    {
        if (issue.Country != EInvoiceCountry.Chile || !issue.TookNumber || CompanyManager is not { IsSampleCompany: false } manager)
            return;
        manager.MarkChangedWithoutUndo();
        SuppressNextSavedFeedback();
        try
        {
            await manager.SaveCompanyAsync(kind: "e-invoice");
        }
        catch (Exception ex)
        {
            ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "Saving a claimed folio");
        }
    }

    /// <summary>Shows e-invoice statuses changed outside an outbox pass, such as an SdI receipt added by hand, on the Invoices page.</summary>
    internal static void RefreshEInvoiceStatuses() => _invoicesPageViewModel?.RefreshInvoicesCommand.Execute(null);

    public static EInvoiceDetailsModalViewModel? EInvoiceDetailsModalViewModel => _appShellViewModel?.EInvoiceDetailsModalViewModel;

    public static EInvoiceCorrectionModalViewModel? EInvoiceCorrectionModalViewModel => _appShellViewModel?.EInvoiceCorrectionModalViewModel;

    private static void OpenNoticePage(string page)
    {
        if (page != Core.EInvoicing.French.FrenchPlatformMessages.EReportingPage)
        {
            NavigationService?.NavigateTo(page);
            return;
        }
        NavigationService?.NavigateTo("Invoices");
        FrenchEReportingModalViewModel?.Open();
    }

    private static void WireEInvoiceOutbox()
    {
        CompanyManager!.CompanyOpened += (_, _) => StartEInvoiceOutbox();
        CompanyManager.CompanyClosed += (_, _) => StopEInvoiceOutbox();
        WireGermanEInvoicing();
        WirePeruChileEInvoicing();
    }

    // Whatever was left in the outbox when the file closed goes now, and every minute after while it stays open.
    private static void StartEInvoiceOutbox()
    {
        StopEInvoiceOutbox();
        _eInvoiceOutboxTimer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _eInvoiceOutboxTimer.Tick += (_, _) => _ = RunEInvoiceOutboxAsync();
        _eInvoiceOutboxTimer.Start();
        _ = RunEInvoiceOutboxAsync();
    }

    private static void StopEInvoiceOutbox()
    {
        _eInvoiceOutboxTimer?.Stop();
        _eInvoiceOutboxTimer = null;
    }

    /// <summary>Runs one outbox pass for the open company; <paramref name="fetchNow"/> also fetches supplier invoices, as Check now does.</summary>
    public static async Task RunEInvoiceOutboxAsync(bool fetchNow = false)
    {
        var data = CompanyManager?.CompanyData;
        if (data == null || CompanyManager!.IsSampleCompany || !EInvoiceOutboxService.HasWork(data))
            return;

        try
        {
            var hadUnsavedChanges = HasUnsavedCompanyChanges;
            var pass = await EInvoiceOutbox.RunAsync(data, fetchNow);
            if (!pass.Changed || CompanyManager?.CompanyData != data)
                return;

            foreach (var rejection in pass.Rejections)
            {
                if (rejection.Kind == EInvoiceDocumentKind.SelfInvoice)
                {
                    AddNotification("E-invoice rejected".Translate(),
                        "{0} rejected self-invoice {1}. Open its expense to see what to fix.".TranslateFormat(EInvoiceCountries.SystemName(rejection.Country), rejection.Number),
                        NotificationType.Warning, () => NavigationService?.NavigateTo("Expenses"));
                    continue;
                }
                if (rejection.Kind == EInvoiceDocumentKind.PaymentComplement)
                {
                    AddNotification("E-invoice rejected".Translate(),
                        "Facturapi refused the payment complement for invoice {0}. Open the payment to see what to fix.".TranslateFormat(rejection.Number),
                        NotificationType.Warning, () => NavigationService?.NavigateTo("Invoices"));
                    continue;
                }
                AddNotification(
                    "E-invoice rejected".Translate(),
                    rejection.Status == EInvoiceStatus.RejectedByCustomer
                        ? "The customer rejected invoice {0}. Open it to see why.".TranslateFormat(rejection.Number)
                        : "{0} rejected invoice {1}. Open it to see what to fix.".TranslateFormat(EInvoiceCountries.SystemName(rejection.Country), rejection.Number),
                    NotificationType.Warning,
                    () => NavigationService?.NavigateTo("Invoices"));
            }
            foreach (var warning in pass.Warnings)
            {
                if (warning.Kind == EInvoiceDocumentKind.SelfInvoice)
                {
                    AddNotification("E-invoice deadline".Translate(),
                        "Self-invoice {0} has to reach {1} by {2}.".TranslateFormat(warning.Number, EInvoiceCountries.SystemName(warning.Country),
                            warning.Deadline.ToLocalTime().ToString(Core.Data.DateFormats.Short)),
                        NotificationType.Warning, () => NavigationService?.NavigateTo("Expenses"));
                    continue;
                }
                if (warning.Kind == EInvoiceDocumentKind.PaymentComplement)
                {
                    AddNotification("E-invoice deadline".Translate(),
                        "The payment complement for invoice {0} has to be stamped by {1}.".TranslateFormat(warning.Number,
                            warning.Deadline.ToLocalTime().ToString(Core.Data.DateFormats.Short)),
                        NotificationType.Warning, () => NavigationService?.NavigateTo("Invoices"));
                    continue;
                }
                AddNotification(
                    "E-invoice deadline".Translate(),
                    "Invoice {0} has to reach {1} by {2}.".TranslateFormat(warning.Number, EInvoiceCountries.SystemName(warning.Country),
                        warning.Deadline.ToLocalTime().ToString(Core.Data.DateFormats.Short)),
                    NotificationType.Warning,
                    () => NavigationService?.NavigateTo("Invoices"));
            }

            foreach (var notice in pass.Notices)
                AddNotification(notice.Title.Translate(), notice.Text.TranslateFormat([.. notice.Arguments]), NotificationType.Warning, () => OpenNoticePage(notice.Page));

            EInvoiceOutboxRan?.Invoke(null, pass);
            _invoicesPageViewModel?.RefreshInvoicesCommand.Execute(null);

            // A status the tax system gave is kept at once, unless the owner has edits of their own waiting to be saved.
            if (!hadUnsavedChanges)
            {
                SuppressNextSavedFeedback();
                await CompanyManager!.SaveCompanyAsync();
            }
        }
        catch (Exception ex)
        {
            ErrorLogger?.LogError(ex, ErrorCategory.Network, "E-invoice outbox");
        }
    }
}
