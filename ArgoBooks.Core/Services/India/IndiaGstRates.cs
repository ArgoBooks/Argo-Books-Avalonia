using System.Globalization;
using ArgoBooks.Core.Models.India;

namespace ArgoBooks.Core.Services.India;

/// <summary>The GST rates a product can carry, and the sale codes in the India rules file each one charges.</summary>
public static class IndiaGstRates
{
    /// <summary>The rates in percent a product can carry today; 0 is nil-rated.</summary>
    public static IReadOnlyList<decimal> Rates { get; } = [0m, 0.25m, 1.5m, 3m, 5m, 18m, 40m];

    /// <summary>The rate a new product starts with, which most goods and services carry.</summary>
    public const decimal StandardRate = 18m;

    public const string ExemptCodeId = "exempt";

    public const string NilRatedCodeId = "nil-rated";

    /// <summary>
    /// The ids of the sale codes for a product's GST rate: CGST and SGST for a sale inside the state, IGST for one outside it,
    /// or the exempt or nil-rated code. Null when the product carries no rate of its own.
    /// </summary>
    public static IReadOnlyList<string>? SaleCodeIds(ProductIndia? product)
    {
        if (product == null)
            return null;
        if (product.IsExempt)
            return [ExemptCodeId];
        if (product.GstRate is not { } rate)
            return null;
        if (rate == 0)
            return [NilRatedCodeId];
        var percent = rate.ToString("0.##", CultureInfo.InvariantCulture);
        return [$"cgst-sgst-{percent}", $"igst-{percent}"];
    }
}
