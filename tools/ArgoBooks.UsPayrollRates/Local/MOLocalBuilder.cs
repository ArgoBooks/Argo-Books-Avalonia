using System.Text.Json;
using System.Text.Json.Serialization;
using ArgoBooks.UsPayrollRates.Census;

namespace ArgoBooks.UsPayrollRates.Local;

/// <summary>Writes Missouri's two earnings taxes: Kansas City's 1% and St. Louis' 1% plus the employer's 0.5% payroll expense tax.</summary>
public class MOLocalBuilder : ILocalBuilder
{
    private const string KansasCityPlace = "2938000";
    private const string StLouisPlace = "2965000";
    private const string StLouisCounty = "29510";

    public string State => "MO";

    public bool IsImplemented => true;

    public void Build(string sourcesFolder, string editionFolder, CensusFiles census)
    {
        List<string> kansasCityZips = census.ZipsForPlace(KansasCityPlace).Order().ToList();
        List<string> stLouisZips = census.ZipsForPlace(StLouisPlace).Union(census.ZipsForCounty(StLouisCounty)).Order().ToList();

        var zips = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (string zip in kansasCityZips)
        {
            zips[zip] = ["MO-KC"];
        }

        foreach (string zip in stLouisZips)
        {
            if (!zips.TryGetValue(zip, out List<string>? ids))
            {
                zips[zip] = ids = [];
            }

            ids.Add("MO-STL");
        }

        var file = new
        {
            areas = new object[]
            {
                new
                {
                    id = "MO-KC", state = "MO", name = "Kansas City", kind = "city", family = "mo-earnings",
                    residentRate = 0.01m, nonresidentRate = 0.01m, collectorId = "MO-KC-REVENUE",
                },
                new
                {
                    id = "MO-STL", state = "MO", name = "St. Louis", kind = "city", family = "mo-earnings",
                    residentRate = 0.01m, nonresidentRate = 0.01m, collectorId = "MO-STL-COLLECTOR",
                    parameters = new { payrollExpenseRate = 0.005m },
                },
            },
            collectors = new object[]
            {
                new
                {
                    id = "MO-KC-REVENUE", name = "City of Kansas City, Missouri Revenue Division",
                    deposits = new object[] { Quarterly() },
                },
                new
                {
                    id = "MO-STL-COLLECTOR", name = "City of St. Louis Collector of Revenue",
                    deposits = new object[] { Quarterly() },
                },
            },
            zips,
            census = new SortedDictionary<string, string[]>(StringComparer.Ordinal)
            {
                [$"county:{StLouisCounty}"] = ["MO-STL"],
                [$"place:{KansasCityPlace}"] = ["MO-KC"],
                [$"place:{StLouisPlace}"] = ["MO-STL"],
            },
        };

        string folder = Path.Combine(editionFolder, "local");
        Directory.CreateDirectory(folder);
        var options = new JsonSerializerOptions { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
        File.WriteAllText(Path.Combine(folder, "MO.json"), JsonSerializer.Serialize(file, options) + "\n");
    }

    // The quarterly returns (St. Louis W-10/P-10, Kansas City RD-110) are due the last day of the month after the quarter.
    private static object Quarterly() => new { frequency = "Quarterly", due = new { rule = "lastDayOfMonthAfterQuarter" } };
}
