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

/// <summary>One subsystem on the month's PILA.</summary>
public sealed class CoPilaPartRow
{
    public string Name { get; init; } = string.Empty;

    public string Administrators { get; init; } = string.Empty;

    public string Employee { get; init; } = string.Empty;

    public string Employer { get; init; } = string.Empty;

    public string Total { get; init; } = string.Empty;
}

/// <summary>One employee's line of the planilla, as it is typed into the operator.</summary>
public sealed class CoPilaPersonRow
{
    public string Name { get; init; } = string.Empty;

    public string IdNumber { get; init; } = string.Empty;

    public string Days { get; init; } = string.Empty;

    public string Ibc { get; init; } = string.Empty;

    public string Health { get; init; } = string.Empty;

    public string Pension { get; init; } = string.Empty;

    public string Arl { get; init; } = string.Empty;

    public string Caja { get; init; } = string.Empty;

    public string Parafiscales { get; init; } = string.Empty;

    public string Total { get; init; } = string.Empty;
}

/// <summary>The month's PILA: what each subsystem is owed, each employee's line of the planilla, when it is due, and the payment once made.</summary>
public partial class CoPilaModalViewModel : ViewModelBase
{
    private readonly List<DateTime> _months = [];

    public event EventHandler? Recorded;

    public DateTime? AsOf { get; set; }

    private DateTime Today => (AsOf ?? DateTime.Today).Date;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    private static string Money(decimal amount) => EmployeesPageViewModel.CoMoney(amount);

    [ObservableProperty]
    private bool _isOpen;

    public ObservableCollection<string> MonthChoices { get; } = [];

    [ObservableProperty]
    private int _monthIndex = -1;

    [ObservableProperty]
    private string _dueTitle = string.Empty;

    [ObservableProperty]
    private string _dueLine = string.Empty;

    public ObservableCollection<CoPilaPartRow> Parts { get; } = [];

    [ObservableProperty]
    private string _employeeTotal = string.Empty;

    [ObservableProperty]
    private string _employerTotal = string.Empty;

    [ObservableProperty]
    private string _total = string.Empty;

    public ObservableCollection<CoPilaPersonRow> People { get; } = [];

    [ObservableProperty]
    private string _withholdingLine = string.Empty;

    [ObservableProperty]
    private bool _isPaid;

    [ObservableProperty]
    private string _paidLine = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _paidOn;

    [ObservableProperty]
    private string _planillaNumber = string.Empty;

    [ObservableProperty]
    private string _amountPaid = string.Empty;

    public void Open()
    {
        var current = new DateTime(Today.Year, Today.Month, 1);
        _months.Clear();
        MonthChoices.Clear();
        foreach (DateTime month in new[] { current.AddMonths(-2), current.AddMonths(-1), current })
        {
            _months.Add(month);
            MonthChoices.Add(PayrollDateText.MonthYear(month));
        }
        MonthIndex = -1;
        MonthIndex = Data != null && CoPayrollService.LinesFor(Data, current).Count == 0 ? 1 : 2;
        IsOpen = true;
    }

    private DateTime Month => _months[Math.Clamp(MonthIndex, 0, _months.Count - 1)];

    partial void OnMonthIndexChanged(int value)
    {
        if (value >= 0 && _months.Count > 0)
            Load();
    }

    [RelayCommand]
    private void RequestClose() => IsOpen = false;

    private static string PartName(string subsystem) => subsystem switch
    {
        "eps" => "Health (EPS)".Translate(),
        "colpensiones" => "Pension on the first 2.3 minimum wages (Colpensiones)".Translate(),
        "afp" => "Pension (AFP and solidarity fund)".Translate(),
        "arl" => "Occupational risk (ARL)".Translate(),
        "ccf" => "Family compensation fund (caja)".Translate(),
        "icbf" => "ICBF",
        _ => "SENA",
    };

    private void Load()
    {
        if (Data is not { } data)
            return;
        CoPayrollSetup setup = data.Settings.Company.CoPayroll ?? new CoPayrollSetup();
        string? nit = CoPayrollService.EmployerNit(data);
        List<CoPilaPart> parts = CoPayrollService.PilaParts(data, Month);
        Parts.Clear();
        foreach (CoPilaPart part in parts)
        {
            Parts.Add(new CoPilaPartRow
            {
                Name = PartName(part.Subsystem),
                Administrators = part.Administrators,
                Employee = part.Employee == 0 ? "–" : Money(part.Employee),
                Employer = Money(part.Employer),
                Total = Money(part.Total),
            });
        }
        decimal total = parts.Sum(p => p.Total);
        EmployeeTotal = Money(parts.Sum(p => p.Employee));
        EmployerTotal = Money(parts.Sum(p => p.Employer));
        Total = Money(total);

        People.Clear();
        List<PayRunLine> lines = CoPayrollService.LinesFor(data, Month);
        foreach (PayRunLine line in lines)
        {
            CoPayLine co = line.Co!;
            CoEmployee? employee = data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId)?.Co;
            People.Add(new CoPilaPersonRow
            {
                Name = line.EmployeeName,
                IdNumber = EmployeeDisplayItem.CoDots(employee?.DocumentNumber ?? string.Empty),
                Days = co.Days.ToString(),
                Ibc = Money(co.Ibc),
                Health = Money(co.Health + co.EmployerHealth),
                Pension = Money(co.Pension + co.Solidarity + co.EmployerPension),
                Arl = "{0}, {1}".TranslateFormat(EmployeeDisplayItem.CoRiskText(employee?.RiskClass ?? 1), Money(co.Arl)),
                Caja = Money(co.Caja),
                Parafiscales = co.Icbf + co.Sena == 0 ? "–" : Money(co.Icbf + co.Sena),
                Total = Money(co.ToPila),
            });
        }

        DateTime due = CoPayrollService.PilaDueDate(nit, Month);
        DueTitle = "{0} to pay by {1}".TranslateFormat(Money(total), PayrollDateText.WithDay(due, PayrollDateText.LongDate(due)));
        DueLine = "{0} is the {1} business day of {2}, the day for a NIT ending in {3}. Fill in the planilla{4} with the lines below and pay it there.".TranslateFormat(
            PayrollDateText.DayMonth(due), PayRunsPageViewModel.CoOrdinal(CoPayrollService.PilaBusinessDay(nit)), PayrollDateText.MonthName(due),
            DigitsEnd(nit), string.IsNullOrWhiteSpace(setup.PilaOperator) ? string.Empty : " " + "on {0}".TranslateFormat(setup.PilaOperator));
        decimal withholding = lines.Sum(l => l.Co!.Withholding);
        WithholdingLine = withholding > 0
            ? "The {0} of withholding tax is not in the PILA: it goes to DIAN on formulario 350.".TranslateFormat(Money(withholding))
            : string.Empty;

        PayrollPayment? paid = CoPayrollService.PilaPaid(data, Month);
        IsPaid = paid != null;
        PaidLine = paid == null
            ? string.Empty
            : "Paid {0} on {1}, planilla {2}.".TranslateFormat(Money(paid.Amount), PayrollDateText.LongDate(paid.PaidOn), paid.Reference ?? "–");
        PaidOn = new DateTimeOffset(Today <= due ? Today : due);
        PlanillaNumber = string.Empty;
        AmountPaid = total.ToString("0");
    }

    [RelayCommand]
    private void Record()
    {
        if (Data is not { } data || PaidOn is not { } on)
            return;
        CoPayrollFilingRecords records = data.CoPayrollFilings ??= new CoPayrollFilingRecords();
        records.Payments.Add(new PayrollPayment
        {
            Id = "PILA-" + Month.ToString("yyyy-MM"),
            AgencyId = CoPayrollService.Pila,
            PeriodStart = Month,
            PeriodEnd = Month.AddMonths(1).AddDays(-1),
            PaidOn = on.Date,
            Amount = decimal.TryParse(AmountPaid.Replace(".", "").Replace(",", ""), out decimal amount) ? amount : 0m,
            Reference = string.IsNullOrWhiteSpace(PlanillaNumber) ? null : PlanillaNumber.Trim(),
        });
        App.CompanyManager?.MarkAsChanged();
        Load();
        Recorded?.Invoke(this, EventArgs.Empty);
    }

    private static string DigitsEnd(string? nit)
    {
        string digits = Core.EInvoicing.Colombian.DianIds.Digits(nit);
        return digits.Length >= 2 ? digits[^2..] : "–";
    }
}
