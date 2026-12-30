namespace ArgoBooks.Core.Models.Payroll.Za;

/// <summary>A month's Employment Tax Incentive and liabilities as its EMP201 declared them, saved when the EMP201 is marked submitted so later changes never rewrite it.</summary>
public sealed record ZaEtiMonth
{
    /// <summary>The first day of the month.</summary>
    [JsonPropertyName("month")]
    public DateTime Month { get; set; }

    [JsonPropertyName("broughtForward")]
    public decimal BroughtForward { get; set; }

    [JsonPropertyName("calculated")]
    public decimal Calculated { get; set; }

    [JsonPropertyName("utilised")]
    public decimal Utilised { get; set; }

    [JsonPropertyName("carriedForward")]
    public decimal CarriedForward { get; set; }

    [JsonPropertyName("paye")]
    public decimal Paye { get; set; }

    [JsonPropertyName("sdl")]
    public decimal Sdl { get; set; }

    /// <summary>The employees' and the employer's UIF together, as the EMP201 declares it.</summary>
    [JsonPropertyName("uif")]
    public decimal Uif { get; set; }
}

/// <summary>A tax certificate number given to an employee, kept so the same number is never made again.</summary>
public sealed record ZaIssuedCertificate
{
    [JsonPropertyName("number")]
    public string Number { get; set; } = string.Empty;

    [JsonPropertyName("employeeId")]
    public string EmployeeId { get; set; } = string.Empty;

    /// <summary>The tax year, named by the year it ends, such as 2027.</summary>
    [JsonPropertyName("taxYear")]
    public int TaxYear { get; set; }

    /// <summary>"08" for the interim reconciliation, "02" for the annual one and for a leaver.</summary>
    [JsonPropertyName("period")]
    public string Period { get; set; } = string.Empty;

    [JsonPropertyName("kind")]
    public ZaCertificateKind Kind { get; set; }

    [JsonPropertyName("from")]
    public DateTime From { get; set; }

    [JsonPropertyName("to")]
    public DateTime To { get; set; }

    [JsonPropertyName("issuedOn")]
    public DateTime IssuedOn { get; set; }

    /// <summary>Withdrawn, so the employee gets a new number while this one stays used.</summary>
    [JsonPropertyName("cancelled")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Cancelled { get; set; }
}

/// <summary>The kinds of South African payroll return that can be marked as filed.</summary>
public static class ZaReturnKinds
{
    /// <summary>The monthly employer declaration, keyed by month such as "2026-12", with the PRN as its reference.</summary>
    public const string Emp201 = "emp201";

    /// <summary>The monthly UIF declaration, keyed by month, with the file name as its reference.</summary>
    public const string Uif = "uif";

    /// <summary>The March to August reconciliation, keyed by tax year such as "2027".</summary>
    public const string Emp501Interim = "emp501-interim";

    /// <summary>The March to February reconciliation, keyed by tax year.</summary>
    public const string Emp501Annual = "emp501-annual";

    /// <summary>The Return of Earnings, keyed by assessment year, with CompEasy's number as its reference.</summary>
    public const string Coida = "coida";
}
