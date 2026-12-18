using System.Text.Json;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.UsPayrollRates.Census;

namespace ArgoBooks.UsPayrollRates.Local;

/// <summary>Alabama's city occupational taxes, hand-entered from each city's own code or page in the sources folder, with ZIP and Census keys from the Census files.</summary>
public class ALLocalBuilder : ILocalBuilder
{
    // Rates and due dates are from each city's code (Birmingham 3A-2, Gadsden 74-112, Opelika 14-27, Auburn 12-34, Leeds page and guide, Midfield ordinance 2008-6); Place is the Census GEOID from the 2026 place gazetteer.
    private static readonly (string Id, string Name, string Place, decimal Rate, bool Monthly)[] Cities =
    [
        ("AL-AUBURN", "Auburn", "0103076", 0.01m, false),
        ("AL-BIRMINGHAM", "Birmingham", "0107000", 0.01m, true),
        ("AL-GADSDEN", "Gadsden", "0128696", 0.02m, true),
        ("AL-LEEDS", "Leeds", "0141968", 0.01m, true),
        ("AL-MIDFIELD", "Midfield", "0148376", 0.01m, true),
        ("AL-OPELIKA", "Opelika", "0157048", 0.01m, false),
    ];

    public string State => "AL";

    public bool IsImplemented => true;

    public void Build(string sourcesFolder, string editionFolder, CensusFiles census)
    {
        var areas = new List<UsLocalAreaRates>();
        var collectors = new List<UsCollector>();
        var zips = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        var places = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);

        foreach (var city in Cities)
        {
            areas.Add(new UsLocalAreaRates
            {
                Id = city.Id,
                State = "AL",
                Name = city.Name,
                Kind = "city",
                Family = "al-occupational",
                ResidentRate = city.Rate,
                NonresidentRate = city.Rate,
                CollectorId = city.Id,
            });
            collectors.Add(new UsCollector { Id = city.Id, Name = $"City of {city.Name}", Deposits = [Deposit(city.Monthly)] });

            places[$"place:{city.Place}"] = [city.Id];
            foreach (string zip in census.ZipsForPlace(city.Place))
            {
                if (!zips.TryGetValue(zip, out List<string>? ids))
                {
                    zips[zip] = ids = [];
                }

                ids.Add(city.Id);
            }
        }

        var file = new { areas, collectors, zips, census = places };
        string path = Path.Combine(editionFolder, "local", "AL.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var options = new JsonSerializerOptions(UsRateJson.Options) { WriteIndented = true };
        File.WriteAllText(path, JsonSerializer.Serialize(file, options) + Environment.NewLine);
    }

    // Monthly cities are due the 20th of the next month; Opelika and Auburn are due the last day of the month after each quarter.
    private static UsDepositOption Deposit(bool monthly) => monthly
        ? new() { Frequency = UsDepositFrequency.Monthly, Due = new UsDueRule { Rule = "dayOfNextMonth", Day = 20 } }
        : new() { Frequency = UsDepositFrequency.Quarterly, Due = new UsDueRule { Rule = "lastDayOfMonthAfterQuarter" } };
}
