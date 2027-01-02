using ArgoBooks.Core.Data;

namespace ArgoBooks.Core.Services.Gulf;

/// <summary>Whether UAE e-invoicing through an accredited service provider is switched on.</summary>
public static class UaeRelease
{
    /// <summary>Stays off until a real business has sent an invoice through its own provider account.</summary>
    public static bool Ready { get; internal set; }

    /// <summary>Whether the app shows UAE e-invoicing to this company.</summary>
    public static bool IsOn(CompanyData? data) => Ready && Is(data?.Settings.Company.Country);

    public static bool Is(string? country) => Countries.Find(country)?.Code == "AE";
}
