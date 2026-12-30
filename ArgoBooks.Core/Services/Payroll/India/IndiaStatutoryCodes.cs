namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>
/// The codes on a pay run line's statutory amounts, and the ids of the bodies they are paid to.
/// Reports, payments and filings find their amounts by these, so the engine must use them exactly.
/// </summary>
public static class IndiaStatutoryCodes
{
    /// <summary>Provident Fund: the employee's 12% and the part of the employer's 12% left after the pension share.</summary>
    public const string ProvidentFund = "pf";

    /// <summary>The employer's share paid into the Employees' Pension Scheme.</summary>
    public const string Pension = "eps";

    /// <summary>The employer's Employees' Deposit Linked Insurance contribution.</summary>
    public const string Edli = "edli";

    /// <summary>The employer's PF administration charge.</summary>
    public const string PfAdmin = "pf-admin";

    public const string Esi = "esi";

    /// <summary>Income tax taken from salary.</summary>
    public const string Tds = "tds";

    public static string ProfessionalTax(string state) => ProfessionalTaxPrefix + state.Trim().ToUpperInvariant();

    public static string LabourWelfareFund(string state) => LabourWelfareFundPrefix + state.Trim().ToUpperInvariant();

    public const string ProfessionalTaxPrefix = "pt:";

    public const string LabourWelfareFundPrefix = "lwf:";

    /// <summary>The Employees' Provident Fund Organisation, which is paid PF, pension, EDLI and the admin charge in one challan.</summary>
    public const string Epfo = "epfo";

    /// <summary>The Employees' State Insurance Corporation.</summary>
    public const string Esic = "esic";

    /// <summary>The Income Tax Department, paid the month's TDS.</summary>
    public const string IncomeTax = "income-tax";

    /// <summary>Professional Tax and the Labour Welfare Fund are paid to each state, under the same id as the line's code.</summary>
    public static string AgencyFor(string code) => code switch
    {
        ProvidentFund or Pension or Edli or PfAdmin => Epfo,
        Esi => Esic,
        Tds => IncomeTax,
        _ => code,
    };
}
