using ArgoBooks.Core.Models.Franchise;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>Sends a location's monthly report to head office, locked with the location's key, through Argo or as a file, the way books go to an accountant.</summary>
public partial class SendToHeadOfficeModalViewModel : ViewModelBase
{
    private MonthlyReport? _report;

    public event EventHandler? Sent;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _subtitle = string.Empty;

    [ObservableProperty]
    private string _headOfficeName = string.Empty;

    [ObservableProperty]
    private string _headOfficeDetail = string.Empty;

    [ObservableProperty]
    private string _headOfficeInitial = string.Empty;

    [ObservableProperty]
    private List<string> _goes = [];

    [ObservableProperty]
    private string _staysText = string.Empty;

    [ObservableProperty]
    private bool _throughArgo = true;

    [ObservableProperty]
    private bool _saveTheFile;

    [ObservableProperty]
    private string _throughArgoDetail = string.Empty;

    [ObservableProperty]
    private string _note = string.Empty;

    [ObservableProperty]
    private string _lockText = string.Empty;

    public void Open(MonthlyReport report)
    {
        if (FranchiseHubViewModel.LinkOf(App.CompanyManager?.CompanyData) is not { } link)
            return;
        _report = report;
        var head = link.Template.HeadOffice;
        var month = FranchiseText.Month(report.Month);
        Subtitle = (report.Correction > 0 ? "Corrected {0} report for {1}" : "{0} report for {1}").TranslateFormat(month, head.LegalName);
        HeadOfficeName = head.LegalName;
        HeadOfficeDetail = "{0} · {1} head office".TranslateFormat(head.ReportsEmail, link.Template.SystemName);
        HeadOfficeInitial = head.LegalName[..1];
        Goes =
        [
            "Gross sales of {0}, by account, with the refunds and what was left out".TranslateFormat(FranchiseText.Money(report.GrossSales)),
            "The statement: fees of {0} and {1} of {2}, {3} in all".TranslateFormat(FranchiseText.Money(report.FeesBeforeTax), report.SalesTaxName,
                FranchiseText.Money(report.SalesTax), FranchiseText.Money(report.Total)),
            "{0}'s profit and loss, by the template's {1} lines".TranslateFormat(report.Month.ToString("MMMM", System.Globalization.CultureInfo.CurrentCulture),
                link.Template.ReportLayout.Count)
        ];
        StaysText = "Your customers, transactions, receipts, employees and pay stay on this computer.".Translate();
        ThroughArgoDetail = "Locked with your location's key. {0}'s Argo Books picks it up, and head office gets an email.".TranslateFormat(link.Template.SystemName);
        LockText = "Once it is sent, {0}'s records are locked so your books and the report stay the same. If you change one later, Argo Books asks you to send a corrected report.".TranslateFormat(
            report.Month.ToString("MMMM", System.Globalization.CultureInfo.CurrentCulture));
        ThroughArgo = true;
        SaveTheFile = false;
        IsSending = false;
        Note = report.Note ?? string.Empty;
        IsOpen = true;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    /// <summary>Raised to lock the report and send it, through Argo or as a saved file; the app calls <see cref="Finish"/> once it has gone.</summary>
    public event EventHandler<ReportSendRequest>? SendRequested;

    [ObservableProperty]
    private bool _isSending;

    [RelayCommand]
    private void Send()
    {
        if (_report == null || IsSending)
            return;
        _report.Note = string.IsNullOrWhiteSpace(Note) ? null : Note.Trim();
        SendRequested?.Invoke(this, new ReportSendRequest(_report, ThroughArgo));
    }

    /// <summary>Closes the window once the report has gone.</summary>
    public void Finish()
    {
        IsSending = false;
        IsOpen = false;
        Sent?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>A report to send, and whether it goes through Argo or is saved as a file.</summary>
public sealed record ReportSendRequest(MonthlyReport Report, bool ThroughArgo);
