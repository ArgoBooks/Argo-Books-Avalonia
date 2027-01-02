using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll.Za;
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

/// <summary>One figure of the EMP201 window, with the copy button the figures typed into eFiling have.</summary>
public sealed partial class ZaEmp201Row : ObservableObject
{
    private readonly Func<ZaEmp201Row, Task> _copy;

    public ZaEmp201Row(string label, decimal amount, bool canCopy, Func<ZaEmp201Row, Task> copy, string heading = "")
    {
        _copy = copy;
        Label = label;
        Amount = MoneyFormat.Number(amount, "ZAR");
        CopyText = amount.ToString("0.00", CultureInfo.InvariantCulture);
        CanCopy = canCopy;
        Heading = heading;
    }

    public string Label { get; }

    public string Amount { get; }

    /// <summary>The amount as eFiling takes it: digits with a dot for cents and no currency sign.</summary>
    public string CopyText { get; }

    /// <summary>Only the figures the employer types have a copy button; eFiling works the totals out itself.</summary>
    public bool CanCopy { get; }

    /// <summary>The heading of the part of the return this row starts, or empty.</summary>
    public string Heading { get; }

    public bool HasHeading => Heading.Length > 0;

    [RelayCommand]
    private Task Copy() => _copy(this);
}

/// <summary>One employee's Employment Tax Incentive for the month, as the EMP201 window lists it.</summary>
/// <param name="Detail">"month 10", or why the month doesn't count.</param>
public sealed record ZaEtiEmployeeRow(string Name, string Detail, string Pay, string Hours, string Amount);

/// <summary>The EMP201 for a month: the figures to type into eFiling, the ETI by employee, and marking it submitted with the PRN SARS gave.</summary>
public partial class ZaEmp201ModalViewModel : ViewModelBase, ICompanyWindow
{
    private readonly Func<CompanyData?> _company;
    private readonly Func<DateTime> _today;
    private readonly Func<DateTime, ZaPayrollRateTable?> _editionFor;
    private readonly Func<string, Task<bool>> _copy;
    private readonly bool _ownBooks;
    private DateTime _month;
    private ZaEmp201Figures? _figures;

    public ZaEmp201ModalViewModel() : this(null, null, null, null)
    {
    }

    /// <param name="company">The books to show, which tests give; null shows the open company's.</param>
    /// <param name="today">The day the window is for, which a submission is dated; null is today.</param>
    /// <param name="editionFor">The rates edition for a day; null uses the app's.</param>
    /// <param name="copy">Puts text on the clipboard; null uses the app's clipboard.</param>
    public ZaEmp201ModalViewModel(Func<CompanyData?>? company, Func<DateTime>? today, Func<DateTime, ZaPayrollRateTable?>? editionFor, Func<string, Task<bool>>? copy)
    {
        _ownBooks = company != null;
        _company = company ?? (() => App.CompanyManager?.CompanyData);
        _today = today ?? (() => DateTime.Today);
        _editionFor = editionFor ?? ZaPayrollRateService.Shared.GetForDate;
        _copy = copy ?? App.CopyToClipboardAsync;
    }

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _intro = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasErrorMessage))]
    private string _errorMessage = string.Empty;

    public bool HasErrorMessage => ErrorMessage.Length > 0;

    public ObservableCollection<ZaEmp201Row> Rows { get; } = [];

    public ObservableCollection<ZaEtiEmployeeRow> EtiEmployees { get; } = [];

    public bool HasEtiEmployees => EtiEmployees.Count > 0;

    [ObservableProperty]
    private bool _isEtiExpanded;

    [ObservableProperty]
    private bool _showsEtiQuestion;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsPrnBox), nameof(CanUnmark))]
    [NotifyCanExecuteChangedFor(nameof(MarkSubmittedCommand), nameof(UnmarkCommand))]
    private bool _isSubmitted;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsPrnBox))]
    [NotifyCanExecuteChangedFor(nameof(MarkSubmittedCommand))]
    private bool _isChanged;

    [ObservableProperty]
    private string _submittedText = string.Empty;

    /// <summary>Each ETI figure that differs from what the submitted EMP201 declared, then and now.</summary>
    public ObservableCollection<string> ChangedLines { get; } = [];

    /// <summary>A month not yet submitted, or one changed since, asks for the PRN; SARS keeps the same PRN for a revised EMP201.</summary>
    public bool ShowsPrnBox => _figures != null && (!IsSubmitted || IsChanged);

    public bool CanUnmark => IsSubmitted;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PrnError), nameof(HasPrnError))]
    [NotifyCanExecuteChangedFor(nameof(MarkSubmittedCommand))]
    private string _prn = string.Empty;

    /// <summary>Shown once something is typed that can't be a PRN.</summary>
    public string? PrnError => Prn.Trim() is { Length: > 0 } typed && typed.Length != ZaEmp201.PrnLength ? "A PRN is 19 characters.".Translate() : null;

    public bool HasPrnError => PrnError != null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusMessage))]
    private string _statusMessage = string.Empty;

    public bool HasStatusMessage => StatusMessage.Length > 0;

    /// <summary>Raised after the month is marked submitted or not, and when either is undone or redone, so the payroll pages refresh.</summary>
    public event EventHandler? Submitted;

    /// <summary>Opens on the month's EMP201.</summary>
    /// <param name="month">Any day of the month of the runs' pay dates.</param>
    public void Open(DateTime month)
    {
        if (_company() is not { } data || !CraFormat.IsSouthAfrica(data.Settings.Company.Country))
            return;

        _month = new DateTime(month.Year, month.Month, 1);
        IsEtiExpanded = false;
        StatusMessage = string.Empty;
        Prn = string.Empty;
        Refresh();
        IsOpen = true;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    private void ToggleEti() => IsEtiExpanded = !IsEtiExpanded;

    public void CloseForCompanyChange()
    {
        IsOpen = false;
        _figures = null;
        Rows.Clear();
        EtiEmployees.Clear();
        ChangedLines.Clear();
        Prn = string.Empty;
        StatusMessage = string.Empty;
        IsSubmitted = false;
        IsChanged = false;
        OnPropertyChanged(nameof(HasEtiEmployees));
        OnPropertyChanged(nameof(ShowsPrnBox));
    }

    private bool CanMarkSubmitted => _figures != null && (!IsSubmitted || IsChanged) && Prn.Trim().Length == ZaEmp201.PrnLength;

    [RelayCommand(CanExecute = nameof(CanMarkSubmitted))]
    private void MarkSubmitted()
    {
        if (_figures is not { } figures)
            return;

        string prn = Prn.Trim();
        DateTime on = _today().Date;
        Change("Mark the EMP201 for {0} as submitted".TranslateFormat(ZaRemittanceModalViewModel.MonthText(_month)),
            data => ZaEmp201.MarkSubmitted(data, figures, prn, on));
    }

    [RelayCommand(CanExecute = nameof(CanUnmark))]
    private void Unmark()
    {
        DateTime month = _month;
        Change("Mark the EMP201 for {0} as not submitted".TranslateFormat(ZaRemittanceModalViewModel.MonthText(month)),
            data => ZaEmp201.Unmark(data, month));
    }

    /// <summary>Changes the filing records with one undo step that puts back the records as they were, as India's filings window does.</summary>
    private void Change(string description, Action<CompanyData> change)
    {
        if (_company() is not { } data)
            return;

        ZaPayrollFilingRecords? before = data.ZaPayrollFilings?.Copy();
        change(data);
        ZaPayrollFilingRecords? after = data.ZaPayrollFilings?.Copy();

        void Apply(ZaPayrollFilingRecords? state)
        {
            data.ZaPayrollFilings = state?.Copy();
            Show();
        }

        void Show()
        {
            Changed();
            if (IsOpen)
                Refresh();
            Submitted?.Invoke(this, EventArgs.Empty);
        }

        HistoryFields.Note(HistoryFields.ZaFilingChanges(before, after));
        App.UndoRedoManager.RecordAction(new DelegateAction(description, () => Apply(before), () => Apply(after)));
        Show();
    }

    private void Refresh()
    {
        Rows.Clear();
        EtiEmployees.Clear();
        ChangedLines.Clear();
        ErrorMessage = string.Empty;
        _figures = null;
        string month = ZaRemittanceModalViewModel.MonthText(_month);
        Title = "EMP201 for {0}".TranslateFormat(month);
        Intro = "Type these into the EMP201 on eFiling for period {0}.".TranslateFormat(_month.ToString("yyyyMM", CultureInfo.InvariantCulture));

        if (_company() is { } data)
        {
            try
            {
                _figures = ZaEmp201.For(data, _month, _editionFor);
            }
            catch (ZaPayrollNotSupportedException)
            {
                ErrorMessage = "Argo Books doesn't have the South African payroll rates for {0}.".TranslateFormat(month);
            }
        }

        if (_figures is { } figures && _company() is { } books)
            Fill(books, figures);
        else
        {
            IsSubmitted = false;
            IsChanged = false;
            SubmittedText = string.Empty;
            ShowsEtiQuestion = false;
        }

        OnPropertyChanged(nameof(HasEtiEmployees));
        OnPropertyChanged(nameof(ShowsPrnBox));
        MarkSubmittedCommand.NotifyCanExecuteChanged();
    }

    private void Fill(CompanyData data, ZaEmp201Figures figures)
    {
        ZaEtiBalance eti = figures.Eti;
        Rows.Add(new ZaEmp201Row(ZaStatutoryCodes.PayeName, figures.Paye, true, CopyAsync));
        Rows.Add(new ZaEmp201Row(ZaStatutoryCodes.SdlName, figures.Sdl, true, CopyAsync));
        Rows.Add(new ZaEmp201Row(ZaStatutoryCodes.UifName, figures.Uif, true, CopyAsync));
        Rows.Add(new ZaEmp201Row("Payroll liability".Translate(), figures.PayrollLiability, false, CopyAsync));
        Rows.Add(new ZaEmp201Row("Brought forward".Translate(), eti.BroughtForward, true, CopyAsync, ZaStatutoryCodes.EtiName));
        Rows.Add(new ZaEmp201Row("Calculated".Translate(), eti.Calculated, true, CopyAsync));
        Rows.Add(new ZaEmp201Row("Utilised".Translate(), eti.Utilised, true, CopyAsync));
        Rows.Add(new ZaEmp201Row("Carried forward".Translate(), eti.CarriedForward, false, CopyAsync));
        Rows.Add(new ZaEmp201Row("PAYE payable".Translate(), figures.PayePayable, false, CopyAsync));
        Rows.Add(new ZaEmp201Row("Total payable".Translate(), figures.TotalPayable, false, CopyAsync));

        // Staff outside the ETI ages can never earn it, so listing them would only bury the young staff the incentive is worked out for.
        foreach (ZaEtiEmployeeLine line in eti.ByEmployee
                     .Where(l => l.Result.Reason is not (ZaEtiReasons.Over29 or ZaEtiReasons.Under18))
                     .OrderBy(l => l.Result.Counts ? 0 : 1))
        {
            EtiEmployees.Add(EtiRow(line));
        }

        ShowsEtiQuestion = eti.BroughtForward + eti.Calculated > 0m;

        IsSubmitted = figures.Submitted != null;
        IsChanged = figures.ChangedSinceSubmitted;
        SubmittedText = figures.Submitted is { } submitted
            ? "Submitted {0} · PRN {1}".TranslateFormat(DateFormats.Format(submitted.FiledOn, data.Settings.Localization.DateFormat), submitted.Reference ?? string.Empty)
            : string.Empty;

        if (IsChanged && ZaEmp201.SubmittedEti(data, _month) is { } saved)
        {
            AddChange("Brought forward".Translate(), saved.BroughtForward, eti.BroughtForward);
            AddChange("Calculated".Translate(), saved.Calculated, eti.Calculated);
            AddChange("Utilised".Translate(), saved.Utilised, eti.Utilised);
            AddChange("Carried forward".Translate(), saved.CarriedForward, eti.CarriedForward);
            if (Prn.Length == 0)
                Prn = figures.Submitted?.Reference ?? string.Empty;
        }
    }

    private void AddChange(string label, decimal then, decimal now)
    {
        if (then != now)
            ChangedLines.Add("{0}: {1} when submitted, {2} now".TranslateFormat(label, MoneyFormat.Number(then, "ZAR"), MoneyFormat.Number(now, "ZAR")));
    }

    private static ZaEtiEmployeeRow EtiRow(ZaEtiEmployeeLine line)
    {
        ZaEtiResult result = line.Result;
        string amount = MoneyFormat.Number(result.Amount, "ZAR");
        if (!result.Counts)
            return new ZaEtiEmployeeRow(line.Employee.Name, NotCounted(result.Reason, line.Remuneration), string.Empty, string.Empty, amount);

        string number = result.MonthNumber.ToString(CultureInfo.InvariantCulture);
        string detail = result.Reason switch
        {
            ZaEtiReasons.Industry => "month {0}, the business's industry can't claim ETI".TranslateFormat(number),
            ZaEtiReasons.NotClaimed => "month {0}, ETI isn't claimed".TranslateFormat(number),
            _ => "month {0}".TranslateFormat(number),
        };
        return new ZaEtiEmployeeRow(line.Employee.Name, detail, CurrencyInfo.FormatAmount(line.Remuneration, "ZAR"),
            "{0} hours".TranslateFormat(line.Hours.ToString("N2", CultureInfo.InvariantCulture)), amount);
    }

    /// <summary>Why a month uses none of the employee's 24, as one sentence per reason.</summary>
    private static string NotCounted(string? reason, decimal pay) => reason switch
    {
        ZaEtiReasons.PayTooHigh => "not counted: pay R{0} is R7,500 or more".TranslateFormat(MoneyFormat.Number(pay, "ZAR")),
        ZaEtiReasons.Over29 => "not counted: over 29".Translate(),
        ZaEtiReasons.Under18 => "not counted: under 18".Translate(),
        ZaEtiReasons.NoId => "not counted: no South African ID or asylum seeker permit".Translate(),
        ZaEtiReasons.Connected => "not counted: related to the owner".Translate(),
        ZaEtiReasons.DomesticWorker => "not counted: domestic worker".Translate(),
        ZaEtiReasons.BelowMinimumWage => "not counted: paid below the minimum wage".Translate(),
        ZaEtiReasons.MonthsUsed => "not counted: 24 months used".Translate(),
        ZaEtiReasons.NotPaid => "not counted: not paid this month".Translate(),
        ZaEtiReasons.EmployedBefore => "not counted: employed before 1 October 2013".Translate(),
        ZaEtiReasons.Ended => "not counted: ETI has ended".Translate(),
        { } other => "not counted: {0}".TranslateFormat(other.Translate()),
        null => "not counted".Translate(),
    };

    private async Task CopyAsync(ZaEmp201Row row)
    {
        if (await _copy(row.CopyText))
            StatusMessage = "Copied {0}.".TranslateFormat(row.Label);
    }

    private void Changed()
    {
        if (!_ownBooks)
            App.CompanyManager?.MarkAsChanged();
    }
}
