using ArgoBooks.Core.Models;
using ArgoBooks.ViewModels;

namespace ArgoBooks;

/// <summary>The app's part in receiving e-invoices: the incoming invoices window the Expenses page opens.</summary>
public partial class App
{
    public static IncomingEInvoicesModalViewModel? IncomingEInvoicesModalViewModel => _appShellViewModel?.IncomingEInvoicesModalViewModel;

    /// <summary>The plan the sidebar shows, which decides the Premium extras.</summary>
    internal static PlanTier SidebarPlan => _appShellViewModel?.SidebarViewModel.Plan ?? PlanTier.Free;
}
