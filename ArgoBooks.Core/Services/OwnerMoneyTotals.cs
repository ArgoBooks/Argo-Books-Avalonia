using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;

namespace ArgoBooks.Core.Services;

/// <summary>What the owner put into the business and took out of it, which stays out of revenue, expenses and profit.</summary>
public static class OwnerMoneyTotals
{
    /// <summary>
    /// Money in and money out between two dates in <paramref name="displayCode"/>, both positive, each entry at the rate
    /// on its own date. Pending is true when a rate is missing, and that entry is left out.
    /// </summary>
    public static (decimal In, decimal Out, bool Pending) Between(CompanyData data, DateTime start, DateTime end, string displayCode)
    {
        decimal moneyIn = 0m, moneyOut = 0m;
        var pending = false;
        foreach (var entry in data.OwnerMoney.Where(e => e.Date.Date >= start.Date && e.Date.Date <= end.Date))
        {
            if (DisplayCurrency.FromNative(entry.Amount, entry.Currency, displayCode, entry.Date.Date) is not { } amount)
                pending = true;
            else if (entry.Direction == OwnerMoneyDirection.In)
                moneyIn += amount;
            else
                moneyOut += amount;
        }
        return (moneyIn, moneyOut, pending);
    }
}
