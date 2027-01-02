using System.Text.Json;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.UsPayrollRates.Census;

namespace ArgoBooks.UsPayrollRates.Local;

/// <summary>West Virginia's city service fees, a flat dollar amount per calendar week worked in the city. Each city's figure comes from its own ordinance or fee page in the sources folder.</summary>
public class WVLocalBuilder : ILocalBuilder
{
    private sealed record City(string Id, string Name, string PlaceGeoid, decimal WeeklyFee, int Day);

    // Huntington's figure is from its 2015 remittance form citing Article 772.04; Parkersburg's from its fees page.
    private static readonly City[] Cities =
    [
        new("WV-HUNTINGTON", "Huntington", "5439460", 5.00m, 30),
        new("WV-MORGANTOWN", "Morgantown", "5455756", 3.00m, 30),
        new("WV-PARKERSBURG", "Parkersburg", "5462140", 2.50m, 30),
        new("WV-WHEELING", "Wheeling", "5486452", 2.00m, 0),
    ];

    public string State => "WV";

    public bool IsImplemented => true;

    public void Build(string sourcesFolder, string editionFolder, CensusFiles census)
    {
        var areas = new List<UsLocalAreaRates>();
        var collectors = new List<UsCollector>();
        var zips = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        var keys = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);

        foreach (City city in Cities)
        {
            areas.Add(new UsLocalAreaRates
            {
                Id = city.Id,
                State = "WV",
                Name = city.Name,
                Kind = "city",
                Family = "cityServiceFee",
                FlatAmount = city.WeeklyFee,
                FlatPer = "week",
                CollectorId = city.Id,
            });

            // Wheeling's regulations set the due date at one month after the quarter; the others at 30 days.
            UsDueRule due = city.Day == 0
                ? new UsDueRule { Rule = "lastDayOfMonthAfterQuarter" }
                : new UsDueRule { Rule = "dayOfMonthAfterQuarter", Day = city.Day };
            collectors.Add(new UsCollector
            {
                Id = city.Id,
                Name = $"City of {city.Name} Finance Department",
                Deposits = [new UsDepositOption { Frequency = UsDepositFrequency.Quarterly, Due = due }],
            });

            keys[$"place:{city.PlaceGeoid}"] = [city.Id];
            foreach (string zip in census.ZipsForPlace(city.PlaceGeoid))
            {
                if (!zips.TryGetValue(zip, out List<string>? ids))
                {
                    ids = [];
                    zips[zip] = ids;
                }

                ids.Add(city.Id);
            }
        }

        var file = new Dictionary<string, object>
        {
            ["areas"] = areas,
            ["collectors"] = collectors,
            ["zips"] = zips,
            ["census"] = keys,
        };

        var options = new JsonSerializerOptions(UsRateJson.Options) { WriteIndented = true };
        string folder = Path.Combine(editionFolder, "local");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "WV.json"), JsonSerializer.Serialize(file, options) + Environment.NewLine);
    }
}
