using System.Reflection;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Platform;

namespace ArgoBooks.Core.Services.Payroll.Editions;

/// <summary>Supplies a country's rate edition in force on a pay date, cached or built in; null is a real answer, with no fallback to another tax year's edition.</summary>
public abstract class PayrollEditionService<T> where T : class, IPayrollEdition
{
    private readonly PayrollEditionFile<T> _file;
    private readonly Func<IEnumerable<(string Name, Func<Stream?> Open)>> _embedded;
    private readonly Func<T, List<string>> _validate;
    private readonly int _currentFormatVersion;

    // A download is checked on a worker thread while a screen reads rates, so every field below is changed only inside this lock.
    private readonly object _gate = new();
    private readonly Dictionary<string, T> _embeddedCopies = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<(string EditionId, int Revision)> _refused = [];
    private readonly Dictionary<string, (long Length, DateTime Written, bool Passed)> _checked = new(StringComparer.OrdinalIgnoreCase);
    private List<T>? _all;

    private readonly object _loadGate = new();
    private Task? _loading;

    /// <param name="resourcePrefix">The start of the built-in editions' resource names, such as ArgoBooks.Core.Resources.Payroll.Za.</param>
    /// <param name="cacheFolderName">The folder under the app's cache that holds downloaded editions, such as PayrollZa.</param>
    /// <param name="validate">Checks a downloaded or cached edition against the country's own rules; tests pass their own, the app the country's validator.</param>
    /// <param name="currentFormatVersion">The newest file layout this app reads; the loader refuses a downloaded or cached edition in a newer one before the country's checks run.</param>
    /// <param name="embeddedSource">Supplies the built-in editions as name and stream opener; tests pass their own, the app reads the assembly.</param>
    protected PayrollEditionService(
        string resourcePrefix,
        string cacheFolderName,
        PayrollEditionFile<T> file,
        Func<T, List<string>> validate,
        int currentFormatVersion,
        IPlatformService? platformService = null,
        Func<IEnumerable<(string Name, Func<Stream?> Open)>>? embeddedSource = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(currentFormatVersion, 1);
        ResourcePrefix = resourcePrefix;
        IPlatformService platform = platformService ?? PlatformServiceFactory.GetPlatformService();
        CacheDirectory = Path.Combine(platform.GetCachePath(), cacheFolderName);
        _file = file ?? throw new ArgumentNullException(nameof(file));
        _validate = validate ?? throw new ArgumentNullException(nameof(validate));
        _currentFormatVersion = currentFormatVersion;
        _embedded = embeddedSource ?? AssemblyResources;
    }

    public string ResourcePrefix { get; }

    public string CacheDirectory { get; }

    /// <summary>Reads and writes this country's edition files, so a download is read the way the cache is.</summary>
    internal PayrollEditionFile<T> EditionFile => _file;

    /// <summary>True once the editions are read, so a screen can read rates without waiting on the checks.</summary>
    public bool IsLoaded => Volatile.Read(ref _all) != null;

    /// <summary>True when the app reads this edition's file layout: from 1 up to the country's current format version.</summary>
    public static bool FormatVersionSupported(IPayrollEdition edition, int currentFormatVersion) =>
        edition.FormatVersion >= 1 && edition.FormatVersion <= currentFormatVersion;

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

    public T? GetForDate(DateTime payDate) =>
        LoadAll().FirstOrDefault(t => t.Covers(payDate));

    public T? GetEdition(string editionId) =>
        LoadAll().FirstOrDefault(t => string.Equals(t.EditionId, editionId, StringComparison.OrdinalIgnoreCase));

    /// <summary>Every edition the app holds, cached or built in.</summary>
    public IReadOnlyList<T> GetAll() => LoadAll();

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
    public T? GetEmbedded(string editionId)
    {
        lock (_gate)
        {
            LoadAll();
            return _embeddedCopies.GetValueOrDefault(editionId);
        }
    }

    /// <summary>What keeps a downloaded or cached edition out; empty when nothing does.</summary>
    internal List<string> Problems(T table)
    {
        // The country's checks are skipped for a newer layout, because they could read a renamed field as zero and pass it.
        if (!FormatVersionSupported(table, _currentFormatVersion))
        {
            return [$"formatVersion {table.FormatVersion} is not one this app reads (1 to {_currentFormatVersion})."];
        }

        return _validate(table);
    }

    /// <summary>Swaps a downloaded or cached edition a pay run tripped over for the built-in copy until the app restarts; null when it is the built-in copy or there is none.</summary>
    public T? FallBackToEmbedded(T table)
    {
        lock (_gate)
        {
            List<T> all = LoadAll();
            if (!_embeddedCopies.TryGetValue(table.EditionId, out T? embedded) || ReferenceEquals(embedded, table))
            {
                return null;
            }

            _refused.Add((table.EditionId, table.Revision));
            int slot = all.FindIndex(t => string.Equals(t.EditionId, table.EditionId, StringComparison.OrdinalIgnoreCase));
            if (slot >= 0 && _refused.Contains((all[slot].EditionId, all[slot].Revision)))
            {
                // A new list rather than an edit, because a caller may be reading the old one on another thread.
                var replaced = new List<T>(all);
                replaced[slot] = embedded;
                _all = replaced;
            }

            return embedded;
        }
    }

    /// <summary>What the held copy has that this edition lacks, such as a band or a fund, since a lost item would quietly stop being taken from pay.</summary>
    public List<string> DroppedFrom(T held, T table) => Dropped(held, table);

    /// <summary>The country's rule for what a revision may not remove; nothing by default.</summary>
    protected virtual List<string> Dropped(T held, T table) => [];

    private List<T> LoadAll()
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
                        && (!_embeddedCopies.TryGetValue(table.EditionId, out T? held) || table.Revision > held.Revision))
                    {
                        _embeddedCopies[table.EditionId] = table;
                    }
                }
            }

            var tables = new Dictionary<string, T>(_embeddedCopies, StringComparer.OrdinalIgnoreCase);
            foreach (string path in CachedFiles())
            {
                // A cached copy no newer than the built-in one adds nothing the app doesn't already hold, so it is passed over before the check.
                if (ReadFile(path) is not { } cached
                    || (_embeddedCopies.TryGetValue(cached.EditionId, out T? builtIn) && cached.Revision <= builtIn.Revision)
                    || _refused.Contains((cached.EditionId, cached.Revision))
                    || !Passes(path, cached))
                {
                    continue;
                }

                if (!tables.TryGetValue(cached.EditionId, out T? current) || cached.Revision > current.Revision)
                {
                    tables[cached.EditionId] = cached;
                }
            }

            _all = tables.Values.ToList();
            return _all;
        }
    }

    // A cached file was checked when it was downloaded, but an older or newer app may have written it, so it is checked once per run unless it changes.
    private bool Passes(string path, T cached)
    {
        try
        {
            var file = new FileInfo(path);
            if (_checked.TryGetValue(path, out var seen) && seen.Length == file.Length && seen.Written == file.LastWriteTimeUtc)
            {
                return seen.Passed;
            }

            bool passed = Problems(cached).Count == 0
                          && !(_embeddedCopies.TryGetValue(cached.EditionId, out T? embedded) && Dropped(embedded, cached).Count > 0);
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

    // Only this country's gzipped files count, because Canada's plain .json editions and the other countries' files share the assembly.
    private IEnumerable<(string Name, Func<Stream?> Open)> EmbeddedEditions()
    {
        try
        {
            return _embedded()
                .Where(e => e.Name.StartsWith(ResourcePrefix, StringComparison.Ordinal)
                            && e.Name.EndsWith(".json.gz", StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    private static IEnumerable<(string Name, Func<Stream?> Open)> AssemblyResources()
    {
        Assembly assembly = typeof(T).Assembly;
        return assembly.GetManifestResourceNames()
            .Select(n => (n, (Func<Stream?>)(() => assembly.GetManifestResourceStream(n))));
    }

    private T? ReadFile(string path)
    {
        try
        {
            using FileStream stream = File.OpenRead(path);
            return _file.Read(stream);
        }
        catch
        {
            // A corrupt file is skipped so one bad edition cannot make every other pay date uncalculable.
            return null;
        }
    }

    private T? ReadEmbedded(Func<Stream?> open)
    {
        try
        {
            using Stream? stream = open();
            return stream == null ? null : _file.Read(stream);
        }
        catch
        {
            return null;
        }
    }
}
