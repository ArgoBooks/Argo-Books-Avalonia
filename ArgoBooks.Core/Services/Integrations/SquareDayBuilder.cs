using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace ArgoBooks.Core.Services.Integrations;

/// <summary>What Square sent for one location over a stretch of days: its completed orders, its payments and its refunds.</summary>
public sealed record SquareLocationReads(
    IReadOnlyList<JsonElement> Orders,
    IReadOnlyList<JsonElement> Payments,
    IReadOnlyList<JsonElement> Refunds);

/// <summary>Turns a Square location's orders, payments and refunds into one summed day per date in the location's time zone.</summary>
public static class SquareDayBuilder
{
    private sealed record LineKey(string ProductName, long? UnitMinor, string TaxSet, bool IsServiceCharge);

    private sealed class LineSum
    {
        public decimal Quantity;
        public long Gross;
        public long Discount;
        public readonly Dictionary<string, long> Tax = new(StringComparer.Ordinal);
    }

    private sealed class DaySum
    {
        public int Orders;
        public readonly Dictionary<LineKey, LineSum> Lines = [];
        public readonly Dictionary<string, SquareTaxRate> Taxes = new(StringComparer.Ordinal);
        public long OrderDiscount;
        public long Tips;
        public long RefundTotal;
        public long RefundTax;
        public long Fees;

        /// <summary>Refunds not tied to an itemized return, whose tax is worked out once the day's sales are known.</summary>
        public readonly List<long> LooseRefunds = [];

        public long SaleNet => Lines.Values.Sum(l => l.Gross - l.Discount);

        public long SaleTax => Lines.Values.Sum(l => l.Tax.Values.Sum());

        public bool IsEmpty => Orders == 0 && Lines.Count == 0 && Tips == 0 && RefundTotal == 0 && LooseRefunds.Count == 0 && Fees == 0;
    }

    /// <summary>Each local day from <paramref name="from"/> to <paramref name="to"/> that had a sale, a refund or a card fee.</summary>
    public static IReadOnlyList<SquareDay> Build(
        string locationId, string locationName, TimeZoneInfo zone, string currency, DateTime from, DateTime to, SquareLocationReads reads)
    {
        var days = new SortedDictionary<DateTime, DaySum>();
        DaySum? DayOf(string? timestamp)
        {
            if (LocalDay(timestamp, zone) is not { } date || date < from.Date || date > to.Date)
                return null;
            if (!days.TryGetValue(date, out var day))
                days[date] = day = new DaySum();
            return day;
        }

        var returnOrderIds = new HashSet<string>(StringComparer.Ordinal);
        var returnRefundIds = new HashSet<string>(StringComparer.Ordinal);
        var returnTenders = new HashSet<(string Tender, long Amount)>();
        var orderTaxShare = new Dictionary<string, decimal>(StringComparer.Ordinal);

        foreach (var order in reads.Orders)
        {
            if (Str(order, "state") is { } state && state != "COMPLETED")
                continue;
            if (DayOf(Str(order, "closed_at")) is not { } day)
                continue;

            var taxes = Arr(order, "taxes")
                .Where(t => Str(t, "uid") != null)
                .GroupBy(t => Str(t, "uid")!)
                .ToDictionary(g => g.Key, g => TaxOf(g.First()), StringComparer.Ordinal);

            var sold = false;
            long lineDiscounts = 0, orderNet = 0, orderTax = 0;
            foreach (var item in Arr(order, "line_items"))
            {
                var discount = Minor(item, "total_discount_money");
                lineDiscounts += discount;
                // A gift card sold is money held for a later sale, which becomes income when the card is spent.
                if (Str(item, "item_type") == "GIFT_CARD")
                    continue;

                var tax = Minor(item, "total_tax_money");
                var net = Minor(item, "total_money") - tax;
                AddLine(day, ItemName(item), Quantity(item), net + discount, discount, AppliedTaxes(item, taxes, day), isServiceCharge: false);
                orderNet += net;
                orderTax += tax;
                sold = true;
            }

            foreach (var charge in Arr(order, "service_charges"))
            {
                // A charge spread over the items is already in each item's total.
                if (Str(charge, "treatment_type") == "APPORTIONED_TREATMENT")
                    continue;
                var tax = Minor(charge, "total_tax_money");
                var net = Minor(charge, "total_money") - tax;
                if (net == 0 && tax == 0)
                    continue;
                var name = string.IsNullOrWhiteSpace(Str(charge, "name")) ? "Service charge" : Str(charge, "name")!.Trim();
                AddLine(day, name, 1m, net, 0, AppliedTaxes(charge, taxes, day), isServiceCharge: true);
                orderNet += net;
                orderTax += tax;
                sold = true;
            }

            var tips = Minor(order, "total_tip_money");
            day.Tips += tips;
            var orderDiscount = Minor(order, "total_discount_money") - lineDiscounts;
            if (orderDiscount > 0)
                day.OrderDiscount += orderDiscount;
            if (sold || tips != 0)
                day.Orders++;
            if (Str(order, "id") is { } orderId && orderNet + orderTax > 0)
                orderTaxShare[orderId] = (decimal)orderTax / (orderNet + orderTax);

            if (!Arr(order, "returns").Any())
                continue;

            // The order's return_amounts sums its returns; an order without it carries the amounts on each return.
            var amounts = Obj(order, "return_amounts") is { } orderAmounts
                ? [orderAmounts]
                : Arr(order, "returns").Select(r => Obj(r, "return_amounts")).OfType<JsonElement>().ToList();
            day.RefundTotal += Math.Abs(amounts.Sum(a => Minor(a, "total_money")));
            day.RefundTax += Math.Abs(amounts.Sum(a => Minor(a, "tax_money")));
            if (Str(order, "id") is { } returnId)
                returnOrderIds.Add(returnId);
            foreach (var refund in Arr(order, "refunds"))
            {
                if (Str(refund, "id") is { } refundId)
                    returnRefundIds.Add(refundId);
                if (Str(refund, "tender_id") is { } tender)
                    returnTenders.Add((tender, Minor(refund, "amount_money")));
            }
        }

        var feeSign = FeeSign(reads.Payments);
        foreach (var payment in reads.Payments)
        {
            if (Str(payment, "status") != "COMPLETED" || DayOf(Str(payment, "created_at")) is not { } day)
                continue;
            day.Fees += feeSign * Arr(payment, "processing_fee").Sum(f => Minor(f, "amount_money"));
        }

        foreach (var refund in reads.Refunds)
        {
            if (Str(refund, "status") is not ("COMPLETED" or "PENDING") || DayOf(Str(refund, "created_at")) is not { } day)
                continue;
            day.Fees += feeSign * Arr(refund, "processing_fee").Sum(f => Minor(f, "amount_money"));

            var amount = Math.Abs(Minor(refund, "amount_money"));
            var itemized = (Str(refund, "order_id") is { } orderId && returnOrderIds.Contains(orderId))
                           || (Str(refund, "id") is { } id && returnRefundIds.Contains(id))
                           || (Str(refund, "payment_id") is { } paymentId && returnTenders.Contains((paymentId, amount)));
            if (itemized || amount == 0)
                continue;

            // An amount refunded without items carries the tax share of the order it came from, or of the day's sales when the order is older.
            if (Str(refund, "order_id") is { } source && orderTaxShare.TryGetValue(source, out var share))
            {
                day.RefundTotal += amount;
                day.RefundTax += RoundMinor(amount * share);
            }
            else
            {
                day.LooseRefunds.Add(amount);
            }
        }

        var result = new List<SquareDay>();
        foreach (var (date, day) in days)
        {
            var dayShare = day.SaleNet + day.SaleTax > 0 ? (decimal)day.SaleTax / (day.SaleNet + day.SaleTax) : 0m;
            foreach (var amount in day.LooseRefunds)
            {
                day.RefundTotal += amount;
                day.RefundTax += RoundMinor(amount * dayShare);
            }
            if (day.IsEmpty)
                continue;
            result.Add(ToDay(date, locationId, locationName, currency, day));
        }
        return result;
    }

    /// <summary>The IANA time zone Square gives a location, or this computer's when it is unknown.</summary>
    public static TimeZoneInfo Zone(string? ianaId)
    {
        if (!string.IsNullOrWhiteSpace(ianaId))
        {
            if (TimeZoneInfo.TryFindSystemTimeZoneById(ianaId, out var zone))
                return zone;
            if (TimeZoneInfo.TryConvertIanaIdToWindowsId(ianaId, out var windowsId) && TimeZoneInfo.TryFindSystemTimeZoneById(windowsId, out zone))
                return zone;
        }
        return TimeZoneInfo.Local;
    }

    /// <summary>The moment a local day starts in the zone.</summary>
    public static DateTimeOffset StartOf(DateTime date, TimeZoneInfo zone)
    {
        var local = DateTime.SpecifyKind(date.Date, DateTimeKind.Unspecified);
        // Where clocks go forward at midnight the day starts at the first minute that exists.
        while (zone.IsInvalidTime(local))
            local = local.AddMinutes(15);
        return new DateTimeOffset(local, zone.GetUtcOffset(local));
    }

    /// <summary>The date a Square timestamp falls on in the zone.</summary>
    public static DateTime? LocalDay(string? timestamp, TimeZoneInfo zone) =>
        DateTimeOffset.TryParse(timestamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at)
            ? TimeZoneInfo.ConvertTime(at, zone).Date
            : null;

    internal static long Minor(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var money) && money.ValueKind == JsonValueKind.Object
        && money.TryGetProperty("amount", out var amount) && amount.TryGetInt64(out var value)
            ? value
            : 0;

    internal static string? MoneyCurrency(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var money) && money.ValueKind == JsonValueKind.Object
            ? Str(money, "currency")
            : null;

    internal static string? Str(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    internal static JsonElement? Obj(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object
            ? value
            : null;

    internal static IEnumerable<JsonElement> Arr(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray()
            : [];

    /// <summary>A tax's key: its catalog id, or its name and rate for a tax added at the till.</summary>
    internal static SquareTaxRate TaxOf(JsonElement tax)
    {
        var name = string.IsNullOrWhiteSpace(Str(tax, "name")) ? "Tax" : Str(tax, "name")!.Trim();
        var percent = decimal.TryParse(Str(tax, "percentage"), NumberStyles.Number, CultureInfo.InvariantCulture, out var p) ? p : 0m;
        var key = Str(tax, "catalog_object_id") is { Length: > 0 } id
            ? id
            : name + "|" + percent.ToString("0.####", CultureInfo.InvariantCulture);
        return new SquareTaxRate(key, name, percent);
    }

    /// <summary>Whether Square states fees as positive amounts taken or as negative amounts deducted, from the first fee it charged.</summary>
    private static int FeeSign(IEnumerable<JsonElement> payments)
    {
        var first = payments
            .SelectMany(p => Arr(p, "processing_fee"))
            .Where(f => Str(f, "type") is null or "INITIAL")
            .Select(f => Minor(f, "amount_money"))
            .FirstOrDefault(a => a != 0);
        return first < 0 ? -1 : 1;
    }

    private static Dictionary<string, long> AppliedTaxes(JsonElement owner, Dictionary<string, SquareTaxRate> taxes, DaySum day)
    {
        var applied = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var tax in Arr(owner, "applied_taxes"))
        {
            if (Str(tax, "tax_uid") is not { } uid || !taxes.TryGetValue(uid, out var rate))
                continue;
            applied[rate.Key] = applied.GetValueOrDefault(rate.Key) + Minor(tax, "applied_money");
            day.Taxes.TryAdd(rate.Key, rate);
        }
        return applied;
    }

    private static void AddLine(DaySum day, string name, decimal quantity, long gross, long discount, Dictionary<string, long> taxes, bool isServiceCharge)
    {
        if (gross == 0 && discount == 0 && taxes.Values.All(t => t == 0))
            return;

        long? unit = null;
        if (quantity > 0)
        {
            var each = gross / quantity;
            if (each == decimal.Truncate(each))
                unit = (long)each;
        }

        var key = new LineKey(name, unit, string.Join("\n", taxes.Keys.OrderBy(k => k, StringComparer.Ordinal)), isServiceCharge);
        if (!day.Lines.TryGetValue(key, out var sum))
            day.Lines[key] = sum = new LineSum();
        sum.Quantity += quantity;
        sum.Gross += gross;
        sum.Discount += discount;
        foreach (var (taxKey, amount) in taxes)
            sum.Tax[taxKey] = sum.Tax.GetValueOrDefault(taxKey) + amount;
    }

    private static SquareDay ToDay(DateTime date, string locationId, string locationName, string currency, DaySum day)
    {
        decimal Money(long minor) => ArgoMoney.ToDecimal(minor, currency);

        var lines = day.Lines
            .OrderBy(l => l.Key.IsServiceCharge)
            .ThenBy(l => l.Key.ProductName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(l => l.Key.UnitMinor ?? long.MaxValue)
            .Select(l =>
            {
                var taxes = l.Value.Tax.OrderBy(t => t.Key, StringComparer.Ordinal).Select(t => new SquareLineTax(t.Key, Money(t.Value))).ToList();
                // A line whose price per unit isn't a whole cent, as for goods sold by weight, is one line of its whole amount with the quantity in its name.
                return l.Key.UnitMinor is { } unit
                    ? new SquareSaleLine(l.Key.ProductName, l.Key.ProductName, l.Value.Quantity, Money(unit), Money(l.Value.Discount), taxes, l.Key.IsServiceCharge)
                    : new SquareSaleLine(l.Key.ProductName,
                        string.Format(CultureInfo.InvariantCulture, "{0} ({1:0.###} sold)", l.Key.ProductName, l.Value.Quantity),
                        1m, Money(l.Value.Gross), Money(l.Value.Discount), taxes, l.Key.IsServiceCharge);
            })
            .ToList();

        var gross = day.Lines.Values.Sum(l => l.Gross);
        var serviceCharges = day.Lines.Where(l => l.Key.IsServiceCharge).Sum(l => l.Value.Gross);
        var discounts = day.Lines.Values.Sum(l => l.Discount) + day.OrderDiscount;
        var taxesUsed = day.Taxes.Values.Where(t => lines.Any(l => l.Taxes.Any(x => x.Key == t.Key))).OrderBy(t => t.Key, StringComparer.Ordinal).ToList();

        var detail = new SquareDayDetail(locationId, lines, taxesUsed, Money(day.OrderDiscount), Money(day.RefundTotal),
            Fingerprint(day, lines));
        return new SquareDay(
            date,
            locationName,
            day.Orders,
            Money(gross),
            Money(discounts),
            Money(day.RefundTotal - day.RefundTax),
            Money(day.SaleTax - day.RefundTax),
            Money(day.Tips),
            Money(day.Fees),
            Money(day.RefundTax),
            Money(serviceCharges),
            detail);
    }

    /// <summary>A digest of everything the day's records are made from, so a re-read day that Square has not changed is left alone.</summary>
    private static string Fingerprint(DaySum day, IEnumerable<SquareSaleLine> lines)
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{day.Orders}|{day.Tips}|{day.OrderDiscount}|{day.RefundTotal}|{day.RefundTax}|{day.Fees}\n");
        foreach (var line in lines)
        {
            text.Append(CultureInfo.InvariantCulture, $"{line.Description}|{line.Quantity}|{line.UnitPrice}|{line.Discount}|{line.IsServiceCharge}");
            foreach (var tax in line.Taxes)
                text.Append(CultureInfo.InvariantCulture, $"|{tax.Key}={tax.Amount}");
            text.Append('\n');
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())))[..16].ToLowerInvariant();
    }

    private static string ItemName(JsonElement item)
    {
        var name = Str(item, "name")?.Trim();
        if (string.IsNullOrEmpty(name))
            name = Str(item, "item_type") == "CUSTOM_AMOUNT" ? "Custom amount" : "Item";
        var variation = Str(item, "variation_name")?.Trim();
        // Square names an item's only variation "Regular", which says nothing about what was sold.
        return string.IsNullOrEmpty(variation) || variation.Equals("Regular", StringComparison.OrdinalIgnoreCase)
                                             || variation.Equals(name, StringComparison.OrdinalIgnoreCase)
            ? name
            : $"{name} - {variation}";
    }

    private static decimal Quantity(JsonElement item) =>
        decimal.TryParse(Str(item, "quantity"), NumberStyles.Number, CultureInfo.InvariantCulture, out var quantity) && quantity > 0 ? quantity : 1m;

    private static long RoundMinor(decimal value) => (long)Math.Round(value, 0, MidpointRounding.AwayFromZero);
}
