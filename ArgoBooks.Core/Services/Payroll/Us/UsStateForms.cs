namespace ArgoBooks.Core.Services.Payroll.Us;

/// <summary>What a state's withholding form asks for.</summary>
public record UsStateFormInfo(
    string State,
    bool HasIncomeTax,
    bool UsesFederalW4,
    string FormName,
    IReadOnlyList<string> FilingStatuses,
    bool AsksAllowances);

/// <summary>Holds sample figures for the preview screens; a later plan replaces it with the real state data.</summary>
public static class UsStateForms
{
    private static readonly string[] NoIncomeTax = ["AK", "FL", "NV", "NH", "SD", "TN", "TX", "WA", "WY"];
    private static readonly string[] FederalW4 = ["CO", "NM", "ND", "SC", "UT"];

    public static UsStateFormInfo For(string state)
    {
        var st = (state ?? string.Empty).Trim().ToUpperInvariant();
        if (NoIncomeTax.Contains(st))
            return new UsStateFormInfo(st, false, false, "", [], false);
        if (FederalW4.Contains(st))
            return new UsStateFormInfo(st, true, true, "Federal W-4", [], false);

        return st switch
        {
            "CA" => new UsStateFormInfo(st, true, false, "DE 4", ["Single", "Married", "Head of household"], true),
            "NY" => new UsStateFormInfo(st, true, false, "IT-2104",
                ["Single", "Married", "Married but withhold at higher single rate"], true),
            "IL" => new UsStateFormInfo(st, true, false, "IL-W-4", [], true),
            "OH" => new UsStateFormInfo(st, true, false, "IT 4", [], true),
            "PA" => new UsStateFormInfo(st, true, false, "", [], false),
            _ => new UsStateFormInfo(st, true, false, "state withholding form", ["Single", "Married"], true),
        };
    }
}
