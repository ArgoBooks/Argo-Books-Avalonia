using System.Text.Json;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.UsPayrollRates.Census;

namespace ArgoBooks.UsPayrollRates.Local;

/// <summary>Writes Oregon's local file: the statewide transit tax, Metro SHS, Multnomah PFA and the TriMet and Lane Transit District employer taxes. The rates are typed in from the sources; only Multnomah County's ZIP codes come from the Census files.</summary>
public class ORLocalBuilder : ILocalBuilder
{
    private const string MultnomahCountyGeoid = "41051";

    public string State => "OR";

    public bool IsImplemented => true;

    public void Build(string sourcesFolder, string editionFolder, CensusFiles census)
    {
        var areas = new List<UsLocalAreaRates>
        {
            new()
            {
                Id = "OR-STT",
                State = "OR",
                Name = "Oregon Statewide Transit Tax",
                Kind = "statewide",
                Family = "or-statewide-transit",
                ResidentRate = 0.001m,
                NonresidentRate = 0.001m,
                CollectorId = "OR-DOR",
            },
            new()
            {
                Id = "OR-METRO",
                State = "OR",
                Name = "Metro Supportive Housing Services tax",
                Kind = "district",
                Family = "or-metro-shs",
                ResidentRate = 0.01m,
                NonresidentRate = 0.01m,
                Threshold = 200000m,
                CollectorId = "OR-PORTLAND",
            },
            new()
            {
                Id = "OR-MULT",
                State = "OR",
                Name = "Multnomah County Preschool for All tax",
                Kind = "county",
                Family = "or-multnomah-pfa",
                ResidentRate = 0.015m,
                NonresidentRate = 0.015m,
                Threshold = 200000m,
                CollectorId = "OR-PORTLAND",
                Parameters = JsonDocument.Parse("""{ "upperThreshold": 400000, "upperRate": 0.03 }""").RootElement.Clone(),
            },
            new()
            {
                Id = "OR-TRIMET",
                State = "OR",
                Name = "TriMet transit payroll tax",
                Kind = "district",
                Family = "or-district-transit",
                CollectorId = "OR-DOR-DISTRICT",
                Parameters = JsonDocument.Parse("""{ "employerRate": 0.008237 }""").RootElement.Clone(),
            },
            new()
            {
                Id = "OR-LTD",
                State = "OR",
                Name = "Lane Transit District payroll tax",
                Kind = "district",
                Family = "or-district-transit",
                CollectorId = "OR-DOR-DISTRICT",
                Parameters = JsonDocument.Parse("""{ "employerRate": 0.008 }""").RootElement.Clone(),
            },
        };

        UsDepositOption[] deposits =
        [
            new() { Frequency = UsDepositFrequency.Quarterly, Due = new UsDueRule { Rule = "lastDayOfMonthAfterQuarter" } },
            new() { Frequency = UsDepositFrequency.Monthly, Due = new UsDueRule { Rule = "dayOfNextMonth", Day = 15 } },
            new() { Frequency = UsDepositFrequency.Semiweekly, Due = new UsDueRule { Rule = "semiweeklyFederal" } },
        ];

        var collectors = new List<UsCollector>
        {
            new() { Id = "OR-DOR", Name = "Oregon Department of Revenue", Deposits = [.. deposits] },
            new() { Id = "OR-PORTLAND", Name = "City of Portland Revenue Division", Deposits = [.. deposits] },
            // The district transit taxes are paid each quarter with Form OQ, not with the withholding deposits.
            new()
            {
                Id = "OR-DOR-DISTRICT",
                Name = "Oregon Department of Revenue (TriMet and Lane Transit taxes)",
                Deposits = [new() { Frequency = UsDepositFrequency.Quarterly, Due = new UsDueRule { Rule = "lastDayOfMonthAfterQuarter" } }],
            },
        };

        var zips = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (string zip in census.ZipsForCounty(MultnomahCountyGeoid).Order(StringComparer.Ordinal))
        {
            zips[zip] = ["OR-MULT"];
        }

        UsSource[] sources =
        [
            new("DOR Statewide Transit Tax", "2026", "https://www.oregon.gov/DOR/programs/businesses/Pages/Statewide-Transit-Tax.aspx"),
            new("2026 Combined Payroll Tax Report 150-211-155", "2026", "https://www.oregon.gov/dor/forms/FormsPubs/combined-payroll_211-155-2_2026.pdf"),
            new("Portland Revenue: personal income tax withholding for employers", "2026", "https://www.portland.gov/revenue/withholding"),
            new("Portland Revenue: personal tax rates and thresholds", "2026", "https://www.portland.gov/revenue/personal-tax"),
            new("Metro SHS taxes FAQ", "2026", "https://www.oregonmetro.gov/what-metro-does/housing-and-homelessness/supportive-housing-services/pay-my-shs-taxes/shs-taxes-faq"),
            new("Multnomah County Preschool for All tax FAQ", "Revised 10/06/2025", "https://multco.us/file/preschool_for_all_faq/download"),
            new("Letter to Multnomah County employers about PFA tax", "undated", "https://multco.us/file/letter_to_employer_about_pfa_tax/download"),
            new("TriMet payroll and self-employment tax information", "Updated February 2026", "https://trimet.org/taxinfo/"),
            new("Oregon DOR TriMet and Lane Transit payroll taxes 150-211-503", "Rev. 11-18-25", "https://www.oregon.gov/dor/forms/formspubs/transit-payroll-taxes_211-503.pdf"),
        ];

        var file = new
        {
            sources,
            areas,
            collectors,
            zips,
            census = new SortedDictionary<string, List<string>> { [$"county:{MultnomahCountyGeoid}"] = ["OR-MULT"] },
        };

        var options = new JsonSerializerOptions(UsRateJson.Options) { WriteIndented = true };
        Directory.CreateDirectory(Path.Combine(editionFolder, "local"));
        File.WriteAllText(Path.Combine(editionFolder, "local", "OR.json"), JsonSerializer.Serialize(file, options) + Environment.NewLine);
    }
}
