using System.Text.Json;
using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.UsPayrollRates.Census;

namespace ArgoBooks.UsPayrollRates.Local;

/// <summary>
/// Indiana's county income tax on wages. Rates are the Department of Revenue's Departmental Notice #1: R47 effective Oct. 1, 2026
/// for the 2026-07 edition and R48 effective Jan. 1, 2027 for the 2027-01 edition. The notice is a PDF, so its table is entered below.
/// </summary>
public class INLocalBuilder : ILocalBuilder
{
    private const string StateFips = "18";
    private const string CollectorId = "IN-DOR";

    // The state adjusted gross income rate each notice states, which the calculator divides the state withholding by to find the county's wage base.
    private static readonly Dictionary<string, decimal> StateRates = new() { ["2026-07"] = 0.0295m, ["2027-01"] = 0.029m };

    private record County(string Code, string Name, decimal Rate2026, decimal Rate2027);

    // The county code is the notice's own, which is also the area id's suffix.
    private static readonly County[] Counties =
    [
        new("01", "Adams", 0.016m, 0.016m),
        new("02", "Allen", 0.0159m, 0.0159m),
        new("03", "Bartholomew", 0.0175m, 0.0175m),
        new("04", "Benton", 0.0179m, 0.0179m),
        new("05", "Blackford", 0.025m, 0.025m),
        new("06", "Boone", 0.0171m, 0.0171m),
        new("07", "Brown", 0.025234m, 0.025234m),
        new("08", "Carroll", 0.024733m, 0.024733m),
        new("09", "Cass", 0.0295m, 0.0295m),
        new("10", "Clark", 0.02m, 0.02m),
        new("11", "Clay", 0.0235m, 0.0235m),
        new("12", "Clinton", 0.0265m, 0.0265m),
        new("13", "Crawford", 0.0165m, 0.0165m),
        new("14", "Daviess", 0.015m, 0.015m),
        new("15", "Dearborn", 0.014m, 0.014m),
        new("16", "Decatur", 0.0245m, 0.0245m),
        new("17", "DeKalb", 0.0213m, 0.0213m),
        new("18", "Delaware", 0.015m, 0.015m),
        new("19", "Dubois", 0.012m, 0.012m),
        new("20", "Elkhart", 0.02m, 0.02m),
        new("21", "Fayette", 0.0282m, 0.0282m),
        new("22", "Floyd", 0.0189m, 0.0189m),
        new("23", "Fountain", 0.021m, 0.021m),
        new("24", "Franklin", 0.017m, 0.017m),
        new("25", "Fulton", 0.0288m, 0.0288m),
        new("26", "Gibson", 0.013m, 0.013m),
        new("27", "Grant", 0.0275m, 0.0275m),
        new("28", "Greene", 0.0235m, 0.0235m),
        new("29", "Hamilton", 0.011m, 0.011m),
        new("30", "Hancock", 0.0194m, 0.0194m),
        new("31", "Harrison", 0.01m, 0.01m),
        new("32", "Hendricks", 0.017m, 0.017m),
        new("33", "Henry", 0.0202m, 0.0202m),
        new("34", "Howard", 0.0235m, 0.0235m),
        new("35", "Huntington", 0.0195m, 0.0195m),
        new("36", "Jackson", 0.021m, 0.021m),
        new("37", "Jasper", 0.02864m, 0.02864m),
        new("38", "Jay", 0.025m, 0.025m),
        new("39", "Jefferson", 0.0103m, 0.0103m),
        new("40", "Jennings", 0.025m, 0.025m),
        new("41", "Johnson", 0.014m, 0.014m),
        new("42", "Knox", 0.017m, 0.017m),
        new("43", "Kosciusko", 0.01m, 0.01m),
        new("44", "LaGrange", 0.0165m, 0.0165m),
        new("45", "Lake", 0.015m, 0.015m),
        new("46", "LaPorte", 0.0145m, 0.0165m),
        new("47", "Lawrence", 0.0175m, 0.0175m),
        new("48", "Madison", 0.0225m, 0.0225m),
        new("49", "Marion", 0.0202m, 0.0202m),
        new("50", "Marshall", 0.0125m, 0.0125m),
        new("51", "Martin", 0.025m, 0.025m),
        new("52", "Miami", 0.0254m, 0.024m),
        new("53", "Monroe", 0.0214m, 0.02205m),
        new("54", "Montgomery", 0.0265m, 0.0265m),
        new("55", "Morgan", 0.0272m, 0.0272m),
        new("56", "Newton", 0.01m, 0.01m),
        new("57", "Noble", 0.0175m, 0.0175m),
        new("58", "Ohio", 0.02m, 0.02m),
        new("59", "Orange", 0.0175m, 0.0175m),
        new("60", "Owen", 0.025m, 0.025m),
        new("61", "Parke", 0.0265m, 0.0265m),
        new("62", "Perry", 0.014m, 0.014m),
        new("63", "Pike", 0.012m, 0.012m),
        new("64", "Porter", 0.005m, 0.005m),
        new("65", "Posey", 0.0145m, 0.0145m),
        new("66", "Pulaski", 0.0285m, 0.0285m),
        new("67", "Putnam", 0.023m, 0.023m),
        new("68", "Randolph", 0.03m, 0.03m),
        new("69", "Ripley", 0.0238m, 0.0238m),
        new("70", "Rush", 0.0215m, 0.0215m),
        new("71", "St. Joseph", 0.0175m, 0.0175m),
        new("72", "Scott", 0.0216m, 0.0216m),
        new("73", "Shelby", 0.017m, 0.017m),
        new("74", "Spencer", 0.008m, 0.008m),
        new("75", "Starke", 0.0171m, 0.0171m),
        new("76", "Steuben", 0.0199m, 0.0199m),
        new("77", "Sullivan", 0.017m, 0.017m),
        new("78", "Switzerland", 0.0145m, 0.0145m),
        new("79", "Tippecanoe", 0.0128m, 0.0138m),
        new("80", "Tipton", 0.026m, 0.026m),
        new("81", "Union", 0.0275m, 0.0275m),
        new("82", "Vanderburgh", 0.0125m, 0.0125m),
        new("83", "Vermillion", 0.015m, 0.015m),
        new("84", "Vigo", 0.02m, 0.02m),
        new("85", "Wabash", 0.029m, 0.029m),
        new("86", "Warren", 0.0212m, 0.0212m),
        new("87", "Warrick", 0.01m, 0.01m),
        new("88", "Washington", 0.02m, 0.02m),
        new("89", "Wayne", 0.0125m, 0.0125m),
        new("90", "Wells", 0.021m, 0.021m),
        new("91", "White", 0.0232m, 0.0232m),
        new("92", "Whitley", 0.016829m, 0.016829m),
    ];

    public string State => "IN";

    public bool IsImplemented => true;

    public void Build(string sourcesFolder, string editionFolder, CensusFiles census)
    {
        string edition = Path.GetFileName(editionFolder.TrimEnd('/', '\\'));
        if (!StateRates.TryGetValue(edition, out decimal stateRate))
        {
            throw new InvalidOperationException($"Indiana has no Departmental Notice #1 entered for edition {edition}.");
        }

        var areas = new List<UsLocalAreaRates>();
        var zips = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        var keys = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        foreach (County county in Counties)
        {
            string id = $"IN-{county.Code}";
            decimal rate = edition == "2026-07" ? county.Rate2026 : county.Rate2027;
            areas.Add(new UsLocalAreaRates
            {
                Id = id,
                State = "IN",
                Name = $"{county.Name} County",
                Kind = "county",
                Family = "in-county",
                ResidentRate = rate,
                NonresidentRate = rate,
                CollectorId = CollectorId,
                Parameters = JsonSerializer.SerializeToElement(new { stateRate }),
            });

            string geoid = FindGeoid($"{county.Name} County", census);
            Of(keys, $"county:{geoid}").Add(id);
            foreach (string zip in census.ZipsForCounty(geoid))
            {
                Of(zips, zip).Add(id);
            }
        }

        // County tax is withheld and filed with the state's withholding, and the Department's filing deadlines page gives the WH-1 dates.
        var collectors = new List<UsCollector>
        {
            new()
            {
                Id = CollectorId,
                Name = "Indiana Department of Revenue",
                Deposits =
                [
                    new UsDepositOption { Frequency = UsDepositFrequency.Monthly, Due = new UsDueRule { Rule = "dayOfNextMonth", Day = 20 } },
                    new UsDepositOption { Frequency = UsDepositFrequency.Annually, Due = new UsDueRule { Rule = "annual", Month = 1, Day = 31 } },
                ],
            },
        };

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
        File.WriteAllText(Path.Combine(folder, "IN.json"), JsonSerializer.Serialize(file, options) + "\n");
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

    // Indiana's county FIPS codes are the odd numbers 001 to 183, and the Census files list names by GEOID only.
    private static string FindGeoid(string name, CensusFiles census)
    {
        for (int i = 1; i <= 183; i += 2)
        {
            string geoid = StateFips + i.ToString().PadLeft(3, '0');
            if (string.Equals(census.Name("county", geoid), name, StringComparison.OrdinalIgnoreCase))
            {
                return geoid;
            }
        }

        throw new InvalidDataException($"The Census files have no Indiana county named {name}.");
    }
}
