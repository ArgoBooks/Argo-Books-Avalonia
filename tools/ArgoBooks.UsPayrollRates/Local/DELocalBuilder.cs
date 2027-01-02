using System.Text.Json;
using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.UsPayrollRates.Census;

namespace ArgoBooks.UsPayrollRates.Local;

/// <summary>Writes Delaware's local file: Wilmington's earned income tax, with its ZIP codes from the Census place file.</summary>
public class DELocalBuilder : ILocalBuilder
{
    private const string AreaId = "DE-WILMINGTON";
    private const string CollectorId = "DE-WILMINGTON-FIN";
    private const string PlaceKey = "place:1077580";

    private static readonly JsonSerializerOptions Output = new(UsRateJson.Options)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public string State => "DE";

    public bool IsImplemented => true;

    public void Build(string sourcesFolder, string editionFolder, CensusFiles census)
    {
        var area = new UsLocalAreaRates
        {
            Id = AreaId,
            State = "DE",
            Name = "Wilmington",
            Kind = "city",
            Family = "wilmington",
            ResidentRate = 0.0125m,
            NonresidentRate = 0.0125m,
            CollectorId = CollectorId,
        };

        // Section 303.C: a quarterly return on the 15th after each quarter, and a monthly return on the 15th when over $50 was withheld.
        var collector = new UsCollector
        {
            Id = CollectorId,
            Name = "City of Wilmington Department of Finance",
            Deposits =
            [
                new UsDepositOption { Frequency = UsDepositFrequency.Quarterly, Due = new UsDueRule { Rule = "dayOfMonthAfterQuarter", Day = 15 } },
                new UsDepositOption { Frequency = UsDepositFrequency.Monthly, Due = new UsDueRule { Rule = "dayOfNextMonth", Day = 15 } },
            ],
        };

        var zips = census.ZipsForPlace("1077580")
            .Where(z => z.Length == 5)
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToDictionary(z => z, _ => new List<string> { AreaId });

        var file = new
        {
            areas = new[] { area },
            collectors = new[] { collector },
            zips,
            census = new Dictionary<string, List<string>> { [PlaceKey] = [AreaId] },
        };

        string folder = Path.Combine(editionFolder, "local");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "DE.json"), JsonSerializer.Serialize(file, Output) + Environment.NewLine);
    }
}
