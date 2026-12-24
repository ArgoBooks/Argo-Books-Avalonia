using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.UsPayrollRates.Census;

namespace ArgoBooks.UsPayrollRates.Local;

/// <summary>
/// Builds local/PA.json from the DCED Real-Time Register export (the Official Register export for 2027 editions): one earned income tax area and, where a local services tax
/// is charged, one LST area for every PSD code, with the tax collectors, ZIP codes and Census county subdivisions.
/// </summary>
public class PALocalBuilder : ILocalBuilder
{
    private const string RegisterFile = "PA-DCED-EIT-LST-register-realtime.csv";

    // The Official Register as of 2026-12-15 holds the rates effective on 2027-01-01.
    private const string Register2027File = "PA-DCED-EIT-LST-official-register-2027.csv";

    // Column positions in the register export, whose headers are generic report box names.
    private const int County = 1;
    private const int Municipality = 3;
    private const int SchoolDistrict = 5;
    private const int NonresidentRate = 6;
    private const int NonresidentDate = 7;
    private const int ResidentRate = 8;
    private const int ResidentDate = 9;
    private const int SchoolEitRate = 10;
    private const int SchoolEitDate = 11;
    private const int SchoolPitRate = 12;
    private const int MunicipalLst = 16;
    private const int SchoolLst = 18;
    private const int TotalLst = 20;
    private const int LstExemption = 21;
    private const int EitCollector = 23;
    private const int MunicipalLstCollector = 37;
    private const int SchoolLstCollector = 51;
    private const int PsdCode = 65;
    private const int Columns = 68;

    private static readonly string[] CountyTypes = ["TOWNSHIP", "BOROUGH", "CITY", "TOWN", "MUNICIPALITY"];

    // Philadelphia's wage tax sits outside Act 32, so the calculator handles its PSD apart from the higher-of rule.
    private const string PhiladelphiaPsd = "510101";

    private const string PhiladelphiaCollector = "CITY OF PHILADELPHIA";

    public string State => "PA";

    public bool IsImplemented => true;

    public void Build(string sourcesFolder, string editionFolder, CensusFiles census)
    {
        string edition = Path.GetFileName(editionFolder.TrimEnd('\\', '/'));
        DateTime editionEnd = EditionEnd(edition);
        string register = Path.Combine(sourcesFolder, "local", "PA", edition.StartsWith("2027", StringComparison.Ordinal) ? Register2027File : RegisterFile);
        if (!File.Exists(register))
        {
            throw new FileNotFoundException($"The Pennsylvania register export is missing: {register}", register);
        }

        List<string[]> rows = ReadCsv(register).Skip(1).Where(r => r.Length >= Columns).ToList();
        Dictionary<string, List<Subdivision>> cousubs = LoadCountySubdivisions(sourcesFolder, census);

        var areas = new List<UsLocalAreaRates>();
        var collectors = new Dictionary<string, UsCollector>();
        var zips = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        var censusMap = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        var idsByPsd = new Dictionary<string, List<string>>();
        int unmatched = 0;

        foreach (string[] row in rows)
        {
            string psd = row[PsdCode];
            if (psd.Length != 6)
            {
                continue;
            }

            // A municipality in two counties appears once for each, with the same PSD code and rates, so its areas are made once and mapped in both counties.
            if (idsByPsd.TryGetValue(psd, out List<string>? made))
            {
                if (made.Count > 0)
                {
                    unmatched += MapMunicipality(census, cousubs, row, made, zips, censusMap) ? 0 : 1;
                }

                continue;
            }

            string name = $"{Title(row[Municipality])} ({Title(row[SchoolDistrict])})";
            decimal resident = Component(row, ResidentRate, ResidentDate, editionEnd)
                + Component(row, SchoolEitRate, SchoolEitDate, editionEnd)
                + Rate(row[SchoolPitRate]);
            decimal nonresident = Component(row, NonresidentRate, NonresidentDate, editionEnd);
            string eitCollector = AddCollector(collectors, FirstNonEmpty(row[EitCollector], row[MunicipalLstCollector], row[SchoolLstCollector]));

            var ids = new List<string>();
            if (eitCollector.Length > 0 && (resident > 0 || nonresident > 0))
            {
                areas.Add(new UsLocalAreaRates
                {
                    Id = $"PA-{psd}",
                    State = "PA",
                    Name = name,
                    Kind = "eit",
                    Family = psd == PhiladelphiaPsd ? "pa-philadelphia" : "pa-eit",
                    ResidentRate = resident,
                    NonresidentRate = nonresident,
                    CollectorId = eitCollector,
                });
                ids.Add($"PA-{psd}");
            }

            decimal lst = Decimal(row[TotalLst]);
            string lstCollector = AddCollector(collectors, FirstNonEmpty(
                Decimal(row[MunicipalLst]) > 0 ? row[MunicipalLstCollector] : string.Empty,
                Decimal(row[SchoolLst]) > 0 ? row[SchoolLstCollector] : string.Empty,
                row[MunicipalLstCollector],
                row[SchoolLstCollector],
                row[EitCollector]));
            if (lst > 0 && lstCollector.Length > 0)
            {
                areas.Add(new UsLocalAreaRates
                {
                    Id = $"PA-{psd}-LST",
                    State = "PA",
                    Name = $"{name} local services tax",
                    Kind = "lst",
                    Family = "pa-lst",
                    FlatAmount = lst,
                    FlatPer = "year",
                    Threshold = Decimal(row[LstExemption]),
                    CollectorId = lstCollector,
                });
                ids.Add($"PA-{psd}-LST");
            }

            idsByPsd[psd] = ids;
            if (ids.Count > 0)
            {
                unmatched += MapMunicipality(census, cousubs, row, ids, zips, censusMap) ? 0 : 1;
            }
        }

        Write(editionFolder, areas, collectors.Values.OrderBy(c => c.Id, StringComparer.Ordinal).ToList(), zips, censusMap);
        Console.WriteLine($"PA {edition}: {areas.Count} areas, {collectors.Count} collectors, {zips.Count} ZIP codes, {censusMap.Count} county subdivisions, {unmatched} municipalities without a Census match.");
    }

    private static DateTime EditionEnd(string edition)
    {
        if (edition.Length != 7 || !int.TryParse(edition[..4], out int year))
        {
            throw new ArgumentException($"'{edition}' is not an edition id such as 2026-07.");
        }

        return edition.EndsWith("01", StringComparison.Ordinal) ? new DateTime(year, 6, 30) : new DateTime(year, 12, 31);
    }

    // The address lookup answers with the current Census code and the ZIP file holds the 2020 one, so both are mapped where they differ.
    private static bool MapMunicipality(CensusFiles census, Dictionary<string, List<Subdivision>> cousubs, string[] row, List<string> ids,
        SortedDictionary<string, List<string>> zips, SortedDictionary<string, List<string>> censusMap)
    {
        List<string> geoids = Match(cousubs, row[County], row[Municipality]);
        foreach (string geoid in geoids)
        {
            Add(censusMap, $"cousub:{geoid}", ids);
            foreach (string zip in census.ZipsForCountySubdivision(geoid))
            {
                Add(zips, zip, ids);
            }
        }

        return geoids.Count > 0;
    }

    // A rate dated after the edition ends is a levy that starts later, so the edition charges nothing for it.
    private static decimal Component(string[] row, int rateColumn, int dateColumn, DateTime editionEnd)
    {
        string date = row[dateColumn].Trim();
        if (date.Length > 0
            && DateTime.TryParseExact(date, "MM/dd/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime from)
            && from > editionEnd)
        {
            return 0m;
        }

        return Rate(row[rateColumn]);
    }

    // The register lists rates as percents.
    private static decimal Rate(string text) => Decimal(text) / 100m;

    private static decimal Decimal(string text) =>
        decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out decimal value) ? value : 0m;

    private static string FirstNonEmpty(params string[] values) =>
        values.Select(v => v.Trim()).FirstOrDefault(v => v.Length > 0) ?? string.Empty;

    private static string AddCollector(Dictionary<string, UsCollector> collectors, string name)
    {
        if (name.Length == 0)
        {
            return string.Empty;
        }

        string id = "PA-" + new string(name.ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
        if (!collectors.ContainsKey(id))
        {
            collectors[id] = new UsCollector
            {
                Id = id,
                Name = name,
                Deposits = string.Equals(name, PhiladelphiaCollector, StringComparison.OrdinalIgnoreCase)
                    ? PhiladelphiaDeposits()
                    :
                    [
                        new UsDepositOption
                        {
                            Frequency = UsDepositFrequency.Quarterly,
                            Due = new UsDueRule { Rule = "dayOfMonthAfterQuarter", Day = 30 },
                        },
                    ],
            };
        }

        return id;
    }

    // Philadelphia puts most employers on monthly wage tax payments due the 15th of the next month; paying monthly is never late for a quarterly filer.
    private static List<UsDepositOption> PhiladelphiaDeposits() =>
    [
        new UsDepositOption { Frequency = UsDepositFrequency.Monthly, Due = new UsDueRule { Rule = "dayOfNextMonth", Day = 15 } },
        new UsDepositOption { Frequency = UsDepositFrequency.Quarterly, Due = new UsDueRule { Rule = "lastDayOfMonthAfterQuarter" } },
    ];

    private static void Add(IDictionary<string, List<string>> map, string key, List<string> ids)
    {
        if (!map.TryGetValue(key, out List<string>? list))
        {
            list = [];
            map[key] = list;
        }

        foreach (string id in ids.Where(id => !list.Contains(id)))
        {
            list.Add(id);
        }
    }

    private static string Title(string text) =>
        CultureInfo.InvariantCulture.TextInfo.ToTitleCase(text.Trim().ToLowerInvariant())
            .Replace(" S D", " SD", StringComparison.Ordinal);

    private static string Squash(string text)
    {
        string upper = new string(text.ToUpperInvariant().Where(c => char.IsLetterOrDigit(c) || c == ' ').ToArray());
        return string.Concat(upper.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w switch { "MT" => "MOUNT", "ST" => "SAINT", _ => w }));
    }

    // The register's name without its township, borough or city ending.
    private static string BaseName(string name)
    {
        string[] words = name.Trim().ToUpperInvariant().Replace(".", string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length > 1 && words[^1] is "TWP" or "BORO" or "CITY" or "TOWNSHIP" or "BOROUGH" or "TOWN")
        {
            words = words[..^1];
        }

        return string.Join(' ', words);
    }

    private static string? Type(string name)
    {
        string last = name.Trim().ToUpperInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? string.Empty;
        return last switch
        {
            "TWP" or "TOWNSHIP" => "TOWNSHIP",
            "BORO" or "BOROUGH" => "BOROUGH",
            "CITY" => "CITY",
            "TOWN" => "TOWN",
            _ => null,
        };
    }

    /// <summary>A county subdivision by name, from the 2026 gazetteer (Current true) or the 2020 ZIP relationship file.</summary>
    private sealed record Subdivision(string Geoid, string Base, string Type, bool Current);

    private static Dictionary<string, List<Subdivision>> LoadCountySubdivisions(string sourcesFolder, CensusFiles census)
    {
        var byCounty = new Dictionary<string, List<Subdivision>>(StringComparer.Ordinal);
        var counties = new Dictionary<string, string>();
        for (int code = 1; code <= 133; code += 2)
        {
            string fips = $"42{code:000}";
            string? name = census.Name("county", fips);
            if (name != null)
            {
                counties[fips] = name.ToUpperInvariant().Replace(" COUNTY", string.Empty, StringComparison.Ordinal).Trim();
            }
        }

        void Add(string geoid, string name, bool current)
        {
            if (geoid.Length < 5 || !counties.TryGetValue(geoid[..5], out string? county))
            {
                return;
            }

            string[] words = name.Trim().ToUpperInvariant().Replace(".", string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length < 2 || !CountyTypes.Contains(words[^1]))
            {
                return;
            }

            if (!byCounty.TryGetValue(county, out List<Subdivision>? list))
            {
                list = [];
                byCounty[county] = list;
            }

            list.Add(new Subdivision(geoid, Squash(string.Join(' ', words[..^1])), words[^1], current));
        }

        foreach (string line in ReadGazetteer(sourcesFolder))
        {
            string[] f = line.Split('|');
            if (f.Length >= 5 && f[0] == "PA")
            {
                Add(f[1], f[4], current: true);
            }
        }

        foreach ((string geoid, string name) in census.RelationNames("cousub").Where(n => n.Key.StartsWith("42", StringComparison.Ordinal)))
        {
            Add(geoid, name, current: false);
        }

        return byCounty;
    }

    private static IEnumerable<string> ReadGazetteer(string sourcesFolder)
    {
        string census = Path.Combine(sourcesFolder, "census");
        string loose = Path.Combine(census, "gaz-unzipped", "2026_Gaz_cousubs_national.txt");
        if (File.Exists(loose))
        {
            return File.ReadAllLines(loose, Encoding.UTF8);
        }

        string zip = Path.Combine(census, "Gaz-2026-cousubs.zip");
        if (!File.Exists(zip))
        {
            throw new FileNotFoundException($"The county subdivision gazetteer is missing: {loose} or {zip}.");
        }

        using ZipArchive archive = ZipFile.OpenRead(zip);
        ZipArchiveEntry entry = archive.Entries.First(e => e.Name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase));
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        return reader.ReadToEnd().Split('\n').Select(l => l.TrimEnd('\r')).ToList();
    }

    // One code from the 2026 gazetteer and one from the 2020 ZIP file, which are the same code unless the Census has renumbered the municipality since.
    private static List<string> Match(Dictionary<string, List<Subdivision>> byCounty, string county, string municipality)
    {
        if (!byCounty.TryGetValue(county.Trim().ToUpperInvariant(), out List<Subdivision>? entries))
        {
            return [];
        }

        string full = Squash(municipality.Replace(".", string.Empty));
        string baseName = Squash(BaseName(municipality));
        string? type = Type(municipality);
        var geoids = new List<string>();
        foreach (bool current in new[] { true, false })
        {
            List<Subdivision> vintage = entries.Where(e => e.Current == current).ToList();
            List<Subdivision> found = vintage.Where(e => e.Base == baseName || e.Base == full).ToList();

            // The register and the Census spell a few names a letter apart, such as Mahantango and Mahantongo.
            if (found.Count == 0)
            {
                found = vintage.Where(e => (type == null || e.Type == type) && OneLetterApart(e.Base, baseName)).ToList();
            }

            if (found.Count > 1 && type != null)
            {
                found = found.Where(s => s.Type == type).ToList();
            }

            if (found.Count == 1 && !geoids.Contains(found[0].Geoid))
            {
                geoids.Add(found[0].Geoid);
            }
        }

        return geoids;
    }

    private static bool OneLetterApart(string a, string b)
    {
        if (a.Length != b.Length)
        {
            return false;
        }

        int differences = 0;
        for (int i = 0; i < a.Length && differences < 2; i++)
        {
            differences += a[i] == b[i] ? 0 : 1;
        }

        return differences == 1;
    }

    private static void Write(string editionFolder, List<UsLocalAreaRates> areas, List<UsCollector> collectors,
        SortedDictionary<string, List<string>> zips, SortedDictionary<string, List<string>> census)
    {
        var options = new JsonSerializerOptions(UsRateJson.Options) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
        string folder = Path.Combine(editionFolder, "local");
        Directory.CreateDirectory(folder);

        var text = new StringBuilder();
        text.Append("{\n  \"areas\": [\n");
        text.Append(string.Join(",\n", areas.OrderBy(a => a.Id, StringComparer.Ordinal).Select(a => "    " + JsonSerializer.Serialize(a, options))));
        text.Append("\n  ],\n  \"collectors\": [\n");
        text.Append(string.Join(",\n", collectors.Select(c => "    " + JsonSerializer.Serialize(c, options))));
        text.Append("\n  ],\n  \"zips\": {\n");
        text.Append(string.Join(",\n", zips.Select(p => $"    \"{p.Key}\": {JsonSerializer.Serialize(p.Value)}")));
        text.Append("\n  },\n  \"census\": {\n");
        text.Append(string.Join(",\n", census.Select(p => $"    \"{p.Key}\": {JsonSerializer.Serialize(p.Value)}")));
        text.Append("\n  }\n}\n");
        File.WriteAllText(Path.Combine(folder, "PA.json"), text.ToString(), new UTF8Encoding(false));
    }

    private static List<string[]> ReadCsv(string path)
    {
        var rows = new List<string[]>();
        using var reader = new StreamReader(path, Encoding.UTF8);
        var field = new StringBuilder();
        var row = new List<string>();
        bool quoted = false;
        int c;
        while ((c = reader.Read()) >= 0)
        {
            char ch = (char)c;
            if (quoted)
            {
                if (ch == '"')
                {
                    if (reader.Peek() == '"')
                    {
                        field.Append('"');
                        reader.Read();
                    }
                    else
                    {
                        quoted = false;
                    }
                }
                else
                {
                    field.Append(ch);
                }

                continue;
            }

            switch (ch)
            {
                case '"':
                    quoted = true;
                    break;
                case ',':
                    row.Add(field.ToString());
                    field.Clear();
                    break;
                case '\r':
                    break;
                case '\n':
                    row.Add(field.ToString());
                    field.Clear();
                    if (row.Count > 1)
                    {
                        rows.Add(row.ToArray());
                    }

                    row = [];
                    break;
                default:
                    field.Append(ch);
                    break;
            }
        }

        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            rows.Add(row.ToArray());
        }

        if (rows.Count > 0 && rows[0].Length > 0)
        {
            rows[0][0] = rows[0][0].TrimStart('﻿');
        }

        return rows;
    }
}
