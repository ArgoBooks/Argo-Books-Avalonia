using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India.Rates;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One payment's card in Record what you paid: what is owed or was paid, and the boxes to record it.</summary>
public sealed partial class IndiaPaymentCard : ObservableObject
{
    private readonly Action<IndiaPaymentCard> _record;
    private readonly Func<IndiaPaymentCard, Task> _downloadFile;

    public IndiaPaymentCard(IndiaAgencyOwed owed, DateTime today, Action<IndiaPaymentCard> record, Func<IndiaPaymentCard, Task> downloadFile)
    {
        Owed = owed;
        _record = record;
        _downloadFile = downloadFile;
        _paidOn = new DateTimeOffset(today);
        if (owed.Challan is { } challan)
        {
            _bsrCode = challan.BsrCode ?? string.Empty;
            _challanSerial = challan.ChallanNumber ?? string.Empty;
        }
    }

    public IndiaAgencyOwed Owed { get; }

    public required string Title { get; init; }

    public required string AmountText { get; init; }

    public required string StatusText { get; init; }

    public bool IsOverdue { get; init; }

    public string Breakdown { get; init; } = string.Empty;

    public bool HasBreakdown => Breakdown.Length > 0;

    /// <summary>A caution under the card, such as a due date nobody has checked on an official page.</summary>
    public string Warning { get; init; } = string.Empty;

    public bool HasWarning => Warning.Length > 0;

    public bool IsRecorded => Owed.IsPaid;

    /// <summary>The upload file's button, such as "Download ECR file", or empty for a body that takes no file.</summary>
    public string FileButton { get; init; } = string.Empty;

    public bool HasFileButton => FileButton.Length > 0;

    /// <summary>What the receipt's number is called, such as "TRRN"; salary TDS asks for the BSR code and challan serial number instead.</summary>
    public string ReferenceLabel { get; init; } = string.Empty;

    public bool CanRecord { get; init; }

    public bool IsTds => Owed.AgencyId == IndiaStatutoryCodes.IncomeTax;

    public bool AsksForReference => CanRecord && !IsTds;

    public bool AsksForChallan => CanRecord && IsTds;

    [ObservableProperty]
    private DateTimeOffset? _paidOn;

    [ObservableProperty]
    private string _reference = string.Empty;

    [ObservableProperty]
    private string _bsrCode = string.Empty;

    [ObservableProperty]
    private string _challanSerial = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => !string.IsNullOrEmpty(Error);

    [RelayCommand]
    private void Record() => _record(this);

    [RelayCommand]
    private Task DownloadFile() => _downloadFile(this);
}

/// <summary>
/// Record what you paid, for a company in India: a card for each payment to EPFO, ESIC, the Income Tax Department and the states,
/// each recorded as the payroll remittance expense with its receipt or challan details.
/// </summary>
public partial class IndiaRemittanceModalViewModel : ViewModelBase
{
    /// <summary>How many days ahead a payment whose period is still running can be recorded, and how long a paid one of the business's own stays listed.</summary>
    public const int RecordAheadDays = 30;

    private readonly Func<CompanyData?> _company;
    private readonly Func<DateTime> _today;
    private readonly Func<bool> _hasPremium;
    private readonly IndiaPayrollRateService _rates;
    private readonly bool _ownBooks;
    private string? _alsoShow;

    public IndiaRemittanceModalViewModel() : this(null, null, null, null)
    {
    }

    /// <param name="company">The books to show, which the screens tool and tests give; null shows the open company's.</param>
    /// <param name="today">The day the window is for; null is today.</param>
    /// <param name="hasPremium">Whether the plan makes the upload files; null asks the app.</param>
    public IndiaRemittanceModalViewModel(Func<CompanyData?>? company, Func<DateTime>? today, Func<bool>? hasPremium, IndiaPayrollRateService? rates)
    {
        _ownBooks = company != null;
        _company = company ?? (() => App.CompanyManager?.CompanyData);
        _today = today ?? (() => DateTime.Today);
        _hasPremium = hasPremium ?? (() => App.HasPremiumFeatures);
        _rates = rates ?? IndiaPayrollRateService.Shared;
    }

    private DateTime Today => _today().Date;

    [ObservableProperty]
    private bool _isPayDuesOpen;

    public ObservableCollection<IndiaPaymentCard> PayDueCards { get; } = [];

    public bool HasNothingToRecord => PayDueCards.Count == 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusMessage))]
    private string _statusMessage = string.Empty;

    public bool HasStatusMessage => StatusMessage.Length > 0;

    /// <summary>Raised after a payment is recorded, undone or redone, so the Pay Runs page can refresh.</summary>
    public event EventHandler? Recorded;

    public void Open()
    {
        if (_company() is not { } data || !IndiaCompany.Is(data))
            return;

        _alsoShow = null;
        StatusMessage = string.Empty;
        Refresh();
        IsPayDuesOpen = true;
    }

    /// <summary>Opens from a Due dates row, showing that row's payment even when it is a while off.</summary>
    public void OpenFor(DueDateRow row)
    {
        Open();
        _alsoShow = row.Id;
        Refresh();
    }

    [RelayCommand]
    private void ClosePayDues() => IsPayDuesOpen = false;

    private void Refresh()
    {
        PayDueCards.Clear();
        if (_company() is { } data)
        {
            foreach (IndiaAgencyOwed owed in Shown(data))
                PayDueCards.Add(Card(data, owed));
        }

        OnPropertyChanged(nameof(HasNothingToRecord));
    }

    /// <summary>
    /// Everything owed, then what was paid for the latest month's pay, then the business's own Professional Tax while it is near:
    /// due within <see cref="RecordAheadDays"/> days, late, or paid in the last <see cref="RecordAheadDays"/> days.
    /// </summary>
    private List<IndiaAgencyOwed> Shown(CompanyData data)
    {
        DateTime today = Today;
        List<IndiaAgencyOwed> runs = IndiaRemittances.ForRuns(data, _rates.GetForDate, today);
        DateTime? latest = data.PayRuns
            .Where(r => r.Status == PayRunStatus.Approved && r.VoidsPayRunId == null && r.PayDate.Date <= today && r.Lines.Any(l => l.India != null))
            .Select(r => (DateTime?)new DateTime(r.PeriodEnd.Year, r.PeriodEnd.Month, 1))
            .Max();
        var shown = runs
            .Where(o => !o.IsPaid
                        || o.Runs.Any(r => latest != null && new DateTime(r.PeriodEnd.Year, r.PeriodEnd.Month, 1) == latest)
                        || RowId(o) == _alsoShow)
            .ToList();
        shown.AddRange(IndiaRemittances.OwnProfessionalTax(data, today, _rates.GetForDate).Where(o =>
            o.IsPaid ? o.PaidBy!.Date.Date >= today.AddDays(-RecordAheadDays) : o.Due <= today.AddDays(RecordAheadDays) || OwnRowId(o) == _alsoShow));
        return shown;
    }

    private static string RowId(IndiaAgencyOwed owed) => $"payroll:{owed.AgencyId}:{owed.PeriodEnd:yyyy-MM}";

    private static string OwnRowId(IndiaAgencyOwed owed) => $"payroll:pt-own:{owed.State}:{IndiaFinancialYear.NameOf(owed.PeriodStart)}";

    private IndiaPaymentCard Card(CompanyData data, IndiaAgencyOwed owed)
    {
        DateTime today = Today;
        bool own = owed.Code.StartsWith(IndiaRemittances.OwnProfessionalTaxPrefix, StringComparison.Ordinal);
        bool professionalTax = owed.Code.StartsWith(IndiaStatutoryCodes.ProfessionalTaxPrefix, StringComparison.Ordinal);
        decimal stillToTake = professionalTax ? IndiaRemittances.ProfessionalTaxStillToTake(data, owed, _rates.GetForDate) : 0m;
        bool ended = owed.PeriodEnd.Date < today;
        bool overdue = !owed.IsPaid && owed.Due is { } due && due.Date < today;
        bool canRecord = !owed.IsPaid && (ended || overdue || owed.Due is { } soon && soon.Date <= today.AddDays(RecordAheadDays));

        return new IndiaPaymentCard(owed, today, Record, DownloadFileAsync)
        {
            Title = Title(owed, own, ended),
            AmountText = CurrencyInfo.FormatAmount(owed.Amount + stillToTake, "INR"),
            StatusText = Status(owed, today),
            IsOverdue = overdue,
            Breakdown = owed.IsPaid ? string.Empty : Breakdown(owed, stillToTake),
            Warning = !owed.IsPaid && owed.Due != null && !owed.DueChecked
                ? "Argo Books hasn't checked this date on an official page. Confirm it with the state before you pay.".Translate()
                : string.Empty,
            FileButton = owed.IsPaid ? string.Empty : owed.KindOrder switch
            {
                0 => "Download ECR file".Translate(),
                1 => "Download contribution file".Translate(),
                _ => string.Empty,
            },
            ReferenceLabel = owed.KindOrder switch
            {
                0 => "TRRN".Translate(),
                1 => "Challan no.".Translate(),
                _ => "Receipt no.".Translate(),
            },
            CanRecord = canRecord,
        };
    }

    private static string Title(IndiaAgencyOwed owed, bool own, bool ended)
    {
        string state = owed.State is { } code ? RegionCodes.NameOf("India", code) : string.Empty;
        string period = Period(owed.PeriodStart, owed.PeriodEnd);
        if (own)
            return "Professional Tax on your business · {0} · {1}".TranslateFormat(owed.AgencyName, IndiaFinancialYear.NameOf(owed.PeriodStart));
        if (owed.KindOrder >= 3 && !ended)
            period = "{0} so far".TranslateFormat(period);
        return owed.KindOrder switch
        {
            0 => "EPFO · Provident Fund · {0}".TranslateFormat(period),
            1 => "ESIC · ESI · {0}".TranslateFormat(period),
            2 => "Income Tax · TDS on salaries · {0}".TranslateFormat(period),
            // A city corporation's Professional Tax or a state's second welfare fund is paid apart, so its own name tells the cards apart.
            _ when owed.AgencyId.Contains('/') => "{0} · {1}".TranslateFormat(owed.AgencyName, period),
            3 => "Labour Welfare Fund · {0} · {1}".TranslateFormat(state, period),
            _ => "Professional Tax · {0} · {1}".TranslateFormat(state, period),
        };
    }

    /// <summary>A period as the cards show it: December 2026, July–December 2026, March 2026–February 2027, or 2026-27 for a tax year.</summary>
    public static string Period(DateTime start, DateTime end)
    {
        int months = (end.Year - start.Year) * 12 + end.Month - start.Month + 1;
        string first = IndiaPayText.MonthName(start.Month);
        string last = IndiaPayText.MonthName(end.Month);
        return months switch
        {
            1 => $"{first} {start.Year}",
            12 => IndiaFinancialYear.NameOf(end),
            _ when start.Year == end.Year => $"{first}–{last} {end.Year}",
            _ => $"{first} {start.Year}–{last} {end.Year}",
        };
    }

    private static string Status(IndiaAgencyOwed owed, DateTime today)
    {
        if (owed.PaidBy is { } expense)
        {
            string paid = IndiaPayText.Date(expense.Date);
            if (owed.Challan is { BsrCode: { } bsr, ChallanNumber: { } serial })
                return "Paid {0} · BSR {1} · Challan {2}".TranslateFormat(paid, bsr, serial);
            if (owed.Payment?.Reference is { Length: > 0 } reference)
            {
                return owed.KindOrder switch
                {
                    0 => "Paid {0} · TRRN {1}".TranslateFormat(paid, reference),
                    1 => "Paid {0} · Challan {1}".TranslateFormat(paid, reference),
                    _ => "Paid {0} · Receipt {1}".TranslateFormat(paid, reference),
                };
            }

            return "Paid {0}".TranslateFormat(paid);
        }

        if (owed.Due is not { } due)
            return "Argo Books has no due date for this. Check it with the state.".Translate();
        string date = IndiaPayText.LongDate(due);
        int months = (owed.PeriodEnd.Year - owed.PeriodStart.Year) * 12 + owed.PeriodEnd.Month - owed.PeriodStart.Month + 1;
        if (due.Date < today)
            return "Overdue since {0}".TranslateFormat(date);
        if (owed.Task == IndiaDueTask.PayAndFile && months == 12)
            return "Due with the yearly return by {0}".TranslateFormat(date);
        if (owed.Task == IndiaDueTask.PayAndFile)
            return "Due with the return by {0}".TranslateFormat(date);
        return "Due {0}".TranslateFormat(date);
    }

    private static string Breakdown(IndiaAgencyOwed owed, decimal stillToTake)
    {
        if (owed.KindOrder == 0)
        {
            return "PF {0} · Admin {1} · Pension {2} · EDLI {3}".TranslateFormat(
                IndiaPayText.Amount(owed.ByCode.GetValueOrDefault(IndiaStatutoryCodes.ProvidentFund)),
                IndiaPayText.Amount(owed.ByCode.GetValueOrDefault(IndiaStatutoryCodes.PfAdmin)),
                IndiaPayText.Amount(owed.ByCode.GetValueOrDefault(IndiaStatutoryCodes.Pension)),
                IndiaPayText.Amount(owed.ByCode.GetValueOrDefault(IndiaStatutoryCodes.Edli)));
        }

        if (stillToTake > 0m)
            return "Taken so far {0} · Still to take {1}".TranslateFormat(IndiaPayText.Amount(owed.Amount), IndiaPayText.Amount(stillToTake));
        if (owed.KindOrder is 1 or 3 && owed.Employer != 0m)
            return "Employees {0} · Your share {1}".TranslateFormat(IndiaPayText.Amount(owed.Employee), IndiaPayText.Amount(owed.Employer));
        return string.Empty;
    }

    private async Task DownloadFileAsync(IndiaPaymentCard card)
    {
        StatusMessage = string.Empty;
        if (_company() is not { } data)
            return;
        IndiaPayrollReturnKind form = card.Owed.KindOrder == 0 ? IndiaPayrollReturnKind.Ecr : IndiaPayrollReturnKind.EsiContributions;
        StatusMessage = await IndiaPayrollFiles.SaveAsync(data, form, card.Owed.PeriodStart, _hasPremium()) ?? string.Empty;
    }

    /// <summary>Records the card's payment as one undo step: the expense, the receipt or challan, and the runs it clears.</summary>
    private void Record(IndiaPaymentCard card)
    {
        card.Error = Check(card);
        if (card.Error != null || card.PaidOn is not { } paidOn || _company() is not { } data)
            return;

        IndiaRemittanceRecorded recorded = IndiaRemittances.Record(data, card.Owed,
            new IndiaPaymentDetails(paidOn.Date, card.Reference, card.IsTds ? card.BsrCode.Trim() : null, card.IsTds ? card.ChallanSerial.Trim() : null));
        string description = "Record payment to {0}".TranslateFormat(card.Owed.AgencyName);

        void Show()
        {
            Changed();
            if (IsPayDuesOpen)
                Refresh();
            Recorded?.Invoke(this, EventArgs.Empty);
        }

        App.UndoRedoManager.RecordAction(new DelegateAction(description,
            () =>
            {
                IndiaRemittances.Undo(data, recorded);
                Show();
            },
            () =>
            {
                IndiaRemittances.Redo(data, recorded);
                Show();
            }));
        StatusMessage = string.Empty;
        Show();
    }

    private string? Check(IndiaPaymentCard card)
    {
        if (card.PaidOn is not { } paidOn)
            return "Choose the day you paid.".Translate();
        if (paidOn.Date > Today)
            return "The day you paid can't be after today.".Translate();
        if (card.IsTds)
        {
            string bsr = card.BsrCode.Trim();
            string serial = card.ChallanSerial.Trim();
            if (bsr.Length != 7 || !bsr.All(char.IsAsciiDigit))
                return "The BSR code is the 7 digits on the challan.".Translate();
            if (serial.Length is 0 or > 5 || !serial.All(char.IsAsciiDigit))
                return "The challan no. is up to 5 digits on the challan.".Translate();
        }

        return null;
    }

    private void Changed()
    {
        if (!_ownBooks)
            App.CompanyManager?.MarkAsChanged();
    }
}
