namespace ArgoBooks.Core.Services;

/// <summary>What the Sales by Customer report adds up for a date range, in one currency: each customer's sales before tax less refunds, keyed by customer id with "" for sales with no customer. Amounts are empty when <see cref="NeedsRates"/> is true.</summary>
/// <param name="WaitingForRates">The sales in the range still waiting for an exchange rate, which count as nothing until it arrives.</param>
public sealed record CustomerSalesFigures(string Currency, bool NeedsRates, IReadOnlyDictionary<string, decimal> NetByCustomerId, int WaitingForRates);
