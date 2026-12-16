using ArgoBooks.Core.Enums;

namespace ArgoBooks.Core.Services.TaxSummary;

/// <summary>Guesses the form line an expense category belongs on from its name.</summary>
public static class TaxLineGuess
{
    // Each rule is (all-of-any groups, T2125 line, Schedule C line); the first rule that matches wins.
    private sealed record Rule(string[][] Needs, string[] Without, string? T2125, string? ScheduleC);

    private static Rule R(string t2125, string c, params string[] any) => new([any], [], t2125, c);

    private static readonly Rule[] Rules =
    [
        new([["uncategorized"]], [], null, null),
        new([["travel", "trip"], ["meal", "food", "entertain"]], [], null, null),
        new([["equipment"]], ["rental", "lease", "repair"], null, null),
        R("8523", "C24b", "meal", "entertain"),
        R("8710", "C16c", "interest"),
        R("8360", "C11", "subcontract"),
        R("8860", "C11", "contractor", "contract service", "contract labo"),
        new([["rental", "lease"], ["equipment", "vehicle", "machine"]], [], "8910", "C20a"),
        R("9281", "C9", "vehicle", "fuel", "mileage", "toll", "parking", "auto"),
        R("8521", "C8", "advertis", "marketing", "promotion"),
        R("8690", "C15", "insurance"),
        R("8710", "C27b", "bank", "card fee", "merchant", "payment processing"),
        R("9180", "C23", "property tax"),
        R("8760", "C23", "licen", "dues", "membership", "permit", "tax"),
        R("8860", "C17", "legal", "accounting", "professional", "consult", "bookkeep"),
        R("8910", "C20b", "rent", "lease"),
        R("8960", "C21", "repair", "maintenance"),
        R("9200", "C24a", "travel"),
        R("9220", "C25", "phone", "internet", "utilit", "electric", "hydro", "water", "heat"),
        R("9275", "C27b", "shipping", "delivery", "freight", "postage", "courier"),
        R("8810", "C27b", "software", "subscription", "hosting", "cloud"),
        R("8810", "C18", "office"),
        R("8320", "C36", "inventory", "purchases", "stock", "resale"),
        R("8320", "C38", "raw material", "ingredient", "materials"),
        R("8811", "C22", "supplies", "stationery"),
        R("9060", "C26", "wage", "salar", "payroll"),
        R("9270", "C10", "commission"),
        R("9270", "C27b", "training", "education", "course")
    ];

    /// <summary>The line code for the category, or null when the name gives no safe guess.</summary>
    public static string? For(TaxForm form, string categoryName)
    {
        var name = categoryName.ToLowerInvariant();

        foreach (var rule in Rules)
        {
            var matches = rule.Needs.All(group => group.Any(name.Contains))
                          && !rule.Without.Any(name.Contains);
            if (matches)
                return form == TaxForm.T2125 ? rule.T2125 : rule.ScheduleC;
        }

        return null;
    }
}
