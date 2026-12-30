namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>The SARS source codes South African payroll writes on IRP5 and IT3(a) certificates, with the English titles the printed certificate shows.</summary>
public static class ZaIrp5Codes
{
    public const string Salary = "3601";
    public const string NonTaxableIncome = "3602";

    /// <summary>Bonuses and leave paid out on leaving.</summary>
    public const string AnnualPayment = "3605";

    public const string Commission = "3606";
    public const string Overtime = "3607";

    public const string TravelAllowance = "3701";

    /// <summary>Kilometre pay up to SARS's rate when the employee also has a travel allowance or is paid above the rate; taxed on assessment, not through PAYE.</summary>
    public const string ReimbursiveTravel = "3702";

    /// <summary>Kilometre pay up to SARS's rate with no travel allowance and nothing paid above the rate, which is never taxed.</summary>
    public const string ReimbursiveTravelNotTaxable = "3703";

    public const string OtherAllowance = "3713";
    public const string NonTaxableAllowance = "3714";

    /// <summary>The part of kilometre pay above SARS's rate, which is taxed in full.</summary>
    public const string ReimbursiveTravelTaxed = "3722";

    /// <summary>General fringe benefits, which is where a low-interest or interest-free loan goes.</summary>
    public const string FringeBenefit = "3801";

    public const string CarBenefit = "3802";
    public const string MedicalBenefit = "3810";
    public const string PensionBenefit = "3817";
    public const string ProvidentBenefit = "3825";
    public const string AnnuityBenefit = "3828";

    /// <summary>The employer's union or bargaining council contribution, a taxable benefit that 4584 repeats on the certificate.</summary>
    public const string CouncilBenefit = "3833";

    public const string Severance = "3901";

    public const string GrossNonTaxable = "3696";
    public const string GrossTaxable = "3699";

    /// <summary>What the employee paid into the fund plus the employer's contribution, which counts as paid by the employee.</summary>
    public const string PensionContributions = "4001";

    public const string ProvidentContributions = "4003";
    public const string MedicalContributions = "4005";
    public const string AnnuityContributions = "4006";
    public const string EmployerPension = "4472";
    public const string EmployerProvident = "4473";
    public const string EmployerMedical = "4474";
    public const string EmployerAnnuity = "4475";
    public const string EmployerCouncil = "4584";
    public const string TotalDeductions = "4497";

    /// <summary>The part of the travel allowance and company car counted as pay for PAYE (80%, or 20% for mostly business use).</summary>
    public const string TaxableAllowancePart = "4582";

    public const string Paye = "4102";
    public const string SeveranceTax = "4115";
    public const string MedicalCredit = "4116";

    /// <summary>The year's Employment Tax Incentive, which goes in the e@syFile file but never on the employee's copy.</summary>
    public const string EtiTotal = "4118";

    public const string AdditionalMedicalCredit = "4120";
    public const string Uif = "4141";
    public const string Sdl = "4142";
    public const string TotalTax = "4149";
    public const string ReasonNoTax = "4150";

    private static readonly HashSet<string> CentsCodes =
        ["4101", "4102", "4115", "4116", "4118", "4120", "4141", "4142", "4149", "6030", "7002", "7003", "7004", "7008"];

    // Codes 3622, 3835 and 3922 are only partly non-taxable, so their split comes from the amount, not the code.
    private static readonly HashSet<string> NonTaxableCodes =
        ["3602", "3703", "3714", "3815", "3821", "3822", "3830", "3832", "3834", "3908"];

    private static readonly Dictionary<string, string> Titles = new()
    {
        [Salary] = "Salary and wages",
        [NonTaxableIncome] = "Non-taxable income",
        [AnnualPayment] = "Annual payment",
        [Commission] = "Commission",
        [Overtime] = "Overtime",
        [TravelAllowance] = "Travel allowance",
        [ReimbursiveTravel] = "Reimbursive travel",
        [ReimbursiveTravelNotTaxable] = "Reimbursive travel",
        [OtherAllowance] = "Other allowances",
        [NonTaxableAllowance] = "Non-taxable allowances",
        [ReimbursiveTravelTaxed] = "Reimbursive travel",
        [FringeBenefit] = "Fringe benefits",
        [CarBenefit] = "Use of a company car",
        [MedicalBenefit] = "Medical aid paid by the employer",
        [PensionBenefit] = "Employer pension fund contributions",
        [ProvidentBenefit] = "Employer provident fund contributions",
        [AnnuityBenefit] = "Employer retirement annuity contributions",
        [CouncilBenefit] = "Employer bargaining council contributions",
        [Severance] = "Severance benefits",
        [GrossNonTaxable] = "Gross non-taxable income",
        [GrossTaxable] = "Gross taxable income",
        [PensionContributions] = "Pension fund contributions",
        [ProvidentContributions] = "Provident fund contributions",
        [MedicalContributions] = "Medical aid contributions",
        [AnnuityContributions] = "Retirement annuity contributions",
        [EmployerPension] = "Employer pension fund contributions",
        [EmployerProvident] = "Employer provident fund contributions",
        [EmployerMedical] = "Employer medical aid contributions",
        [EmployerAnnuity] = "Employer retirement annuity contributions",
        [EmployerCouncil] = "Employer bargaining council contributions",
        [TaxableAllowancePart] = "Taxable part of allowances and car",
        [TotalDeductions] = "Total deductions and contributions",
        [Paye] = "PAYE",
        [SeveranceTax] = "Tax on severance benefits",
        [MedicalCredit] = "Medical tax credit",
        [AdditionalMedicalCredit] = "Additional medical tax credit",
        [Uif] = "UIF",
        [Sdl] = "SDL",
        [TotalTax] = "Total tax, UIF and SDL",
        [ReasonNoTax] = "Reason for no tax",
    };

    /// <summary>Whether the code's amount keeps its cents in the e@syFile file and on the certificate; every other amount is whole rand rounded down.</summary>
    public static bool IsCentsCode(string code) => CentsCodes.Contains(code);

    /// <summary>Whether the income code is added into gross non-taxable income (3696) rather than gross taxable income (3699).</summary>
    public static bool IsNonTaxable(string code) => NonTaxableCodes.Contains(code);

    /// <summary>The English title the printed certificate shows beside the code, or null for a code it never prints.</summary>
    public static string? Title(string code) => Titles.GetValueOrDefault(code);
}
