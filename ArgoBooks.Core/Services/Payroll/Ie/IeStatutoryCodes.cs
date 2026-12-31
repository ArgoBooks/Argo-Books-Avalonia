namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>The codes on an Irish pay run line's statutory amounts, which reports, payments and the files for Revenue and NAERSA find their amounts by.</summary>
public static class IeStatutoryCodes
{
    /// <summary>Income tax (PAYE), from the employee only; a refund is a negative amount.</summary>
    public const string IncomeTax = "income-tax";

    /// <summary>The Universal Social Charge, from the employee only.</summary>
    public const string Usc = "usc";

    /// <summary>Local Property Tax the RPN asks the employer to deduct, from the employee only.</summary>
    public const string Lpt = "lpt";

    /// <summary>PRSI, the employee's and the employer's shares.</summary>
    public const string Prsi = "prsi";

    /// <summary>MyFutureFund auto-enrolment contributions, the employee's and the employer's, paid to NAERSA.</summary>
    public const string MyFutureFund = "myfuturefund";

    /// <summary>One pension's contributions through payroll, the employee's and the employer's, paid to its provider; a line has one per pension.</summary>
    public const string Pension = "pension";
}
