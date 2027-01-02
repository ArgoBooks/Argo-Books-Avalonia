using System.Net;
using System.Text;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;

namespace ArgoBooks.Tests.Services.Integrations;

/// <summary>An item on a Square order: name, quantity, unit price, discount and GST, in cents.</summary>
public sealed record SquareFeedItem(string Name, int Quantity, long Unit, long Discount, long Tax);

/// <summary>Square's JSON, written from its API references, for the café on Fort Street in Vancouver: GST 5% on every item, tips on top, a fee on each card payment.</summary>
public static class SquareFeedFixtures
{
    public const string Fort = "LFORT8QZ3";
    public const string Market = "LMKT5N2WD";
    public const string Vancouver = "America/Vancouver";

    public static readonly DateTime Dec28 = new(2026, 12, 28);
    public static readonly DateTime Dec29 = new(2026, 12, 29);
    public static readonly DateTime Dec30 = new(2026, 12, 30);

    public static TimeZoneInfo Zone => SquareDayBuilder.Zone(Vancouver);

    public static SalesTaxRulesService Rules() => SalesTaxTestRules.Service("CA");

    /// <summary>A café in British Columbia registered for GST, connected to Square with Fort Street included and the market stall left out.</summary>
    public static CompanyData Cafe()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Canada";
        data.Settings.Company.ProvinceState = "British Columbia";
        data.Settings.Localization.Currency = "CAD";
        data.Settings.Company.SalesTaxRegistrations.Add(
            new TaxRegistration { Id = Guid.NewGuid().ToString("N"), Country = "CA", AgencyId = "ca-cra", IsHome = true });

        var square = data.Settings.Integrations.Square;
        square.Connected = true;
        square.ConnectionToken = "fc_test";
        square.MerchantName = "Kettle & Crumb Café";
        square.MerchantId = "MLKC123";
        square.Currency = "CAD";
        square.ImportFrom = Dec28;
        square.Locations =
        [
            new SquareLocationSetting { Id = Fort, Name = "Fort Street", Timezone = Vancouver, Included = true },
            new SquareLocationSetting { Id = Market, Name = "Market stall", Timezone = Vancouver, Included = false }
        ];
        return data;
    }

    /// <summary>GST 5% mapped to the company's GST code, as the Square tab holds it after the first check.</summary>
    public static void MapGst(CompanyData data) =>
        data.Settings.Integrations.Square.TaxCodes.Add(new SquareTaxSetting { SquareTaxId = "GST-5", SquareName = "GST", Percentage = 5m, TaxCodeId = "CA:gst" });

    public static string Money(long amount) => $$"""{"amount":{{amount}},"currency":"CAD"}""";

    private const string GstTax =
        """{"uid":"tax-gst","catalog_object_id":"GST-5","catalog_version":1,"name":"GST","percentage":"5.0","type":"ADDITIVE","scope":"LINE_ITEM"}""";

    private static string LineItem(SquareFeedItem item, int index)
    {
        var gross = item.Quantity * item.Unit;
        var applied = item.Tax == 0 ? "" : $$"""{"uid":"at-{{index}}","tax_uid":"tax-gst","applied_money":{{Money(item.Tax)}}}""";
        return $$"""
            {"uid":"li-{{index}}","name":"{{item.Name}}","quantity":"{{item.Quantity}}","variation_name":"Regular","item_type":"ITEM",
             "base_price_money":{{Money(item.Unit)}},"variation_total_price_money":{{Money(gross)}},"gross_sales_money":{{Money(gross)}},
             "total_discount_money":{{Money(item.Discount)}},"total_tax_money":{{Money(item.Tax)}},"total_money":{{Money(gross - item.Discount + item.Tax)}},
             "applied_taxes":[{{applied}}]}
            """;
    }

    /// <summary>A completed order with its items, tip and optional service charge (cents before tax, and its GST).</summary>
    public static string Order(string id, string closedAt, long tip, IReadOnlyList<SquareFeedItem> items, (string Name, long Amount, long Tax)? charge = null,
        string location = Fort)
    {
        var lines = string.Join(",", items.Select((item, i) => LineItem(item, i)));
        var discount = items.Sum(i => i.Discount);
        var tax = items.Sum(i => i.Tax) + (charge?.Tax ?? 0);
        var charges = charge is { } c
            ? $$"""
              {"uid":"sc-1","name":"{{c.Name}}","amount_money":{{Money(c.Amount)}},"applied_money":{{Money(c.Amount)}},"calculation_phase":"SUBTOTAL_PHASE",
               "taxable":true,"applied_taxes":[{"uid":"at-sc","tax_uid":"tax-gst","applied_money":{{Money(c.Tax)}}}],
               "total_money":{{Money(c.Amount + c.Tax)}},"total_tax_money":{{Money(c.Tax)}},"type":"CUSTOM","treatment_type":"LINE_ITEM_TREATMENT"}
              """
            : "";
        var total = items.Sum(i => i.Quantity * i.Unit - i.Discount) + (charge?.Amount ?? 0) + tax + tip;
        return $$"""
            {"id":"{{id}}","location_id":"{{location}}","state":"COMPLETED","version":4,"created_at":"{{closedAt}}","updated_at":"{{closedAt}}","closed_at":"{{closedAt}}",
             "source":{"name":"Square Point of Sale"},"line_items":[{{lines}}],"taxes":[{{GstTax}}],"service_charges":[{{charges}}],
             "total_money":{{Money(total)}},"total_tax_money":{{Money(tax)}},"total_discount_money":{{Money(discount)}},"total_tip_money":{{Money(tip)}},
             "total_service_charge_money":{{Money(charge?.Amount + charge?.Tax ?? 0)}},
             "tenders":[{"id":"pay-{{id}}","type":"CARD","amount_money":{{Money(total - tip)}},"tip_money":{{Money(tip)}},"payment_id":"pay-{{id}}"}]}
            """;
    }

    /// <summary>A return order for items given back, with the refund Square made on the original payment.</summary>
    public static string ReturnOrder(string id, string closedAt, string sourceOrderId, string paymentId, long total, long tax, string refundId) =>
        $$"""
        {"id":"{{id}}","location_id":"{{Fort}}","state":"COMPLETED","created_at":"{{closedAt}}","closed_at":"{{closedAt}}",
         "returns":[{"uid":"rt-1","source_order_id":"{{sourceOrderId}}",
           "return_line_items":[{"uid":"rli-1","name":"Croissant","quantity":"1","base_price_money":{{Money(total - tax)}},"total_money":{{Money(total)}},"total_tax_money":{{Money(tax)}}}],
           "return_amounts":{"total_money":{{Money(total)}},"tax_money":{{Money(tax)}},"discount_money":{{Money(0)}},"tip_money":{{Money(0)}},"service_charge_money":{{Money(0)}}} }],
         "return_amounts":{"total_money":{{Money(total)}},"tax_money":{{Money(tax)}},"discount_money":{{Money(0)}},"tip_money":{{Money(0)}},"service_charge_money":{{Money(0)}}},
         "refunds":[{"id":"{{refundId}}","location_id":"{{Fort}}","transaction_id":"{{paymentId}}","tender_id":"{{paymentId}}","created_at":"{{closedAt}}",
           "reason":"Returned goods","amount_money":{{Money(total)}},"status":"APPROVED"}],
         "total_money":{{Money(0)}},"total_tax_money":{{Money(0)}},"total_discount_money":{{Money(0)}},"total_tip_money":{{Money(0)}}}
        """;

    /// <summary>A completed card payment with Square's processing fee, which the Payments API states as a positive amount taken.</summary>
    public static string Payment(string id, string createdAt, long amount, long fee, string orderId, string status = "COMPLETED") =>
        $$"""
        {"id":"{{id}}","created_at":"{{createdAt}}","updated_at":"{{createdAt}}","amount_money":{{Money(amount)}},"total_money":{{Money(amount)}},
         "status":"{{status}}","source_type":"CARD","location_id":"{{Fort}}","order_id":"{{orderId}}",
         "processing_fee":[{"effective_at":"{{createdAt}}","type":"INITIAL","amount_money":{{Money(fee)}}}]}
        """;

    /// <summary>A refund on a card payment; the fee Square gives back is a negative amount.</summary>
    public static string Refund(string id, string createdAt, long amount, long feeReturned, string paymentId, string orderId, string status = "COMPLETED") =>
        $$"""
        {"id":"{{id}}","status":"{{status}}","amount_money":{{Money(amount)}},"payment_id":"{{paymentId}}","order_id":"{{orderId}}",
         "location_id":"{{Fort}}","reason":"Returned goods","created_at":"{{createdAt}}","updated_at":"{{createdAt}}",
         "processing_fee":[{"effective_at":"{{createdAt}}","type":"INITIAL","amount_money":{{Money(-feeReturned)}}}]}
        """;

    public static string Payout(string id, string status, long amount, string arrivalDate, string createdAt, string location = Fort) =>
        $$"""
        {"id":"{{id}}","status":"{{status}}","location_id":"{{location}}","created_at":"{{createdAt}}","updated_at":"{{createdAt}}",
         "amount_money":{{Money(amount)}},"destination":{"type":"BANK_ACCOUNT","id":"bact:ca-1"},"version":1,"type":"BATCH",
         "arrival_date":"{{arrivalDate}}","end_to_end_id":"L2100000005"}
        """;

    public static JsonElement Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    public static List<JsonElement> Parse(IEnumerable<string> items) => items.Select(Parse).ToList();

    /// <summary>Monday 28 December at Fort Street: 1,418.50 gross, 36.40 off, GST 69.11, tips 112.35 and 41.43 in card fees.</summary>
    public static List<string> Dec28Orders() =>
    [
        Order("ord-1228-a", "2026-12-28T17:10:00Z", 6000, [new("Latte", 70, 525, 735, 1801)]),
        Order("ord-1228-b", "2026-12-28T21:00:00Z", 3035, [new("Latte", 50, 525, 525, 1286), new("Croissant", 95, 450, 2380, 2019)]),
        // Five to midnight in Vancouver is already the next morning in UTC.
        Order("ord-1228-c", "2026-12-29T07:55:00Z", 2200, [new("Drip coffee", 76, 475, 0, 1805)])
    ];

    public static List<string> Dec28Payments() =>
    [
        Payment("pay-ord-1228-a", "2026-12-28T17:10:00Z", 43816, 2500, "ord-1228-a"),
        Payment("pay-ord-1228-b", "2026-12-28T21:00:00Z", 72435, 1043, "ord-1228-b"),
        Payment("pay-ord-1228-c", "2026-12-29T07:55:00Z", 40105, 600, "ord-1228-c")
    ];

    /// <summary>Tuesday 29 December: twenty lattes from midnight on, and a croissant given back for 13.13 with 0.63 of GST.</summary>
    public static List<string> Dec29Orders() =>
    [
        Order("ord-1229-a", "2026-12-29T08:00:00Z", 1500, [new("Latte", 20, 525, 0, 525)]),
        ReturnOrder("ret-1229", "2026-12-29T19:00:00Z", "ord-1228-b", "pay-ord-1228-b", 1313, 63, "rf-1229")
    ];

    public static List<string> Dec29Payments() => [Payment("pay-ord-1229-a", "2026-12-29T08:00:00Z", 12525, 300, "ord-1229-a")];

    public static List<string> Dec29Refunds() => [Refund("pay-ord-1228-b_rf1229", "2026-12-29T19:00:00Z", 1313, 35, "pay-ord-1228-b", "ret-1229")];

    public static SquareLocationReads Reads(IEnumerable<string> orders, IEnumerable<string>? payments = null, IEnumerable<string>? refunds = null) =>
        new(Parse(orders), Parse(payments ?? []), Parse(refunds ?? []));

    public static IReadOnlyList<SquareDay> Build(SquareLocationReads reads, DateTime from, DateTime to) =>
        SquareDayBuilder.Build(Fort, "Fort Street", Zone, "CAD", from, to, reads);

    /// <summary>A statement line as a bank file brings it in.</summary>
    public static BankStatementLine Deposit(DateTime date, decimal amount, string description = "SQUARE CANADA DEPOSIT") =>
        new() { Id = Guid.NewGuid().ToString("N"), Date = date, Description = description, Amount = amount };

    public static void AddStatement(CompanyData data, params BankStatementLine[] lines) =>
        data.BankImportSessions.Add(new BankImportSession { Id = Guid.NewGuid().ToString("N"), SourceFileName = "statement.csv", Lines = [.. lines] });
}

/// <summary>Stands in for argorobots.com's read endpoint, answering each Square op from the lists it holds.</summary>
public sealed class SquareFeedFakeHandler : HttpMessageHandler
{
    public List<string> Orders { get; } = [];
    public List<string> Payments { get; } = [];
    public List<string> Refunds { get; } = [];
    public List<string> Payouts { get; } = [];

    public string Merchant { get; set; } =
        """{"merchant":{"id":"MLKC123","business_name":"Kettle & Crumb Café","country":"CA","language_code":"en-CA","currency":"CAD","status":"ACTIVE","main_location_id":"LFORT8QZ3"}}""";

    public string Locations { get; set; } =
        """
        {"locations":[
          {"id":"LFORT8QZ3","name":"Fort Street","timezone":"America/Vancouver","status":"ACTIVE","currency":"CAD","country":"CA"},
          {"id":"LMKT5N2WD","name":"Market stall","timezone":"America/Vancouver","status":"ACTIVE","currency":"CAD","country":"CA"}]}
        """;

    /// <summary>How many items a page holds, so paging with the cursor is exercised.</summary>
    public int PageSize { get; set; } = 2;

    /// <summary>An error answer for every read, as argorobots.com sends it.</summary>
    public (HttpStatusCode Status, string Body)? Failure { get; set; }

    public List<(string Op, JsonElement Params)> Requests { get; } = [];

    public FeedApiClient Client() => new(new HttpClient(this), (_, _) => Task.CompletedTask);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = SquareFeedFixtures.Parse(await request.Content!.ReadAsStringAsync(ct));
        var op = body.GetProperty("op").GetString()!;
        var parameters = body.GetProperty("params");
        Requests.Add((op, parameters));
        if (Failure is { } failure)
            return new HttpResponseMessage(failure.Status) { Content = new StringContent(failure.Body, Encoding.UTF8, "application/json") };

        var data = op switch
        {
            "merchant" => Merchant,
            "locations" => Locations,
            "orders" => Page("orders", Orders.Select(SquareFeedFixtures.Parse).Where(o => InWindow(o, "closed_at", parameters, "closed_from", "closed_to")), parameters),
            "payments" => Page("payments", Payments.Select(SquareFeedFixtures.Parse).Where(p => InWindow(p, "created_at", parameters, "begin_time", "end_time")), parameters),
            "refunds" => Page("refunds", Refunds.Select(SquareFeedFixtures.Parse).Where(p => InWindow(p, "created_at", parameters, "begin_time", "end_time")), parameters),
            "payouts" => Page("payouts", Payouts.Select(SquareFeedFixtures.Parse).Where(p => InWindow(p, "created_at", parameters, "begin_time", "end_time")), parameters),
            _ => "{}"
        };
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent($$"""{"success":true,"data":{{data}}}""", Encoding.UTF8, "application/json")
        };
    }

    private static bool InWindow(JsonElement item, string field, JsonElement parameters, string fromName, string toName)
    {
        var at = DateTimeOffset.Parse(item.GetProperty(field).GetString()!);
        var from = DateTimeOffset.Parse(parameters.GetProperty(fromName).GetString()!);
        var to = DateTimeOffset.Parse(parameters.GetProperty(toName).GetString()!);
        return at >= from && at < to;
    }

    private string Page(string field, IEnumerable<JsonElement> items, JsonElement parameters)
    {
        var all = items.ToList();
        var start = parameters.TryGetProperty("cursor", out var cursor) ? int.Parse(cursor.GetString()!) : 0;
        var page = all.Skip(start).Take(PageSize).Select(e => e.GetRawText());
        var next = start + PageSize < all.Count ? $$""","cursor":"{{start + PageSize}}" """ : "";
        return $$"""{"{{field}}":[{{string.Join(",", page)}}]{{next}}}""";
    }
}
