using ArgoBooks.Core.EInvoicing.Peruvian;
using ArgoBooks.Localization;
using ArgoBooks.ViewModels;

namespace ArgoBooks;

/// <summary>The app's part in Peruvian and Chilean e-invoicing: the folios window the settings tab opens, and cancelling an invoice once SUNAT accepts its baja.</summary>
public partial class App
{
    public static ChileFoliosModalViewModel? ChileFoliosModalViewModel => _appShellViewModel?.ChileFoliosModalViewModel;

    private static void WirePeruChileEInvoicing()
    {
        EInvoicingSettingsViewModel.OpenChileFolios = () => ChileFoliosModalViewModel?.Open();
        EInvoiceOutboxRan += (_, _) => CancelVoidedInvoices();
    }

    // SUNAT voided the comprobante, so the invoice leaves the books as a cancelled one, with no undo that would bring back a sale SUNAT no longer has.
    private static void CancelVoidedInvoices()
    {
        if (CompanyManager?.CompanyData is not { } data || InvoiceModalsViewModel is not { } invoices)
            return;
        foreach (var invoice in PeruBajas.VoidedButOpen(data).ToList())
        {
            invoices.CancelInvoice(invoice, undoable: false);
            AddNotification("Comprobante voided".Translate(),
                "SUNAT accepted the baja of {0}, so the invoice is cancelled.".TranslateFormat(invoice.InvoiceNumber),
                NotificationType.Info, () => NavigationService?.NavigateTo("Invoices"));
        }
    }
}
