using ArgoBooks.Core.Data;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>The Indian states the business has staff in, which decide the state levies payroll setup shows and where the business owes its own Professional Tax.</summary>
public static class IndiaWorkStates
{
    /// <summary>How many active employees work in each state, by the state's code.</summary>
    public static Dictionary<string, int> Staff(CompanyData? data) =>
        (data?.Employees ?? [])
            .Where(e => !e.IsArchived)
            .Select(e => RegionCodes.Known("India", e.Province) ?? e.Province.Trim().ToUpperInvariant())
            .Where(s => s.Length > 0)
            .GroupBy(s => s, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

    /// <summary>The states where active employees work, in code order, or the company's own state before anyone is added.</summary>
    public static List<string> Of(CompanyData? data)
    {
        var states = Staff(data).Keys.OrderBy(s => s, StringComparer.Ordinal).ToList();
        if (states.Count == 0 && RegionCodes.Known("India", data?.Settings.Company.ProvinceState ?? string.Empty) is { } own)
        {
            states.Add(own);
        }

        return states;
    }
}
