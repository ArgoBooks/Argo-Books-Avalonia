namespace ArgoBooks.ViewModels;

public partial class AppShellViewModel
{
    private GermanEInvoiceModalViewModel? _germanEInvoiceModalViewModel;

    public GermanEInvoiceModalViewModel GermanEInvoiceModalViewModel
    {
        get
        {
            if (_germanEInvoiceModalViewModel == null)
            {
                _germanEInvoiceModalViewModel = new GermanEInvoiceModalViewModel();
                OnPropertyChanged();
            }
            return _germanEInvoiceModalViewModel;
        }
    }
}
