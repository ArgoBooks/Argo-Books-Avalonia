using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Services.Tds;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The Quarterly TDS tab: Form 138 for the income tax taken from salaries, and the challans each month's tax was paid with.</summary>
public partial class IndiaPayrollFilingsModalViewModel
{
    private TdsQuarter? _filingQuarter;

    public ObservableCollection<IndiaSalaryTdsQuarterRow> SalaryTdsQuarters { get; } = [];

    public ObservableCollection<string> FilingProblems { get; } = [];

    public bool HasFilingProblems => FilingProblems.Count > 0;

    /// <summary>True while Protean hasn't published the January–March format, so the tab says why that row has no file.</summary>
    [ObservableProperty]
    private bool _isWaitingForFormat;

    [ObservableProperty]
    private bool _isMarkingFiled;

    [ObservableProperty]
    private string _markingFiledTitle = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _filedOn;

    [ObservableProperty]
    private string _token = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFilingError))]
    private string? _filingError;

    public bool HasFilingError => !string.IsNullOrEmpty(FilingError);

    private void FillQuarterly(CompanyData data, int year)
    {
        SalaryTdsQuarters.Clear();
        FilingProblems.Clear();
        var challanMonths = new List<DateTime>();
        foreach (IndiaSalaryTdsQuarter quarter in IndiaSalaryTdsReturns.Quarters(data, year, Today))
        {
            string name = QuarterName(quarter.Start);
            bool late = quarter.IsLate && quarter.State is IndiaSalaryTdsReturnState.Ready or IndiaSalaryTdsReturnState.NotReady;
            bool empty = quarter.State is IndiaSalaryTdsReturnState.Open or IndiaSalaryTdsReturnState.WaitingForFormat && quarter.SalaryPaid == 0m;
            TdsQuarter q = quarter.Quarter;
            SalaryTdsQuarters.Add(new IndiaSalaryTdsQuarterRow(() => CreateFileAsync(q), () => StartFiled(q), () => UnmarkFiled(q))
            {
                Quarter = name,
                Due = DocumentDate(quarter.Due),
                Paid = empty ? string.Empty : Amount(quarter.SalaryPaid),
                Taken = empty ? string.Empty : Amount(quarter.TdsTaken),
                Deposited = empty ? string.Empty : Amount(quarter.TdsPaid),
                Status = late ? "Overdue".Translate() : quarter.State switch
                {
                    IndiaSalaryTdsReturnState.Open => "Open".Translate(),
                    IndiaSalaryTdsReturnState.NothingTaken => "Nothing taken: no return needed".Translate(),
                    IndiaSalaryTdsReturnState.WaitingForFormat => "Waiting for the format".Translate(),
                    IndiaSalaryTdsReturnState.NotReady => "Needs fixing".Translate(),
                    IndiaSalaryTdsReturnState.Ready => "Ready".Translate(),
                    _ => "Filed {0}".TranslateFormat(DocumentDate(quarter.Filed!.FiledOn)),
                },
                Tone = late ? IndiaTone.Danger : quarter.State switch
                {
                    IndiaSalaryTdsReturnState.NotReady => IndiaTone.Warning,
                    IndiaSalaryTdsReturnState.Ready => IndiaTone.Info,
                    IndiaSalaryTdsReturnState.Filed => IndiaTone.Good,
                    _ => IndiaTone.Neutral,
                },
                StatusDetail = quarter.Filed is { } filed ? "Token {0}".TranslateFormat(filed.Reference) : string.Empty,
                CanCreateFile = quarter.State == IndiaSalaryTdsReturnState.Ready,
                // A quarter filed outside Argo Books, such as one before the business started with it, can be marked filed without its challans.
                CanMarkFiled = quarter.State is IndiaSalaryTdsReturnState.Ready or IndiaSalaryTdsReturnState.NotReady,
                IsFiled = quarter.State == IndiaSalaryTdsReturnState.Filed,
            });

            foreach (IndiaSalaryTdsProblem problem in quarter.Problems)
            {
                FilingProblems.Add("{0}: {1}".TranslateFormat(name, ProblemText(problem)));
                if (problem is { Issue: IndiaSalaryTdsIssue.NotPaid or IndiaSalaryTdsIssue.NoChallan or IndiaSalaryTdsIssue.NoBsrCode or IndiaSalaryTdsIssue.NoChallanNumber, Month: { } month })
                    challanMonths.Add(month);
            }
        }

        IsWaitingForFormat = SalaryTdsQuarters.Count == 4 && !TdsStatementWriter.Supports(TdsForm.Form138, year, TdsQuarter.Q4);
        OnPropertyChanged(nameof(HasFilingProblems));
        FillChallanChoices(data, year, challanMonths);
    }

    /// <summary>What to do about a problem with a quarter's Form 138, in a sentence.</summary>
    public static string ProblemText(IndiaSalaryTdsProblem problem) => problem.Issue switch
    {
        IndiaSalaryTdsIssue.NoTan => "Add the company's TAN in Edit Company.".Translate(),
        IndiaSalaryTdsIssue.NoCompanyPan => "Add the company's PAN in Edit Company.".Translate(),
        IndiaSalaryTdsIssue.NoResponsiblePerson => "Add the person responsible for TDS on the Returns tab of the TDS window.".Translate(),
        IndiaSalaryTdsIssue.EmployeeWithoutPan => "{0} has no PAN: tax is taken at 20% or more, and the return marks it.".TranslateFormat(problem.Employee ?? string.Empty),
        IndiaSalaryTdsIssue.NotPaid => "Salary TDS for {0} isn't recorded as paid.".TranslateFormat(MonthText(problem.Month!.Value)),
        IndiaSalaryTdsIssue.NoChallan => "Salary TDS for {0} was paid before Argo Books. Enter its challan under Challan details.".TranslateFormat(MonthText(problem.Month!.Value)),
        IndiaSalaryTdsIssue.NoBsrCode => "The challan for {0} has no BSR code.".TranslateFormat(MonthText(problem.Month!.Value)),
        IndiaSalaryTdsIssue.NoChallanNumber => "The challan for {0} has no challan number.".TranslateFormat(MonthText(problem.Month!.Value)),
        _ => problem.FileProblem switch
        {
            TdsProblem.DeducteeHigherRate => "An employee without a PAN had less than 20% taken. Add their PAN, or check the month's tax.".Translate(),
            TdsProblem.DeductorName or TdsProblem.DeductorAddress or TdsProblem.ResponsibleAddress or TdsProblem.DeductorPhone or TdsProblem.ResponsiblePhone
                or TdsProblem.NoEmail or TdsProblem.Email or TdsProblem.DeductorGstin or TdsProblem.ChallanDate =>
                SupplierTdsModalViewModel.ProblemText(new Core.Services.India.TdsFilingProblem(Core.Services.India.TdsFilingIssue.FileFormat, FileProblem: problem.FileProblem)),
            _ => "The quarter's pay runs or challans break a rule of the file format ({0}).".TranslateFormat(problem.FileProblem?.ToString() ?? string.Empty),
        },
    };

    /// <summary>Saves the quarter's Form 138 as the text file the File Validation Utility checks.</summary>
    private async Task CreateFileAsync(TdsQuarter quarter)
    {
        StatusMessage = string.Empty;
        if (!_hasPremium())
        {
            App.OpenUpgradeModal("india-payroll-file");
            return;
        }
        if (_company() is not { } data)
            return;

        int year = SelectedYear;
        var createdOn = DateOnly.FromDateTime(Today);
        if (!TdsStatementWriter.Supports(TdsForm.Form138, year, quarter))
        {
            StatusMessage = "Argo Books can't make this quarter's file yet.".Translate();
            return;
        }
        (TdsStatement? statement, IReadOnlyList<IndiaSalaryTdsProblem> problems) = IndiaSalaryTdsReturns.Build(data, year, quarter);
        if (statement == null || problems.Any(p => p.Blocks) || TdsStatementWriter.Check(statement, createdOn).Count > 0)
        {
            StatusMessage = "Fix the list under the table, then create the file.".Translate();
            return;
        }

        if (await SaveAsync("Save the Form 138 file".Translate(), TdsStatementWriter.FileName(statement), "txt", "Text file".Translate(),
                () => TdsStatementWriter.Write(statement, createdOn), "Payroll.Form138File"))
            StatusMessage = "Saved {0}. Check it with the File Validation Utility, then upload the .fvu file.".TranslateFormat(TdsStatementWriter.FileName(statement));
    }

    private void StartFiled(TdsQuarter quarter)
    {
        _filingQuarter = quarter;
        MarkingFiledTitle = "Mark {0} as filed".TranslateFormat(QuarterName(IndiaSalaryTdsReturns.Start(SelectedYear, quarter)));
        FiledOn = new DateTimeOffset(Today);
        Token = string.Empty;
        FilingError = null;
        IsMarkingFiled = true;
    }

    [RelayCommand]
    private void SaveFiled()
    {
        FilingError = null;
        if (_filingQuarter is not { } quarter)
            return;
        if (FiledOn is not { } filedOn)
            FilingError = "Choose the day you filed.".Translate();
        else if (filedOn.Date > Today)
            FilingError = "The day you filed can't be after today.".Translate();
        else if (!IndiaSalaryTdsReturns.IsToken(Token))
            FilingError = "The token number is the 15 digits the portal gives once it accepts the return.".Translate();
        if (FilingError != null || FiledOn is not { } day)
            return;

        int year = SelectedYear;
        string token = Token;
        Change("Mark {0} as filed".TranslateFormat(QuarterName(IndiaSalaryTdsReturns.Start(year, quarter))),
            data => IndiaSalaryTdsReturns.MarkFiled(data, year, quarter, day.Date, token));
        CancelFiled();
    }

    [RelayCommand]
    private void CancelFiled()
    {
        IsMarkingFiled = false;
        _filingQuarter = null;
        FilingError = null;
    }

    private void UnmarkFiled(TdsQuarter quarter)
    {
        int year = SelectedYear;
        Change("Undo filing of {0}".TranslateFormat(QuarterName(IndiaSalaryTdsReturns.Start(year, quarter))),
            data => IndiaSalaryTdsReturns.UnmarkFiled(data, year, quarter));
    }

    #region Challans

    /// <summary>The months whose challan the return still needs, for the challan form.</summary>
    public ObservableCollection<IndiaChallanMonthChoice> ChallanMonths { get; } = [];

    public bool NeedsChallans => ChallanMonths.Count > 0;

    [ObservableProperty]
    private IndiaChallanMonthChoice? _challanMonth;

    [ObservableProperty]
    private DateTimeOffset? _challanPaidOn;

    [ObservableProperty]
    private string _challanBsrCode = string.Empty;

    [ObservableProperty]
    private string _challanSerial = string.Empty;

    [ObservableProperty]
    private string _challanInterest = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChallanError))]
    private string? _challanError;

    public bool HasChallanError => !string.IsNullOrEmpty(ChallanError);

    partial void OnChallanMonthChanged(IndiaChallanMonthChoice? value)
    {
        ChallanError = null;
        if (value == null || _company() is not { } data)
            return;

        IndiaSalaryTdsChallan? kept = IndiaSalaryTdsReturns.ChallanToFix(data, value.Month);
        DateTime? paid = kept?.PaidOn ?? IndiaSalaryTdsReturns.RemittedOn(data, value.Month);
        ChallanPaidOn = paid is { } day ? new DateTimeOffset(day) : null;
        ChallanBsrCode = kept?.BsrCode ?? string.Empty;
        ChallanSerial = kept?.ChallanNumber ?? string.Empty;
        ChallanInterest = kept is { Interest: > 0m } ? Amount(kept.Interest) : string.Empty;
    }

    private void FillChallanChoices(CompanyData data, int year, List<DateTime> months)
    {
        DateTime? chosen = ChallanMonth?.Month;
        ChallanMonths.Clear();
        foreach (DateTime month in months.Distinct().Order())
            ChallanMonths.Add(new IndiaChallanMonthChoice(month, MonthText(month)));
        OnPropertyChanged(nameof(NeedsChallans));
        ChallanMonth = ChallanMonths.FirstOrDefault(c => c.Month == chosen) ?? ChallanMonths.FirstOrDefault();
        if (ChallanMonth != null && ChallanMonth.Month == chosen)
            OnChallanMonthChanged(ChallanMonth);
    }

    /// <summary>Keeps the challan that paid a month's salary TDS, whose BSR code and serial number the return quotes.</summary>
    [RelayCommand]
    private void SaveChallan()
    {
        ChallanError = null;
        string bsr = ChallanBsrCode.Trim();
        string serial = ChallanSerial.Trim();
        decimal? interest = string.IsNullOrWhiteSpace(ChallanInterest) ? 0m : IndiaTaxSummaryModalViewModel.ParseAmount(ChallanInterest);
        if (ChallanMonth == null)
            ChallanError = "Choose the month the payment is for.".Translate();
        else if (ChallanPaidOn is not { } date)
            ChallanError = "Choose the day you paid.".Translate();
        else if (date.Date > Today)
            ChallanError = "The day you paid can't be after today.".Translate();
        else if (bsr.Length != 7 || !bsr.All(char.IsAsciiDigit))
            ChallanError = "The BSR code is the 7 digits on the challan.".Translate();
        else if (serial.Length is 0 or > 5 || !serial.All(char.IsAsciiDigit))
            ChallanError = "The challan no. is up to 5 digits on the challan.".Translate();
        else if (interest is not >= 0m || interest != decimal.Truncate(interest.Value))
            ChallanError = "Enter the interest in whole rupees, or leave it empty.".Translate();
        if (ChallanError != null || ChallanMonth is not { } month || ChallanPaidOn is not { } paidOn)
            return;

        Change("Record challan for {0}".TranslateFormat(month.Label), data =>
        {
            IndiaSalaryTdsChallan? kept = IndiaSalaryTdsReturns.ChallanToFix(data, month.Month);
            IndiaSalaryTdsReturns.RecordChallan(data, new IndiaSalaryTdsChallan
            {
                Month = month.Month,
                PaidOn = paidOn.Date,
                BsrCode = bsr,
                ChallanNumber = serial,
                Interest = interest!.Value,
                ExpenseId = kept?.ExpenseId,
                Amount = kept?.Amount ?? 0m,
            });
        });
    }

    #endregion
}

/// <summary>A quarter's row on the Quarterly TDS tab, with what can be done with its Form 138.</summary>
public sealed partial class IndiaSalaryTdsQuarterRow(Func<Task> createFile, Action markFiled, Action unmarkFiled) : ObservableObject
{
    public required string Quarter { get; init; }

    public required string Due { get; init; }

    public string Paid { get; init; } = string.Empty;

    public string Taken { get; init; } = string.Empty;

    public string Deposited { get; init; } = string.Empty;

    public required string Status { get; init; }

    public IndiaTone Tone { get; init; }

    public string StatusDetail { get; init; } = string.Empty;

    public bool HasStatusDetail => StatusDetail.Length > 0;

    public bool CanCreateFile { get; init; }

    public bool CanMarkFiled { get; init; }

    public bool IsFiled { get; init; }

    [RelayCommand]
    private Task CreateFile() => createFile();

    [RelayCommand]
    private void MarkFiled() => markFiled();

    [RelayCommand]
    private void UnmarkFiled() => unmarkFiled();
}

/// <summary>A month on the challan form's list.</summary>
public sealed record IndiaChallanMonthChoice(DateTime Month, string Label)
{
    public override string ToString() => Label;
}
