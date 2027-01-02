using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>
/// ViewModel for the Sales Tax modals: filing a registration's period with its payment, and taking a filing back.
/// </summary>
public partial class SalesTaxModalsViewModel : ViewModelBase
{
    private readonly SalesTaxRulesService _rules;

    public SalesTaxModalsViewModel() : this(null)
    {
    }

    public SalesTaxModalsViewModel(SalesTaxRulesService? rules)
    {
        _rules = rules ?? SalesTaxRulesService.Shared;
        FormModal = new SalesTaxFormModalViewModel(_rules) { CorrectionRecorder = RecordCorrection };
    }

    /// <summary>The window that shows a period on the government's own return.</summary>
    public SalesTaxFormModalViewModel FormModal { get; }

    /// <summary>The BIR CAS window of a Philippine company.</summary>
    public BirCasModalViewModel Bir { get; } = new();
    /// <summary>The window that lists a Pakistani month's invoices as IRIS loads them into Annex-C.</summary>
    public FbrAnnexCModalViewModel AnnexCModal { get; } = new();

    /// <summary>Raised when a return is filed or taken back, or that is undone or redone.</summary>
    public event EventHandler? FilingChanged;

    private SalesTaxPeriodRow? _filing;

    [ObservableProperty]
    private bool _isFileModalOpen;

    [ObservableProperty]
    private string _fileTitle = string.Empty;

    [ObservableProperty]
    private string _fileSubtitle = string.Empty;

    /// <summary>How the period's owed figure is made up, one line per amount.</summary>
    public ObservableCollection<SalesTaxFileLine> Lines { get; } = [];

    [ObservableProperty]
    private string _netLabel = string.Empty;

    [ObservableProperty]
    private string _netText = string.Empty;

    [ObservableProperty]
    private string _confirmText = string.Empty;

    [ObservableProperty]
    private string _paidOnLabel = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _paidOn;

    [ObservableProperty]
    private string _paidOnError = string.Empty;

    partial void OnPaidOnChanged(DateTimeOffset? value) => PaidOnError = string.Empty;

    public ObservableCollection<string> PaidFromOptions { get; } = ["Bank transfer", "Cheque", "Credit card", "Cash"];

    [ObservableProperty]
    private string _paidFrom = "Bank transfer";

    [ObservableProperty]
    private string _confirmationNumber = string.Empty;

    [ObservableProperty]
    private string _fileNote = string.Empty;

    /// <summary>Opens the filing form for a period, with what it owes worked out.</summary>
    public void OpenFileModal(SalesTaxPeriodRow row)
    {
        _filing = row;
        var amounts = row.Amounts;
        var currency = CurrencyInfo.GetByCode(row.Currency);
        FileTitle = "File {0}".TranslateFormat(row.FullName);
        FileSubtitle = row.Period.DueDate == null ? row.DatesText : "{0}, due {1}".TranslateFormat(row.DatesText, row.DueFormatted);

        Lines.Clear();
        if (amounts.SchemeOwed is { } schemeOwed)
        {
            Lines.Add(new SalesTaxFileLine("Owed on sales under the {0}".TranslateFormat(amounts.SchemeName ?? string.Empty), currency.Format(schemeOwed)));
        }
        else
        {
            Lines.Add(new SalesTaxFileLine("Tax collected on sales".Translate(), currency.Format(amounts.Collected)));
            if (amounts.Refunded != 0)
                Lines.Add(new SalesTaxFileLine("Less tax on refunds".Translate(), currency.Format(-amounts.Refunded)));
        }
        if (amounts.ReverseCharge != 0)
            Lines.Add(new SalesTaxFileLine("Plus tax you account for under the reverse charge".Translate(), currency.Format(amounts.ReverseCharge)));
        Lines.Add(new SalesTaxFileLine("Less tax paid on purchases".Translate(), currency.Format(-amounts.ClaimedBack)));
        if (amounts.Reversed != 0)
            Lines.Add(new SalesTaxFileLine("Plus tax claimed on goods that were later lost".Translate(), currency.Format(amounts.Reversed)));
        if (amounts.Advance != 0)
            Lines.Add(new SalesTaxFileLine("Less the advance already paid for the year".Translate(), currency.Format(-amounts.Advance)));
        if (amounts.Interest != 0)
            Lines.Add(new SalesTaxFileLine("Plus interest the agency adds for this frequency".Translate(), currency.Format(amounts.Interest)));
        foreach (var correction in amounts.Corrections)
            Lines.Add(new SalesTaxFileLine(correction.Name, correction.OwedFormatted));

        if (row.IsRefundDue)
        {
            NetLabel = "Refund due to you".Translate();
            ConfirmText = "Record Refund".Translate();
            PaidOnLabel = "Received on".Translate();
            FileNote = "Your purchases carried more tax than your sales, so the government owes you the difference.".Translate();
        }
        else
        {
            NetLabel = "Amount to pay".Translate();
            ConfirmText = "Record Payment".Translate();
            PaidOnLabel = "Paid on".Translate();
            FileNote = "This takes the amount off what you owe. It isn't counted as a business expense, since the tax was never your money.".Translate();
        }
        NetText = currency.Format(Math.Abs(amounts.Owed));

        PaidOn = DateTimeOffset.Now;
        PaidOnError = string.Empty;
        PaidFrom = PaidFromOptions[0];
        ConfirmationNumber = string.Empty;
        IsFileModalOpen = true;
    }

    [RelayCommand]
    private void CloseFileModal()
    {
        IsFileModalOpen = false;
        _filing = null;
    }

    [RelayCommand]
    private void ConfirmFile()
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null || _filing is not { } row) return;

        // A return is filed for a period that has ended, so it can't be paid before then.
        var paidOn = (PaidOn ?? DateTimeOffset.Now).Date;
        if (paidOn <= row.Period.End)
        {
            PaidOnError = "The date has to be after the period ends, on {0}.".TranslateFormat(DateFormatService.Format(row.Period.End));
            return;
        }

        var filing = row.IsCompanyWide ? CompanyWideFiling(row) : SalesTaxReturns.NewFiling(data, row.Registration, row.Period, _rules);
        filing.Id = new IdGenerator(data).NextSalesTaxFilingId();
        filing.PaidDate = paidOn;
        filing.PaymentMethod = PaidFrom;
        filing.ConfirmationNumber = ConfirmationNumber.Trim();

        void Add()
        {
            data.SalesTaxFilings.RestoreRecord(filing);
            Changed(data);
        }
        void Take()
        {
            data.SalesTaxFilings.RemoveRecord(filing);
            Changed(data);
        }

        Add();
        HistoryFields.NoteAdded(HistoryFields.SalesTaxReturn, filing);
        App.UndoRedoManager.RecordAction(new DelegateAction($"File sales tax for {row.FullName}", Take, Add));
        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.SalesTaxFiled,
            $"{filing.Frequency.ToString().ToLowerInvariant()}:{(filing.Amount < 0 ? "refund" : "paid")}");
        App.CompanyManager?.MarkAsChanged();
        CloseFileModal();
    }

    /// <summary>A company with no registrations files one return for all its sales tax, as the page shows it in the display currency.</summary>
    private static SalesTaxFiling CompanyWideFiling(SalesTaxPeriodRow row) => new()
    {
        Frequency = row.Frequency,
        PeriodStart = row.Period.Start,
        PeriodEnd = row.Period.End,
        DueDate = row.Period.DueDate,
        Currency = row.Currency,
        Collected = Math.Round(row.Amounts.Collected, 2, MidpointRounding.AwayFromZero),
        Refunded = Math.Round(row.Amounts.Refunded, 2, MidpointRounding.AwayFromZero),
        ClaimedBack = Math.Round(row.Amounts.ClaimedBack, 2, MidpointRounding.AwayFromZero)
    };

    /// <summary>Takes back a filed return, with undo, so the period is owed again.</summary>
    public void RemoveFiling(SalesTaxFiling filing)
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null) return;

        // A bank line matched to the payment is unmatched with it, and matched again if it comes back.
        var lines = data.BankImportSessions.SelectMany(s => s.Lines)
            .Where(l => l.MatchedRecordType == BookRecordType.SalesTaxFiling && l.MatchedRecordId == filing.Id)
            .Select(l => (Line: l, l.MatchStatus, l.MatchedDate, l.MatchConfidence))
            .ToList();
        void Take()
        {
            data.SalesTaxFilings.RemoveRecord(filing);
            foreach (var (line, _, _, _) in lines)
                new BankMatchingService().RejectMatch(line);
            Changed(data);
        }
        void Add()
        {
            data.SalesTaxFilings.RestoreRecord(filing);
            foreach (var (line, status, date, confidence) in lines)
            {
                line.MatchStatus = status;
                line.MatchedRecordType = BookRecordType.SalesTaxFiling;
                line.MatchedRecordId = filing.Id;
                line.MatchedDate = date;
                line.MatchConfidence = confidence;
            }
            Changed(data);
        }

        var history = HistoryFields.SalesTaxReturn.Capture(filing);
        Take();
        HistoryFields.SalesTaxReturn.Note(history, null);
        App.UndoRedoManager.RecordAction(new DelegateAction(
            $"Undo sales tax filing for {SalesTaxPeriods.NameOf(new SalesTaxPeriods.Period(filing.PeriodStart, filing.PeriodEnd, filing.DueDate), filing.Frequency)}",
            Add, Take));
        App.CompanyManager?.MarkAsChanged();
    }

    /// <summary>Records that a GST F7 now stands in place of a filed GST F5, with the corrected totals the window showed, with undo.</summary>
    public void RecordCorrection(SalesTaxFiling filing, SingaporeFiledCheck check)
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null) return;

        var before = (filing.CorrectedBoxes, filing.CorrectedOwed, filing.CorrectedOn);
        var after = (Boxes: SalesTaxForms.Boxes(check.Now), Owed: (decimal?)check.Now.Result, On: (DateTime?)DateTime.Today);
        void Apply()
        {
            (filing.CorrectedBoxes, filing.CorrectedOwed, filing.CorrectedOn) = after;
            Changed(data);
        }
        void Revert()
        {
            (filing.CorrectedBoxes, filing.CorrectedOwed, filing.CorrectedOn) = before;
            Changed(data);
        }

        var history = HistoryFields.SalesTaxReturn.Capture(filing);
        Apply();
        HistoryFields.SalesTaxReturn.Note(history, filing);
        var name = SalesTaxPeriods.NameOf(check.Period, filing.Frequency);
        App.UndoRedoManager.RecordAction(new DelegateAction("Record the GST F7 for {0}".TranslateFormat(name), Revert, Apply));
        App.CompanyManager?.MarkAsChanged();
    }

    /// <summary>Opens a filed period's sales and purchases for editing, with undo.</summary>
    public void Unlock(SalesTaxFiling filing) => SetUnlocked(filing, true, name => "Unlock sales tax for {0}".TranslateFormat(name));

    /// <summary>Locks a filed period's sales and purchases again, with undo.</summary>
    public void Lock(SalesTaxFiling filing) => SetUnlocked(filing, false, name => "Lock sales tax for {0}".TranslateFormat(name));

    private void SetUnlocked(SalesTaxFiling filing, bool unlocked, Func<string, string> describe)
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null || filing.Unlocked == unlocked) return;

        void Apply() { filing.Unlocked = unlocked; Changed(data); }
        void Revert() { filing.Unlocked = !unlocked; Changed(data); }

        var history = HistoryFields.SalesTaxReturn.Capture(filing);
        Apply();
        var name = SalesTaxPeriods.NameOf(new SalesTaxPeriods.Period(filing.PeriodStart, filing.PeriodEnd, filing.DueDate), filing.Frequency);
        HistoryFields.SalesTaxReturn.Note(history, filing);
        App.UndoRedoManager.RecordAction(new DelegateAction(describe(name), Revert, Apply));
        if (unlocked)
            _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.SalesTaxPeriodUnlocked, filing.Frequency.ToString().ToLowerInvariant());
        App.CompanyManager?.MarkAsChanged();
    }

    private void Changed(CompanyData data)
    {
        data.MarkAsModified();
        FilingChanged?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>One amount on the filing form, with what it is.</summary>
public sealed record SalesTaxFileLine(string Label, string Amount);
