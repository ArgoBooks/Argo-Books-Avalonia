using ArgoBooks.Core.Data;

namespace ArgoBooks.Core.Services.Gulf;

/// <summary>Whether Saudi Arabia's features are switched on: ZATCA's Fatoora e-invoicing and the Salla store sync.</summary>
public static class SaudiRelease
{
    /// <summary>Stays off until a real unit has been onboarded with ZATCA and a real Salla store has synced.</summary>
    public static bool Ready { get; internal set; }

    /// <summary>Whether the app shows Saudi Arabia's features to this company.</summary>
    public static bool IsOn(CompanyData? data) => Ready && Is(data?.Settings.Company.Country);

    /// <summary>Whether a company in this country is Saudi, by name, alias or ISO code.</summary>
    public static bool Is(string? country) => Countries.Find(country)?.Code == "SA";
}
