using System.Reflection;
using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Platform;

namespace ArgoBooks.Core.Services.Mileage;

/// <summary>
/// Supplies the mileage rates: the downloaded copy when it is newer than the one built into the app, otherwise the built-in one.
/// </summary>
public class MileageRateService
{
    public const string FileName = "mileage.json";
    private const string ResourceName = "ArgoBooks.Core.Resources.Mileage.mileage.json";

    private readonly string _cacheDirectory;
    private MileageRateFile? _current;

    public MileageRateService(IPlatformService? platformService = null)
    {
        IPlatformService platform = platformService ?? PlatformServiceFactory.GetPlatformService();
        _cacheDirectory = Path.Combine(platform.GetCachePath(), "Mileage");
    }

    /// <summary>Where a downloaded copy goes, shared with <see cref="MileageRateUpdateService"/> so both use the same path.</summary>
    public string CacheDirectory => _cacheDirectory;

    /// <summary>The rates to use, or null only if the built-in copy is unreadable and nothing was downloaded.</summary>
    public virtual MileageRateFile? Current => _current ??= Load();

    /// <summary>Drops the loaded copy so a newly downloaded one is picked up without a restart.</summary>
    public void Invalidate() => _current = null;

    private MileageRateFile? Load()
    {
        var embedded = BuiltIn();
        var cached = ReadCached();
        if (cached != null && (embedded == null || cached.Revision > embedded.Revision))
            return cached;
        return embedded;
    }

    private MileageRateFile? ReadCached()
    {
        try
        {
            var path = Path.Combine(_cacheDirectory, FileName);
            return File.Exists(path) ? ParseValid(File.ReadAllText(path)) : null;
        }
        catch
        {
            // An unreadable download must not stop the built-in rates from loading.
            return null;
        }
    }

    /// <summary>The copy built into the app, for code that has no download to look for.</summary>
    public static MileageRateFile? BuiltIn()
    {
        try
        {
            using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName);
            if (stream == null)
                return null;
            using var reader = new StreamReader(stream);
            return ParseValid(reader.ReadToEnd());
        }
        catch
        {
            return null;
        }
    }

    /// <summary>The file, or null when it does not parse or fails <see cref="MileageRateValidator"/>.</summary>
    public static MileageRateFile? ParseValid(string json)
    {
        try
        {
            var file = JsonSerializer.Deserialize<MileageRateFile>(json);
            return file != null && MileageRateValidator.Validate(file).Count == 0 ? file : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
