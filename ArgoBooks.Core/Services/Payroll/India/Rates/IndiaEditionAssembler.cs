using ArgoBooks.Core.Models.Payroll.India.Rates;

namespace ArgoBooks.Core.Services.Payroll.India.Rates;

/// <summary>Builds one Indian edition from a folder of source files, without validating it.</summary>
public static class IndiaEditionAssembler
{
    /// <summary>Reads edition.json, income-tax.json, provident-fund.json, esi.json, wages.json and every states/*.json in the folder.</summary>
    public static IndiaPayrollRateTable Assemble(string editionFolder)
    {
        var table = Read<IndiaPayrollRateTable>(Path.Combine(editionFolder, "edition.json"));
        table.FormatVersion = IndiaPayrollRateTable.CurrentFormatVersion;
        table.IncomeTax = Read<IndiaIncomeTaxRates>(Path.Combine(editionFolder, "income-tax.json"));
        table.ProvidentFund = Read<IndiaProvidentFundRates>(Path.Combine(editionFolder, "provident-fund.json"));
        table.Esi = Read<IndiaEsiRates>(Path.Combine(editionFolder, "esi.json"));
        table.Wages = Read<IndiaWageRules>(Path.Combine(editionFolder, "wages.json"));

        string states = Path.Combine(editionFolder, "states");
        if (Directory.Exists(states))
        {
            foreach (string file in Directory.GetFiles(states, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                AddState(table, file);
            }
        }

        return table;
    }

    // A state file is a list of dated versions, or a single object when the state's figures don't change during the year.
    private static void AddState(IndiaPayrollRateTable table, string file)
    {
        string text = File.ReadAllText(file);
        List<IndiaStateRates> versions = text.TrimStart().StartsWith('[')
            ? Read<List<IndiaStateRates>>(file, text)
            : [Read<IndiaStateRates>(file, text)];

        string stem = Path.GetFileNameWithoutExtension(file).ToUpperInvariant();
        foreach (IndiaStateRates version in versions)
        {
            if (!string.Equals(version.State, stem, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"{file} holds an entry for state '{version.State}', but the file is named for {stem}.");
            }
        }

        table.States[stem] = versions;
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
