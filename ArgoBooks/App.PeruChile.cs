using ArgoBooks.ViewModels;

namespace ArgoBooks;

/// <summary>The app's part in Chilean e-invoicing: the folios window the settings tab opens.</summary>
public partial class App
{
    public static ChileFoliosModalViewModel? ChileFoliosModalViewModel => _appShellViewModel?.ChileFoliosModalViewModel;

    private static void WirePeruChileEInvoicing() =>
        EInvoicingSettingsViewModel.OpenChileFolios = () => ChileFoliosModalViewModel?.Open();
}
