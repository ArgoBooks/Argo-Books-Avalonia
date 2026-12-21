using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>
/// Fetches a country's sales tax rules from the Argo Books server, so a rate change is a file upload rather than an app release.
/// Every refusal leaves what is already on disk untouched.
/// </summary>
public class SalesTaxRulesUpdateService
{
    private static readonly string UrlTemplate = ApiConfig.BaseUrl + "/resources/downloads/sales-tax/{0}.json.gz";

    private static readonly HashSet<string> CheckedThisRun = new(StringComparer.OrdinalIgnoreCase);

    private readonly SalesTaxRulesService _rules;
    private readonly HttpClient _http;

    public SalesTaxRulesUpdateService(SalesTaxRulesService rules, HttpMessageHandler? handler = null)
    {
        _rules = rules ?? throw new ArgumentNullException(nameof(rules));
        _http = handler == null
            ? new HttpClient { Timeout = TimeSpan.FromSeconds(30) }
            : new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
    }

    /// <summary>Checks the server in the background for the company's country and its bloc, each at most once per run of the app.</summary>
    public static void CheckForUpdateOnce(CompanyData data)
    {
        string? country = data.Settings.Company.Country;
        string? code = SalesTaxRulesService.Shared.For(country)?.Country ?? Countries.Find(country)?.Code;
        if (code == null)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            var updater = new SalesTaxRulesUpdateService(SalesTaxRulesService.Shared);
            if (FirstCheckThisRun(code))
            {
                await updater.TryUpdateAsync(code).ConfigureAwait(false);
            }

            // The bloc is read from the country's file, so it is checked after that file may have changed.
            if (SalesTaxRulesService.Shared.For(code)?.MemberOf is { } bloc && FirstCheckThisRun(bloc))
            {
                await updater.TryUpdateAsync(bloc).ConfigureAwait(false);
            }
        });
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
            if (!response.IsSuccessStatusCode)
            {
                return false;
            }

            bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        }
        catch (Exception)
        {
            // Offline, timed out or cancelled: nobody is waiting on this, so the cache is left alone.
            return false;
        }

        return await Task.Run(() => Accept(code, bytes)).ConfigureAwait(false);
    }

    private static bool FirstCheckThisRun(string code)
    {
        lock (CheckedThisRun)
        {
            return CheckedThisRun.Add(code);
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
