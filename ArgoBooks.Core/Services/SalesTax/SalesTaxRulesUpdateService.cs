using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Shared.Telemetry;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>Fetches a country's sales tax rules from the Argo Books server, so a rate change is a file upload rather than an app release.</summary>
public class SalesTaxRulesUpdateService
{
    private static readonly string UrlTemplate = ApiConfig.BaseUrl + "/resources/downloads/sales-tax/{0}.json.gz";

    private static readonly HashSet<string> Running = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Makes the updater each check uses; a test gives one with a fake server.</summary>
    internal static Func<SalesTaxRulesUpdateService> Updater { get; set; } = () => new SalesTaxRulesUpdateService(SalesTaxRulesService.Shared);

    /// <summary>The most recent check, so a test can wait for it.</summary>
    internal static Task LastCheck { get; private set; } = Task.CompletedTask;

    private readonly SalesTaxRulesService _rules;
    private readonly HttpClient _http;

    public SalesTaxRulesUpdateService(SalesTaxRulesService rules, HttpMessageHandler? handler = null)
    {
        _rules = rules ?? throw new ArgumentNullException(nameof(rules));
        _http = handler == null
            ? new HttpClient { Timeout = TimeSpan.FromSeconds(30) }
            : new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
    }

    /// <summary>Checks the server in the background for the company's country, each registration's country and their blocs, skipping any still being checked.</summary>
    public static void CheckForUpdates(CompanyData data, IErrorLogger? errorLogger = null)
    {
        List<string> codes = new[] { Countries.Find(data.Settings.Company.Country)?.Code }
            .Concat(SalesTaxRegistrations.Of(data).Select(r => r.Country))
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c!.Trim().ToUpperInvariant())
            .Distinct()
            .Where(Start)
            .ToList();
        if (codes.Count == 0)
        {
            return;
        }

        SalesTaxRulesUpdateService updater = Updater();
        // Reading the rules checks every cached file, so it runs off the caller's thread, which is usually the screen's.
        LastCheck = Task.Run(async () =>
        {
            var blocs = new List<string>();
            foreach (string code in codes)
            {
                await updater.CheckAsync(code, errorLogger).ConfigureAwait(false);
                // The bloc is read from the country's file, so it is checked after that file may have changed.
                if (updater.BlocOf(code, errorLogger) is { } bloc && !blocs.Contains(bloc) && Start(bloc))
                {
                    blocs.Add(bloc);
                }
            }

            foreach (string bloc in blocs)
            {
                await updater.CheckAsync(bloc, errorLogger).ConfigureAwait(false);
            }
        });
    }

    private async Task CheckAsync(string code, IErrorLogger? errorLogger)
    {
        try
        {
            await TryUpdateAsync(code).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // A file that can't be read counts as no update, and the copy already held stays in use.
            errorLogger?.LogError(ex, ErrorCategory.Parsing, $"Checking the sales tax rules for {code}");
        }
        finally
        {
            Finish(code);
        }
    }

    private string? BlocOf(string code, IErrorLogger? errorLogger)
    {
        try
        {
            return _rules.For(code)?.MemberOf;
        }
        catch (Exception ex)
        {
            errorLogger?.LogError(ex, ErrorCategory.Parsing, $"Reading the sales tax rules for {code}");
            return null;
        }
    }

    /// <returns>True only when the cache now holds this country's file because of this call.</returns>
    public async Task<bool> TryUpdateAsync(string countryCode, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(countryCode))
        {
            return false;
        }

        string code = countryCode.Trim().ToUpperInvariant();
        byte[] bytes;

        try
        {
            using HttpResponseMessage response = await _http.GetAsync(string.Format(UrlTemplate, code), cancellationToken);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                await Task.Run(() => ForgetDropped(code), cancellationToken).ConfigureAwait(false);
                return false;
            }

            if (!response.IsSuccessStatusCode)
            {
                return false;
            }

            bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        }
        catch (Exception)
        {
            // Offline, timed out or cancelled counts as no update, and the copy already held stays in use.
            return false;
        }

        return await Task.Run(() => Accept(code, bytes)).ConfigureAwait(false);
    }

    // A country taken off the server and out of the app has been dropped, so a copy downloaded before then stops being used.
    private void ForgetDropped(string code)
    {
        if (_rules.HasBuiltIn(code))
        {
            return;
        }

        string cached = Path.Combine(_rules.CacheDirectory, code + ".json.gz");
        try
        {
            if (!File.Exists(cached))
            {
                return;
            }

            File.Delete(cached);
        }
        catch (Exception)
        {
            // A file that can't be removed now is tried again at the next check.
            return;
        }

        _rules.Invalidate();
    }

    private static bool Start(string code)
    {
        lock (Running)
        {
            return Running.Add(code);
        }
    }

    private static void Finish(string code)
    {
        lock (Running)
        {
            Running.Remove(code);
        }
    }

    private bool Accept(string code, byte[] bytes)
    {
        SalesTaxRules? rules;
        using (var stream = new MemoryStream(bytes))
        {
            rules = SalesTaxRulesFile.Read(stream);
        }

        // A server answering with one country's file under every name would otherwise overwrite another country.
        if (rules == null || !string.Equals(rules.Country, code, StringComparison.Ordinal))
        {
            return false;
        }

        // Most checks find the revision already held, so that is settled before the slower validation.
        if (_rules.Held(code) is { } held && rules.Revision <= held.Revision)
        {
            return false;
        }

        if (SalesTaxRulesValidator.Validate(rules, _rules.ExtraCountries).Count > 0)
        {
            return false;
        }

        return Write(code, bytes);
    }

    // A temporary file and a move, because the loader would read a half-written file as corrupt.
    private bool Write(string code, byte[] bytes)
    {
        try
        {
            Directory.CreateDirectory(_rules.CacheDirectory);

            string destination = Path.Combine(_rules.CacheDirectory, code + ".json.gz");
            string temporary = destination + ".tmp";

            File.WriteAllBytes(temporary, bytes);
            File.Move(temporary, destination, overwrite: true);

            _rules.Accepted(destination);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
