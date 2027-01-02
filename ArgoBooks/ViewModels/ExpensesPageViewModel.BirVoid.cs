using ArgoBooks.Core.Services.Philippines;
using ArgoBooks.Localization;

namespace ArgoBooks.ViewModels;

public partial class ExpensesPageViewModel
{
    /// <summary>Refuses a bulk change or delete for a company whose books are registered with the BIR, where each expense is voided on its own with a reason.</summary>
    private static bool RefusedForBirBooks()
    {
        if (!BirPack.IsOn(App.CompanyManager?.CompanyData))
            return false;
        _ = App.ShowInfoDialogAsync("Posted record".Translate(),
            "Your books are registered with the BIR, so posted expenses can't be changed or deleted together. Void each one with its reason instead.".Translate());
        return true;
    }
}

public partial class ExpenseDisplayItem
{
    /// <summary>True for an expense of a company whose books are registered with the BIR, which Edit and Delete void instead.</summary>
    public bool VoidsInsteadOfDeleting { get; init; }
}
