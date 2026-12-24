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

/// <summary>
/// Builds Ohio's local file from The Finder's municipal, JEDD/JEDZ and school district rate tables, with the resident
/// credit rules of RITA and CCA members and the Census ZIP and school district maps.
/// </summary>
public partial class OHLocalBuilder : ILocalBuilder
{
    private const string Rita = "OH-RITA";
    private const string Cca = "OH-CCA";
    private const string SchoolCollector = "OH-SD";

    public string State => "OH";

    public bool IsImplemented => true;

    public void Build(string sourcesFolder, string editionFolder, CensusFiles census)
    {
        string folder = Path.Combine(sourcesFolder, "local", "OH");
        string edition = new DirectoryInfo(editionFolder).Name;
        int year = int.Parse(edition[..4], CultureInfo.InvariantCulture);
        string date = $"{year}{edition[5..]}01";

        var areas = new List<UsLocalAreaRates>();
        var collectors = new List<UsCollector> { RitaCollector(), CcaCollector(), SchoolDistrictCollector() };
        var zips = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        var maps = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);

        Dictionary<string, Credit> rita = ReadRita(Path.Combine(folder, $"RITA-tax-rates-{year}.json"), date);
        // CCA publishes one table at a time, so the newest one stands until the next is out.
        Dictionary<string, Credit> cca = ReadCca(Path.Combine(folder, "CCA-tax-rates.html"));

        var municipalities = ReadMunicipalRates(Path.Combine(folder, "OH-Finder-MuniRateTable.csv"), date);
        var byName = municipalities.GroupBy(m => Key(m.Value.Name)).ToDictionary(g => g.Key, g => g.Select(m => m.Key).ToList());
        var ritaCredit = Match(rita, municipalities, byName);
        var ccaCredit = Match(cca, municipalities, byName);

        foreach ((string code, (string name, decimal rate)) in municipalities.OrderBy(m => m.Key, StringComparer.Ordinal))
        {
            string id = $"OH-{code}";
            string collector = ritaCredit.ContainsKey(code) ? Rita : ccaCredit.ContainsKey(code) ? Cca : id;
            Credit? credit = ritaCredit.GetValueOrDefault(code) ?? ccaCredit.GetValueOrDefault(code);
            var area = new UsLocalAreaRates
            {
                Id = id,
                State = "OH",
                Name = Title(name),
                Kind = "municipality",
                Family = "oh-municipal",
                ResidentRate = rate,
                NonresidentRate = rate,
                CollectorId = collector,
            };
            if (credit != null)
            {
                area.Parameters = JsonSerializer.SerializeToElement(new { creditFactor = credit.Factor, creditLimit = credit.Limit });
            }

            areas.Add(area);
            if (collector == id)
            {
                collectors.Add(MunicipalCollector(id, $"{area.Name} municipal income tax"));
            }

            if (Place(census, code, name) is { } place)
            {
                Map(maps, $"place:{place}", id);
                foreach (string zip in census.ZipsForPlace(place))
                {
                    Map(zips, zip, id);
                }
            }
        }

        foreach ((string id, string name, decimal rate) in ReadJedds(Path.Combine(folder, "OH-Finder-JEDD-JEDZ-rates.csv"), date))
        {
            string areaId = $"OH-{id}";
            areas.Add(new UsLocalAreaRates
            {
                Id = areaId,
                State = "OH",
                Name = Title(name),
                Kind = "jedd",
                Family = "oh-municipal",
                ResidentRate = rate,
                NonresidentRate = rate,
                CollectorId = areaId,
            });
            collectors.Add(MunicipalCollector(areaId, $"{Title(name)} income tax"));
        }

        int districts = 0;
        int unmapped = 0;
        Dictionary<string, List<string>> census39 = SchoolDistrictsByKey(census);
        foreach (District d in ReadDistricts(Path.Combine(folder, "OH-Finder-SDRateTable.csv"), date))
        {
            string id = $"OH-{d.Number}";
            districts++;
            areas.Add(new UsLocalAreaRates
            {
                Id = id,
                State = "OH",
                Name = Title(d.Name),
                Kind = "schoolDistrict",
                Family = "oh-school-district",
                ResidentRate = d.Rate,
                NonresidentRate = d.Rate,
                CollectorId = SchoolCollector,
                Parameters = JsonSerializer.SerializeToElement(new { @base = d.Base }),
            });

            if (census39.TryGetValue(SchoolKey(d.Name), out List<string>? candidates) && Choose(census, candidates, d.Number) is { } geoid)
            {
                Map(maps, $"unsd:{geoid}", id);
                foreach (string zip in census.ZipsForSchoolDistrict(geoid))
                {
                    Map(zips, zip, id);
                }
            }
            else
            {
                unmapped++;
            }
        }

        Console.WriteLine($"OH {edition}: {municipalities.Count} municipalities ({ritaCredit.Count} RITA, {ccaCredit.Count} CCA), {districts} school districts ({unmapped} without a Census match), {areas.Count} areas.");
        Directory.CreateDirectory(Path.Combine(editionFolder, "local"));
        var file = new LocalOut
        {
            Areas = areas,
            Collectors = collectors,
            Zips = zips.ToDictionary(p => p.Key, p => p.Value.ToList()),
            Census = maps.ToDictionary(p => p.Key, p => p.Value.ToList()),
        };
        var options = new JsonSerializerOptions(UsRateJson.Options) { WriteIndented = true };
        File.WriteAllText(Path.Combine(editionFolder, "local", "OH.json"), JsonSerializer.Serialize(file, options) + "\n", new UTF8Encoding(false));
    }

    private static void Map(SortedDictionary<string, SortedSet<string>> map, string key, string id)
    {
        if (!map.TryGetValue(key, out var set))
        {
            set = new SortedSet<string>(StringComparer.Ordinal);
            map[key] = set;
        }

        set.Add(id);
    }

    private static UsCollector MunicipalCollector(string id, string name) => new()
    {
        Id = id,
        Name = name,
        Deposits = MonthlyOrQuarterly(),
    };

    private static List<UsDepositOption> MonthlyOrQuarterly() =>
    [
        new() { Frequency = UsDepositFrequency.Monthly, Due = new UsDueRule { Rule = "dayOfNextMonth", Day = 15 } },
        new() { Frequency = UsDepositFrequency.Quarterly, Due = new UsDueRule { Rule = "lastDayOfMonthAfterQuarter" } },
    ];

    private static UsCollector RitaCollector() => new() { Id = Rita, Name = "Regional Income Tax Agency (RITA)", Deposits = MonthlyOrQuarterly() };

    // The CCA return is due the 15th for monthly filers, the 3rd banking day after the 15th and month end for semimonthly, and the last day of the month after the quarter.
    private static UsCollector CcaCollector()
    {
        UsCollector collector = new() { Id = Cca, Name = "Central Collection Agency (CCA)", Deposits = MonthlyOrQuarterly() };
        collector.Deposits.Insert(1, new UsDepositOption { Frequency = UsDepositFrequency.SemiMonthly, Due = new UsDueRule { Rule = "semiMonthly", Days = 3 } });
        return collector;
    }

    private static UsCollector SchoolDistrictCollector() =>
        new() { Id = SchoolCollector, Name = "Ohio Department of Taxation, school district income tax", Deposits = MonthlyOrQuarterly() };

    private record Credit(decimal Factor, decimal Limit);

    private record District(string Number, string Name, decimal Rate, string Base);

    private static Dictionary<string, (string Name, decimal Rate)> ReadMunicipalRates(string path, string date)
    {
        var best = new Dictionary<string, (string Start, string Name, decimal Rate)>();
        foreach (string line in File.ReadLines(path, Encoding.UTF8))
        {
            string[] f = line.Trim().TrimStart('﻿').Split(',');
            if (f.Length < 5 || string.CompareOrdinal(f[0], date) > 0 || string.CompareOrdinal(f[1], date) < 0)
            {
                continue;
            }

            if (!best.TryGetValue(f[2], out var current) || string.CompareOrdinal(f[0], current.Start) > 0)
            {
                best[f[2]] = (f[0], f[3], decimal.Parse(f[4], CultureInfo.InvariantCulture));
            }
        }

        return best.Where(b => b.Value.Rate > 0).ToDictionary(b => b.Key, b => (b.Value.Name, b.Value.Rate));
    }

    private static List<(string Id, string Name, decimal Rate)> ReadJedds(string path, string date)
    {
        var best = new Dictionary<string, (string Start, string Name, decimal Rate)>();
        foreach (string line in File.ReadLines(path, Encoding.UTF8).Skip(1))
        {
            string[] f = line.Trim().TrimStart('﻿').Split(',');
            if (f.Length < 5 || string.CompareOrdinal(f[0], date) > 0 || string.CompareOrdinal(f[1], date) < 0)
            {
                continue;
            }

            if (!best.TryGetValue(f[2], out var current) || string.CompareOrdinal(f[0], current.Start) > 0)
            {
                best[f[2]] = (f[0], f[3], decimal.Parse(f[4], CultureInfo.InvariantCulture) / 100m);
            }
        }

        return best.Where(b => b.Value.Rate > 0).OrderBy(b => b.Key, StringComparer.Ordinal).Select(b => (b.Key, b.Value.Name, b.Value.Rate)).ToList();
    }

    private static List<District> ReadDistricts(string path, string date)
    {
        var best = new Dictionary<string, (string Start, string Name, decimal Rate)>();
        foreach (string line in File.ReadLines(path, Encoding.UTF8))
        {
            string[] f = line.Trim().TrimStart('﻿').Split(',');
            if (f.Length < 6 || string.CompareOrdinal(f[0], date) > 0 || string.CompareOrdinal(f[1], date) < 0)
            {
                continue;
            }

            if (!best.TryGetValue(f[3], out var current) || string.CompareOrdinal(f[0], current.Start) > 0)
            {
                best[f[3]] = (f[0], f[4], decimal.Parse(f[5], CultureInfo.InvariantCulture));
            }
        }

        var districts = new List<District>();
        foreach ((string number, (string _, string name, decimal rate)) in best.OrderBy(b => b.Key, StringComparer.Ordinal))
        {
            if (rate <= 0)
            {
                continue;
            }

            // The Finder writes the base in the name, and a few names spell it out with a year range.
            string upper = name.ToUpperInvariant();
            string tax = upper.Contains("TRADIT") ? "traditional" : upper.Contains("EARNED") ? "earned" : string.Empty;
            if (tax.Length == 0)
            {
                throw new InvalidDataException($"The Finder school district {number} {name} does not say its tax base.");
            }

            districts.Add(new District(number, BaseMarker().Replace(name, string.Empty).Trim(), rate, tax));
        }

        return districts;
    }

    [GeneratedRegex(@"\s*\((?:[^()]*(?:TRADIT|EARNED)[^()]*)\)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex BaseMarker();

    // RITA's feed is a flat list: five header cells, then name, code, rate, credit factor and credit limit for each member.
    private static Dictionary<string, Credit> ReadRita(string path, string date)
    {
        var members = new Dictionary<string, Credit>();
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
        string[] cells = doc.RootElement.EnumerateArray().Select(e => Clean(e.GetString() ?? string.Empty)).ToArray();
        for (int i = 5; i + 4 < cells.Length; i += 5)
        {
            string name = cells[i];
            if (cells[i + 1].Length == 0 || name.StartsWith("New Tax", StringComparison.OrdinalIgnoreCase) || name.Contains("JED", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            Match added = NewAsOf().Match(name);
            if (added.Success && DateTime.ParseExact(added.Groups[1].Value, "MM/dd/yyyy", CultureInfo.InvariantCulture)
                    .ToString("yyyyMMdd", CultureInfo.InvariantCulture).CompareTo(date) > 0)
            {
                continue;
            }

            // RITA's credit rate caps the wages times rate before the factor applies, so the stored limit is factor times rate, the cap CCA lists, without trailing zeros.
            decimal factor = Percent(cells[i + 3]);
            members[NewAsOf().Replace(name, string.Empty).Replace("*", string.Empty).Trim()] =
                new Credit(factor, (factor * Percent(cells[i + 4])) / 1.000000000000000000000000000000000m);
        }

        return members;
    }

    // CCA's page lists municipality, must file, rate, credit and limit in turn; a "*" credit is limited only by the limit.
    private static Dictionary<string, Credit> ReadCca(string path)
    {
        string text = WebUtility.HtmlDecode(Regex.Replace(Regex.Replace(File.ReadAllText(path, Encoding.UTF8), "(?s)<script.*?</script>|<style.*?</style>", string.Empty), "<[^>]+>", "\n"));
        string[] lines = text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
        int start = Array.IndexOf(lines, "Credit Limit") + 1;
        var members = new Dictionary<string, Credit>();
        for (int i = start; i + 4 < lines.Length && lines[i] != "*" && !lines[i].StartsWith('*'); i += 5)
        {
            string name = lines[i];
            if (name.Contains("**") || lines[i + 3] == "--")
            {
                continue;
            }

            decimal factor = lines[i + 3] == "*" ? 1m : Percent(lines[i + 3]);
            members[name] = new Credit(factor, Percent(lines[i + 4]));
        }

        return members;
    }

    private static Dictionary<string, Credit> Match(Dictionary<string, Credit> members, Dictionary<string, (string Name, decimal Rate)> municipalities,
        Dictionary<string, List<string>> byName)
    {
        var matched = new Dictionary<string, Credit>();
        foreach ((string name, Credit credit) in members)
        {
            string key = Key(name);
            if (key == "oakwoodpauldingcounty")
            {
                key = "oakwoodpaulding";
            }

            if (byName.TryGetValue(key, out var codes) && codes.Count == 1)
            {
                matched[codes[0]] = credit;
            }
            else
            {
                Console.WriteLine($"  credit rules not matched to one Finder municipality: {name}");
            }
        }

        return matched;
    }

    private static string Clean(string cell) => WebUtility.HtmlDecode(Regex.Replace(cell, "<[^>]+>", string.Empty)).Replace(' ', ' ').Trim();

    private static decimal Percent(string text) => decimal.Parse(text.TrimEnd('%').Trim(), CultureInfo.InvariantCulture) / 100m;

    [GeneratedRegex(@"\s*New as of (\d\d/\d\d/\d{4})", RegexOptions.IgnoreCase)]
    private static partial Regex NewAsOf();

    private static string Key(string name)
    {
        string s = name.ToLowerInvariant().Replace("mt.", "mount").Replace("mt ", "mount ").Replace("st.", "st").Replace("saint", "st");
        s = Regex.Replace(s, @"\bvillage\b", string.Empty);
        return Regex.Replace(s, "[^a-z0-9]", string.Empty);
    }

    private static string Title(string name)
    {
        var words = Regex.Split(name.ToLowerInvariant(), @"(?<=[\s\-/(.])");
        var keep = new HashSet<string> { "lsd", "csd", "evsd", "sd", "jedd", "jedz", "ii", "iii", "iv", "vi", "vii", "viii", "ix", "ohio", "co." };
        var result = new StringBuilder();
        foreach (string part in words)
        {
            string trimmed = part.Trim(' ', '-', '/', '(', ')');
            if (keep.Contains(trimmed) && trimmed != "ohio" && trimmed != "co.")
            {
                result.Append(part.Replace(trimmed, trimmed.ToUpperInvariant()));
            }
            else
            {
                result.Append(part.Length > 0 ? char.ToUpperInvariant(part[0]) + part[1..] : part);
            }
        }

        return result.ToString().Replace("(Co.", "(Co.");
    }

    // A district's key is its name without the type word, plus a one letter type, so "BLUFFTON EVSD" meets "Bluffton Exempted Village School District".
    private static string SchoolKey(string finderName)
    {
        string s = Regex.Replace(finderName.ToLowerInvariant().Replace("community", string.Empty), @"\s*\(.*?co\.?\)", string.Empty);
        s = Regex.Replace(s, @"\(.*?\)", string.Empty).Trim();
        s = s.Replace("twp.", "township").Replace("twp", "township").Replace("st.", "st");
        string type = string.Empty;
        foreach ((string abbreviation, string code) in new[] { (" evsd", "ev"), (" lsd", "l"), (" csd", "c"), (" sd", "") })
        {
            if (s.EndsWith(abbreviation, StringComparison.Ordinal))
            {
                s = s[..^abbreviation.Length];
                type = code;
                break;
            }
        }

        return Regex.Replace(s, "[^a-z0-9]", string.Empty) + "|" + type;
    }

    private static Dictionary<string, List<string>> SchoolDistrictsByKey(CensusFiles census)
    {
        var keys = new Dictionary<string, List<string>>();
        for (int n = 3900000; n < 3920000; n++)
        {
            string geoid = n.ToString(CultureInfo.InvariantCulture);
            string? name = census.Name("unsd", geoid);
            if (name == null)
            {
                continue;
            }

            string lower = name.ToLowerInvariant();
            string type = string.Empty;
            foreach ((string phrase, string code) in new[] { (" exempted village school district", "ev"), (" local school district", "l"), (" city school district", "c"), (" school district", "") })
            {
                if (lower.EndsWith(phrase, StringComparison.Ordinal))
                {
                    lower = lower[..^phrase.Length];
                    type = code;
                    break;
                }
            }

            string key = Regex.Replace(lower.Replace("st.", "st").Replace("community", string.Empty), "[^a-z0-9]", string.Empty) + "|" + type;
            if (!keys.TryGetValue(key, out List<string>? geoids))
            {
                keys[key] = geoids = [];
            }

            geoids.Add(geoid);
        }

        return keys;
    }

    // Districts sharing a name are told apart by the county in the Finder number, whose first two digits are the county's place in Ohio's alphabetical list.
    private static string? Choose(CensusFiles census, List<string> candidates, string finderNumber)
    {
        if (candidates.Count == 1)
        {
            return candidates[0];
        }

        int order = int.Parse(finderNumber[..2], CultureInfo.InvariantCulture);
        var countyZips = census.ZipsForCounty($"39{order * 2 - 1:000}").ToHashSet();
        var scored = candidates
            .Select(g => (Geoid: g, Shared: census.ZipsForSchoolDistrict(g).Count(countyZips.Contains)))
            .OrderByDescending(s => s.Shared)
            .ToList();
        return scored[0].Shared > 0 && scored[0].Shared > scored[1].Shared ? scored[0].Geoid : null;
    }

    // The Finder numbers a municipality by its Census place code, except where the Census has since renumbered it, which the name then finds.
    private static string? Place(CensusFiles census, string code, string finderName)
    {
        string place = "39" + code;
        if (census.Name("place", place) != null)
        {
            return place;
        }

        string key = PlaceKey(finderName);
        var matches = census.Names("place")
            .Where(p => p.Key.StartsWith("39", StringComparison.Ordinal) && PlaceKey(p.Value) == key)
            .Select(p => p.Key)
            .ToList();
        return matches.Count == 1 ? matches[0] : null;
    }

    private static string PlaceKey(string name) =>
        Regex.Replace(Regex.Replace(name.ToLowerInvariant(), @"\b(city|village|town)\b", string.Empty), "[^a-z0-9]", string.Empty);

    private class LocalOut
    {
        [JsonPropertyName("areas")]
        public List<UsLocalAreaRates> Areas { get; set; } = [];

        [JsonPropertyName("collectors")]
        public List<UsCollector> Collectors { get; set; } = [];

        [JsonPropertyName("zips")]
        public Dictionary<string, List<string>> Zips { get; set; } = [];

        [JsonPropertyName("census")]
        public Dictionary<string, List<string>> Census { get; set; } = [];
    }
}
