using ArgoBooks.Core.Data;

namespace ArgoBooks.Core.Services.Philippines;

/// <summary>The switch for the Philippine CAS pack: BIR books, audit trail and invoice wording for a business registered in the Philippines.</summary>
public static class BirPack
{
    public static bool Ready { get; internal set; }

    public static bool IsOn(CompanyData? data) => Ready && IsPhilippines(data?.Settings.Company.Country);

    public static bool IsPhilippines(string? country) => Countries.Find(country)?.Code == "PH";
}
