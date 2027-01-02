namespace ArgoBooks.Core.Services.Integrations;

/// <summary>A Salla Payments fee on one order: Salla's charge and the 15% VAT on it.</summary>
public sealed record SallaFee(decimal Fee, decimal Vat)
{
    public decimal Total => Fee + Vat;
}

/// <summary>
/// Salla Payments' fees, worked out from the rates Salla publishes, since its API gives no fee or payout figures.
/// Tabby, Tamara, bank transfer and cash on delivery carry no Salla fee.
/// </summary>
public static class SallaFees
{
    public const string RatesUrl = "https://help.salla.sa/topics/x/m8c13e9kufo5aso90kwokgjz/questions";

    private const decimal FixedFee = 1m;
    private const decimal FeeVat = 0.15m;

    /// <summary>The percentage Salla takes for a payment method, or null when Salla charges nothing for it.</summary>
    public static decimal? Rate(string method, string? cardScheme) => method switch
    {
        "mada" => 0.01m,
        "credit_card" => 0.022m,
        "stc_pay" => 0.013m,
        "apple_pay" or "google_pay" => cardScheme == "mada" ? 0.01m : 0.022m,
        _ => null
    };

    /// <summary>True for the methods whose money comes to the merchant in Salla's payout.</summary>
    public static bool PaidOutBySalla(string method) => Rate(method, null) != null;

    /// <summary>The fee on an order of this total, rounded to the halala, or null when the method has none.</summary>
    public static SallaFee? For(string method, string? cardScheme, decimal total)
    {
        if (Rate(method, cardScheme) is not { } rate)
            return null;
        var fee = Math.Round(FixedFee + total * rate, 2, MidpointRounding.AwayFromZero);
        return new SallaFee(fee, Math.Round(fee * FeeVat, 2, MidpointRounding.AwayFromZero));
    }
}

/// <summary>What a Salla sync brings in, in SAR, before anything is saved.</summary>
public sealed record SallaSyncPreview(
    IReadOnlyList<SallaOrder> Orders,
    IReadOnlyList<SallaRefund> Refunds,
    decimal Sales,
    decimal Vat,
    decimal Refunded,
    decimal Fees,
    decimal FeesVat,
    decimal OnlinePayments,
    int PaidElsewhere,
    int PaidOnDelivery)
{
    /// <summary>What the orders paid through Salla Payments leave in the Salla balance after fees, which the payouts to the bank draw on.</summary>
    public decimal ToBePaidOut => OnlinePayments - Fees - FeesVat;

    public static SallaSyncPreview From(IReadOnlyList<SallaOrder> orders, IReadOnlyList<SallaRefund> refunds)
    {
        decimal fees = 0, feesVat = 0, online = 0;
        foreach (var order in orders)
        {
            var total = ArgoMoney.ToDecimal(order.Total, order.Currency);
            if (SallaFees.For(order.PaymentMethod, order.CardScheme, total) is not { } fee)
                continue;
            fees += fee.Fee;
            feesVat += fee.Vat;
            online += total;
        }
        return new SallaSyncPreview(orders, refunds,
            orders.Sum(o => ArgoMoney.ToDecimal(o.Total, o.Currency)),
            orders.Sum(o => ArgoMoney.ToDecimal(o.Tax, o.Currency)),
            refunds.Sum(r => ArgoMoney.ToDecimal(r.Amount, "SAR")),
            fees, feesVat, online,
            orders.Count(o => o.PaymentMethod is "tabby" or "tamara"),
            orders.Count(o => o.PaymentMethod is "cod" or "bank"));
    }
}
