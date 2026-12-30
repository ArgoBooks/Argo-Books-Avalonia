namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>The codes and English names on a South African pay run line's statutory amounts, and the ids of who they are paid to; reports, payments and returns find amounts by these.</summary>
public static class ZaStatutoryCodes
{
    public const string Paye = "paye";
    public const string Uif = "uif";
    public const string Sdl = "sdl";

    /// <summary>The Employment Tax Incentive, a negative employer amount that lowers what SARS is paid.</summary>
    public const string Eti = "eti";

    public const string Pension = "pension";
    public const string Provident = "provident";
    public const string Annuity = "annuity";
    public const string Medical = "medical";
    public const string Union = "union";

    /// <summary>SARS, paid PAYE, UIF and SDL less the ETI in one EMP201 payment.</summary>
    public const string SarsAgency = "sars";
    public const string SarsName = "SARS";

    public const string PayeName = "PAYE";
    public const string UifName = "UIF";
    public const string SdlName = "SDL";
    public const string EtiName = "Employment Tax Incentive";
    public const string PensionName = "Pension fund";
    public const string ProvidentName = "Provident fund";
    public const string AnnuityName = "Retirement annuity";
    public const string MedicalName = "Medical aid";
    public const string UnionName = "Union or council";

    /// <summary>The agency id of a fund from payroll setup, so each fund's contributions are owed and paid on their own.</summary>
    public static string FundAgency(string fundId) => FundAgencyPrefix + fundId;

    public const string FundAgencyPrefix = "fund:";
}
