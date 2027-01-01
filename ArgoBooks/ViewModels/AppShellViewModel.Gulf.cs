namespace ArgoBooks.ViewModels;

public partial class AppShellViewModel
{
    private ZatcaConnectModalViewModel? _zatcaConnectModalViewModel;
    private UaeSendModalViewModel? _uaeSendModalViewModel;

    public ZatcaConnectModalViewModel ZatcaConnectModalViewModel
    {
        get
        {
            if (_zatcaConnectModalViewModel == null)
            {
                _zatcaConnectModalViewModel = new ZatcaConnectModalViewModel();
                OnPropertyChanged();
            }
            return _zatcaConnectModalViewModel;
        }
    }

    public UaeSendModalViewModel UaeSendModalViewModel
    {
        get
        {
            if (_uaeSendModalViewModel == null)
            {
                _uaeSendModalViewModel = new UaeSendModalViewModel();
                OnPropertyChanged();
            }
            return _uaeSendModalViewModel;
        }
    }
}
