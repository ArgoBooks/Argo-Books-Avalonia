using System.Reflection;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Platform;

namespace ArgoBooks.Core.Services.Payroll.India.Rates;

/// <summary>
/// Supplies the Indian rate edition in force on a pay date, from the cache folder first and then the editions built into the app.
/// Null is a real answer: there is deliberately no fallback to another tax year's edition.
/// </summary>
public class IndiaPayrollRateService
{
    public const string ResourcePrefix = "ArgoBooks.Core.Resources.Payroll.India.";

    private static readonly Lazy<IndiaPayrollRateService> SharedInstance = new(() => new IndiaPayrollRateService());

    private readonly Func<IEnumerable<(string Name, Func<Stream?> Open)>> _embedded;
    private readonly Func<IndiaPayrollRateTable, List<string>> _validate;

    // A download is checked on a worker thread while a screen reads rates, so every field below is changed only inside this lock.
    private readonly object _gate = new();
    private readonly Dictionary<string, IndiaPayrollRateTable> _embeddedCopies = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<(string EditionId, int Revision)> _refused = [];
    private readonly Dictionary<string, (long Length, DateTime Written, bool Passed)> _checked = new(StringComparer.OrdinalIgnoreCase);
    private List<IndiaPayrollRateTable>? _all;

    private readonly object _loadGate = new();
    private Task? _loading;

    /// <param name="embeddedSource">Supplies the built-in editions as name and stream opener; tests pass their own, the app reads the assembly.</param>
    /// <param name="validate">Checks a downloaded or cached edition; tests pass their own, the app uses the validator.</param>
    public IndiaPayrollRateService(
        IPlatformService? platformService = null,
        Func<IEnumerable<(string Name, Func<Stream?> Open)>>? embeddedSource = null,
        Func<IndiaPayrollRateTable, List<string>>? validate = null)
    {
        IPlatformService platform = platformService ?? PlatformServiceFactory.GetPlatformService();
        CacheDirectory = Path.Combine(platform.GetCachePath(), "PayrollIndia");
        _embedded = embeddedSource ?? AssemblyEditions;
        _validate = validate ?? IndiaPayrollRateValidator.Validate;
    }

    /// <summary>The instance the app shares, so a download made by one screen is seen by the others.</summary>
    public static IndiaPayrollRateService Shared => SharedInstance.Value;

    public string CacheDirectory { get; }

    /// <summary>True once the editions are read, so a screen can read rates without waiting on the checks.</summary>
    public bool IsLoaded => Volatile.Read(ref _all) != null;

    /// <summary>Reads the editions on a worker thread, so checking a cached copy doesn't hold up a screen; callers share one read.</summary>
    public Task LoadAsync()
    {
        if (IsLoaded)
        {
            return Task.CompletedTask;
        }

        lock (_loadGate)
        {
            if (_loading == null || _loading.IsCompleted)
            {
                _loading = Task.Run(LoadAll);
            }

            return _loading;
        }
    }

    public IndiaPayrollRateTable? GetForDate(DateTime payDate) =>
        LoadAll().FirstOrDefault(t => t.Covers(payDate));

    public IndiaPayrollRateTable? GetEdition(string editionId) =>
        LoadAll().FirstOrDefault(t => string.Equals(t.EditionId, editionId, StringComparison.OrdinalIgnoreCase));

    /// <summary>Every edition the app holds, cached or built in.</summary>
    public IReadOnlyList<IndiaPayrollRateTable> GetAll() => LoadAll();

    public void Invalidate()
    {
        lock (_gate)
        {
            _all = null;
        }
    }

    /// <summary>Takes up a download that was checked before it was written, so the screen that next reads rates doesn't check it again.</summary>
    internal void Accepted(string path)
    {
        lock (_gate)
        {
            var file = new FileInfo(path);
            _checked[path] = (file.Length, file.LastWriteTimeUtc, true);
            _all = null;
        }
    }

    /// <summary>The copy built into the app for this edition, or null when there is none.</summary>
    public IndiaPayrollRateTable? GetEmbedded(string editionId)
    {
        lock (_gate)
        {
            LoadAll();
            return _embeddedCopies.GetValueOrDefault(editionId);
        }
    }

    /// <summary>What keeps a downloaded or cached edition out; empty when nothing does.</summary>
    internal List<string> Problems(IndiaPayrollRateTable table) => _validate(table);

    /// <summary>Swaps a downloaded or cached edition a pay run tripped over for the built-in copy until the app restarts; null when it is the built-in copy or there is none.</summary>
    public IndiaPayrollRateTable? FallBackToEmbedded(IndiaPayrollRateTable table)
    {
        lock (_gate)
        {
            List<IndiaPayrollRateTable> all = LoadAll();
            if (!_embeddedCopies.TryGetValue(table.EditionId, out IndiaPayrollRateTable? embedded) || ReferenceEquals(embedded, table))
            {
                return null;
            }

            _refused.Add((table.EditionId, table.Revision));
            int slot = all.FindIndex(t => string.Equals(t.EditionId, table.EditionId, StringComparison.OrdinalIgnoreCase));
            if (slot >= 0 && _refused.Contains((all[slot].EditionId, all[slot].Revision)))
            {
                // A new list rather than an edit, because a caller may be reading the old one on another thread.
                var replaced = new List<IndiaPayrollRateTable>(all);
                replaced[slot] = embedded;
                _all = replaced;
            }

            return embedded;
        }
    }

    /// <summary>The state levies the built-in or held copy has and this edition lacks, such as "pt:MH", since a lost file would quietly stop taking that state's levy.</summary>
    public static List<string> Dropped(IndiaPayrollRateTable held, IndiaPayrollRateTable table) =>
        held.ProfessionalTax.Keys.Where(s => !table.ProfessionalTax.ContainsKey(s)).Select(IndiaStatutoryCodes.ProfessionalTax)
            .Concat(held.LabourWelfareFund.Keys.Where(s => !table.LabourWelfareFund.ContainsKey(s)).Select(IndiaStatutoryCodes.LabourWelfareFund))
            .ToList();

    private List<IndiaPayrollRateTable> LoadAll()
    {
        lock (_gate)
        {
            if (_all != null)
            {
                return _all;
            }

            // The built-in copies never change while the app runs, so they are read once and a pay run's copy stays recognisable.
            if (_embeddedCopies.Count == 0)
            {
                foreach ((string _, Func<Stream?> open) in EmbeddedEditions())
                {
                    if (ReadEmbedded(open) is { } table
                        && (!_embeddedCopies.TryGetValue(table.EditionId, out IndiaPayrollRateTable? held) || table.Revision > held.Revision))
                    {
                        _embeddedCopies[table.EditionId] = table;
                    }
                }
            }

            var tables = new Dictionary<string, IndiaPayrollRateTable>(_embeddedCopies, StringComparer.OrdinalIgnoreCase);
            foreach (string path in CachedFiles())
            {
                // A cached copy no newer than the built-in one adds nothing the app doesn't already hold, so it is passed over before the check.
                if (ReadFile(path) is not { } cached
                    || (_embeddedCopies.TryGetValue(cached.EditionId, out IndiaPayrollRateTable? builtIn) && cached.Revision <= builtIn.Revision)
                    || _refused.Contains((cached.EditionId, cached.Revision))
                    || !Passes(path, cached))
                {
                    continue;
                }

                if (!tables.TryGetValue(cached.EditionId, out IndiaPayrollRateTable? current) || cached.Revision > current.Revision)
                {
                    tables[cached.EditionId] = cached;
                }
            }

            _all = tables.Values.ToList();
            return _all;
        }
    }

    // A cached file was checked when it was downloaded, but an older or newer app may have written it, so it is checked once per run unless it changes.
    private bool Passes(string path, IndiaPayrollRateTable cached)
    {
        try
        {
            var file = new FileInfo(path);
            if (_checked.TryGetValue(path, out var seen) && seen.Length == file.Length && seen.Written == file.LastWriteTimeUtc)
            {
                return seen.Passed;
            }

            bool passed = _validate(cached).Count == 0
                          && !(_embeddedCopies.TryGetValue(cached.EditionId, out IndiaPayrollRateTable? embedded) && Dropped(embedded, cached).Count > 0);
            _checked[path] = (file.Length, file.LastWriteTimeUtc, passed);
            return passed;
        }
        catch (Exception)
        {
            // A file that vanishes or can't be checked is skipped like a corrupt one, so the other editions still load.
            return false;
        }
    }

    private IEnumerable<string> CachedFiles()
    {
        try
        {
            return Directory.Exists(CacheDirectory) ? Directory.GetFiles(CacheDirectory, "*.json.gz") : [];
        }
        catch
        {
            // An unreadable cache must not stop the built-in editions from loading.
            return [];
        }
    }

    private IEnumerable<(string Name, Func<Stream?> Open)> EmbeddedEditions()
    {
        try
        {
            return _embedded().ToList();
        }
        catch
        {
            return [];
        }
    }

    private static IEnumerable<(string Name, Func<Stream?> Open)> AssemblyEditions()
    {
        Assembly assembly = typeof(IndiaPayrollRateService).Assembly;
        return assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal)
                        && n.EndsWith(".json.gz", StringComparison.OrdinalIgnoreCase))
            .Select(n => (n, (Func<Stream?>)(() => assembly.GetManifestResourceStream(n))));
    }

    private static IndiaPayrollRateTable? ReadFile(string path)
    {
        try
        {
            using FileStream stream = File.OpenRead(path);
            return IndiaRateFile.Read(stream);
        }
        catch
        {
            // A corrupt file is skipped so one bad edition cannot make every other pay date uncalculable.
            return null;
        }
    }

    private static IndiaPayrollRateTable? ReadEmbedded(Func<Stream?> open)
    {
        try
        {
            using Stream? stream = open();
            return stream == null ? null : IndiaRateFile.Read(stream);
        }
        catch
        {
            return null;
        }
    }
}
