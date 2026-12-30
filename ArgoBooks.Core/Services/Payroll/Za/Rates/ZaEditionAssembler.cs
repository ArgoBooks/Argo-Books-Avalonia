using System.Text.Json.Nodes;
using ArgoBooks.Core.Models.Payroll.Za.Rates;

namespace ArgoBooks.Core.Services.Payroll.Za.Rates;

/// <summary>Builds one South African edition from a folder of source files, without validating it.</summary>
public static class ZaEditionAssembler
{
    public const string EditionFile = "edition.json";

    /// <summary>Every section file an edition folder holds besides edition.json, each with a sources list.</summary>
    public static IReadOnlyList<string> SectionFiles { get; } =
    [
        "income-tax.json", "allowances.json", "fringe-benefits.json", "uif.json", "sdl.json", "eti.json",
        "minimum-wage.json", "bcea.json", "coida.json", "holidays.json", "due.json",
    ];

    public static ZaPayrollRateTable Assemble(string editionFolder)
    {
        (EditionHeader header, List<ZaRateSource> editionSources) = Read<EditionHeader>(editionFolder, EditionFile, sourcesRequired: false);
        var table = new ZaPayrollRateTable
        {
            EditionId = header.EditionId,
            Revision = header.Revision,
            FormatVersion = ZaPayrollRateValidator.CurrentFormatVersion,
            EffectiveFrom = header.EffectiveFrom,
            EffectiveTo = header.EffectiveTo,
            CarriedForward = header.CarriedForward,
        };

        if (editionSources.Count > 0)
        {
            table.Sources["edition"] = editionSources;
        }

        table.IncomeTax = Section<ZaIncomeTaxRates>(table, editionFolder, "income-tax.json");
        table.Allowances = Section<ZaAllowanceRates>(table, editionFolder, "allowances.json");
        table.FringeBenefits = Section<ZaFringeBenefitRates>(table, editionFolder, "fringe-benefits.json");
        table.Uif = Section<ZaUifRates>(table, editionFolder, "uif.json");
        table.Sdl = Section<ZaSdlRates>(table, editionFolder, "sdl.json");
        table.Eti = Section<ZaEtiRates>(table, editionFolder, "eti.json");
        table.MinimumWage = Section<ZaMinimumWageRates>(table, editionFolder, "minimum-wage.json");
        table.Bcea = Section<ZaBceaRates>(table, editionFolder, "bcea.json");
        table.Coida = Section<ZaCoidaRates>(table, editionFolder, "coida.json");
        table.Holidays = Section<HolidaysFile>(table, editionFolder, "holidays.json").Holidays;
        table.Due = Section<ZaDueRules>(table, editionFolder, "due.json");
        return table;
    }

    private static T Section<T>(ZaPayrollRateTable table, string folder, string fileName)
    {
        (T section, List<ZaRateSource> sources) = Read<T>(folder, fileName, sourcesRequired: true);
        table.Sources[Path.GetFileNameWithoutExtension(fileName)] = sources;
        return section;
    }

    // The tool reads its own sources strictly, so a misspelt field stops the build; the app reads the finished file leniently.
    private static (T Section, List<ZaRateSource> Sources) Read<T>(string folder, string fileName, bool sourcesRequired)
    {
        string file = Path.Combine(folder, fileName);
        try
        {
            JsonObject json = JsonNode.Parse(File.ReadAllText(file)) as JsonObject
                              ?? throw new InvalidDataException($"{file} must hold one JSON object.");

            List<ZaRateSource> sources = [];
            if (json.TryGetPropertyValue("sources", out JsonNode? listed))
            {
                sources = listed?.Deserialize<List<ZaRateSource>>(ZaRateFile.StrictOptions) ?? [];
                json.Remove("sources");
            }

            if (sourcesRequired && (sources.Count == 0 || sources.Any(s => string.IsNullOrWhiteSpace(s.Url) || string.IsNullOrWhiteSpace(s.Covers))))
            {
                throw new InvalidDataException($"{file} must list its sources, each with what it covers and its url.");
            }

            T section = json.Deserialize<T>(ZaRateFile.StrictOptions) ?? throw new InvalidDataException($"{file} is empty.");
            return (section, sources);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{file}: {ex.Message}", ex);
        }
    }

    private sealed class EditionHeader
    {
        public string EditionId { get; set; } = string.Empty;

        public int Revision { get; set; }

        public DateTime EffectiveFrom { get; set; }

        public DateTime EffectiveTo { get; set; }

        public bool CarriedForward { get; set; }
    }

    private sealed class HolidaysFile
    {
        public List<ZaHoliday> Holidays { get; set; } = [];
    }
}
