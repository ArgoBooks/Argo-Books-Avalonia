namespace ArgoBooks.Core.Services;

/// <summary>
/// Splits one received amount across the invoices a payment pays.
/// </summary>
public static class PaymentAllocation
{
    /// <summary>
    /// Fills each slot in order up to what it owes until <paramref name="received"/> runs out.
    /// Extra money is left unspent, and an amount of zero or less applies nothing.
    /// </summary>
    public static decimal[] Fill(decimal received, IReadOnlyList<decimal> owes)
    {
        var applied = new decimal[owes.Count];
        var left = received;
        for (var i = 0; i < owes.Count && left > 0; i++)
        {
            applied[i] = Math.Min(left, Math.Max(0, owes[i]));
            left -= applied[i];
        }
        return applied;
    }
}
