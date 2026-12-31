using ArgoBooks.Core.Models.Payroll.Ie.Rates;

namespace ArgoBooks.Core.Services.Payroll.Ie.Rates;

/// <summary>Builds one Irish edition from a folder of source files, without validating it.</summary>
public static class IeEditionAssembler
{
    /// <summary>The source files every edition folder holds besides edition.json, each with its own list of sources.</summary>
    public static readonly IReadOnlyList<string> SectionFiles =
        ["income-tax.json", "usc.json", "prsi.json", "myfuturefund.json", "benefits.json", "pensions.json", "wages.json", "holidays.json", "deadlines.json"];

    /// <summary>Reads edition.json and the section files in the folder; each section keeps the sources its file lists.</summary>
    public static IePayrollRateTable Assemble(string editionFolder)
    {
        List<string> missing = new[] { "edition.json" }.Concat(SectionFiles)
            .Where(name => !File.Exists(Path.Combine(editionFolder, name))).ToList();
        if (missing.Count > 0)
        {
            throw new InvalidDataException($"{editionFolder} has no {string.Join(", ", missing)}.");
        }

        EditionFile edition = Read<EditionFile>(editionFolder, "edition.json", e => e.Sources);
        HolidayFile holidays = Read<HolidayFile>(editionFolder, "holidays.json", h => h.Sources);

        return new IePayrollRateTable
        {
            EditionId = edition.EditionId,
            Revision = edition.Revision,
            FormatVersion = IePayrollRateTable.CurrentFormatVersion,
            EffectiveFrom = edition.EffectiveFrom,
            EffectiveTo = edition.EffectiveTo,
            CheckedOn = edition.CheckedOn,
            Sources = edition.Sources,
            IncomeTax = Read<IeIncomeTaxRates>(editionFolder, "income-tax.json", s => s.Sources),
            Usc = Read<IeUscRates>(editionFolder, "usc.json", s => s.Sources),
            Prsi = Read<IePrsiRates>(editionFolder, "prsi.json", s => s.Sources),
            MyFutureFund = Read<IeMyFutureFundRates>(editionFolder, "myfuturefund.json", s => s.Sources),
            Benefits = Read<IeBenefitRates>(editionFolder, "benefits.json", s => s.Sources),
            Pensions = Read<IePensionRates>(editionFolder, "pensions.json", s => s.Sources),
            Wages = Read<IeWageRates>(editionFolder, "wages.json", s => s.Sources),
            Holidays = holidays.Holidays,
            HolidaySources = holidays.Sources,
            Deadlines = Read<IeDeadlines>(editionFolder, "deadlines.json", s => s.Sources),
        };
    }

    // The tool reads its own sources strictly, so a misspelt field stops the build; the app reads the finished file leniently.
    private static T Read<T>(string folder, string name, Func<T, List<IeSource>> sources)
    {
        string file = Path.Combine(folder, name);
        T section;
        try
        {
            section = JsonSerializer.Deserialize<T>(File.ReadAllText(file), IeRateJson.StrictOptions)
                      ?? throw new InvalidDataException($"{file} is empty.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{file}: {ex.Message}", ex);
        }

        List<IeSource> list = sources(section);
        if (list.Count == 0 || list.Any(s => string.IsNullOrWhiteSpace(s.Covers) || string.IsNullOrWhiteSpace(s.Url) || s.Checked == default))
        {
            throw new InvalidDataException($"{file} must list its sources in \"sources\", each with what it covers, its web address and the day it was checked.");
        }

        return section;
    }

    private sealed class EditionFile
    {
        [JsonPropertyName("editionId")]
        public string EditionId { get; set; } = string.Empty;

        [JsonPropertyName("revision")]
        public int Revision { get; set; }

        [JsonPropertyName("effectiveFrom")]
        public DateTime EffectiveFrom { get; set; }

        [JsonPropertyName("effectiveTo")]
        public DateTime EffectiveTo { get; set; }

        [JsonPropertyName("checkedOn")]
        public DateTime? CheckedOn { get; set; }

        [JsonPropertyName("sources")]
        public List<IeSource> Sources { get; set; } = [];
    }

    private sealed class HolidayFile
    {
        [JsonPropertyName("holidays")]
        public List<IePublicHoliday> Holidays { get; set; } = [];

        [JsonPropertyName("sources")]
        public List<IeSource> Sources { get; set; } = [];
    }
}
