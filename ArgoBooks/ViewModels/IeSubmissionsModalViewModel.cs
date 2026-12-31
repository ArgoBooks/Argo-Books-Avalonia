using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie.Rates;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>Revenue submissions (IE10, IE11): each run's payroll submission with its corrections, and the month's statement with the payment to Revenue.</summary>
public partial class IeSubmissionsModalViewModel : ViewModelBase, ICompanyWindow
{
    public const int SubmissionsTab = 0;

    public const int StatementTab = 1;

    private const string RowPrefix = "payroll-ie:";

    private readonly IeFilingServices _services;
    private readonly IePaymentCards _cards;
    private readonly Dictionary<string, (string FileName, byte[] Bytes)> _madeThisSession = [];
    private bool _refreshing;
    private string? _highlight;

    /// <param name="asOf">The day the window counts from, today unless a test or the screens tool picks another.</param>
    /// <param name="hasPayroll">Whether the payroll plan is held; the app's own check unless a test gives one.</param>
    /// <param name="files">The save and open dialogs; the app's own unless a test gives others.</param>
    /// <param name="now">Now in Irish time, which the files and responses carry.</param>
    /// <param name="copy">Puts text on the clipboard; the app's own unless a test gives one.</param>
    public IeSubmissionsModalViewModel(DateTime? asOf = null, IePayrollRateService? rates = null, Func<bool>? hasPayroll = null, IIeFileDialogs? files = null,
        Func<DateTime>? now = null, Func<string, Task<bool>>? copy = null)
    {
        AsOf = asOf;
        _services = new IeFilingServices(rates, hasPayroll, files, now);
        _cards = new IePaymentCards(_services, () => Today, AfterChange);
        _copy = copy ?? App.CopyToClipboardAsync;
    }

    public DateTime? AsOf { get; set; }

    private DateTime Now => _services.Now(AsOf);

    private DateTime Today => (AsOf ?? Now).Date;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    /// <summary>Raised after a submission, a response, a correction or a payment changes, so the pages refresh.</summary>
    public event EventHandler? Changed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsSubmissions))]
    [NotifyPropertyChangedFor(nameof(ShowsStatement))]
    private int _tab;

    public bool ShowsSubmissions => Tab == SubmissionsTab;

    public bool ShowsStatement => Tab == StatementTab;

    [ObservableProperty]
    private bool _isOpen;

    /// <summary>The run whose payslips Correct opened, or null.</summary>
    public PayRun? Correcting { get; private set; }

    /// <summary>The month or quarter a Due dates row asked about, or null.</summary>
    public DueDateRow? OpenedFrom { get; private set; }

    /// <summary>The years with Irish pay runs or Enhanced Reporting, newest first.</summary>
    public ObservableCollection<int> Years { get; } = [];

    [ObservableProperty]
    private int _selectedYear;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusMessage))]
    private string _statusMessage = string.Empty;

    public bool HasStatusMessage => StatusMessage.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string _error = string.Empty;

    public bool HasError => Error.Length > 0;

    public void Open() => Open(SubmissionsTab);

    public void Open(int tab)
    {
        if (!_services.Allowed())
            return;
        Correcting = null;
        IsCorrecting = false;
        CorrectionLines.Clear();
        OpenedFrom = null;
        _highlight = null;
        _month = null;
        IsPaymentsOpen = false;
        IsPreviewOpen = false;
        MyEnquiries = string.Empty;
        ClearMessages();
        Tab = tab;
        Refresh();
        IsOpen = true;
    }

    /// <summary>The Monthly statement tab, where the payment to Revenue is recorded.</summary>
    public void OpenStatement() => Open(StatementTab);

    /// <summary>The Monthly statement tab on the earliest month still owing Revenue or a pension provider, with the payments shown.</summary>
    public void OpenPayments()
    {
        Open(StatementTab);
        if (!IsOpen || Data is not { } data)
            return;
        IeDue? owed = IeRemittances.Outstanding(data, _services.Rates).FirstOrDefault(d => d.Payee != IePayee.Naersa);
        if (owed != null)
            ShowMonth(owed.Payee == IePayee.Revenue && owed.IsQuarter ? LastRunMonth(data, owed.PeriodStart, owed.PeriodEnd) : owed.PeriodStart);
        IsPaymentsOpen = true;
    }

    /// <summary>The run's payslips with what a report can get wrong, for the Correct button on an accepted run (design 6.3).</summary>
    public void OpenCorrection(PayRun run)
    {
        Open(SubmissionsTab);
        if (!IsOpen)
            return;
        ShowYear(run.PayDate.Year);
        _highlight = run.Id;
        Refresh();
        StartCorrection(run);
    }

    /// <summary>Opens on what a Due dates row is about: a submission to send or the month's statement and payment.</summary>
    public void OpenFor(DueDateRow row, int tab)
    {
        Open(tab);
        if (!IsOpen)
            return;
        OpenedFrom = row;
        if (Data is { } data)
            Follow(data, row.Id);
    }

    // A row id names what the row is for after the provider's prefix, such as submission:{runId} or revenue:2027-01.
    private void Follow(CompanyData data, string id)
    {
        string[] parts = id.StartsWith(RowPrefix, StringComparison.Ordinal) ? id[RowPrefix.Length..].Split(':') : [];
        if (parts.Length < 2)
            return;

        switch (parts[0])
        {
            case "submission":
                FocusRun(data, parts[1]);
                break;
            case "correction":
                if (data.IePayrollFilings?.Submissions.FirstOrDefault(s => s.SubmissionId == parts[1]) is { } submission)
                    FocusRun(data, submission.RunId);
                break;
            case "err":
                if (TryMonth(parts[1].Replace("ERR-", string.Empty, StringComparison.Ordinal), out DateTime errMonth))
                    ShowYear(errMonth.Year);
                _highlight = parts[1];
                Refresh();
                break;
            case "statement":
                if (TryMonth(parts[1], out DateTime statementMonth))
                    ShowMonth(statementMonth);
                break;
            case IeAgencies.Revenue:
                if (TryMonth(parts[1], out DateTime revenueMonth))
                    ShowMonth(revenueMonth);
                else if (TryQuarter(parts[1], out DateTime quarter))
                    ShowMonth(LastRunMonth(data, quarter, quarter.AddMonths(3).AddDays(-1)));
                IsPaymentsOpen = true;
                break;
            case "pension" when parts.Length >= 3:
                if (TryMonth(parts[2], out DateTime pensionMonth))
                    ShowMonth(pensionMonth);
                IsPaymentsOpen = true;
                break;
        }
    }

    private void FocusRun(CompanyData data, string runId)
    {
        if (data.PayRuns.FirstOrDefault(r => r.Id == runId) is { } run)
            ShowYear(run.PayDate.Year);
        _highlight = runId;
        Refresh();
    }

    private static bool TryMonth(string text, out DateTime month) =>
        DateTime.TryParseExact(text.Length > 7 ? text[..7] : text, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out month);

    private static bool TryQuarter(string text, out DateTime quarter)
    {
        quarter = default;
        string[] parts = text.Split("-Q");
        if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int year)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int number) || number is < 1 or > 4)
            return false;
        quarter = new DateTime(year, (number - 1) * 3 + 1, 1);
        return true;
    }

    /// <summary>The last month of a quarter with a pay run, whose statement carries the quarter's payment.</summary>
    private static DateTime LastRunMonth(CompanyData data, DateTime start, DateTime end) =>
        IeMonthlyStatement.Months(data, start.Year).Where(m => m >= start.Date && m <= end.Date).DefaultIfEmpty(start).Max();

    private void ShowYear(int year)
    {
        if (!Years.Contains(year))
            Years.Add(year);
        _refreshing = true;
        SelectedYear = year;
        _refreshing = false;
    }

    private void ShowMonth(DateTime month)
    {
        ShowYear(month.Year);
        _month = new DateTime(month.Year, month.Month, 1);
        Refresh();
    }

    partial void OnSelectedYearChanged(int value)
    {
        if (_refreshing)
            return;
        _month = null;
        Refresh();
    }

    partial void OnTabChanged(int value)
    {
        if (!_refreshing && IsOpen)
            ClearMessages();
    }

    private void ClearMessages()
    {
        StatusMessage = string.Empty;
        Error = string.Empty;
    }

    /// <summary>Builds both tabs again from the company as it stands.</summary>
    public void Refresh()
    {
        if (Data is not { } data)
            return;

        _refreshing = true;
        int keep = SelectedYear;
        List<int> years = [.. data.PayRuns.Where(r => r.Lines.Any(l => l.Ie != null)).Select(r => r.PayDate.Year)
            .Concat((data.IePayrollFilings?.ErrFiles ?? []).Select(f => (f.Month ?? f.PaymentDate ?? Today).Year))
            .Append(Today.Year).Append(keep > 0 ? keep : Today.Year)
            .Distinct().OrderDescending()];
        Same(Years, years);
        SelectedYear = keep > 0 ? keep : years.Contains(Today.Year) ? Today.Year : years[0];
        _refreshing = false;

        RefreshSubmissions(data);
        RefreshStatement(data);
    }

    // A drop-down whose items are cleared loses its choice, so the list changes only when its items do.
    private static void Same<T>(ObservableCollection<T> list, IReadOnlyList<T> items)
    {
        if (list.SequenceEqual(items))
            return;
        list.Clear();
        foreach (T item in items)
            list.Add(item);
    }

    /// <summary>Saves the company, refreshes the window and tells the pages, after a change or its undo.</summary>
    private void AfterChange()
    {
        App.CompanyManager?.MarkAsChanged();
        if (IsOpen)
            Refresh();
        RaiseChanged();
    }

    /// <summary>Tells the pages something changed.</summary>
    protected void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>Puts the filing changes on the undo stack as one step, the extra change after them.</summary>
    private void Record(string description, IReadOnlyList<IeFilingChange> changes, Action? undoMore = null, Action? redoMore = null)
    {
        App.UndoRedoManager.RecordAction(new DelegateAction(description,
            () =>
            {
                undoMore?.Invoke();
                foreach (IeFilingChange change in changes.Reverse())
                    change.Undo();
                AfterChange();
            },
            () =>
            {
                foreach (IeFilingChange change in changes)
                    change.Redo();
                redoMore?.Invoke();
                AfterChange();
            }));
        AfterChange();
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    public void CloseForCompanyChange()
    {
        IsOpen = false;
        Correcting = null;
        OpenedFrom = null;
        _highlight = null;
        _month = null;
        _madeThisSession.Clear();
        IsCorrecting = false;
        CorrectionLines.Clear();
        EmployeeCorrections.Clear();
        MyEnquiries = string.Empty;
        ClearMessages();
    }
}
