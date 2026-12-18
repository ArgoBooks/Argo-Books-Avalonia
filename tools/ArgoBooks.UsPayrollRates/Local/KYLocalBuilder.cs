using System.Text.Json;
using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.UsPayrollRates.Census;

namespace ArgoBooks.UsPayrollRates.Local;

/// <summary>
/// Kentucky's occupational license taxes on wages. County rates are the Kentucky Association of Counties' 2026 payroll
/// table (kaco.org, 2026 databrief); city rates are the ones the Secretary of State's district list (web.sos.ky.gov/occupationaltax)
/// states for wages or payroll. The list's other rows give a net profits or gross receipts rate, which is not a wage tax, so they are left out.
/// The spreadsheet is a binary .xls, so its figures are entered below with the district's official id.
/// </summary>
public class KYLocalBuilder : ILocalBuilder
{
    private const string StateFips = "21";

    private record County(string Id, string Name, string Short, decimal Rate);

    private record City(string Id, string Name, string Gazetteer, decimal Rate, decimal NonresidentRate, string[] Places, string[] Counties);

    // The Secretary of State's district id is the area id where the district has a row; otherwise the county's name in capitals.
    private static readonly County[] Counties =
    [
        new("KY-239", "Adair County", "Adair", 0.005m),
        new("KY-26", "Allen County", "Allen", 0.01m),
        new("KY-BALLARD", "Ballard County", "Ballard", 0.015m),
        new("KY-BATH", "Bath County", "Bath", 0.02m),
        new("KY-16", "Boone County", "Boone", 0.008m),
        new("KY-17", "Bourbon County", "Bourbon", 0.0125m),
        new("KY-19", "Boyd County", "Boyd", 0.01m),
        new("KY-20", "Boyle County", "Boyle", 0.0125m),
        new("KY-190", "Breathitt County", "Breathitt", 0.02m),
        new("KY-24", "Butler County", "Butler", 0.01m),
        new("KY-49", "Caldwell County", "Caldwell", 0.015m),
        new("KY-28", "Campbell County", "Campbell", 0.009m),
        new("KY-33", "Carroll County", "Carroll", 0.015m),
        new("KY-232", "Carter County", "Carter", 0.01m),
        new("KY-35", "Clark County", "Clark", 0.015m),
        new("KY-177", "Clay County", "Clay", 0.01m),
        new("KY-37", "Clinton County", "Clinton", 0.0125m),
        new("KY-230", "Crittenden County", "Crittenden", 0.015m),
        new("KY-41", "Cumberland County", "Cumberland", 0.0125m),
        new("KY-44", "Daviess County", "Daviess", 0.01m),
        new("KY-ELLIOTT", "Elliott County", "Elliott", 0.01m),
        new("KY-59", "Estill County", "Estill", 0.02m),
        new("KY-94", "Fayette County", "Fayette", 0.0225m),
        new("KY-65", "Franklin County", "Franklin", 0.01m),
        new("KY-66", "Gallatin County", "Gallatin", 0.01m),
        new("KY-67", "Garrard County", "Garrard", 0.02m),
        new("KY-240", "Grant County", "Grant", 0.025m),
        new("KY-GRAVES", "Graves County", "Graves", 0.01m),
        new("KY-72", "Grayson County", "Grayson", 0.005m),
        new("KY-186", "Hancock County", "Hancock", 0.016m),
        new("KY-HARDIN", "Hardin County", "Hardin", 0.01m),
        new("KY-7", "Harrison County", "Harrison", 0.015m),
        new("KY-74", "Hart County", "Hart", 0.008m),
        new("KY-218", "Henderson County", "Henderson", 0.01m),
        new("KY-215", "Hickman County", "Hickman", 0.01m),
        new("KY-222", "Hopkins County", "Hopkins", 0.005m),
        new("KY-83", "Jackson County", "Jackson", 0.0185m),
        new("KY-85", "Jessamine County", "Jessamine", 0.01m),
        new("KY-86", "Johnson County", "Johnson", 0.005m),
        new("KY-87", "Kenton County", "Kenton", 0.007m),
        new("KY-88", "Knox County", "Knox", 0.01m),
        new("KY-90", "Laurel County", "Laurel", 0.01m),
        new("KY-LESLIE", "Leslie County", "Leslie", 0.01m),
        new("KY-95", "Lincoln County", "Lincoln", 0.01m),
        new("KY-99", "Livingston County", "Livingston", 0.01m),
        new("KY-100", "Logan County", "Logan", 0.0075m),
        new("KY-102", "Madison County", "Madison", 0.01m),
        new("KY-212", "Magoffin County", "Magoffin", 0.01m),
        new("KY-105", "Marion County", "Marion", 0.01m),
        new("KY-107", "Marshall County", "Marshall", 0.01m),
        new("KY-225", "Martin County", "Martin", 0.02m),
        new("KY-MASON", "Mason County", "Mason", 0.01m),
        new("KY-110", "McCracken County", "McCracken", 0.01m),
        new("KY-111", "McCreary County", "McCreary", 0.015m),
        new("KY-113", "McLean County", "McLean", 0.01m),
        new("KY-191", "Menifee County", "Menifee", 0.0125m),
        new("KY-114", "Mercer County", "Mercer", 0.01m),
        new("KY-115", "Metcalfe County", "Metcalfe", 0.01m),
        new("KY-119", "Monroe County", "Monroe", 0.01m),
        new("KY-120", "Montgomery County", "Montgomery", 0.02m),
        new("KY-MORGAN", "Morgan County", "Morgan", 0.015m),
        new("KY-125", "Nelson County", "Nelson", 0.005m),
        new("KY-127", "Nicholas County", "Nicholas", 0.01m),
        new("KY-130", "Ohio County", "Ohio", 0.0125m),
        new("KY-PENDLETON", "Pendleton County", "Pendleton", 0.01m),
        new("KY-207", "Perry County", "Perry", 0.01m),
        new("KY-196", "Pike County", "Pike", 0.01m),
        new("KY-138", "Powell County", "Powell", 0.0175m),
        new("KY-141", "Pulaski County", "Pulaski", 0.01m),
        new("KY-144", "Robertson County", "Robertson", 0.015m),
        new("KY-145", "Rockcastle County", "Rockcastle", 0.015m),
        new("KY-146", "Rowan County", "Rowan", 0.015m),
        new("KY-149", "Russell County", "Russell", 0.01m),
        new("KY-69", "Scott County", "Scott", 0.01m),
        new("KY-153", "Shelby County", "Shelby", 0.01m),
        new("KY-SIMPSON", "Simpson County", "Simpson", 0.0125m),
        new("KY-SPENCER", "Spencer County", "Spencer", 0.008m),
        new("KY-160", "Taylor County", "Taylor", 0.01m),
        new("KY-162", "Todd County", "Todd", 0.01m),
        new("KY-163", "Union County", "Union", 0.005m),
        new("KY-167", "Warren County", "Warren", 0.01m),
        new("KY-169", "Washington County", "Washington", 0.0075m),
        new("KY-WAYNE", "Wayne County", "Wayne", 0.009m),
        new("KY-172", "Whitley County", "Whitley", 0.01m),
        new("KY-WOLFE", "Wolfe County", "Wolfe", 0.0125m),
        new("KY-WOODFORD", "Woodford County", "Woodford", 0.015m),
    ];

    private static readonly City[] Cities =
    [
        new("KY-193", "Hartford", "Hartford city", 0.01m, 0.01m, ["Hartford city"], []),
        new("KY-203", "Corbin", "Corbin city", 0.01m, 0.01m, ["Corbin city"], []),
        new("KY-183", "Winchester", "Winchester city", 0.02m, 0.02m, ["Winchester city"], []),
        new("KY-229", "Vine Grove", "Vine Grove city", 0.02m, 0.02m, ["Vine Grove city"], []),
        new("KY-81", "Hopkinsville", "Hopkinsville city", 0.0195m, 0.0195m, ["Hopkinsville city"], []),
        new("KY-245", "Salem", "Salem city", 0.01m, 0.01m, ["Salem city"], []),
        new("KY-43", "Danville", "Danville city", 0.0125m, 0.0125m, ["Danville city"], []),
        new("KY-108", "Mayfield", "Mayfield city", 0.019m, 0.019m, ["Mayfield city"], []),
        new("KY-101", "Louisville Metro", "Louisville/Jefferson County metro government (balance)", 0.022m, 0.0145m,
            ["Louisville/Jefferson County metro government (balance)", "Louisville city"], ["Jefferson County"]),
    ];

    // The Secretary of State list notes a 15,000 cap on Nelson County's wages.
    private static readonly Dictionary<string, decimal> WageCaps = new() { ["KY-125"] = 15000m };

    public string State => "KY";

    public bool IsImplemented => true;

    public void Build(string sourcesFolder, string editionFolder, CensusFiles census)
    {
        var areas = new List<UsLocalAreaRates>();
        var collectors = new List<UsCollector>();
        var zips = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        var keys = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);

        foreach (County county in Counties)
        {
            string geoid = FindGeoid("county", county.Name, 1, 3, census);
            Add(areas, collectors, county.Id, county.Name, "county", county.Rate, county.Rate);
            Map(county.Id, zips, keys, [$"county:{geoid}"], census.ZipsForCounty(geoid));
        }

        foreach (City city in Cities)
        {
            var cityKeys = new List<string>();
            var cityZips = new List<string>();
            foreach (string place in city.Places)
            {
                string geoid = FindGeoid("place", place, 1, 5, census);
                cityKeys.Add($"place:{geoid}");
                cityZips.AddRange(census.ZipsForPlace(geoid));
            }

            foreach (string county in city.Counties)
            {
                string geoid = FindGeoid("county", county, 1, 3, census);
                cityKeys.Add($"county:{geoid}");
                cityZips.AddRange(census.ZipsForCounty(geoid));
            }

            Add(areas, collectors, city.Id, city.Name, "city", city.Rate, city.NonresidentRate);
            Map(city.Id, zips, keys, cityKeys, cityZips);
        }

        foreach ((string id, decimal cap) in WageCaps)
        {
            areas.Single(a => a.Id == id).Parameters = JsonSerializer.SerializeToElement(new { wageCap = cap });
        }

        var options = new JsonSerializerOptions(UsRateJson.Options)
        {
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };
        string folder = Path.Combine(editionFolder, "local");
        Directory.CreateDirectory(folder);
        var file = new
        {
            areas,
            collectors,
            zips = zips.ToDictionary(p => p.Key, p => p.Value.ToList()),
            census = keys.ToDictionary(p => p.Key, p => p.Value.ToList()),
        };
        File.WriteAllText(Path.Combine(folder, "KY.json"), JsonSerializer.Serialize(file, options) + "\n");
    }

    private static void Add(List<UsLocalAreaRates> areas, List<UsCollector> collectors, string id, string name, string kind, decimal rate, decimal nonresident)
    {
        areas.Add(new UsLocalAreaRates
        {
            Id = id,
            State = "KY",
            Name = name,
            Kind = kind,
            Family = "ky-occupational",
            ResidentRate = rate,
            NonresidentRate = nonresident,
            CollectorId = id,
        });

        // The sources give no deposit schedule for a district, so the collector lists none.
        collectors.Add(new UsCollector { Id = id, Name = $"{name} occupational tax district" });
    }

    private static void Map(string id, SortedDictionary<string, SortedSet<string>> zips, SortedDictionary<string, SortedSet<string>> keys,
        IEnumerable<string> censusKeys, IEnumerable<string> areaZips)
    {
        foreach (string key in censusKeys)
        {
            Of(keys, key).Add(id);
        }

        foreach (string zip in areaZips)
        {
            Of(zips, zip).Add(id);
        }
    }

    private static SortedSet<string> Of(SortedDictionary<string, SortedSet<string>> map, string key)
    {
        if (!map.TryGetValue(key, out var set))
        {
            set = new SortedSet<string>(StringComparer.Ordinal);
            map[key] = set;
        }

        return set;
    }

    // The Census files list names by GEOID only, so Kentucky's GEOIDs are tried until one carries the name.
    private static string FindGeoid(string kind, string name, int start, int digits, CensusFiles census)
    {
        int limit = (int)Math.Pow(10, digits);
        for (int i = start; i < limit; i++)
        {
            string geoid = StateFips + i.ToString().PadLeft(digits, '0');
            if (census.Name(kind, geoid) == name)
            {
                return geoid;
            }
        }

        throw new InvalidDataException($"The Census {kind} file has no Kentucky {name}.");
    }
}
