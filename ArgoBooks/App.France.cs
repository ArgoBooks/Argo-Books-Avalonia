using ArgoBooks.ViewModels;

namespace ArgoBooks;

/// <summary>The app's part in French e-invoicing: the send window and the e-reporting window.</summary>
public partial class App
{
    public static FrenchSendModalViewModel? FrenchSendModalViewModel => _appShellViewModel?.FrenchSendModalViewModel;

    public static FrenchEReportingModalViewModel? FrenchEReportingModalViewModel => _appShellViewModel?.FrenchEReportingModalViewModel;
}
