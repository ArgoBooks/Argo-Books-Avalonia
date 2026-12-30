namespace ArgoBooks.Core.Services.Payroll.Sg;

/// <summary>The ids of the bodies Singapore statutory amounts are paid to, as the pay run lines' agency ids hold them.</summary>
public static class SgAgencies
{
    /// <summary>CPF Board, which collects CPF, SDL, Community Chest and the funds of employees with an S or T NRIC.</summary>
    public const string Cpf = "cpf";

    /// <summary>MUIS, paid MBMF directly for an employee without an S or T NRIC.</summary>
    public const string Muis = "muis";

    /// <summary>SINDA, paid directly for an Employment Pass holder.</summary>
    public const string Sinda = "sinda";

    /// <summary>The Skills and Workforce Development Agency, paid SDL by PayNow in a month when nobody has CPF.</summary>
    public const string Swda = "swda";

    /// <summary>The body's name as its payments and reports show it; an unknown id is shown as it is.</summary>
    public static string Name(string id) => id switch
    {
        Cpf => "CPF Board",
        Muis => "MUIS",
        Sinda => "SINDA",
        Swda => "Skills and Workforce Development Agency",
        _ => id,
    };
}
