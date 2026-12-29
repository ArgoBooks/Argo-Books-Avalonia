namespace ArgoBooks.Core.Models.Payroll.India.Rates;

/// <summary>The Provident Fund, pension (EPS), EDLI and PF admin rates and wage ceilings.</summary>
public class IndiaProvidentFundRates
{
    /// <summary>The employee's share of PF wages, 12%.</summary>
    [JsonPropertyName("employeeRate")]
    public decimal EmployeeRate { get; set; }

    /// <summary>The employer's share of PF wages, 12%, of which the pension share goes to the EPS and the rest to PF.</summary>
    [JsonPropertyName("employerRate")]
    public decimal EmployerRate { get; set; }

    /// <summary>The part of the employer's share paid into the pension scheme, 8.33% of wages up to the ceiling.</summary>
    [JsonPropertyName("pensionRate")]
    public decimal PensionRate { get; set; }

    [JsonPropertyName("edliRate")]
    public decimal EdliRate { get; set; }

    [JsonPropertyName("adminRate")]
    public decimal AdminRate { get; set; }

    /// <summary>The least admin charge in a month for an establishment with at least one member contributing.</summary>
    [JsonPropertyName("adminMinimum")]
    public decimal AdminMinimum { get; set; }

    /// <summary>The age pension contributions stop at, 58, after which the employer's whole share goes to PF.</summary>
    [JsonPropertyName("pensionEndAge")]
    public int PensionEndAge { get; set; }

    /// <summary>The monthly wage ceiling from each date; it can change in the middle of a tax year, as it did on 17 September 2026.</summary>
    [JsonPropertyName("wageCeilings")]
    public List<IndiaDatedAmount> WageCeilings { get; set; } = [];

    [JsonPropertyName("sources")]
    public List<IndiaCentralSource> Sources { get; set; } = [];

    /// <summary>The ceiling in force on the day, or null when the edition has none that early.</summary>
    public decimal? CeilingOn(DateTime day) =>
        WageCeilings.Where(c => c.From.Date <= day.Date).MaxBy(c => c.From)?.Amount;
}

/// <summary>An amount in force from a date.</summary>
public class IndiaDatedAmount
{
    [JsonPropertyName("from")]
    public DateTime From { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }
}

/// <summary>Where a central figure comes from, and whether Argo Books has read it on an official page.</summary>
public class IndiaCentralSource
{
    /// <summary>The figures the source settles, in words, such as "ESI wage ceiling ₹21,000".</summary>
    [JsonPropertyName("covers")]
    public string Covers { get; set; } = string.Empty;

    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;

    /// <summary>False until the figure is read on a government page, so the pay run asks the user to confirm it before paying.</summary>
    [JsonPropertyName("checked")]
    public bool Checked { get; set; }
}
