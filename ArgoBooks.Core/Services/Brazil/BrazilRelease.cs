using ArgoBooks.Core.Data;

namespace ArgoBooks.Core.Services.Brazil;

/// <summary>Whether Brazil's features are switched on: NFS-e Nacional, the Simples Nacional page and DAS estimate, the Domínio export and the DANFSe.</summary>
public static class BrazilRelease
{
    /// <summary>Stays off until an NFS-e has come back from the Sefin Nacional for a real business's certificate.</summary>
    public static bool Ready { get; internal set; }

    /// <summary>Whether the app shows Brazil's features to this company.</summary>
    public static bool IsOn(CompanyData? data) => Ready && BrazilCompany.Is(data);

    /// <summary>Whether the app shows Brazil's features for a company in this country.</summary>
    public static bool IsOn(string? country) => Ready && Countries.Find(country)?.Code == "BR";
}
