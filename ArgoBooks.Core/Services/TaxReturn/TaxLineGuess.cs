using ArgoBooks.Core.Enums;

namespace ArgoBooks.Core.Services.TaxReturn;

/// <summary>Guesses the form line an expense category belongs on from its name.</summary>
public static class TaxLineGuess
{
    // Each rule is (all-of-any groups, T2125 line, Schedule C line, UK line, Australian line); the first rule that matches wins.
    private sealed record Rule(string[][] Needs, string[] Without, string? T2125, string? ScheduleC, string? Uk, string? Au);

    /// <summary>Marks a rule that doesn't apply to a form, so the search goes on to the next rule.</summary>
    private const string Skip = "skip";

    private const string LeftOut = TaxLines.LeftOut;

    private static Rule R(string? t2125, string? c, string? uk, string? au, params string[] any) => new([any], [], t2125, c, uk, au);

    // The vehicle lines are tried after these rules and before the next table so that they win over its interest, rent and vehicle rules.
    private static readonly Rule[] FirstRules =
    [
        new([["uncategorized"]], [], null, null, null, null),
        // Income tax and the sales tax a business collects and remits are deductible on no form.
        new([["income tax", "estimated tax", "sales tax", "gst", "hst", "instalment", "installment"]], [], null, null, null, null),
        R(Skip, Skip, null, null, "vat", "national insurance", "payg", "self assessment"),
        new([["travel", "trip"], ["entertain"]], [], null, null, null, null),
        new([["travel", "trip"], ["meal", "food"]], [], null, null, "U20", "AP"),
        new([["equipment"]], ["rental", "lease", "repair"], null, null, null, null),
        // Schedule C, the UK and Australia allow no deduction for entertainment, while the T2125 takes it with meals.
        new([["entertain"]], [], "8523", null, LeftOut, LeftOut),
        // A meal away from travel is entertaining in the UK and Australia.
        R("8523", "C24b", LeftOut, LeftOut, "meal")
    ];

    private static readonly Rule[] Rules =
    [
        R("9060", "C27b", "U20", "AP", "mileage paid back"),
        new([["interest"], ["card"]], [], Skip, Skip, "U26", "AQ"),
        R("8710", "C16c", "U25", "AQ", "interest"),
        R("8360", "C11", "U19", "AF", "subcontract"),
        R("8860", "C11", "U19", "AF", "contractor", "contract service", "contract labo"),
        new([["rental", "lease"], ["equipment", "vehicle", "machine"]], [], "8910", "C20a", "U30", "AJ"),
        R("9281", "C9", "U20V", "AN", "vehicle", "fuel", "mileage", "toll", "parking", "auto", "automobile", "automotive"),
        R("8521", "C8", "U24", "AP", "advertis", "marketing", "promotion"),
        R("8690", "C15", "U21", "AP", "insurance"),
        R("8710", "C27b", "U26", "AP", "bank", "card fee", "merchant", "payment processing"),
        R("9180", "C23", "U21", "AP", "property tax"),
        R(Skip, Skip, "U21", "AP", "business rates"),
        // Taxes other than those above are left for the owner to place, since most a UK or Australian business pays aren't deductible.
        R(Skip, Skip, null, null, "tax"),
        R("8760", "C23", "U30", "AP", "licen", "dues", "membership", "permit", "tax"),
        R("8860", "C17", "U28", "AP", "legal", "accounting", "professional", "consult", "bookkeep"),
        R("8910", "C20b", "U21", "AK", "rent", "lease"),
        R("8960", "C21", "U22", "AO", "repair", "maintenance"),
        R("9200", "C24a", "U20", "AP", "travel"),
        R(Skip, Skip, "U23", "AP", "phone", "telephone", "internet"),
        R("9220", "C25", "U21", "AP", "phone", "telephone", "internet", "utilit", "electric", "hydro", "water", "heat"),
        R(Skip, Skip, "U23", "AP", "postage"),
        R("9275", "C27b", "U30", "AP", "shipping", "delivery", "freight", "postage", "courier"),
        R("8810", "C27b", "U23", "AP", "software", "subscription", "hosting", "cloud"),
        R("8810", "C18", "U23", "AP", "office"),
        R("8320", "C36", "U17", "AL", "inventory", "purchases", "stock", "resale"),
        R("8320", "C38", "U17", "AL", "raw material", "ingredient", "materials"),
        R(Skip, Skip, "U23", "AP", "stationery"),
        R("8811", "C22", "U30", "AP", "supplies", "stationery"),
        R(Skip, Skip, "U19", "AG", "superannuation"),
        R("9060", "C26", "U19", "AP", "wage", "salar", "payroll"),
        R("9270", "C10", "U17", "AF", "commission"),
        R("9270", "C27b", "U30", "AP", "training", "education", "course")
    ];

    // These start unrelated longer words, such as "taxi" and "autodesk", so they match only as a whole word or its plural.
    private static readonly HashSet<string> WholeWordsOnly = ["tax", "auto"];

    private static readonly HashSet<string> VehicleWords = ["vehicle", "vehicles", "car", "cars", "truck", "trucks", "auto", "autos", "automobile"];

    /// <summary>The lines a vehicle's parking, loan and lease go on, which must be tried before the general interest, rent and vehicle rules.</summary>
    private sealed record VehicleLines(string Parking, bool Tolls, string Loan, string Lease);

    private static VehicleLines VehicleLinesFor(TaxForm form) => form switch
    {
        TaxForm.T2125 => new("9281P", false, "9281I", "9281L"),
        TaxForm.SA103S or TaxForm.SA103F => new("U20", true, "U25V", "U20V"),
        TaxForm.BpiSchedule => new("AP", true, "AQV", "AJV"),
        _ => new("C9P", true, "C16b", "C20aL")
    };

    private static string? VehicleLine(TaxForm form, string name, Func<string, bool> has)
    {
        var lines = VehicleLinesFor(form);
        if (has("parking") || (lines.Tolls && has("toll")))
            return lines.Parking;

        var words = SplitLetters(name);
        if (!words.Any(VehicleWords.Contains))
            return null;
        if (has("interest") || has("loan"))
            return lines.Loan;
        if (has("lease") || has("leasing") || has("rental"))
            return lines.Lease;
        return null;
    }

    private static IEnumerable<string> SplitLetters(string text)
    {
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var letter = i < text.Length && char.IsLetter(text[i]);
            if (letter && start < 0)
                start = i;
            else if (!letter && start >= 0)
            {
                yield return text[start..i];
                start = -1;
            }
        }
    }

    /// <summary>The line code for the category, <see cref="TaxLines.LeftOut"/> for a name that is never deductible, or null when the name gives no safe guess.</summary>
    public static string? For(TaxForm form, string categoryName)
    {
        var name = categoryName.ToLowerInvariant();
        bool Has(string keyword) => HasWord(name, keyword);

        if (TryMatch(FirstRules, form, Has, out var first))
            return first;

        if (VehicleLine(form, name, Has) is { } vehicle)
            return vehicle;

        if (TryMatch(Rules, form, Has, out var guess))
            return guess;

        return null;
    }

    private static string? Column(Rule rule, TaxForm form) => form switch
    {
        TaxForm.T2125 => rule.T2125,
        TaxForm.SA103S or TaxForm.SA103F => rule.Uk,
        TaxForm.BpiSchedule => rule.Au,
        _ => rule.ScheduleC
    };

    /// <summary>Finds the first rule that matches and applies to the form, whose line may be null for a name that is deliberately given no guess.</summary>
    private static bool TryMatch(Rule[] rules, TaxForm form, Func<string, bool> has, out string? line)
    {
        foreach (var rule in rules)
        {
            if (rule.Needs.All(group => group.Any(has)) && !rule.Without.Any(has) && Column(rule, form) is var column && column != Skip)
            {
                line = column;
                return true;
            }
        }

        line = null;
        return false;
    }

    /// <summary>Whether the keyword starts a word in the name, so "vehicle" finds "Vehicles" but "stock" doesn't find "Shutterstock".</summary>
    private static bool HasWord(string name, string keyword)
    {
        for (var at = name.IndexOf(keyword, StringComparison.Ordinal); at >= 0; at = name.IndexOf(keyword, at + 1, StringComparison.Ordinal))
        {
            if (at > 0 && char.IsLetterOrDigit(name[at - 1]))
                continue;
            if (!WholeWordsOnly.Contains(keyword))
                return true;

            var end = at + keyword.Length;
            var rest = name[end..].TakeWhile(char.IsLetterOrDigit).Count();
            if (rest == 0 || name.AsSpan(end, rest) is "s" or "es")
                return true;
        }
        return false;
    }
}
