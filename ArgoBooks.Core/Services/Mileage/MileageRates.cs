using ArgoBooks.Core.Models.Mileage;

namespace ArgoBooks.Core.Services.Mileage;

/// <summary>The business mileage rates: the IRS rate in US dollars per mile, CRA's allowance in Canadian dollars per kilometre, and the rates other tax authorities publish.</summary>
public static class MileageRates
{
    private static bool _updateChecked;

    public static MileageRateService Rates { get; } = new();

    /// <summary>Checks the website for newer rates once per run of the app, in the background.</summary>
    public static void CheckForUpdateOnce()
    {
        if (_updateChecked)
            return;
        _updateChecked = true;
        _ = new MileageRateUpdateService(Rates).TryUpdateAsync();
    }

    // Each rate covers a period rather than a year because the IRS can change it partway through one, as Announcement 2026-11 does from 1 July 2026.
    /// <summary>The rate for a trip on that day, or null when Argo Books has no rate for it.</summary>
    public static decimal? RateOn(DateTime date) => Rates.Current?.UsRateOn(date);

    /// <summary>CRA's rates for a trip on that day, or null when Argo Books has no rate for it.</summary>
    public static CanadaMileageRate? CanadaRateOn(DateTime date) => Rates.Current?.CanadaRateOn(date);

    /// <summary>The rates the country's tax authority publishes, or null when Argo Books has none and the company types its own.</summary>
    public static CountryMileageRates? CountryRates(string? country) => Rates.Current?.CountryRates(country);

    /// <summary>The rates by car size and yearly distance, as Ireland and France publish, or null when the country has none.</summary>
    public static BandedMileageRates? BandedRates(string? country) => Rates.Current?.BandedRates(country);

    /// <summary>Whether the country's tax authority publishes a rate Argo Books has, so the company doesn't type its own.</summary>
    public static bool HasPublishedRate(string? country) => CountryRates(country) != null || BandedRates(country) != null;
}
