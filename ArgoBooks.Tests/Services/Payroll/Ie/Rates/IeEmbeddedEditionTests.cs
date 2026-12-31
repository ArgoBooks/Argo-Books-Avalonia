using System.Text.Json;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services.Payroll.Ie.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie.Rates;

/// <summary>The edition built into the app, read through the service the app shares, carries every figure of the test copy the engine tests use.</summary>
public class IeEmbeddedEditionTests
{
    // Sources are worded per file and dated by the check, so only the figures are compared.
    private static readonly HashSet<string> NotFigures = ["sources", "holidaySources", "checkedOn"];

    private static IePayrollRateTable Edition() =>
        IePayrollRateService.Shared.GetEmbedded("IE-2027") ?? throw new Xunit.Sdk.XunitException("No built-in IE-2027 edition.");

    [Fact]
    public void TheBuiltInEditionLoadsThroughTheSharedServiceWithNoProblems()
    {
        IePayrollRateTable edition = Edition();

        Assert.Equal("IE-2027", edition.EditionId);
        Assert.Equal(new DateTime(2027, 1, 1), edition.EffectiveFrom);
        Assert.Equal(new DateTime(2027, 12, 31), edition.EffectiveTo);
        Assert.Equal("IE-2027", IePayrollRateService.Shared.GetForDate(new DateTime(2027, 6, 15))?.EditionId);
        Assert.Empty(IePayrollRateValidator.Problems(edition));
    }

    [Fact]
    public void ThereIsNoEditionBefore2027()
    {
        Assert.Null(IePayrollRateService.Shared.GetForDate(new DateTime(2026, 12, 31)));
        Assert.DoesNotContain(IePayrollRateService.Shared.GetAll(), t => t.EffectiveFrom.Year < 2027);
    }

    [Fact]
    public void TheBuiltInEditionCarriesEveryFigureOfTheTestCopy()
    {
        var differences = new List<string>();
        Compare(Node(Edition()), Node(IeTestRates.Edition2027()), "$", differences);

        Assert.True(differences.Count == 0, "The built-in edition and IeTestRates differ at: " + string.Join("; ", differences));
    }

    [Fact]
    public void TheComparisonCatchesAChangedFigure()
    {
        IePayrollRateTable changed = IeTestRates.Edition2027();
        changed.Benefits.Car.Categories[2].Percents[1] = 21.5m;
        changed.Holidays.RemoveAt(9);
        var differences = new List<string>();

        Compare(Node(Edition()), Node(changed), "$", differences);

        Assert.Equal(["$.benefits.car.categories[2].percents[1]: 21 and 21.5", "$.holidays: 10 and 9 entries"], differences);
    }

    private static JsonNode Node(IePayrollRateTable table) => JsonNode.Parse(JsonSerializer.Serialize(table, IeRateJson.Options))!;

    // Numbers compare by value, so 600 and 600.00 are the same figure.
    private static void Compare(JsonNode? a, JsonNode? b, string path, List<string> differences)
    {
        switch (a, b)
        {
            case (JsonObject x, JsonObject y):
                foreach (string key in x.Select(p => p.Key).Union(y.Select(p => p.Key)).Where(k => !NotFigures.Contains(k)))
                {
                    Compare(x[key], y[key], $"{path}.{key}", differences);
                }

                break;
            case (JsonArray x, JsonArray y):
                if (x.Count != y.Count)
                {
                    differences.Add($"{path}: {x.Count} and {y.Count} entries");
                    break;
                }

                for (int i = 0; i < x.Count; i++)
                {
                    Compare(x[i], y[i], $"{path}[{i}]", differences);
                }

                break;
            case (JsonValue x, JsonValue y) when x.GetValueKind() == JsonValueKind.Number && y.GetValueKind() == JsonValueKind.Number:
                if (x.GetValue<decimal>() != y.GetValue<decimal>())
                {
                    differences.Add($"{path}: {x.ToJsonString()} and {y.ToJsonString()}");
                }

                break;
            default:
                if (a?.ToJsonString() != b?.ToJsonString())
                {
                    differences.Add($"{path}: {a?.ToJsonString() ?? "nothing"} and {b?.ToJsonString() ?? "nothing"}");
                }

                break;
        }
    }
}
