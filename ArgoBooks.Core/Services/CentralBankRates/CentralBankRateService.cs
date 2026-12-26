using System.Globalization;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services.InvoiceTemplates;

namespace ArgoBooks.Core.Services.CentralBankRates;

/// <summary>
/// Fetches and keeps the central bank rate a country's tax law converts an invoice's tax with,
/// such as Poland's NBP average rate, and says which bank each tax agency's law names.
/// </summary>
public sealed class CentralBankRateService
{
    private const string CacheFileName = "central_bank_rates.json";

    /// <summary>How long a rate that may still change, or a fetch that found nothing, is kept before the bank is asked again.</summary>
    internal static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(10);

    private static readonly ICentralBankFeed Ecb = new EcbFeed();
    private static readonly ICentralBankFeed Nbp = new NbpFeed();
    private static readonly ICentralBankFeed Cnb = new CnbFeed();
    private static readonly ICentralBankFeed Mnb = new MnbFeed();
    private static readonly ICentralBankFeed Cbuae = new PeggedFeed("CBUAE", "AED", 3.6725m);
    private static readonly ICentralBankFeed Sama = new PeggedFeed("SAMA", "SAR", 3.75m);

    /// <summary>The shared instance the app sets up at launch; null where nothing has, so rendering falls back to the app's own rates.</summary>
    public static CentralBankRateService? Instance { get; set; }

    private readonly IPlatformService? _platform;
    private readonly HttpClient _http;
    private readonly IErrorLogger? _errorLogger;
    private readonly Func<string, ICentralBankFeed?> _feedFor;
    private readonly Func<DateTime> _utcNow;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, CentralBankRate> _final = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (CentralBankRate? Rate, DateTime At)> _recent = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _saveLock = new(1, 1);

    public CentralBankRateService(IPlatformService? platform, HttpClient http, IErrorLogger? errorLogger = null,
        Func<string, ICentralBankFeed?>? feedFor = null, Func<DateTime>? utcNow = null)
    {
        _platform = platform;
        _http = http;
        _errorLogger = errorLogger;
        _feedFor = feedFor ?? FeedFor;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    /// <summary>
    /// The bank whose rate the agency's law converts foreign-currency tax with, or null when the law
    /// names none the app can read, as in the UK, where any published rate or HMRC's own will do.
    /// </summary>
    public static ICentralBankFeed? FeedFor(string agencyId) => agencyId switch
    {
        // Art. 31a ustawy o VAT: the NBP average rate of the last working day before the tax point.
        "pl-ksa" => Nbp,
        // § 38 zákona o DPH: the CNB rate valid on the day the tax becomes due.
        "cz-fs" => Cnb,
        // Áfa tv. § 80: the MNB official rate on the day of supply.
        "hu-nav" => Mnb,
        // Romania's Cod fiscal art. 290 allows the ECB rate beside the BNR's, and the BNR's feed turns automated requests away.
        "ro-anaf" => Ecb,
        "sk-fs" or "hr-pu" or "lt-vmi" or "se-skv" => Ecb,
        "ae-fta" => Cbuae,
        "sa-zatca" => Sama,
        _ => null
    };

    // East of Greenwich the seller's day starts before UTC's, so a day is only in the future once it is past tomorrow in UTC.
    private bool IsFuture(HomeCurrencyRate need) => need.Date.Date > _utcNow().Date.AddDays(1);

    private static string Key(ICentralBankFeed feed, HomeCurrencyRate need) =>
        string.Create(CultureInfo.InvariantCulture, $"{feed.Bank}|{need.Date:yyyy-MM-dd}|{need.From.ToUpperInvariant()}|{need.To.ToUpperInvariant()}");

    /// <summary>The bank's rate for the exchange, when it has been fetched; never waits on the network.</summary>
    public CentralBankRate? TryGet(HomeCurrencyRate need)
    {
        if (_feedFor(need.AgencyId) is not { } feed)
            return null;

        var key = Key(feed, need);
        lock (_lock)
        {
            if (_final.TryGetValue(key, out var rate))
                return rate;
            return _recent.TryGetValue(key, out var recent) && _utcNow() - recent.At < RetryAfter ? recent.Rate : null;
        }
    }

    /// <summary>True when nothing more is to be had from the bank for now: its law names none, the rate is here, or the bank was just asked and had none.</summary>
    public bool IsSettled(HomeCurrencyRate need)
    {
        if (_feedFor(need.AgencyId) is not { } feed || IsFuture(need))
            return true;

        var key = Key(feed, need);
        lock (_lock)
            return _final.ContainsKey(key) || _recent.TryGetValue(key, out var recent) && _utcNow() - recent.At < RetryAfter;
    }

    /// <summary>Fetches the bank's rate for the exchange: the last one it published on or before the day the law names. Null when the bank has none or can't be reached.</summary>
    public async Task<CentralBankRate?> FetchAsync(HomeCurrencyRate need, CancellationToken cancellationToken = default)
    {
        if (_feedFor(need.AgencyId) is not { } feed || IsFuture(need))
            return null;
        if (IsSettled(need))
            return TryGet(need);

        var key = Key(feed, need);
        CentralBankRate? found = null;
        var final = false;
        try
        {
            var day = need.Date.Date;
            var publications = await feed.FetchAsync(_http, day.AddDays(-feed.LookBackDays), day, [need.From, need.To], cancellationToken);
            if (Pick(feed, publications, need) is { } pick)
            {
                found = pick;
                // A bank publishes a day's rate during that day, so an earlier one stands in for it only until then; two days covers every time zone.
                final = pick.PublishedOn.Date == day || day < _utcNow().Date.AddDays(-1);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or FormatException or JsonException or System.Xml.XmlException or InvalidOperationException or KeyNotFoundException)
        {
            if (cancellationToken.IsCancellationRequested)
                throw;
            _errorLogger?.LogWarning($"Could not fetch the {feed.Bank} rate for {need.From}/{need.To} on {need.Date:yyyy-MM-dd}: {ex.Message}", "CentralBankRateService");
        }

        lock (_lock)
        {
            if (final && found != null)
            {
                _final[key] = found;
                _recent.Remove(key);
            }
            else
            {
                _recent[key] = (found, _utcNow());
            }
        }

        if (final)
            await SaveAsync();
        return found;
    }

    /// <summary>Fetches each rate not yet settled, one after another; true when any arrived.</summary>
    public async Task<bool> FetchAllAsync(IEnumerable<HomeCurrencyRate> needs, CancellationToken cancellationToken = default)
    {
        var arrived = false;
        foreach (var need in needs.Where(n => !IsSettled(n)))
            arrived |= await FetchAsync(need, cancellationToken) != null;
        return arrived;
    }

    /// <summary>The rate from the last publication on or before the day that lists both currencies, crossed through the bank's own currency when neither is it.</summary>
    internal static CentralBankRate? Pick(ICentralBankFeed feed, IEnumerable<CentralBankPublication> publications, HomeCurrencyRate need)
    {
        decimal? PerUnit(CentralBankPublication p, string currency) =>
            string.Equals(currency, feed.Currency, StringComparison.OrdinalIgnoreCase) ? 1m
            : p.PerUnit.TryGetValue(currency, out var value) && value > 0 ? value : null;

        foreach (var publication in publications.Where(p => p.Date.Date <= need.Date.Date).OrderByDescending(p => p.Date))
        {
            if (PerUnit(publication, need.From) is { } from && PerUnit(publication, need.To) is { } to)
                return new CentralBankRate(publication.QuotedPerBankUnit ? to / from : from / to, publication.Date.Date, feed.Bank, publication.Table);
        }

        return null;
    }

    /// <summary>Loads the rates fetched before, which never change once the bank has published them.</summary>
    public async Task LoadAsync()
    {
        if (CachePath() is not { } path || !File.Exists(path))
            return;

        try
        {
            await using var stream = File.OpenRead(path);
            var stored = await JsonSerializer.DeserializeAsync<Dictionary<string, CentralBankRate>>(stream);
            if (stored == null)
                return;
            lock (_lock)
            {
                foreach (var (key, rate) in stored.Where(r => r.Value.Rate > 0))
                    _final[key] = rate;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _errorLogger?.LogWarning($"Failed to load the central bank rates: {ex.Message}", "CentralBankRateService");
        }
    }

    private async Task SaveAsync()
    {
        if (CachePath() is not { } path)
            return;

        await _saveLock.WaitAsync();
        var temp = AtomicFile.TempPathFor(path);
        try
        {
            Dictionary<string, CentralBankRate> snapshot;
            lock (_lock)
                snapshot = new Dictionary<string, CentralBankRate>(_final, StringComparer.Ordinal);

            if (Path.GetDirectoryName(path) is { Length: > 0 } directory)
                _platform!.EnsureDirectoryExists(directory);
            await using (var stream = File.Create(temp))
                await JsonSerializer.SerializeAsync(stream, snapshot);
            await AtomicFile.ReplaceAsync(temp, path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AtomicFile.TryDeleteTemp(temp);
            _errorLogger?.LogWarning($"Failed to save the central bank rates: {ex.Message}", "CentralBankRateService");
        }
        finally
        {
            _saveLock.Release();
        }
    }

    private string? CachePath() =>
        _platform is { SupportsFileSystem: true } platform ? platform.CombinePaths(platform.GetAppDataPath(), CacheFileName) : null;
}
