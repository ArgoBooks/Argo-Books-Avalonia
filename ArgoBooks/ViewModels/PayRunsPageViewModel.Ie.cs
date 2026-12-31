using System.Globalization;
using ArgoBooks.Controls.ColumnWidths;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie.Rates;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Utilities;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The Pay Runs page's Irish parts, kept in their own file so that country's branch owns them.</summary>
public partial class PayRunsPageViewModel
{
    private const string Euro = "EUR";

    public bool IsIreland => Region == PayrollRegion.Ireland;

    /// <summary>The Irish table's columns: the run, and what each run sends Revenue.</summary>
    public IePayRunsTableColumnWidths IeColumnWidths { get; } = new();

    /// <summary>The Irish rate editions the due dates are read from; tests swap in their own.</summary>
    public IePayrollRateService IeRates { get; set; } = IePayrollRateService.Shared;

    /// <summary>The day the Irish cards and teaser are counted on, today unless a test picks another.</summary>
    public DateTime? IeAsOf { get; set; }

    private DateTime IeToday => (IeAsOf ?? DateTime.Today).Date;

    /// <summary>Income tax, USC, PRSI and LPT still owed to Revenue for runs paid by the day.</summary>
    [ObservableProperty]
    private string _owedToRevenue = string.Empty;

    /// <summary>The months owed and when the payment is due, such as "January, by 23 Feb on ROS".</summary>
    [ObservableProperty]
    private string _owedToRevenueFor = string.Empty;

    /// <summary>The MyFutureFund contributions due to NAERSA on the day, for the runs paid that day.</summary>
    [ObservableProperty]
    private string _myFutureFundToday = string.Empty;

    [ObservableProperty]
    private string _myFutureFundFor = string.Empty;

    /// <summary>Sets the buttons' and empty list's text for an Irish company.</summary>
    private void ApplyIeText()
    {
        RecordRemittanceTip = "Record what you paid Revenue, so it is no longer shown as owed".Translate();
        RemittanceYearLabel = "Owed to Revenue".Translate();
        EmptyMessage = "Run payroll to work out income tax, USC, PRSI and MyFutureFund, produce payslips and record the wages.".Translate();
    }

    [RelayCommand]
    private void OpenRpns() => IeOpen(IePayrollWindows.OpenRpns);

    [RelayCommand]
    private void OpenSubmissions() => IeOpen(IePayrollWindows.OpenSubmissions);

    [RelayCommand]
    private void OpenMyFutureFund() => IeOpen(IePayrollWindows.OpenMyFutureFund);

    /// <summary>Opens the run's payslips with what a report can get wrong, for a run Revenue has accepted.</summary>
    [RelayCommand]
    private void CorrectRun(PayRunDisplayItem? item)
    {
        if (_all.FirstOrDefault(r => r.Id == item?.Id) is { } run)
            IeOpen(() => IePayrollWindows.OpenCorrection(run));
    }

    // Every Irish payroll window needs the plan, so without it the page asks the shell for the upgrade window instead.
    private void IeOpen(Action open)
    {
        if (!HasPayroll)
        {
            UpgradeRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        open();
    }

    /// <summary>Whether a submission carrying the run has gone to Revenue, so voiding it needs a deletion Revenue would rather not get.</summary>
    private static bool IeSentToRevenue(CompanyData data, PayRun run) =>
        data.IePayrollFilings?.Submissions.Any(s => s.RunId == run.Id && s.Status is IeSubmissionStatus.SentNoResponse
            or IeSubmissionStatus.Completed or IeSubmissionStatus.CompletedWithWarnings or IeSubmissionStatus.CompletedWithErrors) == true;

    /// <summary>The figures the upgrade teaser sits over for an Irish company: the sample bakery's January, moved to the five Fridays ending by today.</summary>
    private void PopulateIeSampleData()
    {
        DateTime friday = IeToday;
        while (friday.DayOfWeek != DayOfWeek.Friday)
            friday = friday.AddDays(-1);

        ApprovedCount = 6;
        YearToDateGross = IeMoney(19_476.36m);
        OwedToRevenue = IeMoney(5_020.13m);
        OwedToRevenueFor = "{0}, by {1} on ROS".TranslateFormat(PayrollDateText.MonthName(friday),
            PayrollDateText.DayMonth(new DateTime(friday.Year, friday.Month, 23).AddMonths(1)));
        MyFutureFundToday = IeMoney(46.38m);
        MyFutureFundFor = "Upload and pay by 18:30".Translate();

        PayRuns.Clear();
        PayRuns.Add(IeSampleRun(friday, "Monthly, {0}".TranslateFormat(PayrollDateText.MonthName(friday)), 11_230.36m, 8_015.57m, 3_313.36m));
        PayRuns.Add(IeSampleRun(friday, IeWeekText(IePeriods.TaxWeek(friday)), 1_918.00m, 1_658.06m, 426.87m));
        for (int back = 1; back <= 4; back++)
        {
            DateTime day = friday.AddDays(-7 * back);
            bool even = back % 2 == 1;
            PayRuns.Add(IeSampleRun(day, IeWeekText(IePeriods.TaxWeek(day)), 1_582.00m, even ? 1_403.26m : 1_403.25m, even ? 319.97m : 319.98m));
        }

        TotalPages = 1;
        CurrentPage = 1;
        PaginationText = PaginationTextHelper.FormatPaginationText(PayRuns.Count, 1, PageSize, 1, "pay run", "pay runs");
        NotifyPaginationChanged();
    }

    private static PayRunDisplayItem IeSampleRun(DateTime payDate, string run, decimal gross, decimal net, decimal toRevenue) => new()
    {
        Id = string.Empty,
        PayDate = IeDate(payDate),
        Run = run,
        Period = run,
        Employees = "3",
        Gross = MoneyFormat.Number(gross, Euro),
        Net = MoneyFormat.Number(net, Euro),
        ToRevenue = MoneyFormat.Number(toRevenue, Euro),
        Status = "Sample",
        IsApproved = false,
    };

    /// <summary>The cards for an Irish company: the calendar year's runs and gross, what Revenue is owed and by when, and the MyFutureFund contributions due today.</summary>
    private void UpdateIeStatistics(CompanyData data)
    {
        DateTime today = IeToday;
        IePayrollSetup setup = data.Settings.Company.IePayroll ?? new IePayrollSetup();

        // Money totals include voided runs, because their reversals are included too and the pair cancels to zero.
        List<PayRun> thisYear = _all
            .Where(r => r.Status != PayRunStatus.Draft && r.PayDate.Year == today.Year)
            .ToList();

        ApprovedCount = thisYear.Count(r => r.Status == PayRunStatus.Approved && r.VoidsPayRunId is not { Length: > 0 });
        YearToDateGross = IeMoney(thisYear.Sum(IeGross));
        RemittanceDueLabel = "Due next".Translate();
        RemittanceDueQuebec = null;
        RemittanceScheduleHint = string.Empty;

        List<(DateTime Month, decimal Amount)> owing = data.PayRuns
            .Where(r => r.Status != PayRunStatus.Draft && r.PayDate.Date <= today && !IePaid(data, r, IeAgencies.Revenue, today))
            .GroupBy(r => new DateTime(r.PayDate.Year, r.PayDate.Month, 1))
            .Select(g => (Month: g.Key, Amount: g.Sum(r => IeAgencyAmount(r, IeAgencies.Revenue))))
            .Where(m => m.Amount != 0m)
            .OrderBy(m => m.Month)
            .ToList();
        decimal owed = owing.Sum(m => m.Amount);
        OwedToRevenue = IeMoney(owed);
        YearToDateRemittance = OwedToRevenue;
        HasRemittanceOwing = owed > 0m;
        OwedToRevenueFor = owing.Count == 0 ? "Nothing owed".Translate() : IeOwedText(setup, owing.Select(m => m.Month).ToList());

        decimal contributions = data.PayRuns
            .Where(r => r.Status != PayRunStatus.Draft && r.PayDate.Date == today && !IePaid(data, r, IeAgencies.Naersa, today))
            .Sum(r => IeAgencyAmount(r, IeAgencies.Naersa));
        MyFutureFundToday = IeMoney(contributions);
        MyFutureFundFor = contributions == 0m
            ? "Nothing due today".Translate()
            : setup.MffSending switch
            {
                IeMffSending.TypeIntoPortal => "Enter in the portal and pay by 18:30".Translate(),
                IeMffSending.ConnectToNaersa => "Send and pay by 18:30".Translate(),
                _ => "Upload and pay by 18:30".Translate(),
            };
    }

    // The next payment covers the earliest month still owed, so its due date is the one shown.
    private string IeOwedText(IePayrollSetup setup, List<DateTime> months)
    {
        string names = months.Count switch
        {
            1 => PayrollDateText.MonthName(months[0]),
            2 => "{0} and {1}".TranslateFormat(PayrollDateText.MonthName(months[0]), PayrollDateText.MonthName(months[1])),
            _ => "{0} to {1}".TranslateFormat(PayrollDateText.MonthName(months[0]), PayrollDateText.MonthName(months[^1])),
        };

        DateTime due = IeRevenueDue(setup.PayRevenue, months[0]);
        return setup.PayRevenue == IePayRevenue.VariableDirectDebit
            ? "{0}, collected {1}".TranslateFormat(names, PayrollDateText.DayMonth(due))
            : "{0}, by {1} on ROS".TranslateFormat(names, PayrollDateText.DayMonth(due));
    }

    /// <summary>When Revenue is paid for a pay month: the 23rd of the next month, Variable Direct Debit's collection day, or the 23rd after the quarter.</summary>
    internal DateTime IeRevenueDue(IePayRevenue payRevenue, DateTime month)
    {
        DateTime next = new DateTime(month.Year, month.Month, 1).AddMonths(1);
        switch (payRevenue)
        {
            case IePayRevenue.VariableDirectDebit:
            {
                IePayrollRateTable? rates = IeEdition(next);
                int fromEnd = rates?.Deadlines.DirectDebitWorkingDayFromEnd is > 0 and var d ? d : 3;
                DateTime day = next.AddMonths(1).AddDays(-1);
                for (int found = 0; ; day = day.AddDays(-1))
                {
                    if (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || rates?.IsPublicHoliday(day) == true)
                        continue;
                    if (++found == fromEnd)
                        return day;
                }
            }
            case IePayRevenue.Quarterly:
            {
                int lastMonth = (month.Month - 1) / 3 * 3 + 3;
                DateTime after = new DateTime(month.Year, lastMonth, 1).AddMonths(1);
                return new DateTime(after.Year, after.Month, IeRosPaymentDay(after));
            }
            default:
                return new DateTime(next.Year, next.Month, IeRosPaymentDay(next));
        }
    }

    private int IeRosPaymentDay(DateTime month) => IeEdition(month)?.Deadlines.RosPaymentDay is > 0 and var day ? day : 23;

    private IePayrollRateTable? IeEdition(DateTime date)
    {
        try
        {
            return IeRates.GetForDate(date) ?? IeRates.GetAll().OrderBy(t => t.EffectiveFrom).LastOrDefault();
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Payroll.LoadIeRates");
            return null;
        }
    }

    private static bool IePaid(CompanyData data, PayRun run, string agencyId, DateTime date) =>
        run.IeRemittanceExpenseIds?.GetValueOrDefault(agencyId) is { Length: > 0 } id
        && data.Expenses.FirstOrDefault(e => e.Id == id) is { } expense
        && expense.Date.Date <= date.Date;

    /// <summary>What the run sends a body, the employee's and the employer's together.</summary>
    internal static decimal IeAgencyAmount(PayRun run, string agencyId) =>
        run.Lines.Sum(l => l.Ie?.Statutory.Where(s => s.AgencyId == agencyId).Sum(s => s.Employee + s.Employer) ?? 0m);

    /// <summary>Gross as Revenue counts it, notional pay from benefits included.</summary>
    internal static decimal IeGross(PayRun run) => run.Lines.Sum(l => l.Ie?.GrossPay ?? l.GrossPay);

    /// <summary>A date as the Irish pages show it, "29/01/2027".</summary>
    internal static string IeDate(DateTime date) => date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    internal static string IeWeekText(int week) => "Weekly, week {0}".TranslateFormat(week);

    private static string IeMoney(decimal amount) => CurrencyInfo.FormatAmount(amount, Euro);
}

public partial class PayRunDisplayItem
{
    /// <summary>The Irish run's frequency and period, such as "Weekly, week 5" or "Monthly, January".</summary>
    [ObservableProperty]
    private string _run = string.Empty;

    /// <summary>What an Irish run sends Revenue: income tax, USC, PRSI and LPT, the employee's and the employer's.</summary>
    [ObservableProperty]
    private string _toRevenue = string.Empty;

    /// <summary>Revenue has accepted a submission carrying the run, so it can be corrected.</summary>
    [ObservableProperty]
    private bool _isAccepted;

    /// <summary>An Irish run in the page's own style: dates as dd/MM/yyyy, the run as its frequency and period, and euro amounts without the sign under the column headings.</summary>
    private static PayRunDisplayItem FromIe(PayRun run, CompanyData? data)
    {
        List<IeSubmission> submissions = data?.IePayrollFilings?.Submissions.Where(s => s.RunId == run.Id).ToList() ?? [];
        string label = IeRunText(run);
        bool standing = run.Status == PayRunStatus.Approved && run.VoidsPayRunId is not { Length: > 0 };
        return new PayRunDisplayItem
        {
            Id = run.Id,
            PayDate = PayRunsPageViewModel.IeDate(run.PayDate),
            Run = label,
            Period = label,
            Employees = run.Lines.Count.ToString(CultureInfo.InvariantCulture),
            Gross = MoneyFormat.Number(PayRunsPageViewModel.IeGross(run), "EUR"),
            Net = MoneyFormat.Number(run.TotalNetPay + run.TotalMileage, "EUR"),
            ToRevenue = MoneyFormat.Number(PayRunsPageViewModel.IeAgencyAmount(run, IeAgencies.Revenue), "EUR"),
            Status = run.Status switch
            {
                PayRunStatus.Draft => "Draft",
                PayRunStatus.Void => "Void",
                _ when run.VoidsPayRunId is { Length: > 0 } => "Reversal",
                _ => IeStatus(submissions.MaxBy(s => s.MadeAt)?.Status),
            },
            IsApproved = standing,
            IsAccepted = standing && submissions.Any(s => s.Status is IeSubmissionStatus.Completed
                or IeSubmissionStatus.CompletedWithWarnings or IeSubmissionStatus.CompletedWithErrors),
            LockedTooltip = FiledPeriodText.Tooltip(data, run.PayDate),
        };
    }

    /// <summary>The run's frequency and period, with its number when it is a second run on the same pay date.</summary>
    internal static string IeRunText(PayRun run)
    {
        IePayLine? ie = run.Lines.Select(l => l.Ie).FirstOrDefault(i => i != null);
        if (ie == null)
            return PayrollDateText.MonthName(run.PayDate);

        string text = ie.Frequency switch
        {
            PayFrequency.Weekly => PayRunsPageViewModel.IeWeekText(ie.PeriodNumber),
            PayFrequency.Biweekly => "Fortnightly, period {0}".TranslateFormat(ie.PeriodNumber),
            PayFrequency.FourWeekly => "Four-weekly, period {0}".TranslateFormat(ie.PeriodNumber),
            _ => "Monthly, {0}".TranslateFormat(PayrollDateText.MonthName(
                ie.PeriodNumber is >= 1 and <= 12 ? new DateTime(ie.TaxYear > 0 ? ie.TaxYear : run.PayDate.Year, ie.PeriodNumber, 1) : run.PayDate)),
        };
        return ie.RunSequence > 1 ? "{0}, run {1}".TranslateFormat(text, ie.RunSequence) : text;
    }

    // The latest submission says where the run stands with Revenue; one never made means it is approved and waiting to go.
    private static string IeStatus(IeSubmissionStatus? status) => status switch
    {
        IeSubmissionStatus.SentNoResponse => "Sent, response not imported",
        IeSubmissionStatus.Completed => "Accepted by Revenue",
        IeSubmissionStatus.CompletedWithWarnings => "Accepted with warnings",
        IeSubmissionStatus.CompletedWithErrors => "Revenue refused some payslips",
        IeSubmissionStatus.Deleted => "Deleted from Revenue",
        _ => "Approved, not sent yet",
    };
}
