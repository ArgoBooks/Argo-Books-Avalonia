using ArgoBooks.Core.Data;

namespace ArgoBooks.Core.Services.Spain;

/// <summary>Whether Spain's features are switched on: VERI*FACTU, IRPF on invoices, Spanish printing, the AEAT Returns page and Norma 43 files.</summary>
public static class SpainRelease
{
    /// <summary>Stays off until a record has gone to the AEAT with a real business's certificate.</summary>
    public static bool Ready { get; internal set; }

    /// <summary>Whether the app shows Spain's features to this company.</summary>
    public static bool IsOn(CompanyData? data) => Ready && SpainCompany.Is(data);

    /// <summary>Whether the app shows Spain's features for a company in this country.</summary>
    public static bool IsOn(string? country) => Ready && SpainCompany.Is(country);
}
