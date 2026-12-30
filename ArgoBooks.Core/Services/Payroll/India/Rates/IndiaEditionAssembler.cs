using ArgoBooks.Core.Models.Payroll.India.Rates;

namespace ArgoBooks.Core.Services.Payroll.India.Rates;

/// <summary>Builds one Indian edition from a folder of source files, without validating it.</summary>
public static class IndiaEditionAssembler
{
    public const string ProfessionalTaxFolder = "professional-tax";

    public const string LabourWelfareFundFolder = "labour-welfare-fund";

    /// <summary>Reads edition.json, income-tax.json, provident-fund.json, esi.json, wages.json, leaving.json, every professional-tax/*.json and every labour-welfare-fund/*.json in the folder.</summary>
    public static IndiaPayrollRateTable Assemble(string editionFolder)
    {
        var table = Read<IndiaPayrollRateTable>(Path.Combine(editionFolder, "edition.json"));
        table.FormatVersion = IndiaPayrollRateTable.CurrentFormatVersion;
        table.IncomeTax = Read<IndiaIncomeTaxRates>(Path.Combine(editionFolder, "income-tax.json"));
        table.ProvidentFund = Read<IndiaProvidentFundRates>(Path.Combine(editionFolder, "provident-fund.json"));
        table.Esi = Read<IndiaEsiRates>(Path.Combine(editionFolder, "esi.json"));
        table.Wages = Read<IndiaWageRules>(Path.Combine(editionFolder, "wages.json"));
        table.Leaving = Read<IndiaLeavingRules>(Path.Combine(editionFolder, "leaving.json"));

        AddStates(table.ProfessionalTax, Path.Combine(editionFolder, ProfessionalTaxFolder));
        AddStates(table.LabourWelfareFund, Path.Combine(editionFolder, LabourWelfareFundFolder));
        return table;
    }

    // Each levy has its own file per state, so the Professional Tax and the welfare fund of one state can change, and be edited, apart.
    private static void AddStates<T>(Dictionary<string, List<T>> levy, string folder) where T : IndiaStateRates
    {
        if (!Directory.Exists(folder))
        {
            return;
        }

        foreach (string file in Directory.GetFiles(folder, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            levy[Path.GetFileNameWithoutExtension(file).ToUpperInvariant()] = ReadState<T>(file);
        }
    }

    /// <summary>Reads one state's file for a levy: a list of dated versions, or a single object when the state's figures don't change during the year.</summary>
    public static List<T> ReadState<T>(string file) where T : IndiaStateRates
    {
        string text = File.ReadAllText(file);
        List<T> versions = text.TrimStart().StartsWith('[')
            ? Read<List<T>>(file, text)
            : [Read<T>(file, text)];

        string stem = Path.GetFileNameWithoutExtension(file).ToUpperInvariant();
        foreach (T version in versions)
        {
            if (!string.Equals(version.State, stem, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"{file} holds an entry for state '{version.State}', but the file is named for {stem}.");
            }
        }

        return versions;
    }

    private static T Read<T>(string file) => Read<T>(file, File.ReadAllText(file));

    // The tool reads its own sources strictly, so a misspelt field stops the build; the app reads the finished file leniently.
    private static T Read<T>(string file, string text)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(text, IndiaRateJson.StrictOptions)
                   ?? throw new InvalidDataException($"{file} is empty.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{file}: {ex.Message}", ex);
        }
    }
}
