using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.German;
using ArgoBooks.Core.Models;
using ArgoBooks.ViewModels;

namespace ArgoBooks;

/// <summary>The app's part in German e-invoicing: the "Save as e-invoice" window and the premium mailbox.</summary>
public partial class App
{
    /// <summary>The "Save as e-invoice" window for German invoices.</summary>
    public static GermanEInvoiceModalViewModel? GermanEInvoiceModalViewModel => _appShellViewModel?.GermanEInvoiceModalViewModel;

    // Watching a mailbox for supplier e-invoices is a Premium feature, so the module asks the plan before each fetch.
    private static void WireGermanEInvoicing() =>
        GermanyModule.MailboxUnlocked = () => EInvoicingAccess.Allows(
            _appShellViewModel?.SidebarViewModel.Plan ?? PlanTier.Free, IsPremiumTrialActive, EInvoicingPremiumFeature.GermanMailbox);
}
