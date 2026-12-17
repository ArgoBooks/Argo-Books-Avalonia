namespace ArgoBooks.Core.Services.Payroll.Us;

/// <summary>Holds sample figures for the preview screens; a later plan replaces it with the real rate files.</summary>
public class SampleUsLocalAreas : IUsLocalAreaSource
{
    private static readonly string[] LocalTaxStates =
        ["PA", "OH", "KY", "NY", "MI", "IN", "MD", "MO", "OR", "CO", "AL", "DE", "WV"];

    private static readonly (UsLocalArea Area, string[] Zips)[] Entries =
    [
        (Area("PA-510101", "PA", "Philadelphia", "City", 0.0375m, 0.0344m, "PA-PHILA", "Philadelphia Department of Revenue"), ["19103", "19104"]),
        (Area("PA-700102", "PA", "Pittsburgh (Pittsburgh SD)", "Municipality and school district", 0.03m, 0.01m, "PA-JORDAN", "Jordan Tax Service"), ["15213"]),
        (Area("PA-461201", "PA", "Lower Merion Twp (Lower Merion SD)", "Municipality and school district", 0.01m, 0.01m, "PA-KEYSTONE", "Keystone Collections Group"), ["19003", "19004"]),
        (Area("PA-461202", "PA", "Narberth Boro (Lower Merion SD)", "Municipality and school district", 0.01m, 0.01m, "PA-KEYSTONE", "Keystone Collections Group"), ["19072", "19004"]),
        (Area("OH-18000", "OH", "Columbus", "City", 0.025m, 0.025m, "OH-COLUMBUS", "Columbus Income Tax Division"), ["43215", "43017"]),
        (Area("OH-22694", "OH", "Dublin", "City", 0.02m, 0.02m, "OH-RITA", "Regional Income Tax Agency"), ["43017"]),
        (Area("OH-SD-2502", "OH", "Dublin City SD", "School district", 0.0075m, 0m, "OH-SD", "Ohio Department of Taxation"), ["43017"]),
        (Area("KY-LOU", "KY", "Louisville Metro", "County", 0.022m, 0.0145m, "KY-LOU", "Louisville Metro Revenue Commission"), ["40202"]),
        (Area("NY-NYC", "NY", "New York City", "City", 0.03876m, 0m, "NY-NYC", "New York State Department of Taxation and Finance"), ["10001", "11201"]),
    ];

    public IReadOnlyList<UsLocalArea> ForZip(string zip)
    {
        var key = (zip ?? string.Empty).Trim();
        if (key.Length > 5)
            key = key[..5];
        return Entries.Where(e => e.Zips.Contains(key)).Select(e => e.Area).ToList();
    }

    public UsLocalArea? Find(string id) =>
        Entries.Select(e => e.Area).FirstOrDefault(a => a.Id == id);

    public bool StateHasLocalTax(string state) =>
        LocalTaxStates.Contains(state, StringComparer.OrdinalIgnoreCase);

    private static UsLocalArea Area(string id, string state, string name, string kind, decimal resident,
        decimal nonresident, string collectorId, string collectorName) =>
        new(id, state, name, kind, resident, nonresident, collectorId, collectorName);
}
