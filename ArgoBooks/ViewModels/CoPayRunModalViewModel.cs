using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Co;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Co;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>Runs a Colombian month: the pay date and who is paid, then the hours, then the review with the PILA and withholding it leaves to pay.</summary>
public partial class CoPayRunModalViewModel : ViewModelBase
{
    private PayRun? _draft;

    public event EventHandler? Approved;

    /// <summary>The day the window opens on, today unless a test or the screens tool picks another.</summary>
    public DateTime? AsOf { get; set; }

    private DateTime Today => (AsOf ?? DateTime.Today).Date;

    public CoPayrollRates Rates { get; private set; } = CoPayrollRates.Latest;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    private static string Money(decimal amount) => EmployeesPageViewModel.CoMoney(amount);

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDateStep), nameof(IsHoursStep), nameof(IsReviewStep), nameof(NextText), nameof(BackText))]
    private int _step = 1;

    public bool IsDateStep => Step == 1;

    public bool IsHoursStep => Step == 2;

    public bool IsReviewStep => Step == 3;

    public string NextText => Step == 3 ? "Approve".Translate() : "Next".Translate();

    public string BackText => Step == 1 ? "Cancel".Translate() : "Back".Translate();

    public ObservableCollection<string> MonthChoices { get; } = [];

    private readonly List<DateTime> _months = [];

    [ObservableProperty]
    private int _monthIndex;

    [ObservableProperty]
    private DateTimeOffset? _payDate;

    /// <summary>What the month brings besides pay, such as the interest on last year's cesantías in January.</summary>
    [ObservableProperty]
    private string _monthNote = string.Empty;

    [ObservableProperty]
    private string _rateNote = string.Empty;

    /// <summary>Why the month can't be run: its rates aren't in Argo yet, or it already has an approved run.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoOn))]
    private string _blockNote = string.Empty;

    public bool CanGoOn => BlockNote.Length == 0;

    public ObservableCollection<PayRunEmployeeSelection> SelectableEmployees { get; } = [];

    public ObservableCollection<CoPayRunHoursRow> HoursRows { get; } = [];

    [ObservableProperty]
    private string _periodNote = string.Empty;

    [ObservableProperty]
    private string _totalEarned = string.Empty;

    public ObservableCollection<string> WorthKnowing { get; } = [];

    public bool HasWorthKnowing => WorthKnowing.Count > 0;

    public ObservableCollection<CoPayRunReviewEmployee> ReviewEmployees { get; } = [];

    [ObservableProperty]
    private string _totalNet = string.Empty;

    [ObservableProperty]
    private string _netNote = string.Empty;

    public ObservableCollection<CoPayRunOwedRow> Owed { get; } = [];

    [ObservableProperty]
    private string _totalCost = string.Empty;

    public CoPayRunModalViewModel()
    {
        WorthKnowing.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasWorthKnowing));
    }

    public void Open()
    {
        if (Data is not { } data)
            return;
        _draft = null;
        Step = 1;
        var current = new DateTime(Today.Year, Today.Month, 1);
        _months.Clear();
        MonthChoices.Clear();
        foreach (DateTime month in new[] { current.AddMonths(-1), current, current.AddMonths(1) })
        {
            _months.Add(month);
            MonthChoices.Add(PayrollDateText.MonthYear(month));
        }
        MonthIndex = 1;
        PayDate = new DateTimeOffset(LastBusinessDay(current));

        SelectableEmployees.Clear();
        foreach (Employee employee in data.Employees.Where(e => e is { IsArchived: false, Co: not null }).OrderBy(e => e.Name))
        {
            SelectableEmployees.Add(new PayRunEmployeeSelection
            {
                Id = employee.Id,
                Name = employee.Name,
                Detail = "{0}, {1} a month".TranslateFormat(employee.Co!.JobTitle, Money(employee.Co.MonthlySalary)),
            });
        }
        FollowMonth();
        IsOpen = true;
    }

    private DateTime Month => _months.Count == 0 ? new DateTime(Today.Year, Today.Month, 1) : _months[Math.Clamp(MonthIndex, 0, _months.Count - 1)];

    partial void OnMonthIndexChanged(int value)
    {
        if (_months.Count == 0)
            return;
        PayDate = new DateTimeOffset(LastBusinessDay(Month));
        FollowMonth();
    }

    private void FollowMonth()
    {
        CoPayrollRates? rates = CoPayrollRates.For(Month);
        Rates = rates ?? CoPayrollRates.Latest;
        RateNote = rates == null
            ? string.Empty
            : "Minimum wage {0} and transport allowance {1} for {2} (Decretos 1985 and 1986 de 2026). UVT {3}.".TranslateFormat(
                Money(rates.MinimumWage), Money(rates.TransportAllowance), rates.Year, Money(rates.Uvt));
        PayRun? standing = Data is { } company ? CoPayrollService.StandingRun(company, Month) : null;
        BlockNote = rates == null
            ? "The {0} minimum wage, transport allowance and UVT aren't in Argo Books yet. Update Argo Books once the decrees are out, then run {1}.".TranslateFormat(
                Month.Year, PayrollDateText.MonthYear(Month))
            : standing != null
                ? "{0} already has an approved pay run, {1}. To change it, void that run on the Pay runs page, then run the month again.".TranslateFormat(
                    PayrollDateText.MonthYear(Month), standing.Id)
                : string.Empty;

        List<string> notes = [];
        if (Month.Month == 1 && Data is { } data && data.Employees.Any(e => e.Co != null && CoPayrollService.CesantiasFor(data, e, Month.Year - 1).Amount > 0))
            notes.Add("January pays the interest on {0}'s cesantías, which employees must have by 31 January.".TranslateFormat(Month.Year - 1));
        if (Month.Month is 6 or 12)
            notes.Add("This month pays half of the year's prima de servicios.".Translate());
        MonthNote = string.Join(" ", notes);
    }

    [RelayCommand]
    private void RequestClose() => IsOpen = false;

    [RelayCommand]
    private void Back()
    {
        if (Step == 1)
            IsOpen = false;
        else
            Step--;
    }

    [RelayCommand]
    private void Next()
    {
        if (!CanGoOn)
            return;
        switch (Step)
        {
            case 1:
                FillHours();
                Step = 2;
                return;
            case 2:
                Review();
                Step = 3;
                return;
            default:
                Approve();
                return;
        }
    }

    private void FillHours()
    {
        if (Data is not { } data)
            return;
        foreach (CoPayRunHoursRow row in HoursRows)
            row.Changed -= OnHoursChanged;
        HoursRows.Clear();
        foreach (PayRunEmployeeSelection chosen in SelectableEmployees.Where(s => s.IsSelected))
        {
            if (data.Employees.FirstOrDefault(e => e.Id == chosen.Id) is not { Co: { } co } employee)
                continue;
            (decimal cesantias, int days) = Month.Month == 1 ? CoPayrollService.CesantiasFor(data, employee, Month.Year - 1) : (0m, 0);
            decimal interest = cesantias > 0 ? CoPayrollCalculator.CesantiasInterest(cesantias, days) : 0m;
            var row = new CoPayRunHoursRow
            {
                EmployeeId = employee.Id,
                Name = employee.Name,
                Salary = Money(co.MonthlySalary),
                NightHours = co.UsualNightHours > 0 ? co.UsualNightHours.ToString("0.##", CultureInfo.InvariantCulture) : string.Empty,
                CesantiasInterest = interest,
                Extras = interest > 0 ? "Cesantías interest {0}".TranslateFormat(Money(interest)) : "–",
            };
            row.Changed += OnHoursChanged;
            HoursRows.Add(row);
        }
        PeriodNote = "{0}: 1 to {1} {2}, paid on {3}. Every month counts as 30 days; an hour is a 210th of the monthly salary.".TranslateFormat(
            PayrollDateText.MonthYear(Month), DateTime.DaysInMonth(Month.Year, Month.Month), PayrollDateText.MonthName(Month),
            PayrollDateText.LongDate(PayDate?.Date ?? Today));
        Recalculate();
    }

    private void OnHoursChanged(object? sender, EventArgs e) => Recalculate();

    /// <summary>Sets the Hours row's values the way a person types them, for a test or the screens tool.</summary>
    public void SetHours(string employeeName, string? days = null, string? night = null, string? holiday = null, string? overtime = null)
    {
        CoPayRunHoursRow row = HoursRows.Single(r => r.Name == employeeName);
        if (days != null) row.Days = days;
        if (night != null) row.NightHours = night;
        if (holiday != null) row.HolidayHours = holiday;
        if (overtime != null) row.OvertimeHours = overtime;
    }

    private void Recalculate()
    {
        if (Data is not { } data)
            return;
        _draft = CoPayrollService.Build(data, Month, PayDate?.Date ?? Today, Inputs(), Rates);
        foreach (CoPayRunHoursRow row in HoursRows)
        {
            PayRunLine? line = _draft.Lines.FirstOrDefault(l => l.EmployeeId == row.EmployeeId);
            row.Earned = line == null ? string.Empty : Money(line.GrossPay);
            List<string> extras = [];
            if (line?.Co is { CesantiasInterestPaid: > 0 } interest)
                extras.Add("Cesantías interest {0}".TranslateFormat(Money(interest.CesantiasInterestPaid)));
            if (line?.Co is { PrimaPaid: > 0 } prima)
                extras.Add("Prima {0}".TranslateFormat(Money(prima.PrimaPaid)));
            row.Extras = extras.Count == 0 ? "–" : string.Join(", ", extras);
        }
        TotalEarned = Money(_draft.TotalGross);
    }

    private Dictionary<string, CoPayInputs> Inputs() =>
        HoursRows.ToDictionary(r => r.EmployeeId, r => new CoPayInputs
        {
            Days = (int)Math.Clamp(CoPayRunHoursRow.Parse(r.Days), 0, 30),
            NightHours = CoPayRunHoursRow.Parse(r.NightHours),
            HolidayHours = CoPayRunHoursRow.Parse(r.HolidayHours),
            OvertimeHours = CoPayRunHoursRow.Parse(r.OvertimeHours),
            CesantiasInterest = r.CesantiasInterest,
            Prima = r.Prima,
        });

    private void Review()
    {
        if (Data is not { } data)
            return;
        Recalculate();
        PayRun run = _draft!;
        CoPayrollSetup setup = data.Settings.Company.CoPayroll ?? new CoPayrollSetup();
        DateTime payDay = PayDate?.Date ?? Today;

        WorthKnowing.Clear();
        ReviewEmployees.Clear();
        foreach (PayRunLine line in run.Lines)
        {
            CoPayLine co = line.Co!;
            var review = new CoPayRunReviewEmployee
            {
                Name = line.EmployeeName,
                Earned = Money(co.Earned),
                Net = Money(co.Net),
                EmployerCost = "You pay on top: pension {0}, health {1}, ARL {2}, caja {3}, ICBF {4}, SENA {5}.".TranslateFormat(
                    Money(co.EmployerPension), Money(co.EmployerHealth), Money(co.Arl), Money(co.Caja), Money(co.Icbf), Money(co.Sena)),
                Basis = co.Withholding > 0
                    ? "Contribution base (IBC) {0}. Withholding base {1} UVT.".TranslateFormat(Money(co.Ibc), co.WithholdingBaseUvt.ToString("0.00", CultureInfo.CurrentCulture))
                    : "Contribution base (IBC) {0}.".TranslateFormat(Money(co.Ibc)),
            };
            void Add(string name, decimal amount, bool total = false, bool net = false)
            {
                if (amount != 0 || total)
                    review.Lines.Add(new CoPayRunReviewLine { Name = name, Amount = Money(amount), IsTotal = total, IsNet = net });
            }

            Add("Salary, {0} days".TranslateFormat(co.Days), co.Salary);
            Add("Night surcharge, {0} h at 35%".TranslateFormat(Hours(co.NightHours)), co.NightPay);
            Add("Holiday work, {0} h at {1}%".TranslateFormat(Hours(co.HolidayHours), Percent(Rates.HolidaySurcharge(payDay))), co.HolidayPay);
            Add("Daytime overtime, {0} h at 125%".TranslateFormat(Hours(co.OvertimeHours)), co.OvertimePay);
            Add("Transport allowance".Translate(), co.TransportAllowance);
            Add("{0} (not salary)".TranslateFormat(co.NonSalaryName ?? "Non-salary payment".Translate()), co.NonSalaryPay);
            Add("Interest on {0} cesantías".TranslateFormat(Month.Year - 1), co.CesantiasInterestPaid);
            Add("Prima de servicios".Translate(), co.PrimaPaid);
            Add("Earned".Translate(), co.Earned, total: true);
            Add("Health {0}%".TranslateFormat(Percent(co.HealthRate)), co.Health);
            Add("Pension 4%".Translate(), co.Pension);
            Add("Pension solidarity fund".Translate(), co.Solidarity);
            Add("Withholding tax".Translate(), co.Withholding);
            Add("Deductions".Translate(), co.Deductions, total: true);
            Add("Net pay".Translate(), co.Net, net: true);
            ReviewEmployees.Add(review);

            if (co.NonSalaryPay > 0 && co.Ibc == Math.Round(co.Salary + co.NightPay + co.HolidayPay + co.OvertimePay))
                WorthKnowing.Add("{0}'s {1} is under 40% of all pay, so none of it counts for contributions.".TranslateFormat(line.EmployeeName, co.NonSalaryName ?? "non-salary payment".Translate()));
            if (co.HolidayPay > 0 && Rates.HolidaySurcharge(payDay) < 1m)
                WorthKnowing.Add("{0}'s holiday hours are paid at the 90% surcharge, which rises to 100% on 1 July {1}.".TranslateFormat(line.EmployeeName, Rates.Year));
            if (setup.Exempt1141 && co.Ibc > 3m * Rates.MinimumWage)
                WorthKnowing.Add("{0} earns more than 3 minimum wages, so you pay health, ICBF and SENA on the {1} above {2}.".TranslateFormat(
                    line.EmployeeName, Money(co.Ibc - 3m * Rates.MinimumWage), Money(3m * Rates.MinimumWage)));
        }

        TotalNet = Money(run.TotalNetPay);
        NetNote = "To the employees' accounts on {0}".TranslateFormat(PayrollDateText.LongDate(payDay));
        decimal pila = run.Lines.Sum(l => l.Co!.ToPila);
        decimal withholding = run.Lines.Sum(l => l.Co!.Withholding);
        decimal provisions = run.Lines.Sum(l => l.Co!.Provisions);
        string? nit = CoPayrollService.EmployerNit(data);
        Owed.Clear();
        Owed.Add(new CoPayRunOwedRow
        {
            Name = "PILA for {0}".TranslateFormat(PayrollDateText.MonthName(Month)),
            Note = "Health, pension, ARL, caja, ICBF and SENA, by {0}{1}".TranslateFormat(
                PayrollDateText.LongDate(CoPayrollService.PilaDueDate(nit, Month)),
                string.IsNullOrWhiteSpace(setup.PilaOperator) ? string.Empty : " " + "on {0}".TranslateFormat(setup.PilaOperator)),
            Amount = Money(pila),
        });
        if (withholding > 0)
            Owed.Add(new CoPayRunOwedRow
            {
                Name = "Withholding tax".Translate(),
                Note = "To DIAN on formulario 350 for {0}, on the date DIAN's calendar gives your NIT".TranslateFormat(PayrollDateText.MonthName(Month)),
                Amount = Money(withholding),
            });
        Owed.Add(new CoPayRunOwedRow
        {
            Name = "Social benefits set aside".Translate(),
            Note = "Prima, cesantías, their interest and vacations earned in {0}".TranslateFormat(PayrollDateText.MonthName(Month)),
            Amount = Money(provisions),
        });
        TotalCost = Money(run.TotalGross + run.TotalEmployerShare);
    }

    private void Approve()
    {
        if (Data is not { } data || _draft == null)
            return;
        PayRun run = _draft;
        if (CoPayrollService.Approve(data, run, AsOf ?? DateTime.Now) is not { } expenses)
        {
            FollowMonth();
            Step = 1;
            return;
        }
        App.CompanyManager?.MarkAsChanged();

        // Undo takes the wage expenses with the run.
        App.UndoRedoManager.RecordAction(new DelegateAction(
            "Approve pay run {0}".TranslateFormat(run.Id),
            () =>
            {
                data.PayRuns.RemoveRecord(run);
                PayrollService.RemoveWageExpenses(data, expenses);
                App.CompanyManager?.MarkAsChanged();
                Approved?.Invoke(this, EventArgs.Empty);
            },
            () =>
            {
                data.PayRuns.RestoreRecord(run);
                PayrollService.RestoreWageExpenses(data, expenses);
                App.CompanyManager?.MarkAsChanged();
                Approved?.Invoke(this, EventArgs.Empty);
            }));

        _draft = null;
        IsOpen = false;
        Approved?.Invoke(this, EventArgs.Empty);
    }

    private static string Hours(decimal hours) => hours.ToString("0.##", CultureInfo.CurrentCulture);

    private static string Percent(decimal rate) => (rate * 100m).ToString("0.##", CultureInfo.CurrentCulture);

    private static DateTime LastBusinessDay(DateTime month)
    {
        DateTime day = new DateTime(month.Year, month.Month, 1).AddMonths(1).AddDays(-1);
        while (!CoHolidays.IsBusinessDay(day))
            day = day.AddDays(-1);
        return day;
    }
}
