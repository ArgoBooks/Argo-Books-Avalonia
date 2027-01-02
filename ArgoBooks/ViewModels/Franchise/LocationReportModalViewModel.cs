using ArgoBooks.Core.Models.Franchise;
using ArgoBooks.Core.Services.Franchise;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A location's monthly report as head office received it: the statement checked against the agreement, what became of the fees, and the profit and loss beside the system's.</summary>
public partial class LocationReportModalViewModel : ViewModelBase
{
    private ReceivedReport? _received;

    /// <summary>Raised to print the location's statement as it arrived.</summary>
    public event EventHandler<ReceivedReport>? PrintRequested;

    /// <summary>Raised to record the fee debit as the invoice's payment.</summary>
    public event EventHandler<ReceivedReport>? DebitRequested;

    /// <summary>Raised to mark a debit the bank sent back.</summary>
    public event EventHandler<ReceivedReport>? ReturnedRequested;

    [ObservableProperty]
    private bool _canRecordDebit;

    [ObservableProperty]
    private bool _canMarkReturned;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _subtitle = string.Empty;

    [ObservableProperty]
    private bool _matches;

    [ObservableProperty]
    private string _checkText = string.Empty;

    [ObservableProperty]
    private string _note = string.Empty;

    [ObservableProperty]
    private string _noteFrom = string.Empty;

    [ObservableProperty]
    private bool _hasNote;

    [ObservableProperty]
    private string _paymentState = string.Empty;

    [ObservableProperty]
    private bool _isPaid;

    [ObservableProperty]
    private bool _isReturned;

    [ObservableProperty]
    private bool _isWaiting;

    [ObservableProperty]
    private RoyaltyStatementParts? _parts;

    public void Open(ReceivedReport received)
    {
        var books = FranchiseHubViewModel.BooksOf(App.CompanyManager?.CompanyData);
        var location = books?.Locations.FirstOrDefault(l => l.Number == received.Report.Location);
        if (books == null || location == null)
            return;
        _received = received;
        var report = received.Report;
        Title = "{0}, {1}".TranslateFormat(location.Title, FranchiseText.Month(report.Month));
        var how = received.Delivery == ReportDelivery.ThroughArgo ? "through Argo".Translate() : "as a file".Translate();
        Subtitle = "{0} · sent by {1} {2} on {3}".TranslateFormat(location.LegalName, report.SentBy ?? location.Owner, how,
            Services.DateFormatService.Format(report.SentAt ?? received.ReceivedAt));

        // Head office works the fees out again from the reported sales, so a report made under old rates or changed by hand shows up here.
        var check = HeadOfficeBooks.Recomputed(books, report);
        Matches = check.Total == report.Total;
        var terms = string.Join(", ", check.Fees.Select(f => f.Basis == FeeBasis.PercentOfGrossSales
            ? "{0} {1}".TranslateFormat(f.Name.ToLowerInvariant(), FranchiseText.Percent(f.Rate))
            : "{0} {1}".TranslateFormat(f.Name.ToLowerInvariant(), FranchiseText.Money(f.Rate))));
        CheckText = Matches
            ? "The fees match {0}'s agreement: {1}, with {2} {3}.".TranslateFormat(location.Title, terms, check.SalesTaxName,
                FranchiseText.Percent(check.SalesTaxRate))
            : "At the agreement's rates the fees come to {0}, not {1}. Ask the location to send the report again from the current template.".TranslateFormat(
                FranchiseText.Money(check.Total), FranchiseText.Money(report.Total));

        Parts = new RoyaltyStatementParts(books.Template, report, location.Agreement, RoyaltyRollUpPageViewModel.SystemShares(books, report.Month));
        Note = report.Note ?? string.Empty;
        HasNote = !string.IsNullOrWhiteSpace(report.Note);
        NoteFrom = "Note from {0}".TranslateFormat(report.SentBy ?? location.Owner);
        IsPaid = received.Payment == ReportPayment.Paid;
        IsReturned = received.Payment == ReportPayment.Returned;
        IsWaiting = !IsPaid && !IsReturned;
        CanRecordDebit = received.InvoiceId != null && received.Payment is ReportPayment.Invoiced or ReportPayment.Returned;
        CanMarkReturned = received.Payment == ReportPayment.Paid;
        var invoice = received.InvoiceId ?? "-";
        PaymentState = received.Payment switch
        {
            ReportPayment.Paid => "Invoice {0}, paid by debit on {1}.".TranslateFormat(invoice, Services.DateFormatService.Format(received.PaymentDate)),
            ReportPayment.Returned => "Invoice {0}. The debit came back unpaid on {1}; {2} is still owed.".TranslateFormat(invoice,
                Services.DateFormatService.Format(received.PaymentDate), FranchiseText.Money(report.Total)),
            ReportPayment.Invoiced => "Invoice {0}, to be collected on {1}.".TranslateFormat(invoice, Services.DateFormatService.Format(report.PaymentDate)),
            _ => "Not invoiced yet.".Translate()
        };
        IsOpen = true;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    private void RecordDebit()
    {
        if (_received != null)
            DebitRequested?.Invoke(this, _received);
    }

    [RelayCommand]
    private void MarkReturned()
    {
        if (_received != null)
            ReturnedRequested?.Invoke(this, _received);
    }

    /// <summary>Shows the report again after its payment changed, from the record now in the books.</summary>
    public void Reload()
    {
        if (_received == null || FranchiseHubViewModel.BooksOf(App.CompanyManager?.CompanyData) is not { } books)
            return;
        if (books.ReportFor(_received.Report.Location, _received.Report.Month) is { } current)
            Open(current);
    }

    [RelayCommand]
    private void Print()
    {
        if (_received != null)
            PrintRequested?.Invoke(this, _received);
    }
}
