using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Sg.Rates;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One payment's card in Record what you paid for Singapore: what a body is owed for a wage month or was paid, and the boxes to record it.</summary>
public sealed partial class SgPaymentCard : ObservableObject
{
    private readonly Action<SgPaymentCard> _record;
    private readonly Func<SgPaymentCard, Task> _downloadFile;
    private readonly Action<SgPaymentCard> _paidOnChanged;

    public SgPaymentCard(SgDue due, DateTime today, Action<SgPaymentCard> record, Func<SgPaymentCard, Task> downloadFile, Action<SgPaymentCard> paidOnChanged)
    {
        Due = due;
        _record = record;
        _downloadFile = downloadFile;
        _paidOnChanged = paidOnChanged;
        _paidOn = new DateTimeOffset(today);
    }

    public SgDue Due { get; }

    public required string Title { get; init; }

    public required string AmountText { get; init; }

    public required string StatusText { get; init; }

    public bool IsOverdue { get; init; }

    /// <summary>Each payment code's part, such as "CPF 14,103.00 · MBMF 48.00 · SDL 63.00".</summary>
    public string Breakdown { get; init; } = string.Empty;

    public bool HasBreakdown => Breakdown.Length > 0;

    /// <summary>Why the money goes to this body, such as an employee without an NRIC paying MBMF to MUIS.</summary>
    public string Note { get; init; } = string.Empty;

    public bool HasNote => Note.Length > 0;

    public bool IsRecorded => Due.IsPaid;

    public bool CanRecord => !Due.IsPaid;

    public bool HasFileButton { get; init; }

    public string ReferenceLabel { get; init; } = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _paidOn;

    [ObservableProperty]
    private string _reference = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsInterest))]
    private string _interestLine = string.Empty;

    public bool ShowsInterest => InterestLine.Length > 0;

    /// <summary>The late payment interest to record, which can be changed to match CPF Board's notice.</summary>
    [ObservableProperty]
    private string _interest = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => !string.IsNullOrEmpty(Error);

    partial void OnPaidOnChanged(DateTimeOffset? value) => _paidOnChanged(this);

    [RelayCommand]
    private void Record() => _record(this);

    [RelayCommand]
    private Task DownloadFile() => _downloadFile(this);
}

/// <summary>Record what you paid for a Singapore company: a card for each wage month's payment to CPF Board, MUIS, SINDA and the Skills and Workforce Development Agency.</summary>
public partial class SgRemittanceModalViewModel : ViewModelBase, ICompanyWindow
{
    private const string Currency = "SGD";

    private readonly SgPayrollRateService _rates;
    private string? _alsoShow;

    public SgRemittanceModalViewModel(SgPayrollRateService? rates = null, DateTime? asOf = null)
    {
        _rates = rates ?? SgPayrollRateService.Shared;
        AsOf = asOf;
    }

    /// <summary>The day the window counts as today, which each card's Paid on starts at.</summary>
    public DateTime? AsOf { get; set; }

    private DateTime Today => (AsOf ?? DateTime.Today).Date;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    [ObservableProperty]
    private bool _isOpen;

    public ObservableCollection<SgPaymentCard> Cards { get; } = [];

    public bool HasNothingToRecord => Cards.Count == 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusMessage))]
    private string _statusMessage = string.Empty;

    public bool HasStatusMessage => StatusMessage.Length > 0;

    public void Open()
    {
        if (Data == null)
            return;

        _alsoShow = null;
        StatusMessage = string.Empty;
        Refresh();
        IsOpen = true;
    }

    /// <summary>Opens from a Due dates row, showing that row's payment even when it was paid a while ago.</summary>
    public void OpenFor(DueDateRow row)
    {
        Open();
        _alsoShow = row.Id;
        Refresh();
    }

    [RelayCommand]
    private void Close()
    {
        IsOpen = false;
        Cards.Clear();
        _alsoShow = null;
    }

    public void CloseForCompanyChange() => Close();

    private void Refresh()
    {
        Cards.Clear();
        if (Data is { } data)
        {
            foreach (SgDue due in Shown(data))
                Cards.Add(Card(data, due));
        }

        OnPropertyChanged(nameof(HasNothingToRecord));
    }

    /// <summary>Everything owed, oldest first, then what was paid for the latest month paid.</summary>
    private List<SgDue> Shown(CompanyData data)
    {
        List<int> years = [.. data.PayRuns
            .Where(r => r.Status != PayRunStatus.Draft && r.Lines.Any(l => l.Sg != null))
            .SelectMany(r => r.Lines.Where(l => l.Sg != null).Select(l => SgRemittances.WageMonthOf(r, l).Year))
            .Distinct()
            .Order()];
        List<SgDue> all = [.. years.SelectMany(y => SgRemittances.Dues(data, y, _rates))];
        DateTime? latestPaid = all.Where(d => d.IsPaid).Select(d => (DateTime?)d.WageMonth).Max();
        return
        [
            .. all.Where(d => !d.IsPaid),
            .. all.Where(d => d.IsPaid && (d.WageMonth == latestPaid || RowId(d) == _alsoShow)).OrderByDescending(d => d.WageMonth),
        ];
    }

    private static string RowId(SgDue due)
    {
        string id = $"payroll-sg:{due.AgencyId}:{due.WageMonth.ToString("yyyy-MM", CultureInfo.InvariantCulture)}";
        return due.Paid is { ExpenseId.Length: > 0 } paid ? $"{id}:{paid.ExpenseId}" : id;
    }

    private SgPaymentCard Card(CompanyData data, SgDue due)
    {
        DateTime today = Today;
        bool overdue = !due.IsPaid && due.DueOn.Date < today;
        var card = new SgPaymentCard(due, today, Record, DownloadFileAsync, UpdateInterest)
        {
            Title = Title(due),
            AmountText = Dollars(due.Amount),
            StatusText = Status(due, today),
            IsOverdue = overdue,
            Breakdown = due.IsPaid || due.AgencyId != SgAgencies.Cpf ? string.Empty : Breakdown(due),
            Note = due.IsPaid ? string.Empty : Note(data, due),
            HasFileButton = !due.IsPaid && due.AgencyId == SgAgencies.Cpf && SgEzPayFile.NeedsSubmission(data, due.WageMonth),
            ReferenceLabel = due.AgencyId is SgAgencies.Muis or SgAgencies.Sinda ? "Cheque or reference".Translate() : "Reference".Translate(),
        };
        UpdateInterest(card);
        return card;
    }

    private static string Title(SgDue due)
    {
        string month = MonthText(due.WageMonth);
        if (due.IsPaid)
            return $"{due.AgencyName} · {month}";
        return due.AgencyId switch
        {
            SgAgencies.Cpf => "CPF Board · CPF, funds and SDL · {0}".TranslateFormat(month),
            SgAgencies.Muis => "MUIS · MBMF paid directly · {0}".TranslateFormat(month),
            SgAgencies.Sinda => "SINDA · SINDA paid directly · {0}".TranslateFormat(month),
            SgAgencies.Swda => "SDL · Skills and Workforce Development Agency · {0}".TranslateFormat(month),
            _ => $"{due.AgencyName} · {month}",
        };
    }

    private static string Status(SgDue due, DateTime today)
    {
        if (due.Paid is { } paid)
        {
            string on = ShortDate(paid.PaidOn);
            return paid.Reference is { Length: > 0 } reference ? "Paid {0} · Reference {1}".TranslateFormat(on, reference) : "Paid {0}".TranslateFormat(on);
        }

        return due.DueOn.Date < today
            ? "Overdue since {0}".TranslateFormat(LongDate(due.DueOn))
            : "Due {0}".TranslateFormat(LongDate(due.DueOn));
    }

    /// <summary>CPF Board's amount by payment code, in EZPay's code order.</summary>
    private static string Breakdown(SgDue due)
    {
        var parts = new List<string>();
        foreach ((string code, string name) in new[]
                 {
                     ("01", "CPF"), ("02", "MBMF"), ("03", "SINDA"), ("04", "CDAC"), ("05", "ECF"), ("10", "Community Chest".Translate()), ("11", "SDL"),
                 })
        {
            if (due.ByPaymentCode.GetValueOrDefault(code) is var amount and not 0m)
                parts.Add($"{name} {Amount(amount)}");
        }

        return string.Join(" · ", parts);
    }

    private string Note(CompanyData data, SgDue due)
    {
        if (due.AgencyId == SgAgencies.Swda)
        {
            string payNow = _rates.GetForDate(due.WageMonth)?.Sdl.PayNowUen ?? string.Empty;
            string uen = SgIds.Normalize(data.Settings.Company.SgPayroll?.Uen);
            return "Nobody had CPF this month, so pay SDL by PayNow to UEN {0}, reference {1} {2}.".TranslateFormat(
                payNow, uen, due.WageMonth.ToString("MMyy", CultureInfo.InvariantCulture));
        }

        if (due.AgencyId is not (SgAgencies.Muis or SgAgencies.Sinda))
            return string.Empty;

        List<Employee> people = [.. due.Runs
            .SelectMany(r => r.Lines.Where(l => l.Sg != null && SgRemittances.WageMonthOf(r, l) == due.WageMonth
                                                && l.Sg.Statutory.Any(s => s.AgencyId == due.AgencyId && s.Employee + s.Employer != 0m)))
            .Select(l => l.EmployeeId)
            .Distinct()
            .Select(id => data.Employees.FirstOrDefault(e => e.Id == id))
            .OfType<Employee>()];
        return string.Join(" ", people.Select(person =>
        {
            bool male = person.Sg?.Sex == SgSex.Male;
            if (due.AgencyId == SgAgencies.Sinda)
                return "SINDA for {0}, who has no NRIC. Pay it to SINDA directly.".TranslateFormat(person.Name);
            return male
                ? "{0} has no NRIC, so his MBMF goes to MUIS, not CPF.".TranslateFormat(person.Name)
                : "{0} has no NRIC, so her MBMF goes to MUIS, not CPF.".TranslateFormat(person.Name);
        }));
    }

    // CPF Board charges interest from the day after the due date, so the line follows the Paid on date as it is picked.
    private void UpdateInterest(SgPaymentCard card)
    {
        card.Error = null;
        if (card.IsRecorded || card.PaidOn is not { } paidOn)
        {
            card.InterestLine = string.Empty;
            card.Interest = string.Empty;
            return;
        }

        decimal interest = SgRemittances.LateInterest(card.Due, paidOn.Date, _rates);
        if (interest <= 0m)
        {
            card.InterestLine = string.Empty;
            card.Interest = string.Empty;
            return;
        }

        SgCpfRatesText rates = RatesText(card.Due.WageMonth);
        card.InterestLine = "Late payment interest: {0} ({1}% a month, at least {2}). Argo Books records it as its own expense."
            .TranslateFormat(Dollars(interest), rates.Percent, rates.Minimum);
        card.Interest = Amount(interest);
    }

    private SgCpfRatesText RatesText(DateTime wageMonth)
    {
        var cpf = _rates.GetForDate(wageMonth)?.Cpf;
        return new SgCpfRatesText(
            (cpf?.LateInterestMonthlyPercent ?? 1.5m).ToString("0.##", CultureInfo.InvariantCulture),
            Dollars(cpf?.LateInterestMinimum ?? 5m));
    }

    private async Task DownloadFileAsync(SgPaymentCard card)
    {
        StatusMessage = string.Empty;
        if (Data is not { } data)
            return;
        StatusMessage = await SgPayrollFiles.SaveEzPayAsync(data, card.Due.WageMonth) ?? string.Empty;
    }

    /// <summary>Records the card's payment as one undo step: the expense, any interest as an expense of its own, and every run of the month it clears.</summary>
    private void Record(SgPaymentCard card)
    {
        card.Error = Check(card, out decimal interest);
        if (card.Error != null || card.PaidOn is not { } paidOn || Data is not { } data)
            return;

        SgRemittanceRecorded? recorded = SgRemittances.RecordPayment(data, card.Due.AgencyId, card.Due.WageMonth, paidOn.Date, card.Reference, interest);
        if (recorded == null)
        {
            Refresh();
            return;
        }

        void Show()
        {
            App.CompanyManager?.MarkAsChanged();
            if (IsOpen)
                Refresh();
            App.SgPayrollHub?.RaiseChanged();
        }

        HistoryFields.Note(HistoryFields.SgPaymentChanges(recorded.Payment));
        App.UndoRedoManager.RecordAction(new DelegateAction("Record payment to {0}".TranslateFormat(card.Due.AgencyName),
            () =>
            {
                SgRemittances.Undo(data, recorded);
                Show();
            },
            () =>
            {
                SgRemittances.Redo(data, recorded);
                Show();
            }));
        StatusMessage = string.Empty;
        Show();
    }

    private string? Check(SgPaymentCard card, out decimal interest)
    {
        interest = 0m;
        if (card.PaidOn is not { } paidOn)
            return "Choose the day you paid.".Translate();
        if (paidOn.Date > Today)
            return "The day you paid can't be after today.".Translate();
        if (card.ShowsInterest && !TryAmount(card.Interest, out interest))
            return "Enter the interest as a number of zero or more.".Translate();
        return null;
    }

    internal static bool TryAmount(string? text, out decimal amount)
    {
        amount = 0m;
        if (string.IsNullOrWhiteSpace(text))
            return true;
        string typed = text.Trim().Replace("S$", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();
        return decimal.TryParse(typed, NumberStyles.Number, CultureInfo.CurrentCulture, out amount) && amount >= 0m;
    }

    internal static string Amount(decimal amount) => MoneyFormat.Number(amount, Currency);

    internal static string Dollars(decimal amount) => MoneyFormat.Format(amount, Currency, "S$", 2);

    internal static string ShortDate(DateTime date) => date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);

    internal static string LongDate(DateTime date) => date.ToString("dddd d MMMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>A month with its year: December 2026.</summary>
    internal static string MonthText(DateTime month) =>
        $"{month.ToString("MMMM", CultureInfo.InvariantCulture).Translate()} {month.Year}";

    private sealed record SgCpfRatesText(string Percent, string Minimum);
}
