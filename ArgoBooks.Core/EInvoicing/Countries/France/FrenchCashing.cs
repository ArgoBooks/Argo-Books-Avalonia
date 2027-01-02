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
    /// The Encaissées still to send, oldest payment first. Payments are covered in date order by what was already reported, so a
    /// payment Mark as paid reported by hand is never reported twice.
    /// </summary>
    public static IReadOnlyList<FrenchCashDue> Due(IEnumerable<Payment> payments, FrenchInvoiceTrack track, EInvoiceDocument document)
    {
        var reported = track.Events.Where(e => e.Code == FrenchStatuses.Cashed).Sum(e => e.Amount ?? 0m);
        var due = new List<FrenchCashDue>();
        var upTo = 0m;
        foreach (var payment in payments.Where(p => !p.IsRefund && p.Amount > 0).OrderBy(p => p.Date).ThenBy(p => p.CreatedAt))
        {
            var from = upTo;
            upTo += payment.Amount;
            var left = upTo - Math.Max(from, reported);
            if (left < 0.01m)
                continue;
            due.Add(new FrenchCashDue(DateOnly.FromDateTime(payment.Date), left, Split(document, left)));
        }
        return due;
    }

    /// <summary>An amount shared over the invoice's VAT rates in proportion to each rate's part of the total, VAT included.</summary>
    public static IReadOnlyList<FrenchRateAmount> Split(EInvoiceDocument document, decimal amount) =>
        FrenchEReporting.Shares(document, amount).Select(s => new FrenchRateAmount { Rate = s.Rate, Amount = s.Amount }).ToList();

    /// <summary>The Encaissée status for one payment, as Mark as paid and the background work both send it.</summary>
    public static FrenchStatusEvent Status(FrenchCashDue due, TimeOnly at) => new()
    {
        Code = FrenchStatuses.Cashed,
        At = due.Day.ToDateTime(at),
        By = FrenchStatusParty.Seller,
        Amount = due.Amount,
        ByRate = [.. due.ByRate]
    };
}
