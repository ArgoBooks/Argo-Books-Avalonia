using ArgoBooks.Core.Models.Payroll;

namespace ArgoBooks.Core.Services.Payroll.Editions;

/// <summary>Fetches a country's rate edition from the Argo Books server, so a rate change is a file upload rather than an app release; every refusal leaves the cache untouched.</summary>
public abstract class PayrollEditionUpdateService<T> where T : class, IPayrollEdition
{
    private readonly PayrollEditionService<T> _rates;
    private readonly string _urlTemplate;
    private readonly string _editionPrefix;
    private readonly HttpMessageHandler? _handler;
    private HttpClient? _http;

    /// <param name="folder">The country's folder under resources/downloads/payroll on the server, such as za.</param>
    /// <param name="editionPrefix">What every edition id of the country starts with, such as ZA-.</param>
    protected PayrollEditionUpdateService(PayrollEditionService<T> rates, string folder, string editionPrefix, HttpMessageHandler? handler = null)
    {
        _rates = rates ?? throw new ArgumentNullException(nameof(rates));
        _urlTemplate = ApiConfig.BaseUrl + "/resources/downloads/payroll/" + folder + "/{0}.json.gz";
        _editionPrefix = editionPrefix;
        _handler = handler;
    }

    // The client is made on the first download, because a payroll page builds an updater each time it opens and only the first one downloads.
    private HttpClient Http => _http ??= _handler == null
        ? new HttpClient { Timeout = TimeSpan.FromSeconds(30) }
        : new HttpClient(_handler) { Timeout = TimeSpan.FromSeconds(30) };

    /// <summary>The server file name for the tax year a pay date is in.</summary>
    public abstract string FileIdFor(DateTime payDate);

    /// <summary>The edition id inside that file: the country's prefix and the file id.</summary>
    public string EditionIdFor(DateTime payDate) => _editionPrefix + FileIdFor(payDate);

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
            using HttpResponseMessage response = await Http.GetAsync(string.Format(_urlTemplate, fileId), cancellationToken);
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

    /// <summary>Checks the server once per run of the app for today's edition, and starts reading the editions, both in the background.</summary>
    /// <param name="checkedFlag">The country's own static flag, so each country checks once.</param>
    protected void CheckOnce(ref bool checkedFlag)
    {
        // The payroll pages call this as they open, so the editions are read before a window needs them.
        _ = _rates.LoadAsync();

        if (checkedFlag)
        {
            return;
        }

        checkedFlag = true;
        _ = TryUpdateForDateAsync(DateTime.Today);
    }

    private bool Accept(string fileId, byte[] bytes)
    {
        try
        {
            T? table;
            using (var stream = new MemoryStream(bytes))
            {
                table = _rates.EditionFile.Read(stream);
            }

            if (table == null)
            {
                return false;
            }

            // A server answering with one edition under every name would otherwise overwrite a tax year it does not cover.
            if (!string.Equals(table.EditionId, _editionPrefix + fileId, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            T? held = _rates.GetEdition(table.EditionId);
            if (held != null && table.Revision <= held.Revision)
            {
                return false;
            }

            if (_rates.Problems(table).Count > 0)
            {
                return false;
            }

            // A revision missing an item the held copy has would quietly stop taking it from pay.
            if ((held ?? _rates.GetEmbedded(table.EditionId)) is { } previous && _rates.DroppedFrom(previous, table).Count > 0)
            {
                return false;
            }

            return Write(fileId, bytes);
        }
        catch (Exception)
        {
            // A country's checks can throw on a malformed file, such as an empty list they read the first entry of, and that is a refusal like any other.
            return false;
        }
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
