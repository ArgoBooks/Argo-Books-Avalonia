using ArgoBooks.Core.Models.Mileage;

namespace ArgoBooks.Core.Services.Mileage;

/// <summary>
/// Fetches the mileage rates from the website, so a new year's rates reach everyone as a file upload rather than an app release.
/// </summary>
public class MileageRateUpdateService
{
    private static readonly string Url = ApiConfig.BaseUrl + "/resources/downloads/mileage/" + MileageRateService.FileName;

    private readonly MileageRateService _rates;
    private readonly HttpClient _http;

    /// <param name="handler">Given by tests so the refusals can be checked without a server, and left null in the app.</param>
    public MileageRateUpdateService(MileageRateService rates, HttpMessageHandler? handler = null)
    {
        _rates = rates ?? throw new ArgumentNullException(nameof(rates));
        _http = handler == null
            ? new HttpClient { Timeout = TimeSpan.FromSeconds(30) }
            : new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
    }

    /// <summary>
    /// Downloads the rates and keeps them when they parse, pass <see cref="MileageRateValidator"/> and are a newer revision than the ones in use.
    /// </summary>
    /// <returns>True only when this call replaced the rates in use.</returns>
    public async Task<bool> TryUpdateAsync(CancellationToken cancellationToken = default)
    {
        string json;
        try
        {
            using HttpResponseMessage response = await _http.GetAsync(Url, cancellationToken);
            if (!response.IsSuccessStatusCode)
                return false;
            json = await response.Content.ReadAsStringAsync(cancellationToken);
        }
        catch (Exception)
        {
            // Offline, a timeout or a cancelled check all leave the rates in use as they are.
            return false;
        }

        var downloaded = MileageRateService.ParseValid(json);
        var inUse = _rates.Current;
        if (downloaded == null || downloaded.Revision <= (inUse?.Revision ?? 0) || (inUse != null && !Covers(downloaded, inUse)))
            return false;

        try
        {
            Directory.CreateDirectory(_rates.CacheDirectory);
            var destination = Path.Combine(_rates.CacheDirectory, MileageRateService.FileName);
            var temporary = destination + ".tmp";

            // Written aside and moved into place, because a reader that found a half-written file would treat it as corrupt.
            File.WriteAllText(temporary, json);
            File.Move(temporary, destination, overwrite: true);

            _rates.Invalidate();
            return true;
        }
        catch (Exception)
        {
            // A read-only or full disk leaves the built-in rates working.
            return false;
        }
    }

    // A file that leaves any day of an in-use period uncovered would leave the trips on it with no rate.
    private static bool Covers(MileageRateFile downloaded, MileageRateFile inUse) =>
        inUse.Canada.All(p => CoversDays(downloaded.Canada.Select(d => (d.From, d.To)), p.From, p.To))
        && inUse.UnitedStates.All(p => CoversDays(downloaded.UnitedStates.Select(d => (d.From, d.To)), p.From, p.To))
        && (inUse.Countries ?? []).All(c => downloaded.CountryRates(c.Country) is { } other
            && c.Periods.All(p => CoversDays(other.Periods
                .Where(d => d.Fuel == null || string.Equals(d.Fuel, p.Fuel, StringComparison.OrdinalIgnoreCase))
                .Select(d => (d.From, d.To)), p.From, p.To)))
        && (inUse.BandedCountries ?? []).All(c => downloaded.BandedRates(c.Country) is { } other
            && c.Periods.All(p => CoversDays(other.Periods.Select(d => (d.From, d.To)), p.From, p.To)));

    private static bool CoversDays(IEnumerable<(DateTime From, DateTime To)> periods, DateTime from, DateTime to)
    {
        var next = from.Date;
        foreach (var (start, end) in periods.OrderBy(p => p.From))
        {
            if (start.Date <= next && end.Date >= next)
                next = end.Date.AddDays(1);
        }
        return next > to.Date;
    }
}
