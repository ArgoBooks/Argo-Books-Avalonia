namespace ArgoBooks.ViewModels;

public partial class AppShellViewModel
{
    private FrenchSendModalViewModel? _frenchSendModalViewModel;
    private FrenchEReportingModalViewModel? _frenchEReportingModalViewModel;

    public FrenchSendModalViewModel FrenchSendModalViewModel
    {
        get
        {
            if (_frenchSendModalViewModel == null)
            {
                _frenchSendModalViewModel = new FrenchSendModalViewModel();
                OnPropertyChanged();
            }
            return _frenchSendModalViewModel;
        }
    }

    public FrenchEReportingModalViewModel FrenchEReportingModalViewModel
    {
        get
        {
            if (_frenchEReportingModalViewModel == null)
            {
                _frenchEReportingModalViewModel = new FrenchEReportingModalViewModel();
                OnPropertyChanged();
            }
            return _frenchEReportingModalViewModel;
        }
    }
}
