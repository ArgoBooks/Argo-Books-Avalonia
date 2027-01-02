using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.EInvoicing.French;

/// <summary>One Encaissée an invoice still needs: the money received on a day, and its share at each VAT rate.</summary>
public sealed record FrenchCashDue(DateOnly Day, decimal Amount, IReadOnlyList<FrenchRateAmount> ByRate);

/// <summary>
/// The Encaissée statuses a French e-invoice owes from the payments recorded on it (BOI-TVA-DECLA-20-30-60): one for each payment
/// on services whose VAT falls due when paid, with the amount split over the invoice's VAT rates.
/// </summary>
public static class FrenchCashing
{
    /// <summary>Whether payments on an invoice of this category are reported: services, with no débits option and VAT to pay.</summary>
    public static bool Applies(FranceEInvoiceSettings? settings, FrenchOperationCategory category) =>
        settings is { VatOnDebits: false } && settings.VatRegime != FrenchVatRegime.Franchise && category != FrenchOperationCategory.Goods;

    /// <summary>
    /// The Encaissées still to send, oldest payment first. Payments are covered in date order by what was already reported, so none
    /// is reported twice. When refunds or deleted payments leave less received than was reported, the one Encaissée due is negative,
    /// for the difference; it is dated on the last refund, or on <paramref name="today"/> when a payment was deleted.
    /// </summary>
    public static IReadOnlyList<FrenchCashDue> Due(IEnumerable<Payment> payments, FrenchInvoiceTrack track, EInvoiceDocument document, DateOnly today)
    {
        var reported = FrenchStatuses.CashedSoFar(track);
        var cash = payments.Where(MovesMoney).ToList();
        var givenBack = -cash.Where(p => p.Amount < 0).Sum(p => p.Amount);
        var net = cash.Sum(p => p.Amount);
        if (reported - net >= 0.01m)
        {
            var day = cash.Where(p => p.Amount < 0).Select(p => DateOnly.FromDateTime(p.Date)).DefaultIfEmpty(today).Max();
            return [new FrenchCashDue(day, net - reported, Split(document, net - reported))];
        }

        var covered = reported + givenBack;
        var due = new List<FrenchCashDue>();
        var upTo = 0m;
        foreach (var payment in cash.Where(p => p.Amount > 0).OrderBy(p => p.Date).ThenBy(p => p.CreatedAt))
        {
            var from = upTo;
            upTo += payment.Amount;
            var left = upTo - Math.Max(from, covered);
            if (left < 0.01m)
                continue;
            due.Add(new FrenchCashDue(DateOnly.FromDateTime(payment.Date), left, Split(document, left)));
        }
        return due;
    }

    /// <summary>The money received on an invoice less what was paid back, which the Encaissées sent must add up to.</summary>
    public static decimal Received(IEnumerable<Payment> payments) => payments.Where(MovesMoney).Sum(p => p.Amount);

    // A credit note takes money off what the customer owes without any changing hands, so only payments and real refunds count.
    internal static bool MovesMoney(Payment payment) =>
        !payment.IsCreditNote && (payment.IsRefund ? payment.Amount < 0 : payment.Amount > 0);

    /// <summary>An amount shared over the invoice's VAT rates in proportion to each rate's part of the total, VAT included.</summary>
    public static IReadOnlyList<FrenchRateAmount> Split(EInvoiceDocument document, decimal amount) =>
        FrenchEReporting.Shares(document, amount).Select(s => new FrenchRateAmount { Rate = s.Rate, Amount = s.Amount }).ToList();

    /// <summary>The Encaissée status for one payment, or for the part of what was reported that was paid back.</summary>
    public static FrenchStatusEvent Status(FrenchCashDue due, TimeOnly at) => new()
    {
        Code = FrenchStatuses.Cashed,
        At = due.Day.ToDateTime(at),
        By = FrenchStatusParty.Seller,
        Amount = due.Amount,
        ByRate = [.. due.ByRate]
    };
}
