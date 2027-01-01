namespace ArgoBooks.ViewModels;

public partial class AppShellViewModel
{
    private ChileFoliosModalViewModel? _chileFoliosModalViewModel;

    public ChileFoliosModalViewModel ChileFoliosModalViewModel
    {
        get
        {
            if (_chileFoliosModalViewModel == null)
            {
                _chileFoliosModalViewModel = new ChileFoliosModalViewModel();
                _chileFoliosModalViewModel.Changed += () => SettingsModalViewModel.EInvoicing.LoadChileFolios();
                OnPropertyChanged();
            }
            return _chileFoliosModalViewModel;
        }
    }
}
