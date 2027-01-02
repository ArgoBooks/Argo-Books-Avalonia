using ArgoBooks.Core.Models.Payroll.Us.Rates;

namespace ArgoBooks.Core.Services.Payroll.Us.Rates;

/// <summary>
/// Fetches a US rate edition from the Argo Books server, so a rate change is a file upload rather than an app release.
/// Every refusal leaves what is already on disk untouched.
/// </summary>
public class UsPayrollRateUpdateService
{
    private static readonly string UrlTemplate = ApiConfig.BaseUrl + "/resources/downloads/payroll/us/{0}.json.gz";

    private static bool _updateChecked;

    private readonly UsPayrollRateService _rates;
    private readonly HttpClient _http;

    public UsPayrollRateUpdateService(UsPayrollRateService rates, HttpMessageHandler? handler = null)
    {
        _rates = rates ?? throw new ArgumentNullException(nameof(rates));
        _http = handler == null
            ? new HttpClient { Timeout = TimeSpan.FromSeconds(30) }
            : new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
    }

    /// <summary>The server file name for the half-year a pay date is in, such as 2026-07.</summary>
    public static string FileIdFor(DateTime payDate) =>
        $"{payDate.Year:D4}-{(payDate.Month <= 6 ? "01" : "07")}";

    /// <summary>The edition id inside that file, such as US-2026-07.</summary>
    public static string EditionIdFor(DateTime payDate) => "US-" + FileIdFor(payDate);

    /// <summary>Checks the server once per run of the app for today's edition, and starts reading the editions, both in the background.</summary>
    public static void CheckForUpdateOnce()
    {
        // The payroll pages call this as they open, so the editions are read before a window needs them.
        _ = UsPayrollRateService.Shared.LoadAsync();

        if (_updateChecked)
        {
            return;
        }

        _updateChecked = true;
        _ = new UsPayrollRateUpdateService(UsPayrollRateService.Shared).TryUpdateForDateAsync(DateTime.Today);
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

        // Reading and checking the file works out a pay for every area, so it runs off the caller's thread, which is usually the screen's.
        return await Task.Run(() => Accept(fileId, bytes)).ConfigureAwait(false);
    }

    private bool Accept(string fileId, byte[] bytes)
    {
        UsPayrollRateTable? table;
        using (var stream = new MemoryStream(bytes))
        {
            table = UsRateFile.Read(stream);
        }

        if (table == null)
        {
            return false;
        }

        // A server answering with one edition under every name would otherwise overwrite a period it does not cover.
        if (!string.Equals(table.EditionId, "US-" + fileId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Most checks find the revision already held, so that is settled before the slow check.
        UsPayrollRateTable? held = _rates.GetEdition(table.EditionId);
        if (held != null && table.Revision <= held.Revision)
        {
            return false;
        }

        if (_rates.Problems(table).Count > 0)
        {
            return false;
        }

        // An employee saved with a state or area the revision lacks could no longer be paid, so a revision retires an area instead of deleting it, even for an edition only downloaded.
        if ((held ?? _rates.GetEmbedded(table.EditionId)) is { } previous && UsPayrollRateService.Dropped(previous, table).Count > 0)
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
