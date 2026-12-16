using ArgoBooks.Core.Models.Mileage;

namespace ArgoBooks.Core.Services.Mileage;

/// <summary>
/// Checks a mileage rate file before the app uses it, the same check whether it was built into the app or downloaded.
/// </summary>
public static class MileageRateValidator
{
    private const decimal MaxRate = 5m;
    private const decimal MaxTierLimit = 100_000m;

    /// <summary>Everything wrong with the file, or an empty list when it is fit to use.</summary>
    public static List<string> Validate(MileageRateFile file)
    {
        var problems = new List<string>();
        // A download can say "canada": null, which deserializes to a null list.
        var canada = file.Canada ?? [];
        var unitedStates = file.UnitedStates ?? [];

        if (file.Revision < 1)
            problems.Add("The revision must be 1 or more.");

        if (canada.Count == 0)
            problems.Add("There are no Canadian rates.");
        if (unitedStates.Count == 0)
            problems.Add("There are no US rates.");

        // The caps sit far above any real rate, so only a typo such as 73 for 0.73 trips them before it reaches every user.
        foreach (var rate in canada)
        {
            if (rate.FirstTier <= 0 || rate.AfterTier <= 0)
                problems.Add($"The Canadian rate starting {rate.From:yyyy-MM-dd} has a rate that is not above 0.");
            if (rate.FirstTier > MaxRate || rate.AfterTier > MaxRate)
                problems.Add($"The Canadian rate starting {rate.From:yyyy-MM-dd} has a rate above 5.");
            if (rate.TierLimit <= 0)
                problems.Add($"The Canadian rate starting {rate.From:yyyy-MM-dd} has a tier limit that is not above 0.");
            if (rate.TierLimit > MaxTierLimit)
                problems.Add($"The Canadian rate starting {rate.From:yyyy-MM-dd} has a tier limit above 100,000.");
            if (rate.TerritoryExtra < 0)
                problems.Add($"The Canadian rate starting {rate.From:yyyy-MM-dd} has a negative territory amount.");
            if (rate.TerritoryExtra > MaxRate)
                problems.Add($"The Canadian rate starting {rate.From:yyyy-MM-dd} has a territory amount above 5.");
            if (rate.To < rate.From)
                problems.Add($"The Canadian rate starting {rate.From:yyyy-MM-dd} ends before it starts.");
        }

        foreach (var rate in unitedStates)
        {
            if (rate.Rate <= 0)
                problems.Add($"The US rate starting {rate.From:yyyy-MM-dd} is not above 0.");
            if (rate.Rate > MaxRate)
                problems.Add($"The US rate starting {rate.From:yyyy-MM-dd} is above 5.");
            if (rate.To < rate.From)
                problems.Add($"The US rate starting {rate.From:yyyy-MM-dd} ends before it starts.");
        }

        if (Overlaps(canada.Select(r => (r.From, r.To)).ToList()))
            problems.Add("Canadian rates have dates that overlap.");
        if (Overlaps(unitedStates.Select(r => (r.From, r.To)).ToList()))
            problems.Add("US rates have dates that overlap.");

        return problems;
    }

    private static bool Overlaps(List<(DateTime From, DateTime To)> ranges)
    {
        var ordered = ranges.OrderBy(r => r.From).ToList();
        for (var i = 1; i < ordered.Count; i++)
        {
            if (ordered[i].From <= ordered[i - 1].To)
                return true;
        }
        return false;
    }
}
