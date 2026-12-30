using System.Text.Json.Nodes;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;

namespace ArgoBooks.Core.Services.Payroll.Sg.Rates;

/// <summary>Builds one Singapore edition from a folder of source files, without validating it.</summary>
public static class SgEditionAssembler
{
    /// <summary>The source files every edition folder holds besides edition.json, each with its own list of sources.</summary>
    public static readonly IReadOnlyList<string> SectionFiles =
        ["cpf.json", "funds.json", "sdl.json", "employment-act.json", "holidays.json", "ir8a.json", "ir21.json"];

    /// <summary>Reads edition.json and the section files in the folder; the edition's sources are every file's sources in that order.</summary>
    public static SgPayrollRateTable Assemble(string editionFolder)
    {
        var table = Read<SgPayrollRateTable>(Path.Combine(editionFolder, "edition.json"));
        table.FormatVersion = SgPayrollRateTable.CurrentFormatVersion;
        var sources = new List<string>(table.Sources);

        table.Cpf = ReadSection<SgCpfRates>(editionFolder, "cpf.json", sources);
        table.Funds = ReadSection<SgFundRates>(editionFolder, "funds.json", sources);
        table.Sdl = ReadSection<SgSdlRates>(editionFolder, "sdl.json", sources);
        table.EmploymentAct = ReadSection<SgEmploymentActRates>(editionFolder, "employment-act.json", sources);
        table.Holidays = ReadSection<HolidayFile>(editionFolder, "holidays.json", sources).Holidays;
        table.Ir8a = ReadSection<SgIr8aRules>(editionFolder, "ir8a.json", sources);
        table.Ir21 = ReadSection<SgIr21Rules>(editionFolder, "ir21.json", sources);

        table.Sources = sources.Distinct(StringComparer.Ordinal).ToList();
        return table;
    }

    // The section types carry no sources of their own, so each file's list is taken out here and kept on the edition.
    private static T ReadSection<T>(string folder, string name, List<string> sources)
    {
        string file = Path.Combine(folder, name);
        JsonObject root;
        try
        {
            root = JsonNode.Parse(File.ReadAllText(file)) as JsonObject
                   ?? throw new InvalidDataException($"{file} must hold one JSON object.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{file}: {ex.Message}", ex);
        }

        if (root["sources"] is not JsonArray list || list.Count == 0
            || list.Any(s => s is not JsonValue value || !value.TryGetValue(out string? url) || string.IsNullOrWhiteSpace(url)))
        {
            throw new InvalidDataException($"{file} must list its sources as web addresses in \"sources\".");
        }

        sources.AddRange(list.Select(s => s!.GetValue<string>()));
        root.Remove("sources");
        return Read<T>(file, root.ToJsonString());
    }

    private static T Read<T>(string file) => Read<T>(file, File.ReadAllText(file));

    // The tool reads its own sources strictly, so a misspelt field stops the build; the app reads the finished file leniently.
    private static T Read<T>(string file, string text)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(text, SgRateJson.StrictOptions)
                   ?? throw new InvalidDataException($"{file} is empty.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{file}: {ex.Message}", ex);
        }
    }

    private sealed class HolidayFile
    {
        [JsonPropertyName("holidays")]
        public List<SgPublicHoliday> Holidays { get; set; } = [];
    }
}
