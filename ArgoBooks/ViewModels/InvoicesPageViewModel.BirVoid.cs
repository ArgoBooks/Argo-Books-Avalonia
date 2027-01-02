using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Philippines;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Philippines;
using ArgoBooks.Localization;

namespace ArgoBooks.ViewModels;

public partial class InvoicesPageViewModel
{
    private static string? BirVoidedTooltip(CompanyData? data, Invoice invoice) =>
        BirPack.IsOn(data) && BirVoids.VoidOf(data, invoice.Id, BirVoidKind.Invoice) is { } entry
            ? "Voided by {0}: {1}".TranslateFormat(entry.VoidedBy, entry.Reason)
            : null;
}

public partial class InvoiceDisplayItem
{
    /// <summary>True for a posted invoice of a company whose books are registered with the BIR, which the delete button voids instead.</summary>
    public bool VoidsInsteadOfDeleting { get; init; }
}
