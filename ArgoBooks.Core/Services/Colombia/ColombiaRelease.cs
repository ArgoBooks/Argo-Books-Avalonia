using ArgoBooks.Core.Data;

namespace ArgoBooks.Core.Services.Colombia;

/// <summary>Whether Colombia's DIAN invoicing is switched on: the factura electrónica, its notes, the documento soporte, Spanish printing and the DIAN settings.</summary>
public static class ColombiaRelease
{
    /// <summary>Stays off until a document has gone to DIAN through a real business's own Dataico account.</summary>
    public static bool Ready { get; internal set; }

    /// <summary>Whether the app shows Colombia's invoicing to this company.</summary>
    public static bool IsOn(CompanyData? data) => Ready && IsColombian(data?.Settings.Company.Country);

    /// <summary>Whether the app shows Colombia's invoicing for a company in this country.</summary>
    public static bool IsOn(string? country) => Ready && IsColombian(country);

    private static bool IsColombian(string? country) => Countries.Find(country)?.Code == "CO";
}
