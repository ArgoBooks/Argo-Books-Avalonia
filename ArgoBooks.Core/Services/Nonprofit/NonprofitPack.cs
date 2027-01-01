using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;

namespace ArgoBooks.Core.Services.Nonprofit;

/// <summary>Whether the nonprofit pages are shown yet; they stay hidden until the pack is released.</summary>
public static class NonprofitRelease
{
    public static bool Ready { get; internal set; }
}

/// <summary>The receipt rules and statement a nonprofit follows, by the country it is registered in.</summary>
public enum NonprofitCountry
{
    /// <summary>CRA official donation receipts and the restricted fund method.</summary>
    Canada,

    /// <summary>IRS written acknowledgments and the two classes of net assets.</summary>
    UnitedStates,

    /// <summary>Gift Aid declarations and the Statement of Financial Activities.</summary>
    UnitedKingdom,

    /// <summary>Plain donation receipts with no tax wording, and the Canadian layout of the statement.</summary>
    Other
}

/// <summary>Decides whether a company gets the nonprofit pages, and which country's rules they follow.</summary>
public static class NonprofitPack
{
    /// <summary>Today's date for the nonprofit pages, replaceable so sample screens can show a fixed day.</summary>
    internal static Func<DateTime> Clock { get; set; } = () => DateTime.Today;

    public static DateTime Today => Clock();

    public static bool IsNonprofit(string? businessType) =>
        BusinessTypes.Is(businessType, CompanyInfo.NonProfit) || BusinessTypes.Is(businessType, CompanyInfo.Charity);

    public static bool IsOn(CompanySettings? settings) =>
        NonprofitRelease.Ready && settings != null && IsNonprofit(settings.Company.BusinessType);

    public static NonprofitCountry CountryOf(string? country) => Countries.Find(country)?.Code switch
    {
        "CA" => NonprofitCountry.Canada,
        "US" => NonprofitCountry.UnitedStates,
        "GB" => NonprofitCountry.UnitedKingdom,
        _ => NonprofitCountry.Other
    };
}
