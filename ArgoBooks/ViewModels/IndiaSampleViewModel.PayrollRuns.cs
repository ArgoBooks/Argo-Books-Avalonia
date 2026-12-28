using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Controls.ColumnWidths;
using ArgoBooks.Core.Data;
using ArgoBooks.Localization;
using ArgoBooks.Utilities;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One pay run on the India Pay Runs page.</summary>
public sealed record IndiaPayRunListRow(string PayDate, string Period, string Employees, string Gross, string Net, string Status);

/// <summary>One employee on the India Employees page.</summary>
public sealed record IndiaEmployeeListRow(string Name, string Job, string WorkState, string MonthlyPay, string TaxRegime, string Status);

/// <summary>A program in India payroll setup, such as PF or a state's Professional Tax, with its own switch.</summary>
public sealed partial class IndiaPayrollProgram : ObservableObject
{
    public required string Name { get; init; }

    public required string Note { get; init; }

    [ObservableProperty]
    private bool _isOn = true;

    /// <summary>A further question under the program, such as whether PF is taken on wages above the ceiling.</summary>
    public string? ChoiceLabel { get; init; }

    public bool HasChoice => ChoiceLabel != null;

    public IReadOnlyList<string> Choices { get; init; } = [];

    [ObservableProperty]
    private int _choiceIndex;

    /// <summary>A percentage the program is paid at, such as the bonus rate.</summary>
    public string? Rate { get; init; }

    public bool HasRate => Rate != null;
}

/// <summary>The India payroll setup window: the employer's codes, the pay calendar and the programs.</summary>
public sealed partial class IndiaPayrollSetupForm : ObservableObject
{
    [ObservableProperty]
    private bool _isOpen;

    public string Tan => IndiaSampleViewModel.Tan;

    [ObservableProperty]
    private string _pfCode = "MHPUN0123456000";

    [ObservableProperty]
    private string _esiCode = "33000123450001001";

    [ObservableProperty]
    private string _professionalTaxNumber = "27581234567P";

    public string ProfessionalTaxNote => "{0} (PTRC)".TranslateFormat(IndiaSampleViewModel.State.Name);

    public IReadOnlyList<string> WorkingDayChoices { get; } =
        ["Monday to Friday".Translate(), "Monday to Saturday".Translate(), "Every day".Translate()];

    [ObservableProperty]
    private int _workingDaysIndex = 1;

    public IReadOnlyList<string> PayDayChoices { get; } =
        ["Last working day of the month".Translate(), "Last day of the month".Translate(), "7th of the next month".Translate()];

    [ObservableProperty]
    private int _payDayIndex;

    public IReadOnlyList<string> UnpaidDayChoices { get; } =
        ["1 ÷ days in the month".Translate(), "1 ÷ 30".Translate(), "1 ÷ 26 working days".Translate()];

    [ObservableProperty]
    private int _unpaidDayIndex;

    [ObservableProperty]
    private string _minimumWage = "13,450";

    public ObservableCollection<IndiaPayrollProgram> Programs { get; } = [];

    public ObservableCollection<string> Missing { get; } = [];

    public bool HasMissing => Missing.Count > 0;

    [RelayCommand]
    private void Close() => IsOpen = false;

    /// <summary>Leaves the ESI code out, so the window shows what it asks for before the first pay run.</summary>
    public void LeaveOutEsiCode()
    {
        EsiCode = "";
        Missing.Add("Add your ESI employer code.".Translate());
        OnPropertyChanged(nameof(HasMissing));
    }
}

/// <summary>A salary component and how the Labour Codes and income tax treat it.</summary>
public sealed partial class IndiaSalaryComponent : ObservableObject
{
    public static IReadOnlyList<string> PaidAsOptions { get; } =
        ["Monthly amount".Translate(), "Hours × 2 × rate".Translate(), "One-off".Translate()];

    public static IReadOnlyList<string> CodeWagesOptions { get; } =
    [
        "Yes".Translate(), "No: HRA".Translate(), "No: conveyance".Translate(), "No: overtime".Translate(), "No: bonus".Translate(),
        "No: commission".Translate(), "No: employer PF or pension".Translate(), "No: gratuity".Translate(), "No: other excluded item".Translate(),
    ];

    public static IReadOnlyList<string> TaxableOptions { get; } = ["Yes".Translate(), "Part, old regime".Translate(), "No".Translate()];

    public required string Name { get; init; }

    public IReadOnlyList<string> PaidAsChoices => PaidAsOptions;

    public IReadOnlyList<string> CodeWagesChoices => CodeWagesOptions;

    public IReadOnlyList<string> TaxableChoices => TaxableOptions;

    [ObservableProperty]
    private int _paidAsIndex;

    /// <summary>Basic, dearness allowance and retaining allowance always count, so they have no choice to make.</summary>
    public bool IsAlwaysCodeWages { get; init; }

    [ObservableProperty]
    private int _codeWagesIndex;

    [ObservableProperty]
    private int _taxableIndex;
}

/// <summary>One salary component on the employee window's Salary tab, by the month and by the year.</summary>
public sealed record IndiaSalaryLine(string Name, string Monthly, string Yearly);

/// <summary>A deduction an employee declares for the old tax regime, and whether the proof has come in.</summary>
public sealed partial class IndiaTaxDeclaration : ObservableObject
{
    public required string Name { get; init; }

    public string Limit { get; init; } = "";

    public bool HasLimit => Limit.Length > 0;

    [ObservableProperty]
    private string _declared = "0";

    /// <summary>Only a declared amount has proof to collect.</summary>
    public bool AsksForProof { get; init; }

    [ObservableProperty]
    private bool _proofReceived;
}

/// <summary>One line of the tax card on the employee window's Income tax tab.</summary>
public sealed record IndiaTaxCardLine(string Name, string Amount, bool IsTotal = false);

/// <summary>An amount an earlier employer paid or took this year.</summary>
public sealed record IndiaEarlierAmount(string Name, string Note);

/// <summary>The India employee window, on one employee, with its five tabs.</summary>
public sealed partial class IndiaEmployeeForm : ObservableObject
{
    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDetailsTab), nameof(IsSalaryTab), nameof(IsProgramsTab), nameof(IsIncomeTaxTab), nameof(IsEarlierTab))]
    private int _selectedTab;

    public bool IsDetailsTab => SelectedTab == 0;

    public bool IsSalaryTab => SelectedTab == 1;

    public bool IsProgramsTab => SelectedTab == 2;

    public bool IsIncomeTaxTab => SelectedTab == 3;

    public bool IsEarlierTab => SelectedTab == 4;

    public string Title { get; init; } = "";

    [RelayCommand]
    private void Close() => IsOpen = false;

    #region Details

    public string FirstName { get; init; } = "";

    public string LastName { get; init; } = "";

    public static IReadOnlyList<string> GenderOptions { get; } = ["Male".Translate(), "Female".Translate(), "Another gender".Translate()];

    public IReadOnlyList<string> Genders => GenderOptions;

    public int GenderIndex { get; init; }

    public string FatherOrSpouse { get; init; } = "";

    public DateTimeOffset? DateOfBirth { get; init; }

    public DateTimeOffset? DateJoined { get; init; }

    public string JobTitle { get; init; } = "";

    public static IReadOnlyList<string> EmploymentOptions { get; } = ["Permanent".Translate(), "Fixed-term".Translate(), "Apprentice".Translate()];

    public IReadOnlyList<string> Employments => EmploymentOptions;

    public int EmploymentIndex { get; init; }

    public IReadOnlyList<string> WorkStates { get; } = GstStates.States.Select(s => s.Label).ToList();

    public int WorkStateIndex { get; init; }

    public string City { get; init; } = "";

    public string CityHelp { get; init; } = "";

    public string Pan { get; init; } = "";

    public string PanKind { get; init; } = "";

    public string Email { get; init; } = "";

    public string Mobile { get; init; } = "";

    public string BankAccount { get; init; } = "";

    public string Ifsc { get; init; } = "";

    public string UnusedLeave { get; init; } = "0";

    #endregion

    #region Salary

    public DateTimeOffset? SalaryFrom { get; init; }

    public IReadOnlyList<IndiaSalaryLine> SalaryLines { get; init; } = [];

    public IndiaSalaryLine Gross { get; init; } = new("", "", "");

    public IndiaSalaryLine EmployerPf { get; init; } = new("", "", "");

    public IndiaSalaryLine CostToCompany { get; init; } = new("", "", "");

    public string CodeWagesNote { get; init; } = "";

    public string EarlierSalaries { get; init; } = "";

    #endregion

    #region PF, ESI and more

    public bool IsPfMember { get; init; }

    public string Uan { get; init; } = "";

    public bool InPensionScheme { get; init; }

    public static IReadOnlyList<string> PfBasisOptions { get; } =
        ["Code wages, up to ₹25,000".Translate(), "All of Code wages".Translate(), "Basic only, up to ₹25,000".Translate()];

    public IReadOnlyList<string> PfBases => PfBasisOptions;

    public int PfBasisIndex { get; init; }

    public string VoluntaryPfLabel { get; init; } = "";

    public string VoluntaryPf { get; init; } = "0";

    public bool IsEsiCovered { get; init; }

    public string EsiNumber { get; init; } = "";

    public string EsiNote { get; init; } = "";

    public string ProfessionalTaxTitle { get; init; } = "";

    public string ProfessionalTaxNote { get; init; } = "";

    public string WelfareFundTitle { get; init; } = "";

    public string WelfareFundNote { get; init; } = "";

    public bool IsManager { get; init; }

    public string GratuityNote { get; init; } = "";

    #endregion

    #region Income tax

    [ObservableProperty]
    private bool _isNewRegime = true;

    public string DeclaredTitle { get; init; } = "";

    public IReadOnlyList<IndiaTaxDeclaration> Declarations { get; init; } = [];

    public string TaxCardTitle { get; init; } = "";

    public IReadOnlyList<IndiaTaxCardLine> TaxCardLines { get; init; } = [];

    public string TaxCardNote { get; init; } = "";

    #endregion

    #region Earlier this year

    public string BeforeArgoNote { get; init; } = "";

    public string EarlierEmployersNote { get; init; } = "";

    public IReadOnlyList<IndiaEarlierAmount> EarlierAmounts { get; init; } = [];

    #endregion
}

/// <summary>One employee's row on the pay run's attendance step.</summary>
public sealed record IndiaAttendanceRow(
    string Name, string MonthlyPay, string DaysWithoutPay, string DaysPaid, string OvertimeHours, string Bonus, string OtherPay, string Gross);

/// <summary>A line of an employee's pay on the review step: an earning, a deduction, or a total.</summary>
public sealed record IndiaReviewLine(string Name, string Amount, bool IsTotal = false, bool IsNet = false)
{
    public bool IsDetail => !IsTotal && !IsNet;
}

/// <summary>One employee on the pay run's review step, opened to show every line of their pay.</summary>
public sealed partial class IndiaReviewEmployee : ObservableObject
{
    public required string Name { get; init; }

    public required string Gross { get; init; }

    public required string Net { get; init; }

    public required IReadOnlyList<IndiaReviewLine> Lines { get; init; }

    public required string EmployerCost { get; init; }

    public required string CodeWages { get; init; }

    [ObservableProperty]
    private bool _isExpanded;

    [RelayCommand]
    private void ToggleExpanded() => IsExpanded = !IsExpanded;
}

/// <summary>The Run payroll window for India: its attendance and pay step and its review step.</summary>
public sealed partial class IndiaRunPayrollForm : ObservableObject
{
    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAttendanceStep), nameof(IsReviewStep), nameof(NextText))]
    private int _step = 2;

    public bool IsAttendanceStep => Step == 2;

    public bool IsReviewStep => Step == 3;

    public string NextText => IsReviewStep ? "Approve".Translate() : "Next".Translate();

    public string MonthNote { get; init; } = "";

    public IReadOnlyList<IndiaAttendanceRow> Attendance { get; init; } = [];

    public string TotalGross { get; init; } = "";

    public string OvertimeNote { get; init; } = "";

    public IReadOnlyList<string> WorthKnowing { get; init; } = [];

    public IReadOnlyList<IndiaReviewEmployee> Employees { get; init; } = [];

    public string TotalNet { get; init; } = "";

    public string NetNote { get; init; } = "";

    public string Owed { get; init; } = "";

    public string OwedNote { get; init; } = "";

    public string TakenFromPay { get; init; } = "";

    public string EmployerShare { get; init; } = "";

    public string PfAdminNote { get; init; } = "";

    public string TotalCost { get; init; } = "";

    [RelayCommand]
    private void Close() => IsOpen = false;
}

public partial class IndiaSampleViewModel
{
    #region PayrollRuns: P1 to P6

    partial void FillPayrollRuns()
    {
        FillPayRunsPage();
        FillEmployeesPage();
        FillPayrollSetup();
        FillSalaryComponents();
        PayrollEmployee = EmployeeForm("Priya Kulkarni");
        RunPayroll = MakeRunPayroll();
    }

    #endregion

    #region December's pay, line by line

    /// <summary>Days paid in December: Vikas More took 1 day without pay.</summary>
    private static int DecemberDaysPaid(string name) => name == "Vikas More" ? 30 : 31;

    private const int DecemberDays = 31;

    /// <summary>Amit Shinde's 6 overtime hours at twice his normal rate: ₹12,400 ÷ 26 ÷ 8 × 2 × 6.</summary>
    private static decimal DecemberOvertime(string name) => name == "Amit Shinde" ? Math.Round(CodeWagesOf(Employee(name)) / 26m / 8m * 2m * 6m) : 0m;

    private static int DecemberOvertimeHours(string name) => name == "Amit Shinde" ? 6 : 0;

    private static IndiaSampleEmployee Employee(string name) => Employees.First(e => e.Name == name);

    /// <summary>Basic plus Special allowance, which is everyone's Code wages here, since what is left out is under half of their pay.</summary>
    private static decimal CodeWagesOf(IndiaSampleEmployee employee) =>
        employee.Pay.Where(p => p.Name is "Basic" or "Special allowance").Sum(p => p.Amount);

    /// <summary>Each part of December's pay, cut down for any day without pay.</summary>
    private static List<IndiaPayPart> DecemberParts(IndiaSampleEmployee employee) =>
        employee.Pay.Select(p => new IndiaPayPart(p.Name, Math.Round(p.Amount * DecemberDaysPaid(employee.Name) / DecemberDays))).ToList();

    private static decimal DecemberCodeWages(IndiaSampleEmployee employee) =>
        DecemberParts(employee).Where(p => p.Name is "Basic" or "Special allowance").Sum(p => p.Amount);

    /// <summary>The employer's share of each employee's December pay; EDLI is worked out on the whole run, so the shares add up to its ₹532.</summary>
    private static readonly Dictionary<string, (decimal Pension, decimal Pf, decimal Edli, decimal Esi, decimal Lwf)> EmployerParts = new()
    {
        ["Rahul Patil"] = (0m, 3_000m, 125m, 0m, 0m),
        ["Priya Kulkarni"] = (0m, 3_000m, 125m, 0m, 75m),
        ["Sneha Joshi"] = (1_291m, 569m, 78m, 504m, 75m),
        ["Amit Shinde"] = (1_033m, 455m, 62m, 403m, 75m),
        ["Vikas More"] = (1_419m, 625m, 85m, 554m, 75m),
        ["Meena Gaikwad"] = (958m, 422m, 57m, 374m, 75m),
    };

    private static string PartName(string name) => name switch
    {
        "HRA" => "House rent allowance".Translate(),
        "Conveyance" => "Conveyance allowance".Translate(),
        _ => name.Translate(),
    };

    private static string Percent(decimal part, decimal whole) =>
        Math.Round(part / whole * 100m, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture) + "%";

    #endregion

    #region P1 Pay Runs page

    public PayRunsTableColumnWidths PayRunColumnWidths { get; } = new();

    public ObservableCollection<IndiaPayRunListRow> PayRunsList { get; } = [];

    public string PayRunsThisYear { get; private set; } = "";

    public string GrossPaidThisYear { get; private set; } = "";

    public string OwedToGovernment { get; private set; } = "";

    public string OwedToGovernmentFor { get; private set; } = "";

    public string DueNext { get; private set; } = "";

    public string DueNextFor { get; private set; } = "";

    public string PayRunsPagination { get; private set; } = "";

    private void FillPayRunsPage()
    {
        // Every month from April paid the same ₹2,50,500 except December; June's net is lower by the half-yearly Labour Welfare Fund.
        var months = new (DateTime PayDate, decimal Gross, decimal Net)[]
        {
            (DecemberPayDate, DecemberPayRunTotal.Gross, DecemberPayRunTotal.Net),
            (new DateTime(2026, 11, 30), 2_50_500m, 2_28_306m),
            (new DateTime(2026, 10, 31), 2_50_500m, 2_28_306m),
            (new DateTime(2026, 9, 30), 2_50_500m, 2_28_306m),
            (new DateTime(2026, 8, 31), 2_50_500m, 2_28_306m),
            (new DateTime(2026, 7, 31), 2_50_500m, 2_28_306m),
            (new DateTime(2026, 6, 30), 2_50_500m, 2_28_181m),
            (new DateTime(2026, 5, 30), 2_50_500m, 2_28_306m),
            (new DateTime(2026, 4, 30), 2_50_500m, 2_28_306m),
        };

        foreach (var (payDate, gross, net) in months)
        {
            var first = new DateTime(payDate.Year, payDate.Month, 1);
            var last = first.AddMonths(1).AddDays(-1);
            var period = $"{first.Day}–{last.Day} {last.ToString("MMM yyyy", CultureInfo.InvariantCulture)}";
            PayRunsList.Add(new IndiaPayRunListRow(DocumentDate(payDate), period, Employees.Count.ToString(CultureInfo.InvariantCulture),
                Rupees(gross), Rupees(net), "Paid".Translate()));
        }

        PayRunsThisYear = months.Length.ToString(CultureInfo.InvariantCulture);
        GrossPaidThisYear = RupeesWhole(months.Sum(m => m.Gross));
        // TDS went in on 6 January and the welfare fund on 12 January, so only PF, ESI and PT are still owed today.
        OwedToGovernment = RupeesWhole(DecemberPayDues.Where(d => d.Office is not ("Income Tax" or "Labour Welfare Fund, Maharashtra")).Sum(d => d.Amount));
        OwedToGovernmentFor = "PF, ESI, PT".Translate();
        var next = DecemberPayDues.Where(d => d.Due >= Today).Min(d => d.Due);
        DueNext = RupeesWhole(DecemberPayDues.Where(d => d.Due == next && d.Office is "EPFO" or "ESIC").Sum(d => d.Amount));
        DueNextFor = "PF and ESI by {0}".TranslateFormat(next.ToString("d MMM", CultureInfo.InvariantCulture));
        PayRunsPagination = PaginationTextHelper.FormatPaginationText(PayRunsList.Count, 1, 25, 1, "pay run", "pay runs");
    }

    #endregion

    #region P1 Employees page

    public IndiaEmployeesTableColumnWidths EmployeeColumnWidths { get; } = new();

    public ObservableCollection<IndiaEmployeeListRow> EmployeesList { get; } = [];

    public string ActiveEmployees { get; private set; } = "";

    public string MonthlyPayroll { get; private set; } = "";

    public string EmployeesPagination { get; private set; } = "";

    private void FillEmployeesPage()
    {
        foreach (var employee in Employees)
        {
            var status = employee.Name == "Amit Shinde" ? "Leaving {0}".TranslateFormat("15 Jan") : "Active".Translate();
            EmployeesList.Add(new IndiaEmployeeListRow(employee.Name, employee.Job.Translate(), State.Name, Rupees(employee.MonthlyPay),
                "New".Translate(), status));
        }

        ActiveEmployees = Employees.Count.ToString(CultureInfo.InvariantCulture);
        MonthlyPayroll = RupeesWhole(Employees.Sum(e => e.MonthlyPay));
        EmployeesPagination = PaginationTextHelper.FormatPaginationText(EmployeesList.Count, 1, 25, 1, "employee", "employees");
    }

    #endregion

    #region P2 Payroll setup

    public IndiaPayrollSetupForm PayrollSetup { get; } = new();

    private void FillPayrollSetup()
    {
        PayrollSetup.Programs.Add(new IndiaPayrollProgram
        {
            Name = "Provident Fund (EPFO)".Translate(),
            Note = "By choice: required at 20 employees".Translate(),
            ChoiceLabel = "PF on wages above ₹25,000".Translate(),
            Choices = ["No".Translate(), "Yes, on all of Code wages".Translate()],
        });
        PayrollSetup.Programs.Add(new IndiaPayrollProgram
        {
            Name = "ESI".Translate(),
            Note = "By choice: required at 10 employees".Translate(),
        });
        PayrollSetup.Programs.Add(new IndiaPayrollProgram
        {
            Name = "Professional Tax, {0}".TranslateFormat(State.Name),
            Note = "Required. Return yearly by 15 March, since last year's tax was under ₹50,000".Translate(),
        });
        PayrollSetup.Programs.Add(new IndiaPayrollProgram
        {
            Name = "Labour Welfare Fund, {0}".TranslateFormat(State.Name),
            Note = "Required at 5 employees".Translate(),
        });
        PayrollSetup.Programs.Add(new IndiaPayrollProgram
        {
            Name = "Gratuity".Translate(),
            Note = "By choice: required at 10 employees".Translate(),
        });
        PayrollSetup.Programs.Add(new IndiaPayrollProgram
        {
            Name = "Bonus".Translate(),
            Note = "By choice: required at 20 employees".Translate(),
            Rate = "8.33",
        });
    }

    #endregion

    #region P3 Salary components

    [ObservableProperty]
    private bool _isSalaryComponentsOpen;

    public ObservableCollection<IndiaSalaryComponent> SalaryComponents { get; } = [];

    public string SalaryComponentsCheck { get; private set; } = "";

    [RelayCommand]
    private void CloseSalaryComponents() => IsSalaryComponentsOpen = false;

    private void FillSalaryComponents()
    {
        void Add(string name, int paidAs, int codeWages, int taxable, bool always = false) =>
            SalaryComponents.Add(new IndiaSalaryComponent
            {
                Name = name.Translate(), PaidAsIndex = paidAs, CodeWagesIndex = codeWages, TaxableIndex = taxable, IsAlwaysCodeWages = always,
            });

        Add("Basic", 0, 0, 0, always: true);
        Add("Dearness allowance", 0, 0, 0, always: true);
        Add("House rent allowance", 0, 1, 1);
        Add("Conveyance allowance", 0, 2, 0);
        Add("Special allowance", 0, 0, 0);
        Add("Overtime", 1, 3, 0);
        Add("Bonus", 2, 4, 0);
        Add("Commission", 2, 5, 0);

        var rahul = Employee("Rahul Patil");
        var leftOut = rahul.MonthlyPay - CodeWagesOf(rahul);
        SalaryComponentsCheck = "{0}: left-out items {1} of {2} ({3}). Under half, so nothing is added.".TranslateFormat(
            rahul.Name, RupeesWhole(leftOut), RupeesWhole(rahul.MonthlyPay), Percent(leftOut, rahul.MonthlyPay));
    }

    #endregion

    #region P4 Employee window

    [ObservableProperty]
    private IndiaEmployeeForm _payrollEmployee = new();

    /// <summary>Opens the employee window on one employee at one of its tabs: 0 Details, 1 Salary, 2 PF, ESI and more, 3 Income tax, 4 Earlier this year.</summary>
    public void OpenEmployeeWindow(string name, int tab)
    {
        PayrollEmployee = EmployeeForm(name);
        PayrollEmployee.SelectedTab = tab;
        PayrollEmployee.IsOpen = true;
    }

    /// <summary>What the window shows about a person beyond section 3 of the design, for the two people it is drawn on.</summary>
    private static readonly Dictionary<string, (string FatherOrSpouse, DateTime Born, string Pan, string Email, string Mobile, string Account, string Uan, string Esi, int Leave)> PersonalDetails = new()
    {
        ["Priya Kulkarni"] = ("Suresh Kulkarni", new DateTime(1994, 4, 12), "BQKPK7723L", "priya.k@example.in", "+91 98810 22334", "50100023456789", "101234567890", "", 9),
        ["Sneha Joshi"] = ("Ramesh Joshi", new DateTime(2001, 9, 22), "DQRPJ4417K", "sneha.j@example.in", "+91 97650 11872", "50100034567812", "101876543210", "3415678901", 6),
    };

    private static IndiaEmployeeForm EmployeeForm(string name)
    {
        var employee = Employee(name);
        var details = PersonalDetails[name];
        var isWoman = employee.Gender == "F";
        var first = name.Split(' ')[0];
        var monthly = employee.MonthlyPay;
        var pfWages = Math.Min(CodeWagesOf(employee), 25_000m);
        var employerPf = Math.Round(pfWages * 0.12m) + 2 * Math.Round(pfWages * 0.005m);
        var leftOut = monthly - CodeWagesOf(employee);
        var inPension = EmployerParts[name].Pension > 0;
        var esiCovered = DecemberPayRun.First(l => l.Employee == name).Esi > 0;
        var gratuityFrom = employee.Joined.AddYears(5);

        return new IndiaEmployeeForm
        {
            Title = "Edit employee: {0}".TranslateFormat(name),
            FirstName = first,
            LastName = name[(first.Length + 1)..],
            GenderIndex = isWoman ? 1 : 0,
            FatherOrSpouse = details.FatherOrSpouse,
            DateOfBirth = details.Born,
            DateJoined = employee.Joined,
            JobTitle = employee.Job.Translate(),
            WorkStateIndex = GstStates.States.ToList().FindIndex(s => s.Code == State.Code),
            City = City,
            CityHelp = "Used for the HRA rule: {0} is one of the eight cities where 50% of salary counts.".TranslateFormat(City),
            Pan = details.Pan,
            PanKind = "Individual".Translate(),
            Email = details.Email,
            Mobile = details.Mobile,
            BankAccount = details.Account,
            Ifsc = Ifsc,
            UnusedLeave = details.Leave.ToString(CultureInfo.InvariantCulture),

            SalaryFrom = new DateTime(2026, 4, 1),
            SalaryLines = employee.Pay.Select(p => new IndiaSalaryLine(PartName(p.Name), Amount(p.Amount), Amount(p.Amount * 12))).ToList(),
            Gross = new IndiaSalaryLine("Gross pay".Translate(), Amount(monthly), Amount(monthly * 12)),
            EmployerPf = new IndiaSalaryLine("Employer PF, EDLI and admin".Translate(), Amount(employerPf), Amount(employerPf * 12)),
            CostToCompany = new IndiaSalaryLine("Cost to company (CTC)".Translate(), Amount(monthly + employerPf), Amount((monthly + employerPf) * 12)),
            CodeWagesNote = "Code wages {0} a month. Left-out items are {1} of pay, under half.".TranslateFormat(
                RupeesWhole(CodeWagesOf(employee)), Percent(leftOut, monthly)),
            EarlierSalaries = name == "Priya Kulkarni"
                ? "Earlier salaries: {0} {1} a month".TranslateFormat(DocumentDate(employee.Joined), RupeesWhole(1_10_000m))
                : "Earlier salaries: none".Translate(),

            IsPfMember = true,
            Uan = details.Uan,
            InPensionScheme = inPension,
            PfBasisIndex = 0,
            VoluntaryPfLabel = isWoman ? "Extra PF she chooses to pay (VPF)".Translate() : "Extra PF he chooses to pay (VPF)".Translate(),
            IsEsiCovered = esiCovered,
            EsiNumber = details.Esi,
            EsiNote = esiCovered
                ? (isWoman ? "Covered until 31 March 2027. Argo Books checks her wages again in April." : "Covered until 31 March 2027. Argo Books checks his wages again in April.").Translate()
                : "Not covered: Code wages are over ₹21,000 a month.".Translate(),
            ProfessionalTaxTitle = "Professional Tax · {0}".TranslateFormat(State.Name),
            ProfessionalTaxNote = isWoman && monthly <= 25_000m
                ? "Nil: women earning up to ₹25,000 a month pay none.".Translate()
                : "₹200 a month, and ₹300 in February.".Translate(),
            WelfareFundTitle = "Labour Welfare Fund · {0}".TranslateFormat(State.Name),
            WelfareFundNote = "₹25 from June and December pay.".Translate(),
            GratuityNote = (isWoman ? "Due if she leaves after 5 years of service: from {0}." : "Due if he leaves after 5 years of service: from {0}.")
                .TranslateFormat(gratuityFrom.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)),

            DeclaredTitle = "Declared for the old regime".Translate(),
            Declarations =
            [
                new IndiaTaxDeclaration { Name = "Rent paid a month".Translate() },
                new IndiaTaxDeclaration
                {
                    Name = "PPF, life insurance, ELSS, home-loan principal".Translate(), Limit = "Limit ₹1,50,000 with PF".Translate(),
                    Declared = "50,000", AsksForProof = true, ProofReceived = true,
                },
                new IndiaTaxDeclaration { Name = "Health insurance".Translate(), Declared = "25,000", AsksForProof = true, ProofReceived = true },
                new IndiaTaxDeclaration { Name = "Home-loan interest".Translate() },
                new IndiaTaxDeclaration
                {
                    Name = (isWoman ? "NPS, her own" : "NPS, his own").Translate(), Limit = "Limit ₹50,000".Translate(),
                },
            ],
            TaxCardTitle = "Tax for 2026-27, new regime".Translate(),
            TaxCardLines =
            [
                new IndiaTaxCardLine("Salary for the year".Translate(), Amount(15_00_000m)),
                new IndiaTaxCardLine("Standard deduction".Translate(), Amount(-75_000m)),
                new IndiaTaxCardLine("Taxable income".Translate(), Amount(14_25_000m), IsTotal: true),
                new IndiaTaxCardLine("Tax".Translate(), Amount(93_750m)),
                new IndiaTaxCardLine("Health and education cess (4%)".Translate(), Amount(3_750m)),
                new IndiaTaxCardLine("Tax for the year".Translate(), Amount(97_500m), IsTotal: true),
                new IndiaTaxCardLine("Taken April to December".Translate(), Amount(73_125m)),
                new IndiaTaxCardLine("Each month for the rest of the year".Translate(), Amount(8_125m), IsTotal: true),
            ],
            TaxCardNote = (isWoman ? "The old regime would be {0} with what she's declared." : "The old regime would be {0} with what he's declared.")
                .TranslateFormat(RupeesWhole(2_21_990m)),

            BeforeArgoNote = "Argo Books has run every pay since April, so there's nothing to add.".Translate(),
            EarlierEmployersNote = "{0} worked here all of 2026-27.".TranslateFormat(first),
            EarlierAmounts =
            [
                new IndiaEarlierAmount("Salary".Translate(), "From their Form 122".Translate()),
                new IndiaEarlierAmount("TDS they took".Translate(), ""),
                new IndiaEarlierAmount("PF they took".Translate(), ""),
                new IndiaEarlierAmount("Professional Tax they took".Translate(), ""),
                new IndiaEarlierAmount((isWoman ? "Other income she asked you to include" : "Other income he asked you to include").Translate(), ""),
            ],
        };
    }

    #endregion

    #region P5 and P6 Run payroll

    [ObservableProperty]
    private IndiaRunPayrollForm _runPayroll = new();

    /// <summary>Opens the Run payroll window at step 2, attendance and pay, or step 3, the review with Vikas More's pay opened up.</summary>
    public void OpenRunPayroll(int step)
    {
        RunPayroll.Step = step;
        RunPayroll.Employees.First(e => e.Name == "Vikas More").IsExpanded = step == 3;
        RunPayroll.IsOpen = true;
    }

    private static IndiaRunPayrollForm MakeRunPayroll()
    {
        var attendance = new List<IndiaAttendanceRow>();
        var review = new List<IndiaReviewEmployee>();
        foreach (var employee in Employees)
        {
            var run = DecemberPayRun.First(l => l.Employee == employee.Name);
            var daysPaid = DecemberDaysPaid(employee.Name);
            attendance.Add(new IndiaAttendanceRow(employee.Name, Amount(employee.MonthlyPay),
                (DecemberDays - daysPaid).ToString(CultureInfo.InvariantCulture), daysPaid.ToString(CultureInfo.InvariantCulture),
                DecemberOvertimeHours(employee.Name).ToString(CultureInfo.InvariantCulture), "0.00", "0.00", Amount(run.Gross)));

            var lines = DecemberParts(employee).Select(p => new IndiaReviewLine(PartName(p.Name), Amount(p.Amount))).ToList();
            if (DecemberOvertime(employee.Name) is var overtime and > 0)
                lines.Add(new IndiaReviewLine("Overtime, {0} hours".TranslateFormat(DecemberOvertimeHours(employee.Name)), Amount(overtime)));
            lines.Add(new IndiaReviewLine("Gross".Translate(), Amount(run.Gross), IsTotal: true));
            void Deduct(string label, decimal amount)
            {
                if (amount > 0)
                    lines.Add(new IndiaReviewLine(label.Translate(), Amount(-amount)));
            }
            Deduct("PF", run.Pf);
            Deduct("ESI", run.Esi);
            Deduct("Professional Tax", run.ProfessionalTax);
            Deduct("Labour Welfare Fund", run.LabourWelfareFund);
            Deduct("Income tax (TDS)", run.Tds);
            lines.Add(new IndiaReviewLine("Net pay".Translate(), Amount(run.Net), IsNet: true));

            var share = EmployerParts[employee.Name];
            var costs = new List<string>();
            void Cost(string label, decimal amount)
            {
                if (amount > 0)
                    costs.Add($"{label.Translate()} {Amount(amount)}");
            }
            Cost("PF pension", share.Pension);
            Cost("PF", share.Pf);
            Cost("EDLI", share.Edli);
            Cost("ESI", share.Esi);
            Cost("LWF", share.Lwf);

            var codeWages = DecemberCodeWages(employee);
            review.Add(new IndiaReviewEmployee
            {
                Name = employee.Name,
                Gross = Amount(run.Gross),
                Net = "net {0}".TranslateFormat(Amount(run.Net)),
                Lines = lines,
                EmployerCost = "Your cost on top: {0}".TranslateFormat(string.Join(" · ", costs)),
                CodeWages = "Code wages {0} (left-out items {1} of pay)".TranslateFormat(Amount(codeWages), Percent(run.Gross - codeWages, run.Gross)),
            });
        }

        var amit = Employee("Amit Shinde");
        var vikas = Employee("Vikas More");
        var covered = DecemberPayRun.Count(l => l.LabourWelfareFund > 0);
        var withheld = DecemberPayRunTotal.Pf + DecemberPayRunTotal.Esi + DecemberPayRunTotal.ProfessionalTax
                       + DecemberPayRunTotal.LabourWelfareFund + DecemberPayRunTotal.Tds;

        return new IndiaRunPayrollForm
        {
            MonthNote = "December 2026 has {0} days. Days without pay come off at 1/{0} of monthly pay.".TranslateFormat(DecemberDays),
            Attendance = attendance,
            TotalGross = Amount(DecemberPayRunTotal.Gross),
            OvertimeNote = "Overtime is paid at twice the normal rate: Code wages ÷ 26 days ÷ 8 hours × 2.".Translate(),
            WorthKnowing =
            [
                "{0}: {1} overtime hours at twice his normal rate, {2}.".TranslateFormat(amit.Name, DecemberOvertimeHours(amit.Name),
                    RupeesWhole(DecemberOvertime(amit.Name))),
                "{0}: 1 day without pay, {1} less.".TranslateFormat(vikas.Name,
                    RupeesWhole(vikas.MonthlyPay - DecemberPayRun.First(l => l.Employee == vikas.Name).Gross)),
                "Labour Welfare Fund comes from June and December pay: ₹25 from {0} employees. Rahul Patil is a manager, so he isn't covered.".TranslateFormat(covered),
                "Everyone is paid at least the {0} minimum wage.".TranslateFormat(RupeesWhole(13_450m)),
            ],
            Employees = review,
            TotalNet = Rupees(DecemberPayRunTotal.Net),
            NetNote = "Paid to your employees on {0}".TranslateFormat(DecemberPayDate.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)),
            Owed = Rupees(DecemberPayDues.Sum(d => d.Amount)),
            OwedNote = "PF and ESI by 15 Jan, TDS by 7 Jan, LWF by 15 Jan, Professional Tax by 15 Mar".Translate(),
            TakenFromPay = Amount(withheld),
            EmployerShare = Amount(EmployerShare),
            PfAdminNote = "PF admin {0} (0.5%, at least ₹500) is worked out on the whole run.".TranslateFormat(Rupees(EmployerPfAdmin)),
            TotalCost = Rupees(DecemberPayCost),
        };
    }

    #endregion
}
