namespace ArgoBooks.Core.Models.Payroll.India.Rates;

/// <summary>One version of a state's Labour Welfare Fund contribution, in one of the four shapes the states use.</summary>
public class IndiaLabourWelfareFundRates : IndiaStateRates
{
    public IndiaLabourWelfareFundRates()
    {
        Name = "Labour Welfare Fund";
    }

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

    /// <summary>The months whose pay it is taken from, such as June and December; empty for every month. Only employees on the register on the month's last day pay.</summary>
    [JsonPropertyName("deductionMonths")]
    public List<int> DeductionMonths { get; set; } = [];

    /// <summary>The fewest days of service by the register day for an employee to pay, as Telangana asks 30; null when there is no such rule.</summary>
    [JsonPropertyName("minimumDaysEmployed")]
    public int? MinimumDaysEmployed { get; set; }

    /// <summary>The headcount at which a shop or office must contribute, which payroll setup shows; null when every size must.</summary>
    [JsonPropertyName("minimumEmployees")]
    public int? MinimumEmployees { get; set; }

    /// <summary>True when managers and supervisors are left out, as in Maharashtra.</summary>
    [JsonPropertyName("excludesManagers")]
    public bool ExcludesManagers { get; set; }

    /// <summary>Supervisors paid at or under this a month are still covered; null when every manager and supervisor is left out.</summary>
    [JsonPropertyName("supervisorWageLimit")]
    public decimal? SupervisorWageLimit { get; set; }

    /// <summary>The least the employer pays for the whole establishment each time, as Madhya Pradesh asks 2,500; null when there is none.</summary>
    [JsonPropertyName("employerMinimum")]
    public decimal? EmployerMinimum { get; set; }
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

    /// <summary>Flat amounts from every month's pay, paid over half-yearly, as in Punjab.</summary>
    MonthlyFlat,
}
