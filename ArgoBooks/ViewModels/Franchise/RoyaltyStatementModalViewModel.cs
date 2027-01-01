using ArgoBooks.Core.Models.Franchise;
using ArgoBooks.Core.Services.Franchise;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A location's monthly statement, worked out from its books: what it owes head office for the month and when it is collected.</summary>
public partial class RoyaltyStatementModalViewModel : ViewModelBase
{
    private MonthlyReport? _report;

    public event EventHandler<MonthlyReport>? SendRequested;

    public event EventHandler<MonthlyReport>? PaymentRequested;

    public event EventHandler<MonthlyReport>? PrintRequested;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _subtitle = string.Empty;

    [ObservableProperty]
    private bool _isSent;

    [ObservableProperty]
    private string _sentText = string.Empty;

    [ObservableProperty]
    private RoyaltyStatementParts? _parts;

    public void Open(DateTime month)
    {
        var data = App.CompanyManager?.CompanyData;
        if (FranchiseHubViewModel.LinkOf(data) is not { } link || data == null)
            return;
        _report = MonthlyReportBuilder.Build(data, link, month);
        Title = "{0} statement".TranslateFormat(FranchiseText.Month(month));
        Subtitle = "{0} {1} · {2} · owed to {3}".TranslateFormat(link.Location, link.LocationName, data.Settings.Company.Name,
            link.Template.HeadOffice.LegalName);
        Parts = new RoyaltyStatementParts(link.Template, _report, link.Agreement);
        var sent = link.Sent.FirstOrDefault(s => s.Month.Year == month.Year && s.Month.Month == month.Month);
        IsSent = sent != null;
        SentText = sent == null ? string.Empty : "Sent to head office on {0}.".TranslateFormat(Services.DateFormatService.Format(sent.SentAt));
        IsOpen = true;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    private void Send()
    {
        if (_report != null)
            SendRequested?.Invoke(this, _report);
    }

    [RelayCommand]
    private void RecordPayment()
    {
        if (_report != null)
            PaymentRequested?.Invoke(this, _report);
    }

    [RelayCommand]
    private void Print()
    {
        if (_report != null)
            PrintRequested?.Invoke(this, _report);
    }
}
