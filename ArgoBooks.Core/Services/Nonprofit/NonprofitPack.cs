using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;

namespace ArgoBooks.Core.Services.Nonprofit;

/// <summary>Whether the nonprofit pages are shown yet; they stay hidden until the pack is released.</summary>
public static class NonprofitRelease
{
    public static bool Ready { get; internal set; }
}

/// <summary>Decides whether a company gets the nonprofit pages; <see cref="NonprofitCountries"/> decides which country's rules they follow.</summary>
public static class NonprofitPack
{
    /// <summary>Today's date for the nonprofit pages, replaceable so sample screens can show a fixed day.</summary>
    internal static Func<DateTime> Clock { get; set; } = () => DateTime.Today;

    public static DateTime Today => Clock();

    public static bool IsNonprofit(string? businessType) =>
        BusinessTypes.Is(businessType, CompanyInfo.NonProfit) || BusinessTypes.Is(businessType, CompanyInfo.Charity);

    public static bool IsOn(CompanySettings? settings) =>
        NonprofitRelease.Ready && settings != null && IsNonprofit(settings.Company.BusinessType);
}
