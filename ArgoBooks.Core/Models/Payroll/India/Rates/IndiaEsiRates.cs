namespace ArgoBooks.Core.Models.Payroll.India.Rates;

/// <summary>The Employees' State Insurance rates, coverage limit and contribution periods.</summary>
public class IndiaEsiRates
{
    [JsonPropertyName("employeeRate")]
    public decimal EmployeeRate { get; set; }

    [JsonPropertyName("employerRate")]
    public decimal EmployerRate { get; set; }

    /// <summary>Employees whose monthly Code wages are at most this are covered, ₹21,000.</summary>
    [JsonPropertyName("wageCeiling")]
    public decimal WageCeiling { get; set; }

    /// <summary>The higher ceiling for a person with a disability, ₹25,000.</summary>
    [JsonPropertyName("disabilityWageCeiling")]
    public decimal DisabilityWageCeiling { get; set; }

    /// <summary>Employees whose average daily wage is at most this pay no employee share; the employer still pays its share.</summary>
    [JsonPropertyName("noEmployeeShareDailyWage")]
    public decimal NoEmployeeShareDailyWage { get; set; }

    /// <summary>The months the six-month contribution periods start in, April and October.</summary>
    [JsonPropertyName("periodStartMonths")]
    public List<int> PeriodStartMonths { get; set; } = [];

    [JsonPropertyName("sources")]
    public List<IndiaCentralSource> Sources { get; set; } = [];

    /// <summary>The first day of the contribution period the month falls in.</summary>
    public DateTime PeriodStart(DateTime month)
    {
        var first = new DateTime(month.Year, month.Month, 1);
        for (int back = 0; back < 12; back++)
        {
            DateTime candidate = first.AddMonths(-back);
            if (PeriodStartMonths.Contains(candidate.Month))
            {
                return candidate;
            }
        }

        return first;
    }
}
