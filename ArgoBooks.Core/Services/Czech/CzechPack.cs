using ArgoBooks.Core.Data;

namespace ArgoBooks.Core.Services.Czech;

/// <summary>The switch for the Czech pack, kept so tests can check a Czech company with the pack off.</summary>
public static class CzechPack
{
    public static bool Ready { get; internal set; } = true;

    /// <summary>True when the pack is switched on and the company is in Czechia.</summary>
    public static bool IsOn(CompanyData? data) => IsOn(data?.Settings.Company.Country);

    public static bool IsOn(string? country) => Ready && CzechIds.IsCzechia(country);
}
