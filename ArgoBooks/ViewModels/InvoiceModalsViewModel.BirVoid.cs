using ArgoBooks.Core.Models.Philippines;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Philippines;
using ArgoBooks.Localization;

namespace ArgoBooks.ViewModels;

public partial class InvoiceModalsViewModel
{
    /// <summary>Opens the void window for a posted invoice of a company whose books are registered with the BIR, and returns true when it took over the delete.</summary>
    private static async Task<bool> OpenBirVoidInsteadAsync(string invoiceId)
    {
        var data = App.CompanyManager?.CompanyData;
        if (data?.GetInvoice(invoiceId) is not { } invoice || !BirPack.IsOn(data))
            return false;

        if (BirVoids.VoidOf(data, invoice.Id, BirVoidKind.Invoice) != null)
        {
            await App.ShowInfoDialogAsync("Voided invoice".Translate(),
                "Invoice {0} is voided. It stays in your records with the reason it was voided, as the BIR asks.".TranslateFormat(invoice.InvoiceNumber));
            return true;
        }

        if (!BirVoids.Locks(data, invoice))
            return false;
        App.SalesTaxModalsViewModel?.BirVoid.Open(invoice);
        return true;
    }

    /// <summary>
    /// Voids a posted invoice: it stays in the list as cancelled with its number, leaves the totals, the books and the VAT return,
    /// and the void is kept with its reason, who voided it and when. One undo step puts it all back.
    /// </summary>
    internal void VoidInvoice(Invoice invoice, string reason, string by)
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null)
            return;
        var ph = data.Settings.Company.Philippines ??= new CompanyPhilippines();
        var entry = BirVoids.For(data, invoice, reason, by, DateTime.UtcNow);
        App.EventLogService?.SetPendingNote(entry.Reason);
        CancelInvoice(invoice, $"Void invoice '{invoice.InvoiceNumber}'",
            () =>
            {
                if (!ph.Voids.Contains(entry))
                    ph.Voids.Add(entry);
            },
            () => ph.Voids.Remove(entry));
    }

    /// <summary>Opens a copy of a voided invoice to correct and issue, dated today under the next number.</summary>
    internal void EnterAgain(Invoice invoice) => DuplicateInvoice(new InvoiceDisplayItem { Id = invoice.Id });
}
