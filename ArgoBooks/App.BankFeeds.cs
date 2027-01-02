using ArgoBooks.Core.Services;

namespace ArgoBooks;

public partial class App
{
    /// <summary>Shows what a bank sync changed when Bank Matching is the page on screen; the page reloads by itself each time it opens.</summary>
    internal static void ReloadBankMatchingIfOpen()
    {
        if (NavigationService?.CurrentPageName == PageNames.BankMatching)
            _bankMatchingPageViewModel?.Reload();
    }
}
