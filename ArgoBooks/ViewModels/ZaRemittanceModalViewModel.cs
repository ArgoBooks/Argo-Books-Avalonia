using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One month's payment to SARS or a fund in Record payments, owed or paid.</summary>
public sealed partial class ZaPaymentRow : ObservableObject
{
    private readonly Action<ZaPaymentRow>? _select;

    public ZaPaymentRow(ZaAgencyOwed owed, Action<ZaPaymentRow>? select)
    {
        Owed = owed;
        _select = select;
    }

    public ZaAgencyOwed Owed { get; }

    public required string Title { get; init; }

    public required string AmountText { get; init; }

    public required string StatusText { get; init; }

    public bool IsOverdue { get; init; }

    /// <summary>What SARS's amount is made of: PAYE, UIF and SDL less the ETI.</summary>
    public string Breakdown { get; init; } = string.Empty;

    public bool HasBreakdown => Breakdown.Length > 0;

    /// <summary>The PRN or the fund's reference a paid row was recorded with.</summary>
    public string ReferenceText { get; init; } = string.Empty;

    public bool HasReference => ReferenceText.Length > 0;

    public bool IsPaid => Owed.IsPaid;

    [ObservableProperty]
    private bool _isSelected;

    partial void OnIsSelectedChanged(bool value)
    {
        if (value)
            _select?.Invoke(this);
    }
}

/// <summary>Record payments for a South African company: each month's EMP201 payment to SARS and each fund's contributions, owed and paid.</summary>
public partial class ZaRemittanceModalViewModel : ViewModelBase, ICompanyWindow
{
    private readonly Func<CompanyData?> _company;
    private readonly Func<DateTime> _today;
    private readonly Func<DateTime, ZaPayrollRateTable?> _editionFor;
    private readonly bool _ownBooks;

    public ZaRemittanceModalViewModel() : this(null, null, null)
    {
    }

    /// <param name="company">The books to show, which tests give; null shows the open company's.</param>
    /// <param name="today">The day the window is for; null is today.</param>
    /// <param name="editionFor">The rates edition for a day, whose holidays move the due dates; null uses the app's.</param>
    public ZaRemittanceModalViewModel(Func<CompanyData?>? company, Func<DateTime>? today, Func<DateTime, ZaPayrollRateTable?>? editionFor)
    {
        _ownBooks = company != null;
        _company = company ?? (() => App.CompanyManager?.CompanyData);
        _today = today ?? (() => DateTime.Today);
        _editionFor = editionFor ?? ZaPayrollRateService.Shared.GetForDate;
    }

    private DateTime Today => _today().Date;

    [ObservableProperty]
    private bool _isOpen;

    public ObservableCollection<ZaPaymentRow> OwedRows { get; } = [];

    public ObservableCollection<ZaPaymentRow> PaidRows { get; } = [];

    public bool HasOwed => OwedRows.Count > 0;

    public bool HasPaid => PaidRows.Count > 0;

    public bool HasNothingToRecord => OwedRows.Count == 0 && PaidRows.Count == 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedTitle), nameof(HasSelection), nameof(IsSarsSelected), nameof(ReferenceLabel), nameof(ShowsPrnHelp))]
    [NotifyCanExecuteChangedFor(nameof(RecordCommand))]
    private ZaPaymentRow? _selected;

    public string SelectedTitle => Selected?.Title ?? string.Empty;

    public bool HasSelection => Selected != null;

    public bool IsSarsSelected => Selected?.Owed.AgencyId == ZaStatutoryCodes.SarsAgency;

    public string ReferenceLabel => IsSarsSelected ? "Payment reference number (PRN)".Translate() : "Reference".Translate();

    public bool ShowsPrnHelp => IsSarsSelected;

    [ObservableProperty]
    private DateTimeOffset? _paidOn;

    [ObservableProperty]
    private string _reference = string.Empty;

    [ObservableProperty]
    private decimal? _penaltyAndInterest;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => !string.IsNullOrEmpty(Error);

    /// <summary>Raised after a payment is recorded, undone or redone, so the payroll pages refresh.</summary>
    public event EventHandler? Recorded;

    /// <summary>Opens on the payment for the body and month given, or on the first one owed.</summary>
    /// <param name="agencyId">"sars", or "fund:" and the fund's id.</param>
    /// <param name="month">Any day of the month of the runs' pay dates.</param>
    public void Open(string? agencyId = null, DateTime? month = null)
    {
        if (_company() is not { } data || !CraFormat.IsSouthAfrica(data.Settings.Company.Country))
            return;

        Error = null;
        PaidOn = new DateTimeOffset(Today);
        Selected = null;
        Refresh(agencyId, month is { } day ? FirstOf(day) : null);
        IsOpen = true;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    public void CloseForCompanyChange()
    {
        IsOpen = false;
        Selected = null;
        OwedRows.Clear();
        PaidRows.Clear();
        Reference = string.Empty;
        PenaltyAndInterest = null;
        Error = null;
        NotifyRows();
    }

    private bool CanRecord => Selected != null;

    /// <summary>Records the chosen payment as one undo step: the expense, the penalty's own expense, the payment and the runs it clears.</summary>
    [RelayCommand(CanExecute = nameof(CanRecord))]
    private void Record()
    {
        Error = Check();
        if (Error != null || Selected is not { } row || PaidOn is not { } paidOn || _company() is not { } data)
            return;

        ZaRemittanceRecorded recorded = ZaRemittances.Record(data, row.Owed,
            new ZaPaymentDetails(paidOn.Date, Reference, Math.Max(0m, PenaltyAndInterest ?? 0m)));
        string description = "Record payment to {0}".TranslateFormat(row.Owed.AgencyName);

        void Show()
        {
            Changed();
            if (IsOpen)
                Refresh(Selected?.Owed.AgencyId, Selected?.Owed.Month);
            Recorded?.Invoke(this, EventArgs.Empty);
        }

        HistoryFields.Note(HistoryFields.ZaPaymentChanges(recorded.Payment));
        App.UndoRedoManager.RecordAction(new DelegateAction(description,
            () =>
            {
                ZaRemittances.Undo(data, recorded);
                Show();
            },
            () =>
            {
                ZaRemittances.Redo(data, recorded);
                Show();
            }));
        Show();
    }

    private string? Check()
    {
        if (PaidOn is not { } paidOn)
            return "Choose the day you paid.".Translate();
        if (paidOn.Date > Today)
            return "The day you paid can't be after today.".Translate();
        if (IsSarsSelected && Reference.Trim().Length != ZaEmp201.PrnLength)
            return "A PRN is 19 characters.".Translate();
        return null;
    }

    partial void OnSelectedChanged(ZaPaymentRow? oldValue, ZaPaymentRow? newValue)
    {
        foreach (ZaPaymentRow owedRow in OwedRows)
            owedRow.IsSelected = ReferenceEquals(owedRow, newValue);

        // A rebuilt list brings back the same payment as a new row, and what was typed for it stays.
        if (oldValue != null && newValue != null && SameKey(oldValue.Owed, newValue.Owed))
            return;

        Error = null;
        PenaltyAndInterest = null;
        Reference = newValue is { } row && row.Owed.AgencyId == ZaStatutoryCodes.SarsAgency && _company() is { } data
            ? ZaEmp201.Submitted(data, row.Owed.Month)?.Reference ?? string.Empty
            : string.Empty;
    }

    private void Refresh(string? agencyId, DateTime? month)
    {
        OwedRows.Clear();
        PaidRows.Clear();
        ZaPaymentRow? chosen = null;
        if (_company() is { } data)
        {
            IReadOnlyList<ZaAgencyOwed> all = ZaRemittances.Owed(data, Today, _editionFor);
            foreach (ZaAgencyOwed owed in all.Where(o => !o.IsPaid))
                OwedRows.Add(Row(data, owed));

            // Paid shows the latest month with pay runs and the one before, so the month just paid sits beside the one being paid now.
            if (all.Count > 0)
            {
                DateTime from = all.Max(o => o.Month).AddMonths(-1);
                foreach (ZaAgencyOwed paid in all.Where(o => o.IsPaid && o.Month >= from).OrderByDescending(o => o.Month))
                    PaidRows.Add(Row(data, paid));
            }

            chosen = OwedRows.FirstOrDefault(r => r.Owed.AgencyId == agencyId && r.Owed.Month == month) ?? OwedRows.FirstOrDefault();
        }

        NotifyRows();
        Selected = chosen;
    }

    private void NotifyRows()
    {
        OnPropertyChanged(nameof(HasOwed));
        OnPropertyChanged(nameof(HasPaid));
        OnPropertyChanged(nameof(HasNothingToRecord));
    }

    private ZaPaymentRow Row(CompanyData data, ZaAgencyOwed owed)
    {
        bool overdue = !owed.IsPaid && owed.Due.Date < Today;
        string due = $"{ZaPayText.DueDay(owed.Due)} {owed.Due.Year}";
        return new ZaPaymentRow(owed, owed.IsPaid ? null : Select)
        {
            Title = Title(owed),
            AmountText = CurrencyInfo.FormatAmount(owed.Amount, "ZAR"),
            StatusText = owed.Payment is { } payment
                ? "Paid {0}".TranslateFormat(DateFormats.Format(payment.PaidOn, data.Settings.Localization.DateFormat))
                : overdue ? "Overdue since {0}".TranslateFormat(due) : "Due {0}".TranslateFormat(due),
            IsOverdue = overdue,
            Breakdown = owed.IsPaid || owed.AgencyId != ZaStatutoryCodes.SarsAgency ? string.Empty : Breakdown(owed),
            ReferenceText = owed.Payment?.Reference ?? string.Empty,
        };
    }

    private void Select(ZaPaymentRow row) => Selected = row;

    /// <summary>"SARS: EMP201 December 2026", or the fund's name and the month.</summary>
    private static string Title(ZaAgencyOwed owed) => owed.AgencyId == ZaStatutoryCodes.SarsAgency
        ? "SARS: EMP201 {0}".TranslateFormat(MonthText(owed.Month))
        : "{0}, {1}".TranslateFormat(owed.AgencyName, MonthText(owed.Month));

    private static string Breakdown(ZaAgencyOwed owed)
    {
        string paye = Amount(owed.ByCode.GetValueOrDefault(ZaStatutoryCodes.Paye));
        string uif = Amount(owed.ByCode.GetValueOrDefault(ZaStatutoryCodes.Uif));
        string sdl = Amount(owed.ByCode.GetValueOrDefault(ZaStatutoryCodes.Sdl));
        decimal eti = owed.ByCode.GetValueOrDefault(ZaStatutoryCodes.Eti);
        return eti switch
        {
            < 0m => "PAYE {0} · UIF {1} · SDL {2} · less ETI {3}".TranslateFormat(paye, uif, sdl, Amount(-eti)),
            > 0m => "PAYE {0} · UIF {1} · SDL {2} · plus ETI given back {3}".TranslateFormat(paye, uif, sdl, Amount(eti)),
            _ => "PAYE {0} · UIF {1} · SDL {2}".TranslateFormat(paye, uif, sdl),
        };
    }

    /// <summary>A month with its year: December 2026.</summary>
    internal static string MonthText(DateTime month) =>
        $"{new DateTime(2000, month.Month, 1).ToString("MMMM", CultureInfo.InvariantCulture).Translate()} {month.Year.ToString(CultureInfo.InvariantCulture)}";

    private static string Amount(decimal amount) => MoneyFormat.Number(amount, "ZAR");

    private static bool SameKey(ZaAgencyOwed a, ZaAgencyOwed b) => a.AgencyId == b.AgencyId && a.Month == b.Month && a.IsPaid == b.IsPaid;

    private static DateTime FirstOf(DateTime date) => new(date.Year, date.Month, 1);

    private void Changed()
    {
        if (!_ownBooks)
            App.CompanyManager?.MarkAsChanged();
    }
}
