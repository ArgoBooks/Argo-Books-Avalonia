using System.Globalization;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Models.SalesTax;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>Fills the {rate} placeholders in a rules code's name with the rates in force on a date.</summary>
public static partial class TaxCodeNames
{
    [GeneratedRegex(@"\{rate(?::([^}]+))?\}")]
    private static partial Regex Placeholder();

    /// <summary>The name with {rate} as the combined percent of the code's parts and {rate:partId} as one part's, such as "GST 5% + QST 9.975%".</summary>
    public static string Resolve(SalesTaxRules rules, TaxCodeRule code, DateTime date) => Resolve(rules, code, date, 0m);

    /// <summary>The name with {rate} raised by <paramref name="added"/>, for a code charged with more parts than its own.</summary>
    public static string Resolve(SalesTaxRules rules, TaxCodeRule code, DateTime date, decimal added)
    {
        return Placeholder().Replace(code.Name, match =>
        {
            if (match.Groups[1].Success)
            {
                return Percent(rules.Part(match.Groups[1].Value)?.PercentOn(date) ?? 0m);
            }

            return Percent(code.Parts.Sum(p => rules.Part(p.PartId)?.PercentOn(date) ?? 0m) + added);
        });
    }

    /// <summary>A percentage such as 5% or 9.975%, with trailing zeros dropped.</summary>
    public static string Percent(decimal percent) => percent.ToString("0.####", CultureInfo.InvariantCulture) + "%";
}
