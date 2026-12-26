using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Rates;

namespace ArgoBooks.Core.Services.Payroll.Us.Local;

/// <summary>The local tax areas of the edition in force on a date, today unless one is given, or of the nearest edition when none is.</summary>
public class EditionLocalAreas(UsPayrollRateService rates, DateTime? asOf = null) : IUsLocalAreaSource
{
    private const int ZipLength = 5;

    private readonly UsPayrollRateService _rates = rates ?? throw new ArgumentNullException(nameof(rates));

    // Looked up on every call, so an edition downloaded while a window is open is seen at once.
    private UsPayrollRateTable? Edition
    {
        get
        {
            DateTime date = asOf ?? DateTime.Today;
            return _rates.GetForDate(date) ?? Nearest(_rates.GetAll(), date);
        }
    }

    // Screens still need the areas while a new half-year's edition is on its way; pay runs check their own pay date's edition.
    private static UsPayrollRateTable? Nearest(IReadOnlyList<UsPayrollRateTable> editions, DateTime date) =>
        editions.Where(t => t.EffectiveFrom <= date).MaxBy(t => t.EffectiveFrom) ?? editions.MinBy(t => t.EffectiveFrom);

    /// <summary>The areas a ZIP code covers, read from its first five digits; retired areas are left out.</summary>
    public IReadOnlyList<UsLocalArea> ForZip(string zip)
    {
        UsPayrollRateTable? table = Edition;
        return table != null && table.Zips.TryGetValue(ZipKey(zip), out List<string>? ids) ? Current(table, ids) : [];
    }

    public bool CoversMostOf(string zip, string areaId) =>
        Edition is { } table
        && table.ZipMajority.TryGetValue(ZipKey(zip), out List<string>? ids)
        && ids.Contains(areaId, StringComparer.OrdinalIgnoreCase);

    private static string ZipKey(string? zip)
    {
        string key = (zip ?? string.Empty).Trim();
        return key.Length > ZipLength ? key[..ZipLength] : key;
    }

    /// <summary>The areas the Census keys map to, without repeats; retired areas are left out.</summary>
    public IReadOnlyList<UsLocalArea> ForCensus(IEnumerable<string> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);

        UsPayrollRateTable? table = Edition;
        if (table == null)
        {
            return [];
        }

        IEnumerable<string> ids = keys.SelectMany(k => table.Census.TryGetValue(k, out List<string>? found) ? found : []);
        return Current(table, ids);
    }

    /// <summary>The area with this id, retired or not, or null when the edition has never heard of it.</summary>
    public UsLocalArea? Find(string id)
    {
        UsPayrollRateTable? table = Edition;
        UsLocalAreaRates? area = string.IsNullOrWhiteSpace(id) ? null : table?.Area(id);
        return area == null ? null : ToArea(table!, area);
    }

    public IReadOnlyList<UsLocalArea> ForState(string state)
    {
        UsPayrollRateTable? table = Edition;
        string code = (state ?? string.Empty).Trim();
        if (table == null || code.Length == 0)
        {
            return [];
        }

        return table.LocalAreas
            .Where(a => !a.Retired && string.Equals(a.State, code, StringComparison.OrdinalIgnoreCase))
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(a => ToArea(table, a))
            .ToList();
    }

    public bool StateHasLocalTax(string state) =>
        !string.IsNullOrWhiteSpace(state)
        && Edition?.LocalAreas.Any(a => !a.Retired && string.Equals(a.State, state.Trim(), StringComparison.OrdinalIgnoreCase)) == true;

    private static List<UsLocalArea> Current(UsPayrollRateTable table, IEnumerable<string> ids) =>
        ids.Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(table.Area)
            .OfType<UsLocalAreaRates>()
            .Where(a => !a.Retired)
            .Select(a => ToArea(table, a))
            .ToList();

    private static UsLocalArea ToArea(UsPayrollRateTable table, UsLocalAreaRates area)
    {
        string collector = table.Collectors
            .FirstOrDefault(c => string.Equals(c.Id, area.CollectorId, StringComparison.OrdinalIgnoreCase))?.Name ?? area.CollectorId;

        return new UsLocalArea(area.Id, area.State, area.Name, area.Kind, area.ResidentRate, area.NonresidentRate, area.CollectorId,
            collector, area.RateText, area.Retired, area.Family);
    }
}
