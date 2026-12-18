using System.Reflection;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Platform;

namespace ArgoBooks.Core.Services.Payroll.Us.Rates;

/// <summary>
/// Supplies the US rate edition in force on a pay date, from the cache folder first and then the editions built into the app.
/// Null is a real answer: there is deliberately no fallback to another edition.
/// </summary>
public class UsPayrollRateService
{
    public const string ResourcePrefix = "ArgoBooks.Core.Resources.Payroll.Us.";

    private static readonly Lazy<UsPayrollRateService> SharedInstance = new(() => new UsPayrollRateService());

    private readonly Func<IEnumerable<(string Name, Func<Stream?> Open)>> _embedded;
    private List<UsPayrollRateTable>? _all;

    /// <param name="embeddedSource">Supplies the built-in editions as name and stream opener; tests pass their own, the app reads the assembly.</param>
    public UsPayrollRateService(
        IPlatformService? platformService = null,
        Func<IEnumerable<(string Name, Func<Stream?> Open)>>? embeddedSource = null)
    {
        IPlatformService platform = platformService ?? PlatformServiceFactory.GetPlatformService();
        CacheDirectory = Path.Combine(platform.GetCachePath(), "PayrollUs");
        _embedded = embeddedSource ?? AssemblyEditions;
    }

    /// <summary>The instance the app shares, so a download made by one screen is seen by the others.</summary>
    public static UsPayrollRateService Shared => SharedInstance.Value;

    public string CacheDirectory { get; }

    public UsPayrollRateTable? GetForDate(DateTime payDate) =>
        LoadAll().FirstOrDefault(t => t.Covers(payDate));

    public UsPayrollRateTable? GetEdition(string editionId) =>
        LoadAll().FirstOrDefault(t => string.Equals(t.EditionId, editionId, StringComparison.OrdinalIgnoreCase));

    /// <summary>Every edition the app holds, cached or built in.</summary>
    public IReadOnlyList<UsPayrollRateTable> GetAll() => LoadAll();

    public void Invalidate() => _all = null;

    private List<UsPayrollRateTable> LoadAll()
    {
        if (_all != null)
        {
            return _all;
        }

        var tables = new List<UsPayrollRateTable>();
        var slots = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        // The higher revision wins, and on a tie the cached copy because it is read first.
        void Keep(UsPayrollRateTable? table)
        {
            if (table == null)
            {
                return;
            }

            if (!slots.TryGetValue(table.EditionId, out int slot))
            {
                slots[table.EditionId] = tables.Count;
                tables.Add(table);
            }
            else if (table.Revision > tables[slot].Revision)
            {
                tables[slot] = table;
            }
        }

        foreach (string path in CachedFiles())
        {
            Keep(ReadFile(path));
        }

        foreach ((string name, Func<Stream?> open) in EmbeddedEditions())
        {
            Keep(ReadEmbedded(open));
        }

        _all = tables;
        return _all;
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
        Assembly assembly = typeof(UsPayrollRateService).Assembly;
        return assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal)
                        && n.EndsWith(".json.gz", StringComparison.OrdinalIgnoreCase))
            .Select(n => (n, (Func<Stream?>)(() => assembly.GetManifestResourceStream(n))));
    }

    private static UsPayrollRateTable? ReadFile(string path)
    {
        try
        {
            using FileStream stream = File.OpenRead(path);
            return UsRateFile.Read(stream);
        }
        catch
        {
            // A corrupt file is skipped so one bad edition cannot make every other pay date uncalculable.
            return null;
        }
    }

    private static UsPayrollRateTable? ReadEmbedded(Func<Stream?> open)
    {
        try
        {
            using Stream? stream = open();
            return stream == null ? null : UsRateFile.Read(stream);
        }
        catch
        {
            return null;
        }
    }
}
