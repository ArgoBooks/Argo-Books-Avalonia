using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.UsPayrollRates.Census;

namespace ArgoBooks.UsPayrollRates.Local;

/// <summary>Michigan's income tax cities: rates and exemptions from Grand Rapids' list, the city names checked against Treasury's list, ZIP codes and Census keys from the Census files.</summary>
public partial class MILocalBuilder : ILocalBuilder
{
    private const string ListFile = "MI-GrandRapids-other-cities-with-income-tax.html";
    private const string TreasuryFile = "MI-Treasury-cities-imposing-income-tax.html";

    // The city page misspells Pontiac; every other name matches Treasury's list.
    private static readonly Dictionary<string, string> Spelling = new() { ["Pontaic"] = "Pontiac" };

    // Place GEOIDs read from the 2026 Census place gazetteer; the build checks each against the gazetteer's name.
    private static readonly Dictionary<string, string> Places = new()
    {
        ["Albion"] = "2600980", ["Battle Creek"] = "2605920", ["Benton Harbor"] = "2607520", ["Big Rapids"] = "2608300",
        ["Detroit"] = "2622000", ["East Lansing"] = "2624120", ["Flint"] = "2629000", ["Grand Rapids"] = "2634000",
        ["Grayling"] = "2634640", ["Hamtramck"] = "2636280", ["Highland Park"] = "2638180", ["Hudson"] = "2639720",
        ["Ionia"] = "2640860", ["Jackson"] = "2641420", ["Lansing"] = "2646000", ["Lapeer"] = "2646040",
        ["Muskegon"] = "2656320", ["Muskegon Heights"] = "2656360", ["Pontiac"] = "2665440", ["Port Huron"] = "2665820",
        ["Portland"] = "2665860", ["Saginaw"] = "2670520", ["Springfield"] = "2675700", ["Walker"] = "2682960",
    };

    public string State => "MI";

    public bool IsImplemented => true;

    public void Build(string sourcesFolder, string editionFolder, CensusFiles census)
    {
        string folder = Path.Combine(sourcesFolder, "local", "MI");
        List<City> cities = ReadCities(Path.Combine(folder, ListFile));
        CheckAgainstTreasury(cities, Path.Combine(folder, TreasuryFile));

        // Treasury takes over Flint's tax on January 1, 2027, so the 2027 editions pay Treasury.
        bool flintToTreasury = new DateTime(int.Parse(Path.GetFileName(editionFolder)[..4], CultureInfo.InvariantCulture), 1, 1) >= new DateTime(2027, 1, 1);

        var areas = new List<UsLocalAreaRates>();
        var collectors = new List<UsCollector>();
        var zips = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        var keys = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);

        foreach (City city in cities.OrderBy(c => c.Name, StringComparer.Ordinal))
        {
            string geoid = Places[city.Name];
            string? gazetteer = census.Name("place", geoid);
            if (gazetteer != $"{city.Name} city")
            {
                throw new InvalidDataException($"Census place {geoid} is '{gazetteer}', not '{city.Name} city'.");
            }

            string id = "MI-" + city.Name.Replace(" ", string.Empty).ToUpperInvariant();
            bool treasury = city.Name == "Detroit" || (city.Name == "Flint" && flintToTreasury);
            string collectorId = treasury ? "MI-TREASURY-" + city.Name.ToUpperInvariant() : id;
            collectors.Add(new UsCollector
            {
                Id = collectorId,
                Name = treasury ? $"Michigan Department of Treasury, City of {city.Name} income tax" : $"City of {city.Name} income tax",
                Deposits = city.Name == "Detroit"
                    ? [new UsDepositOption { Frequency = UsDepositFrequency.Monthly, Due = new UsDueRule { Rule = "dayOfNextMonth", Day = 15 } }]
                    : [],
            });

            areas.Add(new UsLocalAreaRates
            {
                Id = id,
                State = "MI",
                Name = city.Name,
                Kind = "city",
                Family = "mi-city",
                ResidentRate = city.Resident,
                NonresidentRate = city.Nonresident,
                CollectorId = collectorId,
                Parameters = JsonSerializer.SerializeToElement(new Dictionary<string, object>
                {
                    ["exemption"] = city.Exemption,
                    ["proratedForPartYear"] = city.Prorated,
                    ["acceptsCommonForm"] = city.CommonForm,
                    ["ordinanceEffective"] = city.Effective.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                }),
            });

            foreach (string zip in census.ZipsForPlace(geoid))
            {
                Add(zips, zip, id);
            }

            Add(keys, $"place:{geoid}", id);
        }

        var file = new Dictionary<string, object>
        {
            ["sources"] = new[]
            {
                new UsSource("Other Michigan Cities with Income Tax (rates, exemptions, ordinance dates)", "2026", "https://www.grandrapidsmi.gov/departments/fiscal-services/income-tax/other-michigan-cities-with-income-tax/"),
                new UsSource("Which cities impose an income tax? (the 24 cities; Flint administered by Treasury from January 1, 2027)", "2026", "https://www.michigan.gov/taxes/citytax/what-cities-impose-an-income-tax"),
                new UsSource("2026 City of Detroit Income Tax Withholding Guide, Form 5469 (Rev. 05-25)", "2026", "https://www.michigan.gov/taxes/-/media/Project/Websites/taxes/Forms/City-Withholding/TY2026/5469_ty2026.pdf"),
                new UsSource("Census 2020 ZCTA to place relationship file", "2020", "https://www.census.gov/geographies/reference-files/time-series/geo/relationship-files.html"),
            },
            ["areas"] = areas,
            ["collectors"] = collectors,
            ["zips"] = zips,
            ["census"] = keys,
        };
        var options = new JsonSerializerOptions(UsRateJson.Options)
        {
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };
        string target = Path.Combine(editionFolder, "local");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "MI.json"), JsonSerializer.Serialize(file, options) + Environment.NewLine, new UTF8Encoding(false));
    }

    private static void Add(IDictionary<string, List<string>> map, string key, string id)
    {
        if (!map.TryGetValue(key, out var list))
        {
            list = [];
            map[key] = list;
        }

        if (!list.Contains(id))
        {
            list.Add(id);
        }
    }

    private static string PageText(string path)
    {
        string html = File.ReadAllText(path);
        html = Regex.Replace(html, @"(?is)<(script|style)\b.*?</\1>", string.Empty);
        html = WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", "\n"));
        return string.Join("\n", html.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));
    }

    private static List<City> ReadCities(string path)
    {
        var cities = new List<City>();
        foreach (Match m in CityBlock().Matches(PageText(path)))
        {
            string name = m.Groups["name"].Value;
            name = Spelling.GetValueOrDefault(name, name);
            cities.Add(new City(
                name,
                DateTime.ParseExact(m.Groups["eff"].Value, "M/d/yyyy", CultureInfo.InvariantCulture),
                m.Groups["common"].Value == "Yes",
                decimal.Parse(m.Groups["ex"].Value.Replace(",", string.Empty), CultureInfo.InvariantCulture),
                m.Groups["pro"].Value == "Yes",
                decimal.Parse(m.Groups["res"].Value, CultureInfo.InvariantCulture) / 100m,
                decimal.Parse(m.Groups["non"].Value, CultureInfo.InvariantCulture) / 100m));
        }

        if (cities.Count != 24 || cities.Select(c => c.Name).Distinct().Count() != 24)
        {
            throw new InvalidDataException($"Expected 24 Michigan income tax cities in {path}, found {cities.Count}.");
        }

        return cities;
    }

    private static void CheckAgainstTreasury(List<City> cities, string path)
    {
        string text = PageText(path);
        foreach (City city in cities.Where(c => !text.Contains($"\n{c.Name}\n") && !text.Contains($"City of {c.Name}\n")))
        {
            throw new InvalidDataException($"{city.Name} is not on Treasury's list of income tax cities.");
        }
    }

    [GeneratedRegex(@"(?<name>[^\n]+)\nEffective Date of Ordinance\n(?<eff>[\d/]+)\nAccepts Common Form\n(?<common>Yes|No)\nExemption Amount\n(?<ex>[\d,]+)\nExemption is prorated for part-year residency\n(?<pro>Yes|No)\nResident Rate\n(?<res>[\d.]+)%\nNon-Resident Rate\n(?<non>[\d.]+)%")]
    private static partial Regex CityBlock();

    private record City(string Name, DateTime Effective, bool CommonForm, decimal Exemption, bool Prorated, decimal Resident, decimal Nonresident);
}
