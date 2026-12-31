namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>The ids of the bodies Irish statutory amounts are paid to, as the pay run lines' agency ids hold them.</summary>
public static class IeAgencies
{
    /// <summary>Revenue, which collects income tax, USC, PRSI and LPT.</summary>
    public const string Revenue = "revenue";

    /// <summary>The National Automatic Enrolment Retirement Savings Authority, which collects MyFutureFund contributions.</summary>
    public const string Naersa = "naersa";

    /// <summary>What every pension provider's agency id starts with; the employee's pension id follows it.</summary>
    public const string PensionPrefix = "pension:";

    /// <summary>The agency id of the provider of the employee's pension with this id.</summary>
    public static string Pension(string pensionId) => PensionPrefix + pensionId;

    /// <summary>Whether the agency id is a pension provider's.</summary>
    public static bool IsPension(string id) => id.StartsWith(PensionPrefix, StringComparison.Ordinal);

    /// <summary>The body's name as its payments and reports show it; a pension provider's name comes from the pension itself, so an unknown id is shown as it is.</summary>
    public static string Name(string id) => id switch
    {
        Revenue => "Revenue",
        Naersa => "NAERSA",
        _ => id,
    };
}
