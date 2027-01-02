using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Integrations;

namespace ArgoBooks.Core.Services.Integrations;

/// <summary>
/// Finds Salla's payouts among bank deposits. Salla shares no payout figures, so a deposit naming Salla is matched to the
/// oldest orders still in the Salla balance whose running total it equals, and is ignored since those sales are in the books.
/// </summary>
public static class SallaPayouts
{
    public const string IgnoreReason = "Salla payout (already imported)";

    /// <summary>How far the running total may be from the deposit per order, in halalas, since the fees are worked out from Salla's rates.</summary>
    private const long HalalasPerOrder = 2;

    /// <summary>True when the bank's description names Salla, in English or Arabic.</summary>
    public static bool NamesSalla(string? description) =>
        !string.IsNullOrEmpty(description) &&
        (description.Contains("salla", StringComparison.OrdinalIgnoreCase) || description.Contains("سلة", StringComparison.Ordinal));

    public static void AutoIgnore(List<BankStatementLine> lines, CompanyData data)
    {
        var balance = data.Settings.Integrations.Salla.Balance;
        if (balance.Count == 0)
            return;
        var changed = false;

        // A deposit the merchant took back out of Ignored hands its orders back to the balance.
        var byId = lines.Where(l => !string.IsNullOrEmpty(l.Id)).ToDictionary(l => l.Id, StringComparer.Ordinal);
        foreach (var entry in balance.Where(e => e.PaidOutLineId != null))
        {
            if (byId.TryGetValue(entry.PaidOutLineId!, out var line) && !(line.MatchStatus == BankLineMatchStatus.Ignored && line.IgnoreReason == IgnoreReason))
            {
                entry.PaidOutLineId = null;
                changed = true;
            }
        }

        foreach (var line in lines.Where(l => l.Amount > 0 && l.MatchStatus is not (BankLineMatchStatus.Matched or BankLineMatchStatus.Ignored)
                                              && NamesSalla(l.Description)).OrderBy(l => l.Date))
        {
            var unpaid = balance.Where(e => e.PaidOutLineId == null && e.Date.Date < line.Date.Date).OrderBy(e => e.Date).ToList();
            if (Carried(unpaid, ArgoMoney.ToMinorUnits(line.Amount, "SAR")) is not { } count)
                continue;
            foreach (var entry in unpaid.Take(count))
                entry.PaidOutLineId = line.Id;
            line.MatchStatus = BankLineMatchStatus.Ignored;
            line.IgnoreReason = IgnoreReason;
            changed = true;
        }

        if (changed)
            data.MarkAsModified();
    }

    /// <summary>How many of the oldest entries the deposit carries, the count whose running total is closest to it within the allowance, or null when none is.</summary>
    internal static int? Carried(IReadOnlyList<SallaBalanceEntry> unpaid, long deposit)
    {
        int? best = null;
        long bestOff = long.MaxValue, running = 0;
        for (var i = 0; i < unpaid.Count; i++)
        {
            running += unpaid[i].Net;
            var off = Math.Abs(running - deposit);
            if (off <= HalalasPerOrder * (i + 1) && off < bestOff)
            {
                best = i + 1;
                bestOff = off;
            }
        }
        return best;
    }
}
