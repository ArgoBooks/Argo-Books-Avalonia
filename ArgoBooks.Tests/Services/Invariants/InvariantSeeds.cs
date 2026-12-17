using System.Globalization;

namespace ArgoBooks.Tests.Services.Invariants;

/// <summary>
/// The seeds the invariant tests build companies from: 1 to 20 by default, or whatever the
/// ARGO_INVARIANT_SEEDS environment variable lists, such as "1-300" or "7,42" or "1-5,42".
/// </summary>
public static class InvariantSeeds
{
    public const string VariableName = "ARGO_INVARIANT_SEEDS";

    public static IEnumerable<object[]> All() =>
        Parse(Environment.GetEnvironmentVariable(VariableName)).Select(seed => new object[] { seed });

    internal static IReadOnlyList<int> Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return Enumerable.Range(1, 20).ToList();

        var seeds = new List<int>();
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var range = part.Split('-', StringSplitOptions.TrimEntries);
            if (range.Length == 1 && int.TryParse(range[0], NumberStyles.None, CultureInfo.InvariantCulture, out var one))
                seeds.Add(one);
            else if (range.Length == 2
                     && int.TryParse(range[0], NumberStyles.None, CultureInfo.InvariantCulture, out var from)
                     && int.TryParse(range[1], NumberStyles.None, CultureInfo.InvariantCulture, out var to)
                     && from <= to)
                seeds.AddRange(Enumerable.Range(from, to - from + 1));
            else
                throw new FormatException($"{VariableName} has \"{part}\", which is neither a seed like 7 nor a range like 1-300.");
        }

        return seeds.Distinct().ToList();
    }
}
