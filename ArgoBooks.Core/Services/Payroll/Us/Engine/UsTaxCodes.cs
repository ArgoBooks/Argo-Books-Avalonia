namespace ArgoBooks.Core.Services.Payroll.Us.Engine;

/// <summary>The codes tax lines are stored and summed under, and the agency ids they are paid to.</summary>
public static class UsTaxCodes
{
    public const string Federal = "federal";
    public const string SocialSecurity = "social-security";
    public const string Medicare = "medicare";
    public const string Futa = "futa";
    public const string IrsAgency = "irs";
    public const string IrsAgencyName = "IRS";

    /// <summary>The state income tax line, which is also its agency id.</summary>
    public static string State(string state) => $"state:{Normalize(state)}";

    /// <summary>The state unemployment line, which is also its agency id.</summary>
    public static string Unemployment(string state) => $"sui:{Normalize(state)}";

    public static string Program(string state, string programCode) => $"program:{Normalize(state)}:{programCode}";

    public static string Local(string areaId) => $"local:{areaId}";

    public static string LocalAgency(string collectorId) => $"local:{collectorId}";

    /// <summary>A two-letter state code in the form every code and lookup uses.</summary>
    public static string Normalize(string? state) => (state ?? string.Empty).Trim().ToUpperInvariant();
}
