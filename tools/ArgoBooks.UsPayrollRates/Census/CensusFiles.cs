using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace ArgoBooks.UsPayrollRates.Census;

/// <summary>
/// Reads the Census 2020 ZCTA relationship files, the NCES ZCTA-to-school-district file and the gazetteers
/// from the sources folder's census subfolder, so local builders can map ZIP codes to places and back.
/// </summary>
public class CensusFiles
{
    private const string SchoolFile = "grf25_lea_zcta5ce20.xlsx";

    private readonly string _folder;
    private readonly Dictionary<string, Relation> _relations = new();
    private readonly Dictionary<string, double> _zipLand = new();
    private readonly Dictionary<string, Dictionary<string, string>> _names = new();
    private Dictionary<string, string>? _schoolNames;

    private CensusFiles(string folder)
    {
        _folder = folder;
    }

    /// <summary>Opens the census files under the sources folder, or the folder itself when it holds them directly.</summary>
    public static CensusFiles Load(string sourcesFolder)
    {
        if (!Directory.Exists(sourcesFolder))
        {
            throw new DirectoryNotFoundException($"The sources folder {sourcesFolder} does not exist.");
        }

        string census = Path.Combine(sourcesFolder, "census");
        return new CensusFiles(Directory.Exists(census) ? census : sourcesFolder);
    }

    public IReadOnlyList<string> ZipsForPlace(string placeGeoid) => Relate("place").ZipsFor(placeGeoid);

    public IReadOnlyList<string> ZipsForCountySubdivision(string geoid) => Relate("cousub").ZipsFor(geoid);

    public IReadOnlyList<string> ZipsForCounty(string geoid) => Relate("county").ZipsFor(geoid);

    public IReadOnlyList<string> ZipsForSchoolDistrict(string geoid) => Relate("school").ZipsFor(geoid);

    public IReadOnlyList<string> PlacesForZip(string zip) => Relate("place").OthersFor(zip);

    public IReadOnlyList<string> CountySubdivisionsForZip(string zip) => Relate("cousub").OthersFor(zip);

    public IReadOnlyList<string> CountiesForZip(string zip) => Relate("county").OthersFor(zip);

    public IReadOnlyList<string> SchoolDistrictsForZip(string zip) => Relate("school").OthersFor(zip);

    /// <summary>True when the place, county subdivision, county or school district (unsd, elsd or scsd) holds more than half the ZIP's land.</summary>
    public bool CoversMostOf(string kind, string geoid, string zip) =>
        Relate(kind is "unsd" or "elsd" or "scsd" ? "school" : kind).CoversMostOf(zip, geoid);

    /// <summary>Every name the 2020 relationship file gives a place, county subdivision or county, by GEOID, which can differ from the 2026 gazetteer's.</summary>
    public IReadOnlyDictionary<string, string> RelationNames(string kind) => Relate(kind).Names;

    /// <summary>Every name in a gazetteer, by GEOID.</summary>
    public IReadOnlyDictionary<string, string> Names(string kind)
    {
        if (!_names.TryGetValue(kind, out var names))
        {
            names = LoadNames(kind);
            _names[kind] = names;
        }

        return names;
    }

    /// <summary>The gazetteer name for a GEOID. Kind is place, cousub, county, unsd, elsd, scsd or zcta; null when unknown.</summary>
    public string? Name(string kind, string geoid)
    {
        if (Names(kind).TryGetValue(geoid, out string? name))
        {
            return name;
        }

        // A school district the gazetteers lack still has the name the NCES file gives it.
        if (kind is "unsd" or "elsd" or "scsd")
        {
            Relate("school");
            return _schoolNames != null && _schoolNames.TryGetValue(geoid, out string? lea) ? lea : null;
        }

        return null;
    }

    private Relation Relate(string kind)
    {
        if (!_relations.TryGetValue(kind, out var relation))
        {
            relation = kind switch
            {
                "school" => LoadSchools(),
                "place" or "cousub" or "county" => LoadRelation(kind),
                _ => throw new ArgumentException($"Unknown relationship kind '{kind}'.", nameof(kind)),
            };
            _relations[kind] = relation;
        }

        return relation;
    }

    private Relation LoadRelation(string kind)
    {
        string suffix = kind switch { "place" => "PLACE", "cousub" => "COUSUB", _ => "COUNTY" };
        string path = Path.Combine(_folder, $"ZCTA520-{kind}20-rel-2020.txt");
        var relation = new Relation();
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"The Census relationship file is missing: {path}", path);
        }

        using var reader = new StreamReader(path, Encoding.UTF8);
        string[] header = Split(reader.ReadLine() ?? string.Empty, '|');
        int Column(string name) => Array.IndexOf(header, name) is >= 0 and var index
            ? index
            : throw new InvalidDataException($"{path} has no {name} column.");
        int zipColumn = Column("GEOID_ZCTA5_20");
        int otherColumn = Column($"GEOID_{suffix}_20");
        int nameColumn = Column($"NAMELSAD_{suffix}_20");
        int zipLandColumn = Column("AREALAND_ZCTA5_20");
        int otherLandColumn = Column($"AREALAND_{suffix}_20");
        int partColumn = Column("AREALAND_PART");
        int last = new[] { zipColumn, otherColumn, nameColumn, zipLandColumn, otherLandColumn, partColumn }.Max();

        while (reader.ReadLine() is { } line)
        {
            string[] fields = Split(line, '|');
            if (fields.Length <= last)
            {
                continue;
            }

            // Rows with no ZIP or no place are the parts of the map the other file does not cover.
            relation.Add(fields[zipColumn], fields[otherColumn], Land(fields[partColumn]), Land(fields[zipLandColumn]), Land(fields[otherLandColumn]));
            if (fields[otherColumn].Length > 0)
            {
                relation.Names[fields[otherColumn]] = fields[nameColumn];
            }

            // The county file covers every ZIP, so it is where a school district's ZIP finds its land.
            if (kind == "county" && fields[zipColumn].Length > 0)
            {
                _zipLand[fields[zipColumn]] = Land(fields[zipLandColumn]);
            }
        }

        return relation.Filtered();
    }

    private static double Land(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : 0d;

    // The NCES file gives each district's share of a ZIP in square miles; the ZIP's own land comes from the Census county file in square metres.
    private Relation LoadSchools()
    {
        const double SquareMetresPerSquareMile = 2_589_988.110336;
        Relate("county");
        var relation = new Relation();
        var parts = new List<(string Zip, string District, double Part)>();
        var districtLand = new Dictionary<string, double>();
        _schoolNames = new Dictionary<string, string>();
        using Stream? stream = OpenSchoolWorkbook();
        if (stream == null)
        {
            throw new FileNotFoundException($"The NCES school district file is missing: {Path.Combine(_folder, "grf25", "GRF25", SchoolFile)} or NCES-EDGE-GRF25.zip.");
        }

        using var book = new ZipArchive(stream, ZipArchiveMode.Read);
        var strings = new List<string>();
        ZipArchiveEntry? shared = book.GetEntry("xl/sharedStrings.xml");
        if (shared != null)
        {
            using var s = shared.Open();
            using var xml = XmlReader.Create(s);
            while (xml.ReadToFollowing("si"))
            {
                strings.Add(ReadText(xml.ReadSubtree()));
            }
        }

        ZipArchiveEntry sheet = book.GetEntry("xl/worksheets/sheet1.xml")
            ?? throw new InvalidDataException($"{SchoolFile} has no first worksheet.");
        using Stream sheetStream = sheet.Open();
        using var rows = XmlReader.Create(sheetStream);
        int[]? columns = null;
        while (rows.ReadToFollowing("row"))
        {
            string[] cells = ReadRow(rows.ReadSubtree(), strings);
            if (columns == null)
            {
                columns = new[] { "LEAID", "NAME_LEA25", "ZCTA5CE20", "LANDAREA" }.Select(name => Array.IndexOf(cells, name) is >= 0 and var index
                    ? index
                    : throw new InvalidDataException($"{SchoolFile} has no {name} column.")).ToArray();
                continue;
            }

            if (cells.Length <= columns.Max())
            {
                continue;
            }

            string district = cells[columns[0]];
            string zip = cells[columns[2]];
            double part = Land(cells[columns[3]]) * SquareMetresPerSquareMile;
            if (district.Length == 0)
            {
                continue;
            }

            _schoolNames[district] = cells[columns[1]];
            districtLand[district] = districtLand.GetValueOrDefault(district) + part;

            // ZCTA 00000 is the part of a district no ZIP covers, which counts toward its land and nothing else.
            if (zip.Length > 0 && zip != "00000")
            {
                parts.Add((zip, district, part));
            }
        }

        foreach ((string zip, string district, double part) in parts)
        {
            relation.Add(zip, district, part, _zipLand.GetValueOrDefault(zip), districtLand[district]);
        }

        return relation.Filtered();
    }

    private Stream? OpenSchoolWorkbook()
    {
        string loose = Path.Combine(_folder, "grf25", "GRF25", SchoolFile);
        if (File.Exists(loose))
        {
            return File.OpenRead(loose);
        }

        string zip = Path.Combine(_folder, "NCES-EDGE-GRF25.zip");
        if (!File.Exists(zip))
        {
            return null;
        }

        using var archive = ZipFile.OpenRead(zip);
        ZipArchiveEntry? entry = archive.GetEntry($"GRF25/{SchoolFile}");
        if (entry == null)
        {
            return null;
        }

        // A workbook is itself a zip, which needs a seekable stream, so it is copied out of the outer archive.
        var memory = new MemoryStream();
        using (var source = entry.Open())
        {
            source.CopyTo(memory);
        }

        memory.Position = 0;
        return memory;
    }

    private static string[] ReadRow(XmlReader row, List<string> strings)
    {
        var cells = new List<string>();
        using (row)
        {
            row.Read();
            while (row.ReadToFollowing("c"))
            {
                string reference = row.GetAttribute("r") ?? string.Empty;
                string? type = row.GetAttribute("t");
                string value = string.Empty;
                using (XmlReader cell = row.ReadSubtree())
                {
                    cell.Read();
                    while (cell.Read())
                    {
                        if (cell.NodeType == XmlNodeType.Element && cell.LocalName == "v")
                        {
                            value = cell.ReadElementContentAsString();
                        }
                        else if (cell.NodeType == XmlNodeType.Element && cell.LocalName == "is")
                        {
                            value = ReadText(cell.ReadSubtree());
                        }
                    }
                }

                if (type == "s" && int.TryParse(value, out int index) && index < strings.Count)
                {
                    value = strings[index];
                }

                int column = ColumnIndex(reference);
                while (cells.Count <= column)
                {
                    cells.Add(string.Empty);
                }

                cells[column] = value;
            }
        }

        return cells.ToArray();
    }

    private static int ColumnIndex(string reference)
    {
        int column = 0;
        foreach (char c in reference.TakeWhile(char.IsLetter))
        {
            column = column * 26 + (char.ToUpperInvariant(c) - 'A' + 1);
        }

        return Math.Max(column - 1, 0);
    }

    // A shared string may be split into rich-text runs, so every text node under it is joined.
    private static string ReadText(XmlReader element)
    {
        var text = new StringBuilder();
        using (element)
        {
            while (element.Read())
            {
                if (element.NodeType == XmlNodeType.Element && element.LocalName == "t")
                {
                    text.Append(element.ReadElementContentAsString());
                }
            }
        }

        return text.ToString();
    }

    private Dictionary<string, string> LoadNames(string kind)
    {
        var names = new Dictionary<string, string>();
        string stem = kind switch
        {
            "place" => "place",
            "cousub" => "cousubs",
            "county" => "counties",
            "unsd" => "unsd",
            "elsd" => "elsd",
            "scsd" => "scsd",
            "zcta" => "zcta",
            _ => string.Empty,
        };
        if (stem.Length == 0)
        {
            throw new ArgumentException($"Unknown gazetteer kind '{kind}'.", nameof(kind));
        }

        using TextReader? reader = OpenGazetteer(stem);
        if (reader == null)
        {
            throw new FileNotFoundException($"The gazetteer is missing: {Path.Combine(_folder, "gaz-unzipped", $"2026_Gaz_{stem}_national.txt")} or Gaz-2026-{stem}.zip.");
        }

        char delimiter = '|';
        string headerLine = reader.ReadLine() ?? string.Empty;
        if (headerLine.Contains('\t'))
        {
            delimiter = '\t';
        }

        string[] header = Split(headerLine, delimiter);
        int geoid = Array.IndexOf(header, "GEOID");
        int name = Array.IndexOf(header, "NAME");
        if (geoid < 0)
        {
            throw new InvalidDataException($"The {stem} gazetteer has no GEOID column.");
        }

        while (reader.ReadLine() is { } line)
        {
            string[] fields = Split(line, delimiter);
            if (fields.Length > geoid)
            {
                // The ZCTA gazetteer has no name column, so the code stands in for it.
                names[fields[geoid]] = name >= 0 && fields.Length > name ? fields[name] : fields[geoid];
            }
        }

        return names;
    }

    private TextReader? OpenGazetteer(string stem)
    {
        string file = $"2026_Gaz_{stem}_national.txt";
        string loose = Path.Combine(_folder, "gaz-unzipped", file);
        if (File.Exists(loose))
        {
            return new StreamReader(loose, Encoding.UTF8);
        }

        string zip = Path.Combine(_folder, $"Gaz-2026-{stem}.zip");
        if (!File.Exists(zip))
        {
            return null;
        }

        using var archive = ZipFile.OpenRead(zip);
        ZipArchiveEntry? entry = archive.Entries.FirstOrDefault(e => e.Name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase));
        if (entry == null)
        {
            return null;
        }

        using var source = entry.Open();
        return new StringReader(new StreamReader(source, Encoding.UTF8).ReadToEnd());
    }

    private static string[] Split(string line, char delimiter) =>
        line.TrimStart('\uFEFF').Split(delimiter).Select(f => f.Trim()).ToArray();

    /// <summary>ZIP-to-area pairs with the land they share, keeping a pair holding 1% of the ZIP's land or 5% of the area's, so a sliver of a big ZIP doesn't suggest a town miles away.</summary>
    private class Relation
    {
        private const double ShareOfZip = 0.01;
        private const double ShareOfArea = 0.05;

        private static readonly IReadOnlyList<string> None = [];
        private readonly Dictionary<string, List<string>> _zipsByOther = new();
        private readonly Dictionary<string, List<string>> _othersByZip = new();
        private readonly Dictionary<(string Zip, string Other), (double Part, double ZipLand, double OtherLand)> _pairs = new();

        public Dictionary<string, string> Names { get; } = new();

        public void Add(string zip, string other, double part, double zipLand, double otherLand)
        {
            if (zip.Length == 0 || other.Length == 0)
            {
                return;
            }

            _pairs[(zip, other)] = _pairs.TryGetValue((zip, other), out var held)
                ? (held.Part + part, zipLand, otherLand)
                : (part, zipLand, otherLand);
        }

        /// <summary>Builds the two lookups from the pairs worth keeping, in the order the file lists them.</summary>
        public Relation Filtered()
        {
            foreach (((string zip, string other), (double part, double zipLand, double otherLand)) in _pairs)
            {
                // A ZIP with no land on record can't be measured, so its pairs are all kept.
                bool keep = zipLand <= 0 || (part > 0 && (part >= ShareOfZip * zipLand || (otherLand > 0 && part >= ShareOfArea * otherLand)));
                if (keep)
                {
                    AddTo(_zipsByOther, other, zip);
                    AddTo(_othersByZip, zip, other);
                }
            }

            return this;
        }

        public bool CoversMostOf(string zip, string other) =>
            _pairs.TryGetValue((zip, other), out var pair) && pair.ZipLand > 0 && pair.Part > pair.ZipLand / 2;

        public IReadOnlyList<string> ZipsFor(string other) =>
            _zipsByOther.TryGetValue(other, out var zips) ? zips : None;

        public IReadOnlyList<string> OthersFor(string zip) =>
            _othersByZip.TryGetValue(zip, out var others) ? others : None;

        private static void AddTo(Dictionary<string, List<string>> map, string key, string value)
        {
            if (!map.TryGetValue(key, out var list))
            {
                list = [];
                map[key] = list;
            }

            if (!list.Contains(value))
            {
                list.Add(value);
            }
        }
    }
}
