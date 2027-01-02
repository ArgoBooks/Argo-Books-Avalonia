namespace ArgoBooks.Core.Models.Payroll.India;

/// <summary>What salary TDS takes into account for one tax year besides this employer's pay runs: declared deductions, earlier employers' pay and pay made before Argo Books.</summary>
public class IndiaTaxYearDetails
{
    /// <summary>The tax year, such as 2026-27.</summary>
    [JsonPropertyName("taxYear")]
    public string TaxYear { get; set; } = string.Empty;

    [JsonPropertyName("declarations")]
    public IndiaTaxDeclarations Declarations { get; set; } = new();

    [JsonPropertyName("earlierEmployers")]
    public IndiaEarlierEmployers EarlierEmployers { get; set; } = new();

    /// <summary>One row per month this employer paid before running payroll in Argo Books.</summary>
    [JsonPropertyName("paidBeforeArgo")]
    public List<IndiaEarlierMonth> PaidBeforeArgo { get; set; } = [];
}

/// <summary>The deductions an employee declares for the old regime, each with whether its proof has come in.</summary>
public class IndiaTaxDeclarations
{
    /// <summary>Rent paid each month for the home they live in, which the HRA exemption is worked out from.</summary>
    [JsonPropertyName("rentPerMonth")]
    public IndiaTaxDeclaration RentPerMonth { get; set; } = new();

    /// <summary>PPF, life insurance, ELSS, home-loan principal and the like (section 123), on top of the PF taken from pay.</summary>
    [JsonPropertyName("savings")]
    public IndiaTaxDeclaration Savings { get; set; } = new();

    /// <summary>Health insurance for the employee, their spouse and children (section 126).</summary>
    [JsonPropertyName("healthInsurance")]
    public IndiaTaxDeclaration HealthInsurance { get; set; } = new();

    [JsonPropertyName("parentsHealthInsurance")]
    public IndiaTaxDeclaration ParentsHealthInsurance { get; set; } = new();

    /// <summary>A parent covered is a senior citizen, which raises the limit for parents' health insurance.</summary>
    [JsonPropertyName("parentsAreSenior")]
    public bool ParentsAreSenior { get; set; }

    /// <summary>Interest for the year on a loan for the home they live in.</summary>
    [JsonPropertyName("homeLoanInterest")]
    public IndiaTaxDeclaration HomeLoanInterest { get; set; } = new();

    /// <summary>Their own NPS contributions for the year (section 124(3)).</summary>
    [JsonPropertyName("ownPension")]
    public IndiaTaxDeclaration OwnPension { get; set; } = new();
}

/// <summary>An amount declared for the year and whether the proof has been received.</summary>
public class IndiaTaxDeclaration
{
    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    [JsonPropertyName("proofReceived")]
    public bool ProofReceived { get; set; }
}

/// <summary>What earlier employers paid and took this tax year, and other income the employee asked to be included, from their Form 122.</summary>
public class IndiaEarlierEmployers
{
    /// <summary>Taxable salary after the earlier employers' exemptions.</summary>
    [JsonPropertyName("salary")]
    public decimal Salary { get; set; }

    [JsonPropertyName("tds")]
    public decimal Tds { get; set; }

    [JsonPropertyName("providentFund")]
    public decimal ProvidentFund { get; set; }

    [JsonPropertyName("professionalTax")]
    public decimal ProfessionalTax { get; set; }

    /// <summary>Income from other sources the employee wants taxed through salary, so they owe nothing at the year's end.</summary>
    [JsonPropertyName("otherIncome")]
    public decimal OtherIncome { get; set; }
}

/// <summary>One month this employer paid before running payroll in Argo Books.</summary>
public class IndiaEarlierMonth
{
    /// <summary>Any day in the month paid.</summary>
    [JsonPropertyName("month")]
    public DateTime Month { get; set; }

    [JsonPropertyName("gross")]
    public decimal Gross { get; set; }

    /// <summary>The house rent allowance in the gross, which the old regime's rent exemption is worked out on.</summary>
    [JsonPropertyName("houseRentAllowance")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal HouseRentAllowance { get; set; }

    /// <summary>The basic pay and dearness allowance in the gross, which the rent exemption is measured against.</summary>
    [JsonPropertyName("basicPay")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal BasicPay { get; set; }

    [JsonPropertyName("providentFund")]
    public decimal ProvidentFund { get; set; }

    [JsonPropertyName("esi")]
    public decimal Esi { get; set; }

    [JsonPropertyName("professionalTax")]
    public decimal ProfessionalTax { get; set; }

    [JsonPropertyName("labourWelfareFund")]
    public decimal LabourWelfareFund { get; set; }

    [JsonPropertyName("tds")]
    public decimal Tds { get; set; }
}
