using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Co;
using ArgoBooks.Core.Services.Payroll.Co;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A Colombian employee: identity, contract and pay, the EPS, funds and risk class, the bank account, and last year's cesantías.</summary>
public partial class CoEmployeeModalViewModel : ViewModelBase
{
    public static readonly string[] EpsNames = ["EPS SURA", "Nueva EPS", "Sanitas", "Salud Total", "Compensar EPS", "Famisanar", "Coosalud", "Mutual Ser", "Savia Salud"];

    public static readonly string[] PensionFunds = ["Protección", "Porvenir", "Colfondos", "Skandia", "Colpensiones"];

    public static readonly string[] CesantiasFunds = ["Protección", "Porvenir", "Colfondos", "Skandia", "Fondo Nacional del Ahorro"];

    public static readonly string[] Banks = ["Bancolombia", "Banco de Bogotá", "Davivienda", "BBVA Colombia", "Banco de Occidente", "Banco Popular", "Banco AV Villas", "Nequi", "Daviplata"];

    private static readonly (string Code, string Name)[] DocumentTypes =
        [("13", "Cédula de ciudadanía"), ("22", "Cédula de extranjería"), ("41", "Pasaporte"), ("47", "PEP"), ("48", "PPT")];

    private static readonly (string Code, string Name)[] Cities =
        [("05001", "Medellín"), ("05266", "Envigado"), ("05360", "Itagüí"), ("05088", "Bello"), ("11001", "Bogotá D.C."), ("76001", "Cali"), ("08001", "Barranquilla")];

    private Employee? _editing;

    public event EventHandler? EmployeeSaved;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _name = string.Empty;

    public IReadOnlyList<string> DocumentTypeChoices { get; } = DocumentTypes.Select(t => t.Name).ToList();

    [ObservableProperty]
    private int _documentTypeIndex;

    [ObservableProperty]
    private string _documentNumber = string.Empty;

    [ObservableProperty]
    private string _email = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _startDate;

    public IReadOnlyList<string> CityChoices { get; } = Cities.Select(c => c.Name).ToList();

    [ObservableProperty]
    private int _cityIndex;

    [ObservableProperty]
    private string _jobTitle = string.Empty;

    public IReadOnlyList<string> ContractChoices { get; } =
        [EmployeeDisplayItem.CoContractText(CoContract.Indefinite), EmployeeDisplayItem.CoContractText(CoContract.FixedTerm),
         EmployeeDisplayItem.CoContractText(CoContract.ForWork), EmployeeDisplayItem.CoContractText(CoContract.Apprenticeship)];

    [ObservableProperty]
    private int _contractIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SalaryLine))]
    private string _monthlySalary = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SalaryLine))]
    private bool _integralSalary;

    [ObservableProperty]
    private string _usualNightHours = string.Empty;

    public IReadOnlyList<string> DependantChoices { get; } = ["None".Translate(), "1", "2", "3", "4"];

    [ObservableProperty]
    private int _dependantsIndex;

    [ObservableProperty]
    private string _nonSalaryName = string.Empty;

    [ObservableProperty]
    private string _nonSalaryAmount = string.Empty;

    public IReadOnlyList<string> EpsChoices => EpsNames;

    [ObservableProperty]
    private string? _eps;

    public IReadOnlyList<string> PensionChoices => PensionFunds;

    [ObservableProperty]
    private string? _pensionFund;

    [ObservableProperty]
    private bool _noPension;

    public IReadOnlyList<string> CesantiasChoices => CesantiasFunds;

    [ObservableProperty]
    private string? _cesantiasFund;

    public IReadOnlyList<string> RiskChoices { get; } =
        [.. Enumerable.Range(1, 5).Select(c => "{0}, {1}".TranslateFormat(EmployeeDisplayItem.CoRiskText(c), Rate(c)))];

    [ObservableProperty]
    private int _riskIndex;

    [ObservableProperty]
    private string _workCentre = string.Empty;

    public IReadOnlyList<string> BankChoices => Banks;

    [ObservableProperty]
    private string? _bank;

    public IReadOnlyList<string> AccountTypeChoices { get; } = ["Savings".Translate(), "Current".Translate()];

    [ObservableProperty]
    private int _accountTypeIndex;

    [ObservableProperty]
    private string _accountNumber = string.Empty;

    [ObservableProperty]
    private string _openingYear = string.Empty;

    [ObservableProperty]
    private string _openingCesantias = string.Empty;

    [ObservableProperty]
    private string _openingDays = "360";

    /// <summary>What the salary means this year, such as "1.37 minimum wages. Gets the transport allowance of $294,254."</summary>
    public string SalaryLine
    {
        get
        {
            if (!decimal.TryParse(MonthlySalary, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal salary) || salary <= 0)
                return string.Empty;
            CoPayrollRates rates = CoPayrollRates.Y2027;
            string times = (salary / rates.MinimumWage).ToString("0.##", CultureInfo.CurrentCulture);
            if (IntegralSalary)
                return "{0} minimum wages. Integral: 70% counts for contributions, and no prima or cesantías.".TranslateFormat(times);
            if (salary < rates.MinimumWage)
                return "Below the 2027 minimum wage of {0}.".TranslateFormat(EmployeesPageViewModel.CoMoney(rates.MinimumWage));
            return salary <= 2m * rates.MinimumWage
                ? "{0} minimum wages. Gets the transport allowance of {1} a month.".TranslateFormat(times, EmployeesPageViewModel.CoMoney(rates.TransportAllowance))
                : "{0} minimum wages. Above 2, so no transport allowance.".TranslateFormat(times);
        }
    }

    public void OpenAdd()
    {
        _editing = null;
        Title = "Add employee".Translate();
        Fill(new Employee { Co = new CoEmployee() });
        IsOpen = true;
    }

    public void OpenEdit(Employee employee)
    {
        _editing = employee;
        Title = "Edit {0}".TranslateFormat(employee.Name);
        Fill(employee);
        IsOpen = true;
    }

    [RelayCommand]
    private void RequestClose() => IsOpen = false;

    private void Fill(Employee employee)
    {
        CoEmployee co = employee.Co ?? new CoEmployee();
        Name = employee.Name;
        DocumentTypeIndex = Math.Max(0, Array.FindIndex(DocumentTypes, t => t.Code == co.DocumentType));
        DocumentNumber = EmployeeDisplayItem.CoDots(co.DocumentNumber);
        Email = co.Email;
        StartDate = employee.StartDate is { } start ? new DateTimeOffset(start) : null;
        CityIndex = Math.Max(0, Array.FindIndex(Cities, c => c.Code == co.WorkCity));
        JobTitle = co.JobTitle;
        ContractIndex = (int)co.Contract;
        MonthlySalary = co.MonthlySalary > 0 ? co.MonthlySalary.ToString("0", CultureInfo.InvariantCulture) : string.Empty;
        IntegralSalary = co.IntegralSalary;
        UsualNightHours = co.UsualNightHours > 0 ? co.UsualNightHours.ToString("0.##", CultureInfo.InvariantCulture) : string.Empty;
        DependantsIndex = Math.Clamp(co.Dependants, 0, 4);
        NonSalaryName = co.NonSalaryName ?? string.Empty;
        NonSalaryAmount = co.NonSalaryAmount > 0 ? co.NonSalaryAmount.ToString("0", CultureInfo.InvariantCulture) : string.Empty;
        Eps = EpsNames.Contains(co.Eps) ? co.Eps : null;
        PensionFund = PensionFunds.Contains(co.PensionFund) ? co.PensionFund : null;
        NoPension = co.NoPension;
        CesantiasFund = CesantiasFunds.Contains(co.CesantiasFund) ? co.CesantiasFund : null;
        RiskIndex = Math.Clamp(co.RiskClass, 1, 5) - 1;
        WorkCentre = co.WorkCentre ?? string.Empty;
        Bank = Banks.Contains(co.Bank) ? co.Bank : null;
        AccountTypeIndex = co.AccountType == "Corriente" ? 1 : 0;
        AccountNumber = co.AccountNumber;
        OpeningYear = co.OpeningYear > 0 ? co.OpeningYear.ToString(CultureInfo.InvariantCulture) : string.Empty;
        OpeningCesantias = co.OpeningCesantias > 0 ? co.OpeningCesantias.ToString("0", CultureInfo.InvariantCulture) : string.Empty;
        OpeningDays = co.OpeningDays.ToString(CultureInfo.InvariantCulture);
    }

    [RelayCommand]
    private void Save()
    {
        if (Data is not { } data || string.IsNullOrWhiteSpace(Name))
            return;
        Employee employee = _editing ?? new Employee { Id = "EMP-CO-" + Guid.NewGuid().ToString("N")[..8], PayType = PayType.Salary, PayFrequency = PayFrequency.Monthly };
        CoEmployee co = employee.Co ??= new CoEmployee();
        employee.Name = Name.Trim();
        employee.StartDate = StartDate?.Date;
        employee.Province = "ANT";
        co.DocumentType = DocumentTypes[Math.Clamp(DocumentTypeIndex, 0, DocumentTypes.Length - 1)].Code;
        co.DocumentNumber = new string(DocumentNumber.Where(char.IsAsciiLetterOrDigit).ToArray());
        co.Email = Email.Trim();
        co.WorkCity = Cities[Math.Clamp(CityIndex, 0, Cities.Length - 1)].Code;
        co.JobTitle = JobTitle.Trim();
        co.Contract = (CoContract)Math.Clamp(ContractIndex, 0, 3);
        co.MonthlySalary = Number(MonthlySalary);
        co.IntegralSalary = IntegralSalary;
        co.UsualNightHours = decimal.TryParse(UsualNightHours, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal hours) ? hours : 0m;
        co.Dependants = Math.Clamp(DependantsIndex, 0, 4);
        co.NonSalaryName = string.IsNullOrWhiteSpace(NonSalaryName) ? null : NonSalaryName.Trim();
        co.NonSalaryAmount = Number(NonSalaryAmount);
        co.Eps = Eps ?? string.Empty;
        co.PensionFund = PensionFund ?? string.Empty;
        co.NoPension = NoPension;
        co.CesantiasFund = CesantiasFund ?? string.Empty;
        co.RiskClass = RiskIndex + 1;
        co.WorkCentre = string.IsNullOrWhiteSpace(WorkCentre) ? null : WorkCentre.Trim();
        co.Bank = Bank ?? string.Empty;
        co.AccountType = AccountTypeIndex == 1 ? "Corriente" : "Ahorros";
        co.AccountNumber = AccountNumber.Trim();
        co.OpeningYear = int.TryParse(OpeningYear, out int year) ? year : 0;
        co.OpeningCesantias = Number(OpeningCesantias);
        co.OpeningDays = int.TryParse(OpeningDays, out int days) ? Math.Clamp(days, 0, 360) : 360;
        employee.PayRate = co.MonthlySalary * 12m;
        if (_editing == null)
            data.Employees.Add(employee);
        App.CompanyManager?.MarkAsChanged();
        IsOpen = false;
        EmployeeSaved?.Invoke(this, EventArgs.Empty);
    }

    // Pesos are whole, so the points and commas people type as thousands separators are dropped.
    private static decimal Number(string text) =>
        decimal.TryParse(text.Replace(".", "").Replace(",", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out decimal value) ? value : 0m;

    private static string Rate(int riskClass) =>
        (CoPayrollRates.Y2027.ArlRate(riskClass) * 100m).ToString("0.000", CultureInfo.CurrentCulture) + "%";
}
