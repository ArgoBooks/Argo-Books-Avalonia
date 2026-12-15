using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services;

/// <summary>
/// Which dates a filed sales tax return locks. A date is locked while any filing that covers it has not been
/// unlocked; the sales, purchases and refunds dated in it are then not to be changed. The fingerprint is
/// what those records looked like, so a change made anyway (a sync, an import) can be found and put back.
/// </summary>
public static class FiledPeriodLock
{
    // The USD figures and timestamps are rewritten by background conversion, so they are not part of what was filed.
    private static readonly string[] IgnoredTransactionProperties =
    [
        nameof(Transaction.TotalUSD), nameof(Transaction.UnitPriceUSD), nameof(Transaction.ShippingCostUSD),
        nameof(Transaction.TaxAmountUSD), nameof(Transaction.DiscountUSD), nameof(Transaction.FeeUSD),
        nameof(Transaction.IsPendingConversion), nameof(Transaction.UpdatedAt)
    ];

    private static readonly string[] IgnoredLineItemProperties =
        [nameof(LineItem.CostOfGoodsUSD), nameof(LineItem.IsCostOfGoodsPending)];

    private static readonly string[] IgnoredPaymentProperties =
        [nameof(Payment.AmountUSD), nameof(Payment.IsPendingConversion), "UpdatedAt"];

    private static readonly HashSet<string> IgnoredJsonNames = BuildIgnoredNames();

    private static HashSet<string> BuildIgnoredNames()
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        void Add(Type type, IEnumerable<string> properties)
        {
            foreach (var name in properties)
            {
                if (type.GetProperty(name) is not { } property)
                    continue;
                names.Add(property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? name);
            }
        }
        Add(typeof(Transaction), IgnoredTransactionProperties);
        Add(typeof(LineItem), IgnoredLineItemProperties);
        Add(typeof(Payment), IgnoredPaymentProperties);
        return names;
    }

    private static bool Covers(SalesTaxFiling filing, DateTime date) =>
        filing.PeriodStart.Date <= date.Date && date.Date <= filing.PeriodEnd.Date;

    /// <summary>The locked filing covering <paramref name="date"/> with the latest period end, or null.</summary>
    public static SalesTaxFiling? LockingFiling(CompanyData data, DateTime date) =>
        data.SalesTaxFilings
            .Where(f => !f.Unlocked && Covers(f, date))
            .OrderByDescending(f => f.PeriodEnd)
            .FirstOrDefault();

    public static bool IsLocked(CompanyData data, DateTime date) => LockingFiling(data, date) != null;

    /// <summary>Whether the sale the invoice made is dated in a locked period.</summary>
    public static bool IsInvoiceLocked(CompanyData data, Invoice invoice) =>
        data.Revenues.Any(r => r.InvoiceId == invoice.Id && IsLocked(data, r.Date));

    /// <summary>Whether the return's sale or purchase, its refund, credit note or supplier credit is dated in a locked period.</summary>
    public static bool IsReturnLocked(CompanyData data, Return ret)
    {
        var originalDate = ret.ReturnType == "Expense"
            ? data.Expenses.FirstOrDefault(e => e.Id == ret.OriginalTransactionId)?.Date
            : data.Revenues.FirstOrDefault(r => r.Id == ret.OriginalTransactionId)?.Date;
        if (originalDate is { } original && IsLocked(data, original))
            return true;

        if (ReturnRefunds.Find(data, ret) is not { } refund)
            return false;
        return refund.Payment is { } payment && IsLocked(data, payment.Date)
               || refund.CreditNote is { } creditNote && IsLocked(data, creditNote.Date)
               || refund.Expense is { } credit && IsLocked(data, credit.Date);
    }

    /// <summary>A hash of the locked records dated in each locked filing's period, keyed by the filing's id.</summary>
    public static Dictionary<string, string> Fingerprints(CompanyData data)
    {
        var result = new Dictionary<string, string>();
        foreach (var filing in data.SalesTaxFilings.Where(f => !f.Unlocked))
        {
            var records = new List<(string Id, object Record)>();
            records.AddRange(data.Revenues.Where(r => Covers(filing, r.Date)).Select(r => (r.Id, (object)r)));
            records.AddRange(data.Expenses.Where(e => Covers(filing, e.Date)).Select(e => (e.Id, (object)e)));
            records.AddRange(data.Payments.Where(p => p.IsRefund && Covers(filing, p.Date)).Select(p => (p.Id, (object)p)));

            var text = new StringBuilder();
            foreach (var (_, record) in records.OrderBy(r => r.Id, StringComparer.Ordinal))
            {
                var node = JsonSerializer.SerializeToNode(record, record.GetType());
                Strip(node);
                text.Append(node?.ToJsonString()).Append('\n');
            }
            result[filing.Id] = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
        }
        return result;
    }

    private static void Strip(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var name in IgnoredJsonNames)
                    obj.Remove(name);
                foreach (var child in obj.Select(p => p.Value).ToList())
                    Strip(child);
                break;
            case JsonArray array:
                foreach (var child in array)
                    Strip(child);
                break;
        }
    }
}
