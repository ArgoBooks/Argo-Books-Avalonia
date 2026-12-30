using ArgoBooks.Core.Models.Payroll.India.Rates;

namespace ArgoBooks.Core.Services.Payroll.India.Rates;

/// <summary>
/// Fetches an Indian rate edition from the Argo Books server, so a Budget or state rate change is a file upload rather than an app release.
/// Every refusal leaves what is already on disk untouched.
/// </summary>
public class IndiaPayrollRateUpdateService
{
    private static readonly string UrlTemplate = ApiConfig.BaseUrl + "/resources/downloads/payroll/india/{0}.json.gz";

    private static bool _updateChecked;

    private readonly IndiaPayrollRateService _rates;
    private readonly HttpClient _http;

    public IndiaPayrollRateUpdateService(IndiaPayrollRateService rates, HttpMessageHandler? handler = null)
    {
        _rates = rates ?? throw new ArgumentNullException(nameof(rates));
        _http = handler == null
            ? new HttpClient { Timeout = TimeSpan.FromSeconds(30) }
            : new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
    }

    /// <summary>The server file name for the tax year a pay date is in, such as 2026-27.</summary>
    public static string FileIdFor(DateTime payDate) => IndiaTaxYear.Label(payDate);

    /// <summary>The edition id inside that file, such as IN-2026-27.</summary>
    public static string EditionIdFor(DateTime payDate) => "IN-" + FileIdFor(payDate);

    /// <summary>Checks the server once per run of the app for today's edition, and starts reading the editions, both in the background.</summary>
    public static void CheckForUpdateOnce()
    {
        // The payroll pages call this as they open, so the editions are read before a window needs them.
        _ = IndiaPayrollRateService.Shared.LoadAsync();

        if (_updateChecked)
        {
            return;
        }

        _updateChecked = true;
        _ = new IndiaPayrollRateUpdateService(IndiaPayrollRateService.Shared).TryUpdateForDateAsync(DateTime.Today);
    }

    public Task<bool> TryUpdateForDateAsync(DateTime payDate, CancellationToken cancellationToken = default) =>
        TryUpdateAsync(FileIdFor(payDate), cancellationToken);

    /// <returns>True only when the cache now holds this edition because of this call.</returns>
    public async Task<bool> TryUpdateAsync(string fileId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(fileId))
        {
            return false;
        }

        byte[] bytes;

        try
        {
            using HttpResponseMessage response = await _http.GetAsync(string.Format(UrlTemplate, fileId), cancellationToken);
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

        return await Task.Run(() => Accept(fileId, bytes)).ConfigureAwait(false);
    }

    private bool Accept(string fileId, byte[] bytes)
    {
        IndiaPayrollRateTable? table;
        using (var stream = new MemoryStream(bytes))
        {
            table = IndiaRateFile.Read(stream);
        }

        if (table == null)
        {
            return false;
        }

        // A server answering with one edition under every name would otherwise overwrite a tax year it does not cover.
        if (!string.Equals(table.EditionId, "IN-" + fileId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        IndiaPayrollRateTable? held = _rates.GetEdition(table.EditionId);
        if (held != null && table.Revision <= held.Revision)
        {
            return false;
        }

        if (_rates.Problems(table).Count > 0)
        {
            return false;
        }

        // A revision missing a state's levy that the held copy has would quietly stop taking it from pay.
        if ((held ?? _rates.GetEmbedded(table.EditionId)) is { } previous && IndiaPayrollRateService.Dropped(previous, table).Count > 0)
        {
            return false;
        }

        return Write(fileId, bytes);
    }

    // A temporary file and a move, because the loader would read a half-written file as corrupt.
    private bool Write(string fileId, byte[] bytes)
    {
        try
        {
            Directory.CreateDirectory(_rates.CacheDirectory);

            string destination = Path.Combine(_rates.CacheDirectory, fileId + ".json.gz");
            string temporary = destination + ".tmp";

            File.WriteAllBytes(temporary, bytes);
            File.Move(temporary, destination, overwrite: true);

            _rates.Accepted(destination);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
