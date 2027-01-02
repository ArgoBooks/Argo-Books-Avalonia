namespace ArgoBooks.Core.Models.Payroll.Co;

/// <summary>The Colombia-only details of an employee. Null for every other country.</summary>
public class CoEmployee
{
    /// <summary>The identity document's type by DIAN's code: 13 cédula de ciudadanía, 22 cédula de extranjería, 41 pasaporte, 47 PEP, 48 PPT.</summary>
    [JsonPropertyName("documentType")]
    public string DocumentType { get; set; } = "13";

    [JsonPropertyName("documentNumber")]
    public string DocumentNumber { get; set; } = string.Empty;

    /// <summary>How Colombians name a document type, such as "Cédula" for 13.</summary>
    public static string DocumentName(string? type) => type switch
    {
        "22" => "Cédula de extranjería",
        "41" => "Pasaporte",
        "47" => "PEP",
        "48" => "PPT",
        _ => "Cédula",
    };

    [JsonPropertyName("jobTitle")]
    public string JobTitle { get; set; } = string.Empty;

    [JsonPropertyName("contract")]
    public CoContract Contract { get; set; } = CoContract.Indefinite;

    /// <summary>The monthly salary agreed in the contract.</summary>
    [JsonPropertyName("monthlySalary")]
    public decimal MonthlySalary { get; set; }

    /// <summary>A salario integral, which already holds the benefits and is at least 13 minimum wages.</summary>
    [JsonPropertyName("integral")]
    public bool IntegralSalary { get; set; }

    /// <summary>The ARL risk class from I to V of the work the employee does.</summary>
    [JsonPropertyName("riskClass")]
    public int RiskClass { get; set; } = 1;

    /// <summary>The workplace the risk class belongs to, when the company has more than one.</summary>
    [JsonPropertyName("workCentre")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? WorkCentre { get; set; }

    /// <summary>The health insurer (EPS) the employee chose.</summary>
    [JsonPropertyName("eps")]
    public string Eps { get; set; } = string.Empty;

    /// <summary>The pension fund (AFP or Colpensiones).</summary>
    [JsonPropertyName("pensionFund")]
    public string PensionFund { get; set; } = string.Empty;

    /// <summary>The fund the cesantías are paid into each February.</summary>
    [JsonPropertyName("cesantiasFund")]
    public string CesantiasFund { get; set; } = string.Empty;

    /// <summary>A pensioner or someone otherwise not paying into a pension fund.</summary>
    [JsonPropertyName("noPension")]
    public bool NoPension { get; set; }

    /// <summary>Works nights on a regular roster, so each month's night hours start from this figure.</summary>
    [JsonPropertyName("usualNightHours")]
    public decimal UsualNightHours { get; set; }

    /// <summary>The dependants the employee claims for withholding, up to four.</summary>
    [JsonPropertyName("dependants")]
    public int Dependants { get; set; }

    /// <summary>A monthly payment agreed as not part of salary, such as a vehicle allowance.</summary>
    [JsonPropertyName("nonSalaryAmount")]
    public decimal NonSalaryAmount { get; set; }

    [JsonPropertyName("nonSalaryName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NonSalaryName { get; set; }

    [JsonPropertyName("bank")]
    public string Bank { get; set; } = string.Empty;

    [JsonPropertyName("accountType")]
    public string AccountType { get; set; } = "Ahorros";

    [JsonPropertyName("accountNumber")]
    public string AccountNumber { get; set; } = string.Empty;

    /// <summary>Where the nómina electrónica and payslips go.</summary>
    [JsonPropertyName("email")]
    public string Email { get; set; } = string.Empty;

    /// <summary>The municipality's DANE code where the employee works, which the nómina electrónica carries.</summary>
    [JsonPropertyName("workCity")]
    public string WorkCity { get; set; } = "05001";

    /// <summary>The cesantías owed for the last year paid outside Argo Books, which its interest and the fund deposit are worked out from.</summary>
    [JsonPropertyName("openingCesantias")]
    public decimal OpeningCesantias { get; set; }

    /// <summary>The days of that year the cesantías cover, 360 for a full year.</summary>
    [JsonPropertyName("openingDays")]
    public int OpeningDays { get; set; } = 360;

    /// <summary>The year those cesantías are for.</summary>
    [JsonPropertyName("openingYear")]
    public int OpeningYear { get; set; }

    public CoEmployee Copy() => (CoEmployee)MemberwiseClone();
}

public enum CoContract
{
    Indefinite,
    FixedTerm,
    ForWork,
    Apprenticeship,
}
