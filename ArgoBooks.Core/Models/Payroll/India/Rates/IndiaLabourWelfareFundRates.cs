namespace ArgoBooks.Core.Models.Payroll.India.Rates;

/// <summary>One version of a state's Labour Welfare Fund contribution, in one of the four shapes the states use.</summary>
public class IndiaLabourWelfareFundRates : IndiaStateRates
{
    public IndiaLabourWelfareFundRates()
    {
        Name = "Labour Welfare Fund";
    }

    /// <summary>
    /// Which of the state's funds this is, for a state with more than one by type of business, as Kerala's factories fund and its shops fund;
    /// blank for a state's only fund. The first fund in the file is the one a business is in until payroll setup says otherwise.
    /// </summary>
    [JsonPropertyName("fund")]
    public string Fund { get; set; } = string.Empty;

    /// <summary>The businesses the fund covers, which payroll setup shows beside the choice of fund, such as "Shops and commercial establishments".</summary>
    [JsonPropertyName("covers")]
    public string? Covers { get; set; }

    [JsonPropertyName("shape")]
    public IndiaLwfShape Shape { get; set; }

    /// <summary>The employee's flat amount each time it is taken.</summary>
    [JsonPropertyName("employee")]
    public decimal Employee { get; set; }

    /// <summary>The employer's flat amount for each employee each time.</summary>
    [JsonPropertyName("employer")]
    public decimal Employer { get; set; }

    /// <summary>For the percentage shape, the employee's share of the month's pay, such as 0.002 for 0.2%, kept to the paisa.</summary>
    [JsonPropertyName("employeeRate")]
    public decimal? EmployeeRate { get; set; }

    /// <summary>For the percentage shape, the most taken from the employee in a month.</summary>
    [JsonPropertyName("employeeCap")]
    public decimal? EmployeeCap { get; set; }

    [JsonPropertyName("employerRate")]
    public decimal? EmployerRate { get; set; }

    [JsonPropertyName("employerCap")]
    public decimal? EmployerCap { get; set; }

    /// <summary>For the percentage shape, the employer's share as a multiple of the employee's, as Haryana's employer pays exactly twice; used in place of the employer's rate and cap.</summary>
    [JsonPropertyName("employerMultiple")]
    public decimal? EmployerMultiple { get; set; }

    /// <summary>True when a rise published after it took effect is recovered in the next pay run, as Haryana announces each year's cap months into the year.</summary>
    [JsonPropertyName("catchUpWhenRaised")]
    public bool CatchUpWhenRaised { get; set; }

    /// <summary>The months whose pay it is taken from, such as June and December; empty for every month. Only employees on the register on <see cref="RegisterDay"/> pay.</summary>
    [JsonPropertyName("deductionMonths")]
    public List<int> DeductionMonths { get; set; } = [];

    /// <summary>
    /// For flat amounts, true when an employee's share that a month with no pay could not take is taken from their next pay,
    /// the employer's share being owed for that month all the same, as in Chandigarh.
    /// </summary>
    [JsonPropertyName("missedTakenFromNextPay")]
    public bool MissedTakenFromNextPay { get; set; }

    /// <summary>False when the deduction months were not read on an official page, though the amounts were; null when they stand with the version's own flag.</summary>
    [JsonPropertyName("deductionMonthsChecked")]
    public bool? DeductionMonthsChecked { get; set; }

    /// <summary>Which day of the month an employee must be on the register to pay for it.</summary>
    [JsonPropertyName("registerDay")]
    public IndiaLwfRegisterDay RegisterDay { get; set; }

    /// <summary>The fewest days of service by the register day for an employee to pay, as Telangana asks 30; null when there is no such rule.</summary>
    [JsonPropertyName("minimumDaysEmployed")]
    public int? MinimumDaysEmployed { get; set; }

    /// <summary>The age on the register day from which an employee is a member, as Kerala's shops fund takes members from 18; null for no lower limit.</summary>
    [JsonPropertyName("fromAge")]
    public int? FromAge { get; set; }

    /// <summary>The age on the register day at which membership ends, as Kerala's shops fund stops at 55; null for no upper limit.</summary>
    [JsonPropertyName("belowAge")]
    public int? BelowAge { get; set; }

    /// <summary>The headcount at which a shop or office must contribute, which payroll setup shows; null when every size must.</summary>
    [JsonPropertyName("minimumEmployees")]
    public int? MinimumEmployees { get; set; }

    /// <summary>The headcount at which each other kind of establishment must contribute in place of <see cref="MinimumEmployees"/>, 0 for any size.</summary>
    [JsonPropertyName("minimumEmployeesByKind")]
    public Dictionary<IndiaEstablishmentKind, int> MinimumEmployeesByKind { get; set; } = new();

    /// <summary>True in editions written before <see cref="MinimumEmployeesByKind"/>, meaning factories contribute at any size.</summary>
    [JsonPropertyName("factoriesAlwaysCovered")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool FactoriesAlwaysCovered { get; set; }

    /// <summary>True when micro enterprises are outside the fund, as in Madhya Pradesh since December 2014.</summary>
    [JsonPropertyName("excludesMicroEnterprises")]
    public bool ExcludesMicroEnterprises { get; set; }

    /// <summary>True when managers are left out, as in Maharashtra and Andhra Pradesh.</summary>
    [JsonPropertyName("excludesManagers")]
    public bool ExcludesManagers { get; set; }

    /// <summary>True when supervisors are left out, those paid over <see cref="SupervisorWageLimit"/> where there is one, as Maharashtra's 3,500; Andhra Pradesh keeps them in.</summary>
    [JsonPropertyName("excludesSupervisors")]
    public bool ExcludesSupervisors { get; set; }

    /// <summary>Supervisors paid at or under this a month are still covered; null when every supervisor is left out.</summary>
    [JsonPropertyName("supervisorWageLimit")]
    public decimal? SupervisorWageLimit { get; set; }

    /// <summary>The least the employer pays for the whole establishment each time it contributes, as Madhya Pradesh asks 2,500 a half-year; null when there is none.</summary>
    [JsonPropertyName("employerMinimum")]
    public decimal? EmployerMinimum { get; set; }

    /// <summary>The headcount at which this kind of establishment must contribute, or null when every size must.</summary>
    public int? MinimumEmployeesFor(IndiaEstablishmentKind kind)
    {
        if (MinimumEmployeesByKind.TryGetValue(kind, out int minimum))
        {
            return minimum;
        }

        return kind == IndiaEstablishmentKind.Factory && FactoriesAlwaysCovered ? 0 : MinimumEmployees;
    }
}

/// <summary>Which day of the month the welfare fund looks at the register.</summary>
public enum IndiaLwfRegisterDay
{
    /// <summary>The month's last day, as most states' registers on 30 June and 31 December.</summary>
    LastDay,

    /// <summary>The month's last working day, taken as its last day other than a Sunday, as in Punjab and Chandigarh.</summary>
    LastWorkingDay,

    /// <summary>Any day of the month, as Gujarat charges everyone on the register "in the month of June".</summary>
    AnyDayInMonth,
}

/// <summary>The four ways states collect the Labour Welfare Fund.</summary>
public enum IndiaLwfShape
{
    /// <summary>Flat amounts from the pay of two months a year, such as June and December in Maharashtra.</summary>
    HalfYearlyFlat,

    /// <summary>Flat amounts from the pay of one month a year, such as December in Karnataka.</summary>
    YearlyFlat,

    /// <summary>A share of each month's pay up to a cap, with the employer paying its own share, as in Haryana.</summary>
    MonthlyPercentageWithCap,

    /// <summary>Flat amounts from every month's pay, paid over as the dues say, half-yearly in Punjab and monthly for Kerala's shops fund.</summary>
    MonthlyFlat,
}
