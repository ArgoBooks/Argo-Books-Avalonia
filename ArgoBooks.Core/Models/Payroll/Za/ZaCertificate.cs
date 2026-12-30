namespace ArgoBooks.Core.Models.Payroll.Za;

/// <summary>One IRP5 or IT3(a), built once from the pay lines and used by both the e@syFile file and the printed certificate; the numbers are its IRP5 codes.</summary>
public sealed class ZaCertificate
{
    /// <summary>Code 3010.</summary>
    public string Number { get; set; } = string.Empty;

    /// <summary>Code 3015.</summary>
    public ZaCertificateKind Kind { get; set; }

    /// <summary>Code 3020: A for an ID or passport, M for an asylum seeker, R for a refugee.</summary>
    public string Nature { get; set; } = "A";

    /// <summary>The identity the employee gave, which decides the number SARS needs from them.</summary>
    public ZaIdentityKind Identity { get; set; }

    /// <summary>Code 3025, the year the tax year ends.</summary>
    public int TaxYear { get; set; }

    /// <summary>"08" for the interim reconciliation, "02" for the annual one and for a leaver.</summary>
    public string Period { get; set; } = string.Empty;

    /// <summary>Code 3170.</summary>
    public DateTime From { get; set; }

    /// <summary>Code 3180.</summary>
    public DateTime To { get; set; }

    /// <summary>Code 3200.</summary>
    public decimal PeriodsInYear { get; set; }

    /// <summary>Code 3210, a fraction for a part period.</summary>
    public decimal PeriodsWorked { get; set; }

    public string EmployeeId { get; set; } = string.Empty;

    /// <summary>Code 3160.</summary>
    public string? EmployeeNumber { get; set; }

    /// <summary>Code 3030.</summary>
    public string Surname { get; set; } = string.Empty;

    /// <summary>Code 3040.</summary>
    public string FirstNames { get; set; } = string.Empty;

    /// <summary>Code 3050.</summary>
    public string Initials { get; set; } = string.Empty;

    /// <summary>Code 3060.</summary>
    public string? IdNumber { get; set; }

    /// <summary>Code 3070.</summary>
    public string? PassportNumber { get; set; }

    /// <summary>Code 3075, the three-letter code.</summary>
    public string? PassportCountry { get; set; }

    /// <summary>Code 3066 with 3065 type 3, an asylum seeker permit.</summary>
    public string? PermitNumber { get; set; }

    /// <summary>Code 3080.</summary>
    public DateTime? DateOfBirth { get; set; }

    /// <summary>Code 3100.</summary>
    public string? IncomeTaxNumber { get; set; }

    /// <summary>Code 3263, normally the employer's own industry code.</summary>
    public string? Sic7Code { get; set; }

    /// <summary>Code 3125.</summary>
    public string? Email { get; set; }

    /// <summary>Code 3136.</summary>
    public string? WorkNumber { get; set; }

    /// <summary>Code 3138.</summary>
    public string? CellNumber { get; set; }

    /// <summary>Codes 3144 to 3151, where the employee works.</summary>
    public ZaAddress WorkAddress { get; set; } = new();

    /// <summary>Codes 3211 to 3285.</summary>
    public ZaAddress Residential { get; set; } = new();

    /// <summary>Code 3288, which is this value plus one.</summary>
    public ZaPostalKind PostalKind { get; set; }

    public ZaPostalAddress? Postal { get; set; }

    /// <summary>Code 3240.</summary>
    public ZaBankAccountType BankAccountType { get; set; }

    /// <summary>Code 3241.</summary>
    public string? BankAccountNumber { get; set; }

    /// <summary>Code 3242.</summary>
    public string? BranchCode { get; set; }

    /// <summary>Code 3243.</summary>
    public string? BankName { get; set; }

    /// <summary>Code 3245.</summary>
    public string? AccountHolder { get; set; }

    /// <summary>Code 3246.</summary>
    public ZaHolderRelationship HolderRelationship { get; set; } = ZaHolderRelationship.Own;

    /// <summary>Income codes in ascending order, in whole rand except the codes SARS keeps cents for.</summary>
    public List<ZaCertificateAmount> Income { get; set; } = [];

    /// <summary>Code 3696.</summary>
    public decimal GrossNonTaxable { get; set; }

    /// <summary>Code 3699.</summary>
    public decimal GrossTaxable { get; set; }

    /// <summary>Deduction and employer contribution codes in ascending order.</summary>
    public List<ZaCertificateAmount> Deductions { get; set; } = [];

    /// <summary>Code 4497.</summary>
    public decimal TotalDeductions { get; set; }

    /// <summary>Code 4102.</summary>
    public decimal Paye { get; set; }

    /// <summary>Code 4115, tax on severance benefits from SARS's directive.</summary>
    public decimal Severance { get; set; }

    /// <summary>Code 4116.</summary>
    public decimal MedicalCredit { get; set; }

    /// <summary>Code 4120.</summary>
    public decimal AdditionalMedicalCredit { get; set; }

    /// <summary>Code 4141, the employee's and the employer's UIF together.</summary>
    public decimal Uif { get; set; }

    /// <summary>Code 4142.</summary>
    public decimal Sdl { get; set; }

    /// <summary>Code 4149.</summary>
    public decimal TotalTax { get; set; }

    /// <summary>Code 4150, the IT3(a) reason, such as "02" for pay below the tax threshold.</summary>
    public string? ReasonNoTax { get; set; }

    /// <summary>Code 3230, at most five.</summary>
    public List<ZaCertificateDirective> Directives { get; set; } = [];

    /// <summary>Code 3026: null when the employer can't claim the incentive, so the field is left out.</summary>
    public bool? EtiIndicator { get; set; }

    /// <summary>Code 3190.</summary>
    public DateTime? EtiFrom { get; set; }

    /// <summary>The ETI block, one entry for every month of the reconciliation.</summary>
    public List<ZaEtiCertificateMonth> EtiMonths { get; set; } = [];

    /// <summary>Code 3220.</summary>
    public bool FixedRate { get; set; }

    /// <summary>Code 3195, a voluntary over-deduction.</summary>
    public bool Voluntary { get; set; }

    /// <summary>Code 4118, the sum of the months' ETI.</summary>
    public decimal EtiTotal => EtiMonths.Sum(m => m.Eti);
}

/// <summary>One code and its amount on a certificate.</summary>
public sealed record ZaCertificateAmount(string Code, decimal Amount);

/// <summary>A SARS tax directive the certificate names under code 3230; a lump sum directive also gives its issue date (3231), income source code (3232) and amount (3233).</summary>
/// <param name="SourceCode">The lump sum's income code, such as 3901 for severance; null for a fixed-rate tax directive.</param>
public sealed record ZaCertificateDirective(string Number, DateTime? IssuedOn = null, string? SourceCode = null, decimal Amount = 0m);

/// <summary>One month of a certificate's ETI block: 7006 month ("03" for March to "02" for February), 7005 cycle, 7007 hours, 7002 remuneration, 7003 minimum wage, 7008 wage paid and 7004 ETI.</summary>
public sealed record ZaEtiCertificateMonth(string Month, int Cycle, decimal Hours, decimal Remuneration, decimal MinimumWage, decimal WagePaid, decimal Eti)
{
    /// <summary>The most ETI hours code 7007 reports.</summary>
    public const decimal MostHours = 160m;

    private readonly decimal _hours = Math.Min(Hours, MostHours);

    public decimal Hours { get => _hours; init => _hours = Math.Min(value, MostHours); }
}
