using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A reason for leaving the final pay offers, with the UIF employment status code the UI-19 and the declaration file report.</summary>
public sealed record ZaLeavingReasonChoice(string Code, string Name)
{
    public override string ToString() => Name;
}

/// <summary>One line of the final pay's amounts, where a total is set apart and a deduction is greyed.</summary>
public sealed class ZaFinalPayRow
{
    public required string Name { get; init; }

    public required string Amount { get; init; }

    public bool IsTotal { get; init; }

    public bool IsDeduction { get; init; }
}

/// <summary>The final pay window for a South African employee who is leaving: pay to the last day, unused leave, any severance, the final tax-period PAYE, and the leaver's papers once it is approved.</summary>
public partial class ZaFinalPayModalViewModel : ViewModelBase, ICompanyWindow
{
    private readonly Func<CompanyData?> _company;
    private readonly Func<DateTime> _today;
    private readonly ZaPayrollService _payroll;
    private readonly bool _ownBooks;
    private readonly Func<bool> _hasPayroll;
    private Employee? _employee;
    private ZaFinalPayDraft? _draft;
    private ZaFinalPayApproval? _approval;
    private bool _loading;

    public ZaFinalPayModalViewModel() : this(null, null, null)
    {
    }

    /// <param name="company">The books to work in, which tests give; null uses the open company's.</param>
    /// <param name="today">The day the window is for; null is today.</param>
    /// <param name="payroll">The payroll service, whose rates the pay is worked on; null is the app's.</param>
    /// <param name="hasPayroll">Whether the plan unlocks payroll; null asks the app.</param>
    public ZaFinalPayModalViewModel(Func<CompanyData?>? company, Func<DateTime>? today, ZaPayrollService? payroll, Func<bool>? hasPayroll = null)
    {
        _ownBooks = company != null;
        _company = company ?? (() => App.CompanyManager?.CompanyData);
        _today = today ?? (() => DateTime.Today);
        _payroll = payroll ?? ZaPayrollService.Shared;
        _hasPayroll = hasPayroll ?? (() => App.HasPayrollFeatures);
        _reason = Reasons[0];
    }

    private DateTime Today => _today().Date;

    /// <summary>Prints the leaver's IRP5 or IT3(a); the hub sets it to the payroll files.</summary>
    public Func<Employee, Task>? PrintIrp5 { get; set; }

    /// <summary>Prints the leaver's UI-19; the hub sets it to the payroll files.</summary>
    public Func<Employee, Task>? PrintUi19 { get; set; }

    /// <summary>Prints the leaver's certificate of service, with the reason for leaving when the second argument is true; the hub sets it to the payroll files.</summary>
    public Func<Employee, bool, Task>? PrintServiceCertificate { get; set; }

    /// <summary>Raised after approving and after its undo or redo, so the Employees and Pay Runs pages reload.</summary>
    public event EventHandler? FinalPayChanged;

    /// <summary>The final pay the window shows, for tests.</summary>
    internal ZaFinalPayDraft? Draft => _draft;

    /// <summary>The employee the window is for.</summary>
    public Employee? Employee => _employee;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _lastDay;

    [ObservableProperty]
    private DateTimeOffset? _payDate;

    public IReadOnlyList<ZaLeavingReasonChoice> Reasons { get; } = ZaUi19.Reasons.Select(r => new ZaLeavingReasonChoice(r.Code, r.Name.Translate())).ToList();

    [ObservableProperty]
    private ZaLeavingReasonChoice _reason;

    [ObservableProperty]
    private bool _hasSeverance;

    [ObservableProperty]
    private decimal? _severanceAmount;

    [ObservableProperty]
    private string _directiveNumber = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _directiveIssuedOn;

    [ObservableProperty]
    private decimal? _severanceTax;

    [ObservableProperty]
    private bool _recoverLoan;

    [ObservableProperty]
    private bool _hasLoan;

    [ObservableProperty]
    private string _recoverLoanText = string.Empty;

    /// <summary>Prints why the employee left on the certificate of service, which BCEA section 42 leaves to the employee's choice.</summary>
    [ObservableProperty]
    private bool _printReason;

    [ObservableProperty]
    private string _netPay = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPapersNote))]
    private string _papersNote = string.Empty;

    public bool HasPapersNote => PapersNote.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string _error = string.Empty;

    public bool HasError => Error.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsPrintReason))]
    private bool _hasDraft;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApproveCommand))]
    private bool _canApprove;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditable), nameof(ShowsPapers))]
    [NotifyCanExecuteChangedFor(nameof(ApproveCommand), nameof(PrintIrp5Command), nameof(PrintUi19Command), nameof(PrintServiceCertificateCommand))]
    private bool _isApproved;

    /// <summary>The employee's final pay was approved before the window opened, so the window only prints the papers.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditable), nameof(ShowsPapers), nameof(ShowsPrintReason))]
    [NotifyCanExecuteChangedFor(nameof(PrintIrp5Command), nameof(PrintUi19Command), nameof(PrintServiceCertificateCommand))]
    private bool _isRecorded;

    /// <summary>The boxes take typing until the final pay is in the books.</summary>
    public bool IsEditable => !ShowsPapers;

    /// <summary>The footer offers the IRP5, UI-19 and certificate of service once the final pay is in the books.</summary>
    public bool ShowsPapers => IsApproved || IsRecorded;

    public bool ShowsPrintReason => HasDraft || IsRecorded;

    public ObservableCollection<ZaFinalPayRow> Earnings { get; } = [];

    public ObservableCollection<ZaFinalPayRow> Deductions { get; } = [];

    public void Open(Employee employee)
    {
        if (_company() is not { } data || !CraFormat.IsSouthAfrica(data.Settings.Company.Country))
            return;

        _employee = employee;
        _draft = null;
        _approval = null;
        _loading = true;
        Title = "Final pay: {0}".TranslateFormat(employee.Name);
        DateTime lastDay = (employee.EndDate ?? employee.Za?.Leaving?.LastDay ?? Today).Date;
        LastDay = new DateTimeOffset(lastDay);
        PayDate = new DateTimeOffset(lastDay);
        Reason = Reasons.FirstOrDefault(r => r.Code == employee.Za?.Leaving?.Status?.Trim()) ?? Reasons[0];
        HasSeverance = false;
        SeveranceAmount = null;
        DirectiveNumber = string.Empty;
        DirectiveIssuedOn = null;
        SeveranceTax = null;
        RecoverLoan = false;
        PrintReason = false;
        IsApproved = false;
        IsRecorded = false;
        _loading = false;
        IsOpen = true;
        Recalculate();
    }

    [RelayCommand]
    private void Close()
    {
        IsOpen = false;
        _draft = null;
    }

    public void CloseForCompanyChange()
    {
        IsOpen = false;
        _employee = null;
        _draft = null;
        _approval = null;
        IsApproved = false;
        IsRecorded = false;
        Clear();
    }

    partial void OnLastDayChanged(DateTimeOffset? value) => Recalculate();

    partial void OnPayDateChanged(DateTimeOffset? value) => Recalculate();

    partial void OnReasonChanged(ZaLeavingReasonChoice value) => Recalculate();

    partial void OnHasSeveranceChanged(bool value) => Recalculate();

    partial void OnSeveranceAmountChanged(decimal? value) => Recalculate();

    partial void OnDirectiveNumberChanged(string value) => Recalculate();

    partial void OnDirectiveIssuedOnChanged(DateTimeOffset? value) => Recalculate();

    partial void OnSeveranceTaxChanged(decimal? value) => Recalculate();

    partial void OnRecoverLoanChanged(bool value) => Recalculate();

    private void Clear()
    {
        Earnings.Clear();
        Deductions.Clear();
        NetPay = string.Empty;
        PapersNote = string.Empty;
        RecoverLoanText = string.Empty;
        HasLoan = false;
        HasDraft = false;
        Error = string.Empty;
        CanApprove = false;
    }

    // Works the final pay out again from what is entered, so every amount follows the typing.
    private void Recalculate()
    {
        if (_loading || !IsOpen || IsApproved || _employee is not { } employee || _company() is not { } data)
            return;

        Clear();
        _draft = null;
        IsRecorded = false;
        if (LastDay is not { } lastDay)
        {
            Error = "Enter the last day.".Translate();
            return;
        }

        if (PayDate is not { } payDate)
        {
            Error = "Enter the pay date.".Translate();
            return;
        }

        if (employee.StartDate is { } joined && lastDay.Date < joined.Date)
        {
            Error = "The last day is before {0} started.".TranslateFormat(FirstName(employee));
            return;
        }

        if (employee.Za?.Leaving is { } leaving && ZaFinalPay.PaidThrough(data, employee.Id) is { } paidThrough && paidThrough >= leaving.LastDay.Date)
        {
            Error = "{0}'s final pay is already approved. Void that pay run first to pay it again.".TranslateFormat(FirstName(employee));
            IsRecorded = true;
            return;
        }

        bool severanceComplete = SeveranceComplete();
        ZaFinalPayDraft draft;
        try
        {
            ZaPayrollRateTable edition = _payroll.EditionFor(payDate.Date);
            decimal leaveDays = UnusedLeave(data, employee, lastDay.Date, edition);
            draft = ZaFinalPay.Draft(data, employee, lastDay.Date, Reason.Code, payDate.Date, severanceComplete ? Severance() : null, RecoverLoan, leaveDays, _payroll);
        }
        catch (ZaEmployeePayRefusedException ex)
        {
            Error = "Argo Books can't work out this final pay: {0}".TranslateFormat(ex.Refusal.Translate());
            return;
        }
        catch (ZaPayrollNotSupportedException ex)
        {
            Error = "Argo Books can't work out this final pay: {0}".TranslateFormat(ex.Message.Translate());
            return;
        }

        _draft = draft;
        Show(data, draft);
        HasDraft = true;
        if (HasSeverance && !severanceComplete)
        {
            Error = "Enter the severance amount, the directive number, the date SARS issued it and the tax on it.".Translate();
            return;
        }

        CanApprove = true;
    }

    private bool SeveranceComplete() =>
        SeveranceAmount is > 0m && !string.IsNullOrWhiteSpace(DirectiveNumber) && DirectiveIssuedOn != null && SeveranceTax is >= 0m;

    private ZaSeverance Severance() => new()
    {
        DirectiveNumber = DirectiveNumber.Trim(),
        DirectiveIssuedOn = DirectiveIssuedOn?.Date,
        Amount = SeveranceAmount ?? 0m,
        Tax = SeveranceTax ?? 0m,
    };

    // The balance on the last day does not yet hold what this final pay builds, so the payout takes that period's days too.
    private static decimal UnusedLeave(CompanyData data, Employee employee, DateTime lastDay, ZaPayrollRateTable edition)
    {
        decimal built = ZaLeave.BuiltPerPay(employee.Za?.DaysPerWeek ?? 0m, ZaTaxYear.PeriodsInYear(employee.PayFrequency), edition.Bcea);
        return Math.Max(0m, ZaLeave.Balance(data, employee, lastDay) + built);
    }

    private void Show(CompanyData data, ZaFinalPayDraft draft)
    {
        PayRunLine line = draft.Line;
        ZaPayLine za = line.Za!;
        decimal severanceTax = za.Severance?.Tax ?? 0m;

        foreach (ZaPayItem item in za.Items.Where(i => i.InGross && i.Kind == ZaPayItemKind.LeavePayout))
            Earnings.Add(Row("Unused annual leave, {0} days at {1}".TranslateFormat(Days(draft.LeaveDays), Rand(draft.LeaveDayRate)), item.Amount));
        foreach (ZaPayItem item in za.Items.Where(i => i.InGross && i.Kind != ZaPayItemKind.LeavePayout))
            Earnings.Add(Row(ItemName(draft, item), item.Amount));
        Earnings.Add(Row("Gross".Translate(), line.GrossPay, total: true));

        foreach (PayrollStatutoryLine statutory in za.Statutory.Where(s => s.Employee != 0m))
        {
            if (statutory.Code == ZaStatutoryCodes.Paye)
            {
                string paye = za.Tax.FinalPeriod ? "PAYE (final tax-period calculation)".Translate() : ZaStatutoryCodes.PayeName;
                if (statutory.Employee - severanceTax != 0m)
                    Deductions.Add(Row(paye, -(statutory.Employee - severanceTax), deduction: true));
                if (severanceTax != 0m)
                    Deductions.Add(Row("Tax on severance benefits".Translate(), -severanceTax, deduction: true));
                continue;
            }

            Deductions.Add(Row(statutory.Code == ZaStatutoryCodes.Uif ? ZaStatutoryCodes.UifName : statutory.AgencyName, -statutory.Employee, deduction: true));
        }

        foreach (ZaRecovery recovery in za.Recoveries.Where(r => r.Amount != 0m))
            Deductions.Add(Row(recovery.Name.Translate(), -recovery.Amount, deduction: true));

        NetPay = Amount(line.NetPay);
        HasLoan = draft.LoanOwing > 0m;
        RecoverLoanText = HasLoan ? "Recover the rest of the loan ({0}) from this pay".TranslateFormat(Rand(draft.LoanOwing)) : string.Empty;
        if (!HasLoan && RecoverLoan)
        {
            _loading = true;
            RecoverLoan = false;
            _loading = false;
        }

        PapersNote = "After approval: IRP5, UI-19 and certificate of service, due by {0}.".TranslateFormat(Date(data, draft.PapersDue));
    }

    private string ItemName(ZaFinalPayDraft draft, ZaPayItem item)
    {
        if (item.Kind != ZaPayItemKind.Salary || _employee is not { } employee)
            return item.Name.Translate();

        // A salary paid in full for the period says so, since the last day can fall on a weekend at the end of it.
        PayRun run = draft.Run;
        decimal rate = employee.Za?.PayChanges.Where(c => c.From.Date <= run.PeriodStart.Date).MaxBy(c => c.From)?.Rate ?? employee.PayRate;
        decimal full = Math.Round(rate / ZaTaxYear.PeriodsInYear(employee.PayFrequency), 2, MidpointRounding.AwayFromZero);
        return item.Amount == full && employee.PayFrequency == PayFrequency.Monthly
            ? "Salary to the last day ({0} in full)".TranslateFormat(ZaPayText.MonthName(run.PeriodStart.Month))
            : "Salary to the last day".Translate();
    }

    [RelayCommand(CanExecute = nameof(CanApproveNow))]
    private void Approve()
    {
        // Approving makes a new pay run, so it needs the plan, while the papers printed after it stay open without one.
        if (!_hasPayroll())
        {
            App.OpenPayrollUpgrade();
            return;
        }

        if (_draft is not { } draft || _employee is not { } employee || _company() is not { } data)
            return;

        HistoryValues leaving = HistoryFields.ZaLeaver.Capture(employee);
        ZaFinalPayApproval approval = ZaFinalPay.Approve(data, draft.Run, employee, draft.Status, draft.LastDay, _payroll);
        _approval = approval;
        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.PayRunApproved, PayRunModalsViewModel.TelemetryRegionFor(PayrollRegion.SouthAfrica));
        Changed();

        HistoryFields.ZaLeaver.Note(leaving, employee);

        // Undo takes the run, its wage expenses and the leaving back together, or the employee would be left gone with nothing paid.
        App.UndoRedoManager.RecordAction(new DelegateAction(
            "Final pay for {0}".TranslateFormat(employee.Name),
            () =>
            {
                approval.Undo();
                if (ReferenceEquals(_approval, approval))
                {
                    _approval = null;
                    IsApproved = false;
                    Recalculate();
                }
                else if (IsRecorded && ReferenceEquals(_employee, employee))
                {
                    Recalculate();
                }

                Changed();
            },
            () =>
            {
                approval.Redo();
                if (IsOpen && ReferenceEquals(_employee, employee) && !IsApproved)
                    ShowApproved(data, employee, approval, draft);
                Changed();
            }));

        ShowApproved(data, employee, approval, draft);
    }

    private void ShowApproved(CompanyData data, Employee employee, ZaFinalPayApproval approval, ZaFinalPayDraft draft)
    {
        _approval = approval;
        _draft = draft;
        IsApproved = true;
        CanApprove = false;
        Error = string.Empty;
        PapersNote = "Final pay approved. Give {0} the IRP5, UI-19 and certificate of service by {1}.".TranslateFormat(
            FirstName(employee), Date(data, draft.PapersDue));
    }

    private bool CanApproveNow() => CanApprove && !IsApproved;

    private void Changed()
    {
        if (!_ownBooks)
            App.CompanyManager?.MarkAsChanged();
        FinalPayChanged?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand(CanExecute = nameof(CanPrintIrp5))]
    private Task PrintIrp5Papers() => _employee is { } employee && PrintIrp5 is { } print ? print(employee) : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanPrintUi19))]
    private Task PrintUi19Form() => _employee is { } employee && PrintUi19 is { } print ? print(employee) : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanPrintServiceCertificate))]
    private Task PrintCertificateOfService() =>
        _employee is { } employee && PrintServiceCertificate is { } print ? print(employee, PrintReason) : Task.CompletedTask;

    private bool CanPrintIrp5() => ShowsPapers && PrintIrp5 != null;

    private bool CanPrintUi19() => ShowsPapers && PrintUi19 != null;

    private bool CanPrintServiceCertificate() => ShowsPapers && PrintServiceCertificate != null;

    /// <summary>The IRP5 button, enabled once the final pay is approved.</summary>
    public IAsyncRelayCommand PrintIrp5Command => PrintIrp5PapersCommand;

    /// <summary>The UI-19 button, enabled once the final pay is approved.</summary>
    public IAsyncRelayCommand PrintUi19Command => PrintUi19FormCommand;

    /// <summary>The certificate of service button, enabled once the final pay is approved.</summary>
    public IAsyncRelayCommand PrintServiceCertificateCommand => PrintCertificateOfServiceCommand;

    private static ZaFinalPayRow Row(string name, decimal amount, bool total = false, bool deduction = false) =>
        new() { Name = name, Amount = Amount(amount), IsTotal = total, IsDeduction = deduction };

    private static string Amount(decimal amount) => MoneyFormat.Number(amount, "ZAR");

    private static string Rand(decimal amount) => CurrencyInfo.FormatAmount(amount, "ZAR");

    private static string Days(decimal days) => days.ToString("0.00", CultureInfo.InvariantCulture);

    private static string Date(CompanyData data, DateTime date) => DateFormats.Format(date, data.Settings.Localization.DateFormat);

    private static string FirstName(Employee employee) =>
        employee.Za?.FirstNames is { Length: > 0 } names ? names.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0]
        : employee.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? employee.Name;
}
