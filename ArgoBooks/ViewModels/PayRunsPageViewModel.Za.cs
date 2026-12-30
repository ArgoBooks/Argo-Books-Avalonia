using System.Globalization;
using ArgoBooks.Controls.ColumnWidths;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Utilities;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The Pay Runs page's South African parts, kept in their own file so that country's branch owns them.</summary>
public partial class PayRunsPageViewModel
{
    /// <summary>The day the South African cards are counted on, today unless a test picks another.</summary>
    public DateTime? ZaAsOf { get; set; }

    /// <summary>The South African rates edition for a day, which the due dates are read from; tests swap in their own.</summary>
    public Func<DateTime, ZaPayrollRateTable?> ZaEditionFor { get; set; } = ZaPayrollRateService.Shared.GetForDate;

    public ZaPayRunsTableColumnWidths ZaColumnWidths { get; } = new();

    /// <summary>The start of the tax year the gross card counts from, such as "Since 1 March 2026".</summary>
    [ObservableProperty]
    private string _zaGrossSince = string.Empty;

    /// <summary>Sets the buttons', cards' and empty list's text for a South African company.</summary>
    private void ApplyZaText()
    {
        RecordRemittanceTip = "Record what you paid SARS and each fund, so it is no longer shown as owed".Translate();
        RemittanceYearLabel = "Owed to SARS and funds".Translate();
        YearEndTip = "EMP201s, UIF declarations, EMP501 reconciliations and the COIDA Return of Earnings".Translate();
        EmptyMessage = "Run payroll to work out PAYE, UIF, SDL and ETI, produce payslips and record the wages.".Translate();
    }

    /// <summary>Puts the last day and leaving of the run's South African employees back as they are now, since voiding a final pay takes them back.</summary>
    private static Action ZaLeavingAsNow(CompanyData data, PayRun run)
    {
        List<(Employee Employee, DateTime? EndDate, ZaLeaving? Leaving)> now = [.. run.Lines
            .Where(l => l.Za != null)
            .Select(l => data.Employees.FirstOrDefault(e => e.Id == l.EmployeeId))
            .OfType<Employee>()
            .Where(e => e.Za != null)
            .Select(e => (e, e.EndDate, e.Za!.Leaving))];
        return () =>
        {
            foreach ((Employee employee, DateTime? endDate, ZaLeaving? leaving) in now)
            {
                employee.EndDate = endDate;
                employee.Za!.Leaving = leaving;
            }
        };
    }

    /// <summary>The figures the upgrade teaser sits over for a South African company: the sample bakery's December, marked Sample.</summary>
    private void PopulateZaSampleData()
    {
        ApprovedCount = 37;
        YearToDateGross = CurrencyInfo.FormatAmount(1_398_212.31m, "ZAR");
        ZaGrossSince = "Since {0}".TranslateFormat("1 March 2026");
        YearToDateRemittance = CurrencyInfo.FormatAmount(50_942.98m, "ZAR");
        OwedToGovernmentFor = "PAYE, UIF, SDL and funds".Translate();
        RemittanceDue = "EMP201 and SARS".Translate();
        RemittanceDueLabel = "Due next".Translate();
        RemittanceDueQuebec = null;
        DueNextFor = "Thu 7 Jan";

        PayRuns.Clear();
        PayRuns.Add(ZaSampleRun(new DateTime(2026, 12, 31), PayFrequency.Weekly, new DateTime(2026, 12, 26), new DateTime(2027, 1, 1), 1, 1_280.00m, 1_267.20m));
        PayRuns.Add(ZaSampleRun(new DateTime(2026, 12, 24), PayFrequency.Monthly, new DateTime(2026, 12, 1), new DateTime(2026, 12, 31), 5, 156_432.31m, 114_516.92m));
        PayRuns.Add(ZaSampleRun(new DateTime(2026, 12, 24), PayFrequency.Weekly, new DateTime(2026, 12, 19), new DateTime(2026, 12, 25), 1, 1_280.00m, 1_267.20m));
        PayRuns.Add(ZaSampleRun(new DateTime(2026, 12, 18), PayFrequency.Weekly, new DateTime(2026, 12, 12), new DateTime(2026, 12, 18), 1, 1_600.00m, 1_584.00m));

        TotalPages = 1;
        CurrentPage = 1;
        PaginationText = PaginationTextHelper.FormatPaginationText(PayRuns.Count, 1, PageSize, 1, "pay run", "pay runs");
        NotifyPaginationChanged();
    }

    private static PayRunDisplayItem ZaSampleRun(DateTime payDate, PayFrequency frequency, DateTime start, DateTime end, int employees, decimal gross, decimal net) => new()
    {
        Id = string.Empty,
        PayDate = payDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        ZaPaid = EmployeeDisplayItem.ZaFrequencyName(frequency),
        Period = ZaPeriod(start, end),
        Employees = employees.ToString(CultureInfo.InvariantCulture),
        Gross = MoneyFormat.Number(gross, "ZAR"),
        Net = MoneyFormat.Number(net, "ZAR"),
        Status = "Sample",
        IsApproved = false,
    };

    /// <summary>The cards for a South African company, whose tax year runs from 1 March and whose payments go to SARS and each fund by the 7th.</summary>
    private void UpdateZaStatistics(CompanyData data)
    {
        DateTime today = (ZaAsOf ?? DateTime.Today).Date;
        int taxYear = ZaTaxYear.For(today);

        // Money totals include voided runs, because their reversals are included too and the pair cancels to zero.
        List<PayRun> thisYear = _all
            .Where(r => r.Status != PayRunStatus.Draft && r.Lines.Any(l => l.Za != null) && ZaTaxYear.For(r.PayDate) == taxYear)
            .ToList();

        ApprovedCount = thisYear.Count(r => r.Status == PayRunStatus.Approved && r.VoidsPayRunId is not { Length: > 0 });
        YearToDateGross = CurrencyInfo.FormatAmount(thisYear.Sum(r => r.TotalGross), "ZAR");
        ZaGrossSince = "Since {0}".TranslateFormat(ZaTaxYear.Start(taxYear).ToString("d MMMM yyyy", CultureInfo.InvariantCulture));

        List<ZaAgencyOwed> unpaid;
        try
        {
            unpaid = ZaRemittances.Owed(data, today, ZaEditionFor).Where(o => !o.IsPaid).ToList();
        }
        catch (ZaPayrollNotSupportedException)
        {
            unpaid = [];
        }

        // The card reads the same unpaid groups as Record payments and Due dates, so a paid month's void credit isn't taken off what is owed.
        decimal owed = unpaid.Sum(o => o.Amount);
        YearToDateRemittance = CurrencyInfo.FormatAmount(owed, "ZAR");
        OwedToGovernmentFor = "PAYE, UIF, SDL and funds".Translate();
        HasRemittanceOwing = owed > 0m;
        RemittanceDueLabel = "Due next".Translate();
        RemittanceDueQuebec = null;
        RemittanceScheduleHint = string.Empty;

        if (unpaid.Count == 0)
        {
            RemittanceDue = "Nothing due".Translate();
            DueNextFor = string.Empty;
            return;
        }

        DateTime next = unpaid.Min(o => o.Due);
        List<ZaAgencyOwed> first = unpaid.Where(o => o.Due == next).ToList();
        RemittanceDue = first.Any(o => o.AgencyId == ZaStatutoryCodes.SarsAgency) ? "EMP201 and SARS".Translate()
            : first.Count == 1 ? first[0].AgencyName
            : "Funds".Translate();
        DueNextFor = next.ToString("ddd d MMM", CultureInfo.InvariantCulture);
    }

    /// <summary>A period as the South African page shows it: "1 to 31 Dec 2026", "28 Nov to 4 Dec 2026" or "26 Dec 2026 to 1 Jan 2027".</summary>
    internal static string ZaPeriod(DateTime start, DateTime end)
    {
        string to = end.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
        string from = start.Year != end.Year ? start.ToString("d MMM yyyy", CultureInfo.InvariantCulture)
            : start.Month != end.Month ? start.ToString("d MMM", CultureInfo.InvariantCulture)
            : start.Day.ToString(CultureInfo.InvariantCulture);
        return "{0} to {1}".TranslateFormat(from, to);
    }
}

public partial class PayRunDisplayItem
{
    /// <summary>How often the run's staff are paid, the South African page's Paid column.</summary>
    public string ZaPaid { get; init; } = string.Empty;

    /// <summary>A South African run in the page's own style: dates in the company's format, the Paid column, and amounts without the rand sign under the money headings.</summary>
    private static PayRunDisplayItem FromZa(PayRun run, CompanyData? data) => new()
    {
        Id = run.Id,
        PayDate = data != null ? DateFormats.Format(run.PayDate, data.Settings.Localization.DateFormat) : run.PayDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        ZaPaid = EmployeeDisplayItem.ZaFrequencyName(run.Lines.FirstOrDefault(l => l.Za != null)?.Za!.Frequency ?? PayFrequency.Monthly),
        Period = PayRunsPageViewModel.ZaPeriod(run.PeriodStart, run.PeriodEnd),
        Employees = run.Lines.Count.ToString(CultureInfo.InvariantCulture),
        Gross = MoneyFormat.Number(run.TotalGross, "ZAR"),
        Net = MoneyFormat.Number(run.TotalNetPay + run.TotalMileage, "ZAR"),
        Status = run.Status switch
        {
            PayRunStatus.Draft => "Draft",
            PayRunStatus.Void => "Void",
            _ => run.VoidsPayRunId is { Length: > 0 } ? "Reversal" : "Approved",
        },
        IsApproved = run.Status == PayRunStatus.Approved && run.VoidsPayRunId is not { Length: > 0 },
        LockedTooltip = FiledPeriodText.Tooltip(data, run.PayDate),
    };
}

/// <summary>Column widths for the South African Pay runs table, which has a Paid column after the pay date.</summary>
public partial class ZaPayRunsTableColumnWidths : TableColumnWidthsBase
{
    [ObservableProperty]
    private double _payDateColumnWidth = 120;

    [ObservableProperty]
    private double _paidColumnWidth = 100;

    [ObservableProperty]
    private double _periodColumnWidth = 200;

    [ObservableProperty]
    private double _employeesColumnWidth = 100;

    [ObservableProperty]
    private double _grossColumnWidth = 130;

    [ObservableProperty]
    private double _netColumnWidth = 130;

    [ObservableProperty]
    private double _statusColumnWidth = 110;

    [ObservableProperty]
    private double _actionsColumnWidth = 120;

    public ZaPayRunsTableColumnWidths()
    {
        ColumnOrder = ["PayDate", "Paid", "Period", "Employees", "Gross", "Net", "Status", "Actions"];

        RegisterColumn("PayDate", new ColumnDef { StarValue = 0.8, MinWidth = 100, PreferredWidth = 120 }, w => PayDateColumnWidth = w);
        RegisterColumn("Paid", new ColumnDef { StarValue = 0.7, MinWidth = 90, PreferredWidth = 100 }, w => PaidColumnWidth = w);
        RegisterColumn("Period", new ColumnDef { StarValue = 1.5, MinWidth = 160, PreferredWidth = 200 }, w => PeriodColumnWidth = w);
        RegisterColumn("Employees", new ColumnDef { StarValue = 0.7, MinWidth = 90, PreferredWidth = 100 }, w => EmployeesColumnWidth = w);
        RegisterColumn("Gross", new ColumnDef { StarValue = 0.9, MinWidth = 110, PreferredWidth = 130 }, w => GrossColumnWidth = w);
        RegisterColumn("Net", new ColumnDef { StarValue = 0.9, MinWidth = 110, PreferredWidth = 130 }, w => NetColumnWidth = w);
        RegisterColumn("Status", new ColumnDef { StarValue = 0.7, MinWidth = 90, PreferredWidth = 110 }, w => StatusColumnWidth = w);
        RegisterColumn("Actions", new ColumnDef { IsFixed = true, FixedWidth = ActionsWidth(3), MinWidth = ActionsWidth(3) }, w => ActionsColumnWidth = w);
    }
}
