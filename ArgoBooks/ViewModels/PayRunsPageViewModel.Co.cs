using System.Globalization;
using ArgoBooks.Controls.ColumnWidths;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Co;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.Co;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Utilities;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The Pay Runs page's Colombian parts, kept in their own file so that country's branch owns them.</summary>
public partial class PayRunsPageViewModel
{
    public bool IsColombia => Region == PayrollRegion.Colombia;

    /// <summary>The Colombian table's columns: the run, then where its PILA and nómina electrónica stand.</summary>
    public CoPayRunsTableColumnWidths CoColumnWidths { get; } = new();

    /// <summary>The day the Colombian cards are counted on, today unless a test or the screens tool picks another.</summary>
    public DateTime? CoAsOf { get; set; }

    private DateTime CoToday => (CoAsOf ?? DateTime.Today).Date;

    /// <summary>The PILA still to pay for months paid by the day.</summary>
    [ObservableProperty]
    private string _coPilaDue = string.Empty;

    /// <summary>The month and the last day, such as "January, by 9 Feb".</summary>
    [ObservableProperty]
    private string _coPilaFor = string.Empty;

    /// <summary>How many of the latest month's nómina electrónica documents DIAN has accepted, such as "6 of 6 accepted".</summary>
    [ObservableProperty]
    private string _coNomina = string.Empty;

    [ObservableProperty]
    private string _coNominaFor = string.Empty;

    private void ApplyCoText()
    {
        RecordRemittanceTip = "Record the PILA you paid, so it is no longer shown as owed".Translate();
        RemittanceYearLabel = "PILA due".Translate();
        EmptyMessage = "Run payroll to work out health, pension, ARL, the parafiscales and the social benefits, produce payslips and send the nómina electrónica.".Translate();
    }

    [RelayCommand]
    private void OpenNomina() => CoOpen(CoPayrollWindows.OpenNomina);

    [RelayCommand]
    private void OpenPila() => CoOpen(CoPayrollWindows.OpenPila);

    [RelayCommand]
    private void OpenPrestaciones() => CoOpen(CoPayrollWindows.OpenPrestaciones);

    // Every Colombian payroll window needs the plan, so without it the page asks the shell for the upgrade window instead.
    private void CoOpen(Action open)
    {
        if (!HasPayroll)
        {
            UpgradeRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        open();
    }

    /// <summary>The figures the upgrade teaser sits over for a Colombian company: the sample bakery's last three months, ending with the month before today.</summary>
    private void PopulateCoSampleData()
    {
        var thisMonth = new DateTime(CoToday.Year, CoToday.Month, 1);
        ApprovedCount = 3;
        YearToDateGross = EmployeesPageViewModel.CoMoney(58_730_382m);
        CoPilaDue = EmployeesPageViewModel.CoMoney(4_735_214m);
        CoPilaFor = string.Empty;
        CoNomina = "6 of 6 accepted".Translate();
        CoNominaFor = string.Empty;

        PayRuns.Clear();
        decimal[] earned = [21_634_467m, 18_548_117m, 18_547_798m];
        decimal[] net = [20_097_756m, 17_208_300m, 17_207_981m];
        for (int back = 1; back <= 3; back++)
        {
            DateTime month = thisMonth.AddMonths(-back);
            PayRuns.Add(new PayRunDisplayItem
            {
                Id = string.Empty,
                PayDate = CoDate(month.AddMonths(1).AddDays(-3)),
                Period = CoMonth(month),
                Employees = "6",
                Gross = EmployeesPageViewModel.CoMoney(earned[back - 1]),
                Net = EmployeesPageViewModel.CoMoney(net[back - 1]),
                Pila = "Sample".Translate(),
                Nomina = "Sample".Translate(),
                Status = "Sample",
                IsApproved = false,
            });
        }

        TotalPages = 1;
        CurrentPage = 1;
        PaginationText = PaginationTextHelper.FormatPaginationText(PayRuns.Count, 1, PageSize, 1, "pay run", "pay runs");
        NotifyPaginationChanged();
    }

    /// <summary>The cards for a Colombian company: the year's runs and earnings, the PILA still to pay, and the latest month's nómina electrónica.</summary>
    private void UpdateCoStatistics(CompanyData data)
    {
        DateTime today = CoToday;
        List<PayRun> thisYear = _all.Where(r => r.Status != PayRunStatus.Draft && r.PayDate.Year == today.Year).ToList();
        ApprovedCount = thisYear.Count(r => r.Status == PayRunStatus.Approved && r.VoidsPayRunId is not { Length: > 0 });
        YearToDateGross = EmployeesPageViewModel.CoMoney(thisYear.Sum(r => r.TotalGross));

        List<DateTime> months = _all
            .Where(r => r.Status == PayRunStatus.Approved && CoPayrollService.IsColombian(r) && r.PayDate.Date <= today)
            .Select(CoPayrollService.MonthOf).Distinct().OrderBy(m => m).ToList();

        List<DateTime> unpaid = months.Where(m => CoPayrollService.PilaPaid(data, m) == null).ToList();
        decimal owed = unpaid.Sum(m => CoPayrollService.PilaParts(data, m).Sum(p => p.Total));
        CoPilaDue = owed > 0 ? EmployeesPageViewModel.CoMoney(owed) : "Nothing due".Translate();
        CoPilaFor = unpaid.Count == 0
            ? string.Empty
            : "{0}, by {1}".TranslateFormat(PayrollDateText.MonthName(unpaid[0]), CoShortDate(CoPayrollService.PilaDueDate(CoPayrollService.EmployerNit(data), unpaid[0])));
        YearToDateRemittance = CoPilaDue;

        if (months.Count == 0)
        {
            CoNomina = "Nothing to send".Translate();
            CoNominaFor = string.Empty;
            return;
        }

        DateTime latest = months[^1];
        int people = CoPayrollService.LinesFor(data, latest).Select(l => l.EmployeeId).Distinct().Count();
        List<CoNominaDocument> documents = CoPayrollService.Documents(data, latest);
        int accepted = documents.Where(d => d.Status == CoNominaStatus.Accepted).Select(d => d.EmployeeId).Distinct().Count();
        int adjusted = documents.Count(d => d.Kind == CoNominaKind.Replace && d.Status == CoNominaStatus.Accepted);
        CoNomina = accepted == 0
            ? "Not sent".Translate()
            : "{0} of {1} accepted".TranslateFormat(accepted, people);
        CoNominaFor = accepted == 0
            ? "{0}, send by {1}".TranslateFormat(PayrollDateText.MonthName(latest), CoShortDate(CoPayrollService.NominaDueDate(latest)))
            : adjusted > 0
                ? "{0}, {1} adjusted".TranslateFormat(PayrollDateText.MonthName(latest), adjusted)
                : PayrollDateText.MonthName(latest);
    }

    /// <summary>A date as the Colombian pages show it, "29/01/2027".</summary>
    internal static string CoDate(DateTime date) => date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    internal static string CoMonth(DateTime month) => PayrollDateText.MonthYear(month);

    internal static string CoShortDate(DateTime date) => PayrollDateText.DayMonth(date);

    /// <summary>A business day's position in its month, "7th".</summary>
    internal static string CoOrdinal(int n) => n switch
    {
        2 => "2nd".Translate(),
        3 => "3rd".Translate(),
        _ => "{0}th".TranslateFormat(n),
    };
}

public partial class PayRunDisplayItem
{
    /// <summary>The run's PILA, such as "$4,735,214, due 9 Feb" or "Paid 8 Feb".</summary>
    [ObservableProperty]
    private string _pila = string.Empty;

    /// <summary>Where the month's nómina electrónica stands, such as "6 accepted, 1 adjusted".</summary>
    [ObservableProperty]
    private string _nomina = string.Empty;

    private static PayRunDisplayItem FromCo(PayRun run, CompanyData? data)
    {
        DateTime month = CoPayrollService.MonthOf(run);
        var item = new PayRunDisplayItem
        {
            Id = run.Id,
            PayDate = PayRunsPageViewModel.CoDate(run.PayDate),
            Period = PayRunsPageViewModel.CoMonth(month),
            Employees = run.Lines.Count.ToString(CultureInfo.InvariantCulture),
            Gross = EmployeesPageViewModel.CoMoney(run.TotalGross),
            Net = EmployeesPageViewModel.CoMoney(run.TotalNetPay),
            Status = run.Status switch
            {
                PayRunStatus.Draft => "Draft",
                PayRunStatus.Void => "Void",
                _ => run.VoidsPayRunId is { Length: > 0 } ? "Reversal" : "Paid",
            },
            IsApproved = run.Status == PayRunStatus.Approved && run.VoidsPayRunId is not { Length: > 0 },
            LockedTooltip = FiledPeriodText.Tooltip(data, run.PayDate),
        };
        if (data == null || !item.IsApproved)
            return item;

        decimal pila = run.Lines.Sum(l => l.Co?.ToPila ?? 0m);
        item.Pila = CoPayrollService.PilaPaid(data, month) is { } paid
            ? "Paid {0}".TranslateFormat(PayrunsDay(paid.PaidOn))
            : "{0}, due {1}".TranslateFormat(EmployeesPageViewModel.CoMoney(pila),
                PayrunsDay(CoPayrollService.PilaDueDate(CoPayrollService.EmployerNit(data), month)));

        List<CoNominaDocument> documents = CoPayrollService.Documents(data, month).Where(d => d.RunId == run.Id).ToList();
        int accepted = documents.Count(d => d.Status == CoNominaStatus.Accepted && d.Kind != CoNominaKind.Delete);
        int adjusted = documents.Count(d => d.Kind == CoNominaKind.Replace && d.Status == CoNominaStatus.Accepted);
        item.Nomina = documents.Count == 0
            ? "Send by {0}".TranslateFormat(PayrunsDay(CoPayrollService.NominaDueDate(month)))
            : adjusted > 0
                ? "{0} accepted, {1} adjusted".TranslateFormat(accepted, adjusted)
                : "{0} accepted".TranslateFormat(accepted);
        return item;
    }

    private static string PayrunsDay(DateTime date) => PayRunsPageViewModel.CoShortDate(date);
}
