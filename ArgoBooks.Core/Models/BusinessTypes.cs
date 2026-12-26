using ArgoBooks.Core.Data;

namespace ArgoBooks.Core.Models;

/// <summary>The business types each country offers, as the stored values on <see cref="CompanyInfo.BusinessType"/>.</summary>
public static class BusinessTypes
{
    private static readonly string[] Canada =
    [
        CompanyInfo.SoleProprietorship, CompanyInfo.Partnership, CompanyInfo.Corporation,
        CompanyInfo.CoOperative, CompanyInfo.NonProfit, CompanyInfo.OtherBusinessType
    ];

    private static readonly string[] UnitedStates =
    [
        CompanyInfo.SoleProprietorship, CompanyInfo.Partnership, CompanyInfo.Llc, CompanyInfo.SCorporation,
        CompanyInfo.CCorporation, CompanyInfo.NonProfit, CompanyInfo.OtherBusinessType
    ];

    private static readonly string[] UnitedKingdom =
    [
        CompanyInfo.SoleProprietorship, CompanyInfo.Partnership, CompanyInfo.LimitedCompany,
        CompanyInfo.Llp, CompanyInfo.Charity, CompanyInfo.OtherBusinessType
    ];

    private static readonly string[] Elsewhere =
    [
        CompanyInfo.SoleProprietorship, CompanyInfo.Partnership, CompanyInfo.Corporation,
        CompanyInfo.NonProfit, CompanyInfo.OtherBusinessType
    ];

    /// <summary>The types the country offers, in the order they are listed.</summary>
    public static IReadOnlyList<string> For(string? country) => Countries.Find(country)?.Code switch
    {
        "CA" => Canada,
        "US" => UnitedStates,
        "GB" => UnitedKingdom,
        _ => Elsewhere
    };

    /// <summary>The country's types, then any of the given saved types it doesn't offer, so a company never loses the type it was saved with.</summary>
    public static IReadOnlyList<string> OptionsFor(string? country, params string?[] saved)
    {
        var options = For(country).ToList();
        foreach (var type in saved)
        {
            if (!string.IsNullOrWhiteSpace(type) && !options.Contains(type, StringComparer.Ordinal))
                options.Add(type);
        }
        return options;
    }

    public static bool IsUnitedKingdom(string? country) => Countries.Find(country)?.Code == "GB";

    /// <summary>Whether a saved type is this one, ignoring case as the sales tax due dates do.</summary>
    public static bool Is(string? saved, string type) => string.Equals(saved?.Trim(), type, StringComparison.OrdinalIgnoreCase);
}
