using System.Reflection;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Platform;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>Supplies each checked country's sales tax rules, from the cache when it holds a newer revision and otherwise the built-in copy.</summary>
public class SalesTaxRulesService
{
    public const string ResourcePrefix = "ArgoBooks.Core.Resources.SalesTax.";

    private static readonly Lazy<SalesTaxRulesService> SharedInstance = new(() => new SalesTaxRulesService());

    private readonly IReadOnlyList<SalesTaxRules> _extra;
    private readonly HashSet<string> _extraCountries;
    private readonly bool _builtIn;
    private readonly bool _downloads;

    // A download is checked on a worker thread while a screen reads rules, so every field below is changed only inside this lock.
    private readonly object _gate = new();
    private Dictionary<string, SalesTaxRules>? _embedded;
    private readonly Dictionary<string, (long Length, DateTime Written, bool Passed)> _checked = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, SalesTaxRules>? _all;

    /// <param name="extra">Files held as if built into the app; tests pass their made-up countries here.</param>
    /// <param name="builtIn">False to leave out the files built into the app, so a test sees only the files it passes.</param>
    /// <param name="downloads">False to leave out the rules downloaded to the cache, so the result depends only on the app's own files.</param>
    public SalesTaxRulesService(IPlatformService? platformService = null, IEnumerable<SalesTaxRules>? extra = null, bool builtIn = true, bool downloads = true)
    {
        _builtIn = builtIn;
        _downloads = downloads;
        IPlatformService platform = platformService ?? PlatformServiceFactory.GetPlatformService();
        CacheDirectory = Path.Combine(platform.GetCachePath(), "SalesTax");
        _extra = extra?.ToList() ?? [];
        _extraCountries = new HashSet<string>(_extra.Select(r => r.Country), StringComparer.Ordinal);
    }

    /// <summary>The instance the app shares, so a download made by one screen is seen by the others.</summary>
    public static SalesTaxRulesService Shared => SharedInstance.Value;

    /// <summary>Only the rules built into the app, for output that must come out the same on every machine.</summary>
    public static SalesTaxRulesService BuiltInOnly() => new(downloads: false);

    public string CacheDirectory { get; }

    /// <summary>The rules for a country given by name, alias or two-letter code, or null when Argo Books hasn't checked it.</summary>
    public SalesTaxRules? For(string? country) =>
        Find(country) is { Bloc: null } rules ? rules : null;

    public bool IsChecked(string? country) => For(country) != null;

    /// <summary>Every file the app holds, countries and blocs, in code order.</summary>
    public IReadOnlyList<SalesTaxRules> All() => LoadAll().Values.OrderBy(r => r.Country, StringComparer.Ordinal).ToList();

    /// <summary>A bloc's file, such as EU, or null when the app holds none.</summary>
    public SalesTaxRules? Bloc(string id) =>
        LoadAll().TryGetValue(id, out SalesTaxRules? rules) && rules.Bloc != null ? rules : null;

    /// <summary>The bloc a country belongs to, from its own file or, for a member Argo Books has no file for, from the bloc's list of members.</summary>
    public string? MemberOf(string? country) =>
        For(country) is { } file ? file.MemberOf : BlocListing(country)?.Country;

    /// <summary>How a country taxes sellers based abroad: its own file's rule or, where it gives none, its bloc's.</summary>
    public ForeignSellerRule? ForeignSellersIn(string? country) =>
        For(country)?.ForeignSellers ?? (Bloc(MemberOf(country) ?? string.Empty) ?? BlocListing(country))?.ForeignSellers;

    /// <summary>How a country taxes a seller from <paramref name="sellerBloc"/>: the bloc's own rule when the country is a member, as a member's rule is for sellers outside the bloc, otherwise <see cref="ForeignSellersIn"/>.</summary>
    public ForeignSellerRule? ForeignSellersIn(string? country, string? sellerBloc) =>
        sellerBloc != null && MemberOf(country) == sellerBloc && Bloc(sellerBloc)?.ForeignSellers is { } blocRule
            ? blocRule
            : ForeignSellersIn(country);

    /// <summary>The code of the country whose tax covers a place in another country, such as CH for an address in Liechtenstein, or null when the place's own country taxes it.</summary>
    public string? CoveringCountry(string country, string? postalCode) =>
        LoadAll().Values.FirstOrDefault(r => r.Bloc == null && r.PlaceOfSupply.CoveredAreas?.Any(a => a.Covers(country, postalCode)) == true)?.Country;

    private SalesTaxRules? BlocListing(string? country)
    {
        if (string.IsNullOrWhiteSpace(country))
        {
            return null;
        }

        string code = Countries.Find(country)?.Code ?? country.Trim();
        return LoadAll().Values.FirstOrDefault(r => r.Bloc?.Members?.Contains(code, StringComparer.OrdinalIgnoreCase) == true);
    }

    public void Invalidate()
    {
        lock (_gate)
        {
            _all = null;
        }
    }

    /// <summary>The codes of the files passed in as extra, which validation accepts beyond the real countries.</summary>
    internal IReadOnlyCollection<string> ExtraCountries => _extraCountries;

    /// <summary>The file held under a code, country or bloc.</summary>
    internal SalesTaxRules? Held(string code) => LoadAll().GetValueOrDefault(code);

    /// <summary>Whether the app holds its own copy of the code, built in or passed in as extra.</summary>
    internal bool HasBuiltIn(string code)
    {
        lock (_gate)
        {
            _embedded ??= Highest((_builtIn ? AssemblyFiles() : []).Concat(_extra));
            return _embedded.ContainsKey(code);
        }
    }

    /// <summary>Takes up a download that was checked before it was written, so the next read doesn't check it again.</summary>
    internal void Accepted(string path)
    {
        lock (_gate)
        {
            var file = new FileInfo(path);
            _checked[path] = (file.Length, file.LastWriteTimeUtc, true);
            _all = null;
        }
    }

    private SalesTaxRules? Find(string? country)
    {
        if (string.IsNullOrWhiteSpace(country))
        {
            return null;
        }

        Dictionary<string, SalesTaxRules> all = LoadAll();
        string trimmed = country.Trim();
        if (all.TryGetValue(trimmed, out SalesTaxRules? byCode))
        {
            return byCode;
        }

        if (Countries.Find(trimmed) is { } known)
        {
            return all.GetValueOrDefault(known.Code);
        }

        // Puerto Rico has rules but is not in the country list, so its name is matched against the files themselves.
        return all.Values.FirstOrDefault(r => string.Equals(r.Name, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    private Dictionary<string, SalesTaxRules> LoadAll()
    {
        lock (_gate)
        {
            if (_all != null)
            {
                return _all;
            }

            // The built-in copies never change while the app runs, so they are read once.
            _embedded ??= Highest((_builtIn ? AssemblyFiles() : []).Concat(_extra));

            var all = new Dictionary<string, SalesTaxRules>(_embedded, StringComparer.OrdinalIgnoreCase);
            foreach ((string path, SalesTaxRules cached) in _downloads ? CachedFiles() : [])
            {
                // A cached copy no newer than the one already held adds nothing, so it is passed over before the slow check.
                if ((!all.TryGetValue(cached.Country, out SalesTaxRules? held) || cached.Revision > held.Revision) && Passes(path, cached))
                {
                    all[cached.Country] = cached;
                }
            }

            _all = all;
            return _all;
        }
    }

    private static Dictionary<string, SalesTaxRules> Highest(IEnumerable<SalesTaxRules> files)
    {
        var highest = new Dictionary<string, SalesTaxRules>(StringComparer.OrdinalIgnoreCase);
        foreach (SalesTaxRules rules in files)
        {
            if (!highest.TryGetValue(rules.Country, out SalesTaxRules? held) || rules.Revision > held.Revision)
            {
                highest[rules.Country] = rules;
            }
        }

        return highest;
    }

    // A cached file was checked when it was downloaded, but an older or newer app may have written it, so it is checked once per run unless it changes.
    private bool Passes(string path, SalesTaxRules cached)
    {
        try
        {
            var file = new FileInfo(path);
            if (_checked.TryGetValue(path, out var seen) && seen.Length == file.Length && seen.Written == file.LastWriteTimeUtc)
            {
                return seen.Passed;
            }

            bool passed = SalesTaxRulesValidator.Validate(cached, _extraCountries).Count == 0;
            _checked[path] = (file.Length, file.LastWriteTimeUtc, passed);
            return passed;
        }
        catch (Exception)
        {
            // A file that vanishes or can't be checked is skipped like a corrupt one, so the other countries still load.
            return false;
        }
    }

    private IEnumerable<(string Path, SalesTaxRules Rules)> CachedFiles()
    {
        string[] paths;
        try
        {
            paths = Directory.Exists(CacheDirectory) ? Directory.GetFiles(CacheDirectory, "*.json.gz") : [];
        }
        catch
        {
            // An unreadable cache must not stop the built-in files from loading.
            return [];
        }

        var files = new List<(string, SalesTaxRules)>();
        foreach (string path in paths)
        {
            try
            {
                using FileStream stream = File.OpenRead(path);
                if (SalesTaxRulesFile.Read(stream) is { } rules)
                {
                    files.Add((path, rules));
                }
            }
            catch
            {
                // A file that can't be opened is skipped so one bad country cannot hide the others.
            }
        }

        return files;
    }

    private static IEnumerable<SalesTaxRules> AssemblyFiles()
    {
        var files = new List<SalesTaxRules>();
        try
        {
            Assembly assembly = typeof(SalesTaxRulesService).Assembly;
            foreach (string name in assembly.GetManifestResourceNames()
                         .Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal) && n.EndsWith(".json.gz", StringComparison.OrdinalIgnoreCase)))
            {
                using Stream? stream = assembly.GetManifestResourceStream(name);
                if (stream != null && SalesTaxRulesFile.Read(stream) is { } rules)
                {
                    files.Add(rules);
                }
            }
        }
        catch
        {
            // The files read before a failure are still used.
        }

        return files;
    }
}
