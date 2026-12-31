namespace ArgoBooks.ViewModels;

public partial class AppShellViewModel
{
    private IncomingEInvoicesModalViewModel? _incomingEInvoicesModalViewModel;

    public IncomingEInvoicesModalViewModel IncomingEInvoicesModalViewModel
    {
        get
        {
            if (_incomingEInvoicesModalViewModel == null)
            {
                _incomingEInvoicesModalViewModel = new IncomingEInvoicesModalViewModel();
                OnPropertyChanged();
            }
            return _incomingEInvoicesModalViewModel;
        }
    }
}
