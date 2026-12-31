using ArgoBooks.Core.Data;

namespace ArgoBooks.Core.Services.Czech;

/// <summary>The switch for the Czech pack, whose screens stay hidden until its files and figures are built.</summary>
public static class CzechPack
{
    public static bool Ready { get; internal set; }

    /// <summary>True when the pack is switched on and the company is in Czechia.</summary>
    public static bool IsOn(CompanyData? data) => IsOn(data?.Settings.Company.Country);

    public static bool IsOn(string? country) => Ready && CzechIds.IsCzechia(country);
}
