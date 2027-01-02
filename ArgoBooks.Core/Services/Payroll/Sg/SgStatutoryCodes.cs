namespace ArgoBooks.Core.Services.Payroll.Sg;

/// <summary>The codes on a Singapore pay run line's statutory amounts, which reports, payments and the CPF submission find their amounts by.</summary>
public static class SgStatutoryCodes
{
    /// <summary>CPF for the month, the employee's and the employer's shares.</summary>
    public const string Cpf = "cpf";

    public const string Cdac = "cdac";

    public const string Ecf = "ecf";

    public const string Mbmf = "mbmf";

    public const string Sinda = "sinda";

    /// <summary>The Community Chest donation of an employee who signed up, taken from pay.</summary>
    public const string CommunityChest = "community-chest";

    /// <summary>The Skills Development Levy, paid by the employer only.</summary>
    public const string Sdl = "sdl";

    /// <summary>A negative employer amount on the run's first line, so the month's SDL adds up to the total rounded down to the dollar.</summary>
    public const string SdlRounding = "sdl-rounding";

    /// <summary>CPF still owed on earlier months once the year's AW ceiling is worked out again, paid with this month's CPF.</summary>
    public const string CpfAwTopUp = "cpf-aw-topup";

    /// <summary>The payment code the CPF submission lists the amount under; null for a code it doesn't carry.</summary>
    public static string? PaymentCode(string code) => code switch
    {
        Cpf or CpfAwTopUp => "01",
        Mbmf => "02",
        Sinda => "03",
        Cdac => "04",
        Ecf => "05",
        CommunityChest => "10",
        Sdl or SdlRounding => "11",
        _ => null,
    };
}
