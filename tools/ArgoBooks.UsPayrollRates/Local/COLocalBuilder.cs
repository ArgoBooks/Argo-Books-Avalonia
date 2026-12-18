using System.Text.Json;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.UsPayrollRates.Census;

namespace ArgoBooks.UsPayrollRates.Local;

/// <summary>Colorado's occupational privilege taxes, hand-entered from the city pages in the sources folder, with ZIP and Census keys from the Census files.</summary>
public class COLocalBuilder : ILocalBuilder
{
    // The Census place GEOID of each city, from the 2026 place gazetteer.
    private static readonly (string Id, string Name, string Place, decimal Employee, decimal Employer, decimal? Threshold, bool AtLeast)[] Cities =
    [
        ("CO-DENVER", "Denver", "0820000", 5.75m, 4.00m, 500m, true),
        ("CO-GLENDALE", "Glendale", "0830340", 5.00m, 5.00m, 750m, false),
        ("CO-GREENWOODVILLAGE", "Greenwood Village", "0833035", 2.00m, 2.00m, 250m, true),
        ("CO-SHERIDAN", "Sheridan", "0869645", 3.00m, 3.00m, null, true),
    ];

    public string State => "CO";

    public bool IsImplemented => true;

    public void Build(string sourcesFolder, string editionFolder, CensusFiles census)
    {
        var areas = new List<UsLocalAreaRates>();
        var collectors = new List<UsCollector>();
        var zips = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        var places = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);

        foreach (var city in Cities)
        {
            string collectorId = city.Id;
            areas.Add(new UsLocalAreaRates
            {
                Id = city.Id,
                State = "CO",
                Name = city.Name,
                Kind = "city",
                Family = "co-opt",
                FlatAmount = city.Employee,
                FlatPer = "month",
                Threshold = city.Threshold,
                CollectorId = collectorId,
                Parameters = JsonSerializer.SerializeToElement(new { employerAmount = city.Employer, thresholdAtLeast = city.AtLeast }),
            });
            collectors.Add(new UsCollector
            {
                Id = collectorId,
                Name = city.Id == "CO-DENVER" ? "Denver Department of Finance, Treasury Division" : $"City of {city.Name}",
                Deposits = city.Id == "CO-DENVER" ? DenverDeposits() : [],
            });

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
        string path = Path.Combine(editionFolder, "local", "CO.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var options = new JsonSerializerOptions(UsRateJson.Options) { WriteIndented = true };
        File.WriteAllText(path, JsonSerializer.Serialize(file, options) + Environment.NewLine);
    }

    // Denver's return is due the last day of the month after the period: monthly for 10 or more employees, quarterly for fewer.
    private static List<UsDepositOption> DenverDeposits() =>
    [
        new() { Frequency = UsDepositFrequency.Monthly, Due = new UsDueRule { Rule = "dayOfNextMonth", Day = 31 } },
        new() { Frequency = UsDepositFrequency.Quarterly, Due = new UsDueRule { Rule = "lastDayOfMonthAfterQuarter" } },
    ];
}
