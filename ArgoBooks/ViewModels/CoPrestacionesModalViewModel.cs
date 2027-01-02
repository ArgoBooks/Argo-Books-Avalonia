using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Co;
using ArgoBooks.Core.Services.Payroll.Co;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One employee's cesantías for last year: the fund, the base, the amount and its interest.</summary>
public sealed class CoCesantiasRow
{
    public string Name { get; init; } = string.Empty;

    public string Fund { get; init; } = string.Empty;

    public string Days { get; init; } = string.Empty;

    public string Base { get; init; } = string.Empty;

    public string Cesantias { get; init; } = string.Empty;

    public string Interest { get; init; } = string.Empty;

    public string InterestPaid { get; init; } = string.Empty;
}

/// <summary>What one employee's benefits have built up to this year.</summary>
public sealed class CoBuiltUpRow
{
    public string Name { get; init; } = string.Empty;

    public string Prima { get; init; } = string.Empty;

    public string Cesantias { get; init; } = string.Empty;

    public string Interest { get; init; } = string.Empty;

    public string Vacations { get; init; } = string.Empty;
}

/// <summary>The social benefits: last year's cesantías to deposit and their interest, and what the prima, cesantías and vacations have built up this year.</summary>
public partial class CoPrestacionesModalViewModel : ViewModelBase
{
    public event EventHandler? Recorded;

    public DateTime? AsOf { get; set; }

    private DateTime Today => (AsOf ?? DateTime.Today).Date;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    private static string Money(decimal amount) => EmployeesPageViewModel.CoMoney(amount);

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _lastYearTitle = string.Empty;

    public ObservableCollection<CoCesantiasRow> LastYear { get; } = [];

    [ObservableProperty]
    private string _lastYearCesantias = string.Empty;

    [ObservableProperty]
    private string _lastYearInterest = string.Empty;

    [ObservableProperty]
    private string _depositLine = string.Empty;

    [ObservableProperty]
    private bool _isDeposited;

    [ObservableProperty]
    private DateTimeOffset? _depositedOn;

    [ObservableProperty]
    private string _thisYearTitle = string.Empty;

    [ObservableProperty]
    private string _thisYearNote = string.Empty;

    public ObservableCollection<CoBuiltUpRow> ThisYear { get; } = [];

    [ObservableProperty]
    private string _primaTotal = string.Empty;

    [ObservableProperty]
    private string _cesantiasTotal = string.Empty;

    [ObservableProperty]
    private string _interestTotal = string.Empty;

    [ObservableProperty]
    private string _vacationsTotal = string.Empty;

    [ObservableProperty]
    private string _datesLine = string.Empty;

    public void Open()
    {
        Load();
        IsOpen = true;
    }

    [RelayCommand]
    private void RequestClose() => IsOpen = false;

    private void Load()
    {
        if (Data is not { } data)
            return;
        int year = Today.Year;
        int lastYear = year - 1;
        List<Employee> people = data.Employees.Where(e => e is { IsArchived: false, Co: not null }).OrderBy(e => e.Name).ToList();
        List<PayRunLine> paidThisYear = data.PayRuns
            .Where(r => CoPayrollService.IsColombian(r) && r.Status == PayRunStatus.Approved && r.PeriodEnd.Year == year)
            .SelectMany(r => r.Lines.Where(l => l.Co != null))
            .ToList();

        LastYearTitle = "Cesantías for {0}".TranslateFormat(lastYear);
        LastYear.Clear();
        decimal cesantiasTotal = 0m, interestTotal = 0m;
        foreach (Employee employee in people)
        {
            CoEmployee co = employee.Co!;
            (decimal cesantias, int days) = CoPayrollService.CesantiasFor(data, employee, lastYear);
            if (cesantias <= 0)
                continue;
            decimal interest = CoPayrollCalculator.CesantiasInterest(cesantias, days);
            PayRun? paidIn = CoPayrollService.StandingRun(data, new DateTime(year, 1, 1)) is { } january
                             && january.Lines.Any(l => l.EmployeeId == employee.Id && l.Co?.CesantiasInterestPaid > 0)
                ? january
                : null;
            cesantiasTotal += cesantias;
            interestTotal += interest;
            LastYear.Add(new CoCesantiasRow
            {
                Name = employee.Name,
                Fund = co.CesantiasFund,
                Days = days.ToString(),
                Base = Money(Math.Round(cesantias * 360m / Math.Max(1, days))),
                Cesantias = Money(cesantias),
                Interest = Money(interest),
                InterestPaid = paidIn == null ? "Due by 31 Jan".Translate() : "Paid {0}".TranslateFormat(PayrollDateText.DayMonth(paidIn.PayDate)),
            });
        }
        LastYearCesantias = Money(cesantiasTotal);
        LastYearInterest = Money(interestTotal);

        var depositBy = new DateTime(year, 2, 14);
        PayrollPayment? deposit = data.CoPayrollFilings?.Payments.FirstOrDefault(p => p.AgencyId == CoPayrollService.Cesantias && p.PeriodStart.Year == lastYear);
        IsDeposited = deposit != null;
        DepositLine = deposit != null
            ? "Deposited in the funds on {0}. {1}'s nómina electrónica reports them.".TranslateFormat(
                PayrollDateText.LongDate(deposit.PaidOn), PayrollDateText.MonthName(deposit.PaidOn))
            : "Deposit each person's cesantías in their own fund by {0}, through the fund's site or the PILA operator. Each day late costs a day's salary.".TranslateFormat(
                PayrollDateText.WithDay(depositBy, PayrollDateText.LongDate(depositBy)));
        DepositedOn = new DateTimeOffset(Today < depositBy ? Today : depositBy);

        ThisYearTitle = "Built up in {0}".TranslateFormat(year);
        List<DateTime> months = data.PayRuns.Where(r => CoPayrollService.IsColombian(r) && r.Status == PayRunStatus.Approved && r.PeriodEnd.Year == year)
            .Select(CoPayrollService.MonthOf).Distinct().OrderBy(m => m).ToList();
        ThisYearNote = months.Count == 0
            ? "Nothing yet: it builds up with each month's payroll.".Translate()
            : "Up to {0}'s payroll: what the business owes so far, set aside as a cost each month.".TranslateFormat(
                PayrollDateText.MonthName(months[^1]));
        ThisYear.Clear();
        foreach (Employee employee in people)
        {
            List<CoPayLine> lines = paidThisYear.Where(l => l.EmployeeId == employee.Id).Select(l => l.Co!).ToList();
            ThisYear.Add(new CoBuiltUpRow
            {
                Name = employee.Name,
                Prima = Money(lines.Sum(l => l.PrimaProvision)),
                Cesantias = Money(lines.Sum(l => l.CesantiasProvision)),
                Interest = Money(lines.Sum(l => l.InterestProvision)),
                Vacations = Money(lines.Sum(l => l.VacationProvision)),
            });
        }
        List<CoPayLine> all = paidThisYear.Select(l => l.Co!).ToList();
        PrimaTotal = Money(all.Sum(l => l.PrimaProvision));
        CesantiasTotal = Money(all.Sum(l => l.CesantiasProvision));
        InterestTotal = Money(all.Sum(l => l.InterestProvision));
        VacationsTotal = Money(all.Sum(l => l.VacationProvision));
        DatesLine = "Prima de servicios: half by 30 June and half by 20 December. Cesantías: into the fund by 14 February {0}, and their 12% interest to the employee by 31 January {0}. Vacations: 15 working days for each year worked.".TranslateFormat(year + 1);
    }

    [RelayCommand]
    private void RecordDeposit()
    {
        if (Data is not { } data || DepositedOn is not { } on)
            return;
        int lastYear = Today.Year - 1;
        CoPayrollFilingRecords records = data.CoPayrollFilings ??= new CoPayrollFilingRecords();
        records.Payments.RemoveAll(p => p.AgencyId == CoPayrollService.Cesantias && p.PeriodStart.Year == lastYear);
        records.Payments.Add(new PayrollPayment
        {
            Id = "CES-" + lastYear,
            AgencyId = CoPayrollService.Cesantias,
            PeriodStart = new DateTime(lastYear, 1, 1),
            PeriodEnd = new DateTime(lastYear, 12, 31),
            PaidOn = on.Date,
            Amount = data.Employees.Where(e => e is { IsArchived: false, Co: not null }).Sum(e => CoPayrollService.CesantiasFor(data, e, lastYear).Amount),
        });
        App.CompanyManager?.MarkAsChanged();
        Load();
        Recorded?.Invoke(this, EventArgs.Empty);
    }
}
