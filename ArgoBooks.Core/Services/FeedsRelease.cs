using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.Payroll;

namespace ArgoBooks.Core.Services;

/// <summary>Whether the Square, Wise and Qonto connections are switched on, which waits until each has run against a real account.</summary>
public static class FeedsRelease
{
    public static bool Ready { get; internal set; }

    /// <summary>Connect Wise needs a Wise Platform partnership; until Wise signs one, Wise is a statement file import only.</summary>
    public static bool WiseSignInReady { get; internal set; }

    // The countries in Square's developer agreement.
    private static readonly HashSet<string> SquareCountries = ["CAN", "USA", "GBR", "IRL", "FRA", "ESP", "AUS", "JPN"];

    // The countries Qonto opens business accounts in.
    private static readonly HashSet<string> QontoCountries = ["FRA", "DEU", "ITA", "ESP", "AUT", "BEL", "NLD", "PRT"];

    public static bool IsSquareOfferedTo(CompanyData? data) => Ready && InCountries(data, SquareCountries);

    public static bool IsWiseOfferedTo(CompanyData? data) => Ready && data != null;

    public static bool IsQontoOfferedTo(CompanyData? data) => Ready && InCountries(data, QontoCountries);

    private static bool InCountries(CompanyData? data, HashSet<string> countries) =>
        CraFormat.Alpha3Country(data?.Settings.Company.Country) is { } code && countries.Contains(code);
}
