using ArgoBooks.ViewModels;

namespace ArgoBooks;

/// <summary>The app's part in Saudi and UAE e-invoicing: connecting to ZATCA and the UAE send window.</summary>
public partial class App
{
    public static ZatcaConnectModalViewModel? ZatcaConnectModalViewModel => _appShellViewModel?.ZatcaConnectModalViewModel;

    public static UaeSendModalViewModel? UaeSendModalViewModel => _appShellViewModel?.UaeSendModalViewModel;
}
