using ArgoBooks.Core.Models.India;

namespace ArgoBooks.Core.Models.Invoices;

/// <summary>The TCS an invoice collects on one kind of goods, kept as it was worked out when the invoice was saved.</summary>
public sealed record InvoiceTcs
{
    [JsonPropertyName("goods")]
    public TcsGoods Goods { get; set; }

    /// <summary>The Form 143 collection code, such as 1073 for scrap.</summary>
    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    /// <summary>What the buyer is charged for those goods with their GST, in rupees.</summary>
    [JsonPropertyName("base")]
    public decimal Base { get; set; }

    /// <summary>The rate in percent.</summary>
    [JsonPropertyName("rate")]
    public decimal Rate { get; set; }

    /// <summary>The TCS in whole rupees, which the invoice adds to its total.</summary>
    [JsonPropertyName("tcs")]
    public decimal Tcs { get; set; }

    /// <summary>True when the buyer had no valid PAN, so the higher rate was used.</summary>
    [JsonPropertyName("noPan")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool NoPan { get; set; }
}

/// <summary>The TCS goods on one line of a sale and how its amount is counted.</summary>
/// <param name="Rate">The rate the buyer pays on them, in percent.</param>
/// <param name="AddsGst">True when the line's GST is charged on top of its amount, which then counts toward the TCS.</param>
/// <param name="GstRate">The line's GST rate.</param>
/// <param name="UnitAbove">For a motor vehicle, the price of one above which it takes TCS; null for goods that take it whatever the amount.</param>
public sealed record TcsLineMark(TcsGoods Goods, decimal Rate, bool NoPan, bool AddsGst, decimal GstRate, decimal? UnitAbove)
{
    /// <summary>What the buyer is charged for the line, with its GST.</summary>
    public decimal AmountOf(Common.LineItem line, bool pricesIncludeTax)
    {
        var gross = line.Subtotal;
        return pricesIncludeTax || !AddsGst ? gross : gross + Math.Round(gross * GstRate / 100m, 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>Whether the line takes TCS at the amount it is charged.</summary>
    public bool Takes(Common.LineItem line, decimal amount) =>
        amount > 0 && (UnitAbove is not { } above || line.Quantity > 0 && amount / line.Quantity > above);
}
