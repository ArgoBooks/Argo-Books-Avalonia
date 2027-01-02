namespace ArgoBooks.Core.Models.Payroll.Co;

/// <summary>The Colombian figures stored on a pay run line. Null for every other country.</summary>
public class CoPayLine
{
    [JsonPropertyName("days")]
    public int Days { get; set; } = 30;

    /// <summary>The salary for the days worked.</summary>
    [JsonPropertyName("salary")]
    public decimal Salary { get; set; }

    /// <summary>The full month's salary the line was worked out on, which the cesantías take as their base while it stays the same.</summary>
    [JsonPropertyName("monthlySalary")]
    public decimal MonthlySalary { get; set; }

    /// <summary>The full month's transport allowance the employee is owed, which counts in the cesantías base (Ley 1 de 1963 art. 7).</summary>
    [JsonPropertyName("monthlyTransport")]
    public decimal MonthlyTransport { get; set; }

    [JsonPropertyName("nightHours")]
    public decimal NightHours { get; set; }

    /// <summary>The recargo nocturno: 35% on top of the hourly value for ordinary hours worked between 19:00 and 06:00.</summary>
    [JsonPropertyName("nightPay")]
    public decimal NightPay { get; set; }

    [JsonPropertyName("holidayHours")]
    public decimal HolidayHours { get; set; }

    /// <summary>The recargo dominical y festivo on ordinary hours worked on a Sunday or public holiday.</summary>
    [JsonPropertyName("holidayPay")]
    public decimal HolidayPay { get; set; }

    [JsonPropertyName("overtimeHours")]
    public decimal OvertimeHours { get; set; }

    /// <summary>Daytime overtime (hora extra diurna) at 125% of the hourly value.</summary>
    [JsonPropertyName("overtimePay")]
    public decimal OvertimePay { get; set; }

    [JsonPropertyName("transport")]
    public decimal TransportAllowance { get; set; }

    [JsonPropertyName("nonSalary")]
    public decimal NonSalaryPay { get; set; }

    [JsonPropertyName("nonSalaryName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NonSalaryName { get; set; }

    /// <summary>Last year's interest on cesantías, paid in January.</summary>
    [JsonPropertyName("cesantiasInterestPaid")]
    public decimal CesantiasInterestPaid { get; set; }

    /// <summary>The prima paid in June or December.</summary>
    [JsonPropertyName("primaPaid")]
    public decimal PrimaPaid { get; set; }

    /// <summary>The ingreso base de cotización the social security contributions are worked out on.</summary>
    [JsonPropertyName("ibc")]
    public decimal Ibc { get; set; }

    [JsonPropertyName("healthRate")]
    public decimal HealthRate { get; set; }

    [JsonPropertyName("health")]
    public decimal Health { get; set; }

    [JsonPropertyName("pension")]
    public decimal Pension { get; set; }

    /// <summary>The fondo de solidaridad pensional, from four minimum wages.</summary>
    [JsonPropertyName("solidarity")]
    public decimal Solidarity { get; set; }

    [JsonPropertyName("withholding")]
    public decimal Withholding { get; set; }

    /// <summary>The withholding base in UVT, shown beside the retención on the review.</summary>
    [JsonPropertyName("withholdingBaseUvt")]
    public decimal WithholdingBaseUvt { get; set; }

    [JsonPropertyName("employerHealth")]
    public decimal EmployerHealth { get; set; }

    [JsonPropertyName("employerPension")]
    public decimal EmployerPension { get; set; }

    /// <summary>What rounding the month's health up to the hundred adds to the employer's health.</summary>
    [JsonPropertyName("healthRounding")]
    public decimal HealthRounding { get; set; }

    /// <summary>What rounding each pension administrator's part up to the hundred adds to the employer's pension.</summary>
    [JsonPropertyName("pensionRounding")]
    public decimal PensionRounding { get; set; }

    /// <summary>From the pension reform, both shares of the pension paid to Colpensiones; the rest of the pension goes to the worker's fund.</summary>
    [JsonPropertyName("colpensionesPart")]
    public decimal ColpensionesPart { get; set; }

    [JsonPropertyName("arlRate")]
    public decimal ArlRate { get; set; }

    [JsonPropertyName("arl")]
    public decimal Arl { get; set; }

    [JsonPropertyName("caja")]
    public decimal Caja { get; set; }

    [JsonPropertyName("icbf")]
    public decimal Icbf { get; set; }

    [JsonPropertyName("sena")]
    public decimal Sena { get; set; }

    /// <summary>The month's share of the prima the business sets aside.</summary>
    [JsonPropertyName("primaProvision")]
    public decimal PrimaProvision { get; set; }

    [JsonPropertyName("cesantiasProvision")]
    public decimal CesantiasProvision { get; set; }

    [JsonPropertyName("interestProvision")]
    public decimal InterestProvision { get; set; }

    [JsonPropertyName("vacationProvision")]
    public decimal VacationProvision { get; set; }

    /// <summary>Everything the employee earned in the month, the devengado.</summary>
    [JsonIgnore]
    public decimal Earned => Salary + NightPay + HolidayPay + OvertimePay + TransportAllowance + NonSalaryPay + CesantiasInterestPaid + PrimaPaid;

    /// <summary>What comes out of the employee's pay: health, pension, the solidarity fund and the withholding.</summary>
    [JsonIgnore]
    public decimal Deductions => Health + Pension + Solidarity + Withholding;

    [JsonIgnore]
    public decimal Net => Earned - Deductions;

    /// <summary>The employer's own contributions through PILA.</summary>
    [JsonIgnore]
    public decimal EmployerShare => EmployerHealth + EmployerPension + Arl + Caja + Icbf + Sena;

    /// <summary>The benefits set aside for the month, paid later.</summary>
    [JsonIgnore]
    public decimal Provisions => PrimaProvision + CesantiasProvision + InterestProvision + VacationProvision;

    /// <summary>What goes through PILA for the line: both shares of health and pension, the solidarity fund, ARL and the parafiscales.</summary>
    [JsonIgnore]
    public decimal ToPila => Health + Pension + Solidarity + EmployerShare;

    /// <summary>Everything owed for the line to PILA and, as retención en la fuente, to DIAN.</summary>
    [JsonIgnore]
    public decimal TotalStatutory => ToPila + Withholding;
}
