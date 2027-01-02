using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;

namespace ArgoBooks.Core.Services.Franchise;

/// <summary>Whether the franchise pages are shown yet; they stay hidden until the pack is released.</summary>
public static class FranchiseRelease
{
    public static bool Ready { get; internal set; }
}

/// <summary>Which side of a franchise system a company is on.</summary>
public enum FranchiseRole
{
    None,

    /// <summary>The franchisor, who makes the template and rolls up every location's reports.</summary>
    HeadOffice,

    /// <summary>A franchisee's company, started from head office's template.</summary>
    Location
}

/// <summary>Decides whether a company gets the franchise pages, and which side's.</summary>
public static class FranchisePack
{
    /// <summary>Today's date for the franchise pages, replaceable so sample screens can show a fixed day.</summary>
    internal static Func<DateTime> Clock { get; set; } = () => DateTime.Today;

    public static DateTime Today => Clock();

    public static FranchiseRole RoleOf(CompanyData? data)
    {
        if (!FranchiseRelease.Ready || data == null)
            return FranchiseRole.None;
        if (data.Settings.Company.Franchise != null)
            return FranchiseRole.Location;
        return data.Franchise is { Off: false } ? FranchiseRole.HeadOffice : FranchiseRole.None;
    }

    public static bool IsOn(CompanyData? data) => RoleOf(data) != FranchiseRole.None;

    /// <summary>The month before <paramref name="date"/>'s, as the first of that month: the month a report is due for.</summary>
    public static DateTime LastMonth(DateTime date) => new DateTime(date.Year, date.Month, 1).AddMonths(-1);
}
