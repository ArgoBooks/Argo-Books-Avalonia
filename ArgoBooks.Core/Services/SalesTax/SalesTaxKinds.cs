using System.Text.RegularExpressions;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>
/// The fixed kinds of product and purchase a rules file can give its own code to, such as groceries or meals.
/// </summary>
public static partial class SalesTaxKinds
{
    public static IReadOnlyList<string> ProductKinds { get; } =
    [
        "standard", "groceries", "freshProduce", "restaurantMeals", "alcohol", "books", "newspapers", "clothing", "childrensClothing", "medicine",
        "medicalDevices", "digitalServices", "passengerTransport", "accommodation", "financialServices", "insurance",
        "education", "healthcare", "residentialRent", "land",
    ];

    public static IReadOnlyList<string> PurchaseKinds { get; } =
    [
        "general", "meals", "entertainment", "vehicles", "fuel", "travel", "gifts", "phone", "capital",
    ];

    private static readonly (Regex Words, string Kind)[] Guesses =
    [
        (MealWords(), "meals"),
        (EntertainmentWords(), "entertainment"),
        (FuelWords(), "fuel"),
        (TravelWords(), "travel"),
        (GiftWords(), "gifts"),
    ];

    /// <summary>The purchase kind a category's name suggests, or null when it suggests none.</summary>
    public static string? GuessPurchaseKind(string categoryName)
    {
        if (string.IsNullOrWhiteSpace(categoryName))
        {
            return null;
        }

        foreach ((Regex words, string kind) in Guesses)
        {
            if (words.IsMatch(categoryName))
            {
                return kind;
            }
        }

        return null;
    }

    [GeneratedRegex(@"\b(meals?|restaurants?|food and drink)\b", RegexOptions.IgnoreCase)]
    private static partial Regex MealWords();

    [GeneratedRegex(@"\bentertainment\b", RegexOptions.IgnoreCase)]
    private static partial Regex EntertainmentWords();

    [GeneratedRegex(@"\b(fuel|gas|petrol)\b", RegexOptions.IgnoreCase)]
    private static partial Regex FuelWords();

    [GeneratedRegex(@"\btravel\b", RegexOptions.IgnoreCase)]
    private static partial Regex TravelWords();

    [GeneratedRegex(@"\bgifts?\b", RegexOptions.IgnoreCase)]
    private static partial Regex GiftWords();
}
