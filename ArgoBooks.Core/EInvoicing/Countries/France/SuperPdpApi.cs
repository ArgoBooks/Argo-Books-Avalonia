using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;

namespace ArgoBooks.Core.EInvoicing.French;

/// <summary>Super PDP behind the platform contract: each call of <see cref="IFrenchPlatformApi"/> as the route of its OpenAPI 1.45.0.beta.</summary>
internal sealed class SuperPdpApi(EInvoiceRouteContext context, FranceEInvoiceSettings settings) : IFrenchPlatformApi
{
    private const string Api = "/v1.beta";
    private const int Page = 100;
    private const int SearchPage = 1000;

    // The DGFiP's context for e-reporting data, which the business process of an international invoice names.
    private const string EReportingContext = "urn.cpro.gouv.fr:1p0:ereporting";

    private SuperPdpClient? _client;

    private SuperPdpClient Client => _client ??= new SuperPdpClient(context.Http, settings.ClientId?.Trim(),
        context.Credentials.FrenchPlatformSecret?.Trim(), settings.ViaEuProxy, context.Clock);

    private DateTime Now => context.Clock.GetUtcNow().UtcDateTime;

    public async Task<FrenchCall<FrenchPlatformAccount>> AccountAsync(CancellationToken cancellationToken)
    {
        var session = await CallAsync(c => c.GetAsync(Api + "/oauth2_sessions/me", cancellationToken), a => a.Json as JsonObject);
        if (!session.Ok || session.Value is not { } me)
            return session.As<FrenchPlatformAccount>();
        var verification = Text(me["company_verification_status"]);
        if (verification != "verified")
            return FrenchCall<FrenchPlatformAccount>.Done(new FrenchPlatformAccount(null, null, settings.Environment,
                verification == "failed" ? FrenchVerification.NotStarted : FrenchVerification.Pending, verification == "failed", null, false));

        var company = await CallAsync(c => c.GetAsync(Api + "/companies/me", cancellationToken), a => a.Json as JsonObject);
        if (!company.Ok || company.Value is not { } found)
            return company.As<FrenchPlatformAccount>();
        var regime = Text(found["vat_regime"]) switch
        {
            "monthly" => FrenchVatRegime.MonthlyReal,
            "quarterly" => FrenchVatRegime.QuarterlyReal,
            "vat_exemption" => FrenchVatRegime.Franchise,
            _ => (FrenchVatRegime?)null
        };
        var name = Text(found["formal_name"]) is { Length: > 0 } formal ? formal : Text(found["trade_name"]);
        var siren = Text(found["number_scheme"]) == "fr_siren" ? FrenchIds.Digits(Text(found["number"])) : null;
        return FrenchCall<FrenchPlatformAccount>.Done(new FrenchPlatformAccount(name, siren,
            Text(found["env"]) == "production" ? EInvoiceEnvironment.Production : EInvoiceEnvironment.Test,
            FrenchVerification.Verified, false, regime, found["has_vat_on_debits"] is JsonValue debits && debits.TryGetValue<bool>(out var on) && on));
    }

    public Task<FrenchCall<IReadOnlyList<FrenchReceivingAddress>>> ReceivingAddressesAsync(CancellationToken cancellationToken) =>
        CallAsync(c => c.GetAsync(Api + "/directory_entries", cancellationToken), a => (IReadOnlyList<FrenchReceivingAddress>)Items(a.Json?["data"])
            .Where(e => e["is_replyto"] is not JsonValue reply || !reply.TryGetValue<bool>(out var r) || !r)
            .Select(Address).ToList());

    public Task<FrenchCall<FrenchReceivingAddress>> RegisterReceivingAddressAsync(string siren, DateOnly from, CancellationToken cancellationToken) =>
        CallAsync(c => c.PostAsync(Api + "/directory_entries", new JsonObject
        {
            ["directory"] = "ppf",
            ["identifier"] = siren,
            ["effective_date"] = Day(from)
        }, cancellationToken), a => Address(a.Json as JsonObject ?? []));

    public Task<FrenchCall<bool>> SetVatRegimeAsync(FrenchVatRegime regime, bool vatOnDebits, CancellationToken cancellationToken) =>
        CallAsync(c => c.PatchAsync(Api + "/companies", new JsonObject
        {
            ["vat_regime"] = regime switch
            {
                FrenchVatRegime.MonthlyReal => "monthly",
                FrenchVatRegime.QuarterlyReal => "quarterly",
                _ => "vat_exemption"
            },
            ["has_vat_on_debits"] = vatOnDebits
        }, cancellationToken), _ => true);

    public Task<FrenchCall<IReadOnlyList<FrenchDirectoryEntry>>> LookUpAsync(string siren, CancellationToken cancellationToken) =>
        CallAsync(c => c.GetPublicAsync(Api + "/french_directory/entries?number=" + Uri.EscapeDataString(siren), cancellationToken),
            a => (IReadOnlyList<FrenchDirectoryEntry>)Items(a.Json?["data"]).Select(e =>
            {
                var company = e["company"] as JsonObject;
                return new FrenchDirectoryEntry
                {
                    Identifier = Text(e["identifier"]) ?? string.Empty,
                    IsActive = e["is_active"] is JsonValue active && active.TryGetValue<bool>(out var live) && live,
                    Name = Text(company?["formal_name"]) ?? string.Empty,
                    Address = Text(company?["address"]),
                    PostCode = Text(company?["postcode"]),
                    City = Text(company?["city"]),
                    CheckedAt = context.Clock.GetLocalNow().DateTime
                };
            }).Where(e => e.Identifier.Length > 0).ToList(), signedIn: false);

    public Task<FrenchCall<FrenchPlatformInvoice>> SendInvoiceAsync(byte[] file, string externalId, CancellationToken cancellationToken) =>
        CallAsync(c => c.UploadAsync($"{Api}/invoices?external_id={Uri.EscapeDataString(externalId)}&processing_rule=B2B", file, "application/pdf",
            cancellationToken), a => Invoice(a.Json as JsonObject ?? throw new FormatException("No invoice in Super PDP's answer.")));

    // The list has no filter on external_id, so each month from the first day the file could have gone is read through, a thousand at a time.
    public async Task<FrenchCall<FrenchPlatformInvoice?>> FindSentAsync(string externalId, DateTime since, CancellationToken cancellationToken)
    {
        for (var month = new DateTime(since.Year, since.Month, 1); month <= Now; month = month.AddMonths(1))
        {
            var date = month.ToString("yyyy-MM", CultureInfo.InvariantCulture);
            string? after = null;
            while (true)
            {
                var list = await CallAsync(c => c.GetAsync($"{Api}/invoices?direction=out&date={date}&limit={SearchPage}&expand%5B%5D=events"
                        + (after == null ? string.Empty : "&starting_after_id=" + Uri.EscapeDataString(after)), cancellationToken),
                    a => new FrenchInvoicePage(Items(a.Json?["data"]).Select(Invoice).ToList(),
                        a.Json?["has_after"] is JsonValue more && more.TryGetValue<bool>(out var m) && m));
                if (!list.Ok)
                    return list.As<FrenchPlatformInvoice?>();
                if (list.Value!.Invoices.FirstOrDefault(i => i.ExternalId == externalId) is { } found)
                    return FrenchCall<FrenchPlatformInvoice?>.Done(found);
                if (!list.Value.More || list.Value.Invoices.Count == 0 || list.Value.Invoices[^1].Id == after)
                    break;
                after = list.Value.Invoices[^1].Id;
            }
        }
        return FrenchCall<FrenchPlatformInvoice?>.Done(null);
    }

    public Task<FrenchCall<FrenchEventPage>> EventsAsync(string? invoiceId, string? afterId, CancellationToken cancellationToken)
    {
        var query = new List<string> { "limit=1000" };
        if (invoiceId != null)
            query.Add("invoice_id=" + Uri.EscapeDataString(invoiceId));
        if (afterId != null)
            query.Add("starting_after_id=" + Uri.EscapeDataString(afterId));
        return CallAsync(c => c.GetAsync(Api + "/invoice_events?" + string.Join('&', query), cancellationToken),
            a => new FrenchEventPage(Items(a.Json?["data"]).Select(Event).ToList(), a.Json?["has_after"] is JsonValue more && more.TryGetValue<bool>(out var m) && m));
    }

    public Task<FrenchCall<FrenchPlatformEvent>> PostStatusAsync(string invoiceId, FrenchStatusEvent status, string currency, CancellationToken cancellationToken) =>
        CallAsync(c => c.PostAsync(Api + "/invoice_events", StatusBody(invoiceId, status, currency), cancellationToken),
            a => Event(a.Json as JsonObject ?? throw new FormatException("No event in Super PDP's answer.")));

    /// <summary>The body of POST /v1.beta/invoice_events: the fr: code, the reason and note of a refusal, and the amounts of a payment.</summary>
    internal static JsonObject StatusBody(string invoiceId, FrenchStatusEvent status, string currency)
    {
        var body = new JsonObject
        {
            ["invoice_id"] = long.TryParse(invoiceId, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : invoiceId,
            ["status_code"] = "fr:" + status.Code.ToString(CultureInfo.InvariantCulture)
        };
        var detail = new JsonObject();
        if (status.ReasonCode is { Length: > 0 } reason)
            detail["reason"] = reason;
        if (!string.IsNullOrWhiteSpace(status.Note))
            detail["notes"] = new JsonArray(new JsonObject { ["contents"] = new JsonArray(new JsonObject { ["content"] = status.Note.Trim() }) });
        var day = Day(DateOnly.FromDateTime(status.At));
        if (status.Code == FrenchStatuses.Cashed && status.ByRate is { Count: > 0 } rates)
            detail["reported_data"] = new JsonArray(rates.Select(r => (JsonNode)new JsonObject
            {
                ["type_code"] = "MEN", ["amount"] = Money(r.Amount), ["currency_code"] = currency, ["value_percent"] = Percent(r.Rate), ["date"] = day
            }).ToArray());
        else if (status.Code is FrenchStatuses.Cashed or FrenchStatuses.PaymentSent && status.Amount is { } amount)
            detail["reported_data"] = new JsonArray(new JsonObject
            {
                ["type_code"] = status.Code == FrenchStatuses.Cashed ? "MEN" : "MPA", ["amount"] = Money(amount), ["currency_code"] = currency, ["date"] = day
            });
        if (detail.Count > 0)
            body["details"] = new JsonArray(detail);
        return body;
    }

    public Task<FrenchCall<FrenchInvoicePage>> IncomingAsync(string? afterId, CancellationToken cancellationToken) =>
        CallAsync(c => c.GetAsync($"{Api}/invoices?direction=in&limit={Page}&expand%5B%5D=events" + (afterId == null ? string.Empty : "&starting_after_id=" + Uri.EscapeDataString(afterId)),
            cancellationToken), a => new FrenchInvoicePage(Items(a.Json?["data"]).Select(Invoice).ToList(),
            a.Json?["has_after"] is JsonValue more && more.TryGetValue<bool>(out var m) && m));

    public Task<FrenchCall<byte[]>> DownloadAsync(string invoiceId, CancellationToken cancellationToken) =>
        CallAsync(c => c.GetFileAsync($"{Api}/invoices/{Uri.EscapeDataString(invoiceId)}?format=original", cancellationToken), a => a.Body);

    public async Task<FrenchCall<bool>> ReportTransactionsAsync(FrenchTransactionReport report, FrenchReportContext reportContext, CancellationToken cancellationToken)
    {
        var households = TransactionsBody(report);
        if (households.Count > 0)
        {
            var sent = await CallAsync(c => c.PostAsync(Api + "/b2c_transactions", new JsonObject { ["data"] = households }, cancellationToken), _ => true);
            if (!sent.Ok)
                return sent;
        }
        var foreign = ForeignInvoicesBody(report, reportContext);
        if (foreign.Count == 0)
            return FrenchCall<bool>.Done(true);
        return await CallAsync(c => c.PostAsync(Api + "/b2bint_invoices", new JsonObject { ["data"] = foreign }, cancellationToken), _ => true);
    }

    public async Task<FrenchCall<bool>> ReportPaymentsAsync(FrenchPaymentReport report, CancellationToken cancellationToken)
    {
        var households = HouseholdPaymentsBody(report);
        if (households.Count > 0)
        {
            var sent = await CallAsync(c => c.PostAsync(Api + "/b2c_payments", new JsonObject { ["data"] = households }, cancellationToken), _ => true);
            if (!sent.Ok)
                return sent;
        }
        var foreign = ForeignPaymentsBody(report);
        if (foreign.Count == 0)
            return FrenchCall<bool>.Done(true);
        return await CallAsync(c => c.PostAsync(Api + "/b2bint_payments", new JsonObject { ["data"] = foreign }, cancellationToken), _ => true);
    }

    /// <summary>Household sales as b2c_transactions: one per day and category, with a subtotal for each VAT rate.</summary>
    internal static JsonArray TransactionsBody(FrenchTransactionReport report) => new(report.Households
        .GroupBy(h => (h.Day, h.Category))
        .Select(g => (JsonNode)new JsonObject
        {
            ["external_id"] = $"argo-b2c-{g.Key.Day:yyyyMMdd}-{g.Key.Category}",
            ["date"] = Day(g.Key.Day),
            ["currency"] = "EUR",
            ["category_code"] = g.Key.Category,
            ["role_code"] = "SE",
            ["tax_exclusive_amount"] = Money(g.Sum(h => h.Net)),
            ["tax_total"] = Money(g.Sum(h => h.Vat)),
            ["tax_subtotals"] = new JsonArray(g.Select(h => (JsonNode)new JsonObject
            {
                ["tax_percent"] = Percent(h.Rate), ["taxable_amount"] = Money(h.Net), ["tax_total"] = Money(h.Vat)
            }).ToArray())
        }).ToArray());

    /// <summary>Invoices to businesses outside France as b2bint_invoices, each with its parties, totals and VAT breakdown.</summary>
    internal static JsonArray ForeignInvoicesBody(FrenchTransactionReport report, FrenchReportContext reportContext) => new(report.Foreign
        .Select(f =>
        {
            reportContext.Documents.TryGetValue(f.InvoiceId, out var document);
            var seller = new JsonObject { ["country"] = "FR" };
            if (reportContext.Siren is { } siren)
            {
                seller["company_id"] = siren;
                seller["company_id_scheme_id"] = FrenchIds.SirenScheme;
            }
            if (reportContext.VatNumber is { Length: > 0 } vat)
            {
                seller["tax_registration_id"] = vat;
                seller["tax_registration_id_qualifying_id"] = "VA";
            }
            var buyer = new JsonObject { ["country"] = f.CountryCode.Length == 2 ? f.CountryCode : "ZZ" };
            if (f.VatId is { Length: > 0 } buyerVat)
            {
                buyer["tax_registration_id"] = buyerVat;
                buyer["tax_registration_id_qualifying_id"] = "VA";
            }
            var currency = document?.Currency ?? "EUR";
            var invoice = new JsonObject
            {
                ["external_id"] = ExternalId("argo-b2bint-", f.InvoiceId),
                ["direction"] = "out",
                ["number"] = f.Number,
                ["issue_date"] = Day(f.Date),
                ["type_code"] = document?.TypeCode ?? EInvoiceTypeCodes.Invoice,
                ["business_process"] = new JsonObject { ["id"] = document?.BusinessProcess ?? (f.Category == FrenchReportCategories.Goods ? "B1" : "S1"), ["type_id"] = EReportingContext },
                ["seller"] = seller,
                ["buyer"] = buyer,
                ["currency_code"] = currency,
                ["total"] = new JsonObject { ["tax_amount"] = Money(f.Vat), ["tax_exclusive_amount"] = Money(f.Net), ["currency_code"] = currency },
                ["tax_subtotals"] = new JsonArray((document?.VatBreakdown ?? []).Select(v =>
                {
                    var category = new JsonObject { ["code"] = v.Category, ["percent"] = Percent(v.Rate) };
                    if (v.ExemptionReason is { Length: > 0 } reason)
                        category["exemption_reason"] = reason;
                    if (v.ExemptionReasonCode is { Length: > 0 } code)
                        category["exemption_reason_code"] = code;
                    return (JsonNode)new JsonObject { ["taxable_amount"] = Money(v.TaxableAmount), ["tax_amount"] = Money(v.TaxAmount), ["tax_category"] = category };
                }).ToArray())
            };
            if (document?.DueDate is { } due)
                invoice["due_date"] = Day(due);
            if (document?.TaxPointDateCode is { Length: > 0 } dueOn)
                invoice["tax_due_date_type_code"] = dueOn;
            return (JsonNode)invoice;
        }).ToArray());

    internal static JsonArray HouseholdPaymentsBody(FrenchPaymentReport report) => new(report.Households
        .GroupBy(p => p.Day)
        .Select(g => (JsonNode)new JsonObject
        {
            ["external_id"] = $"argo-b2c-pay-{g.Key:yyyyMMdd}",
            ["date"] = Day(g.Key),
            ["subtotals"] = new JsonArray(g.Select(p => (JsonNode)new JsonObject
            {
                ["tax_percent"] = Percent(p.Rate), ["amount"] = Money(p.Amount), ["currency_code"] = "EUR"
            }).ToArray())
        }).ToArray());

    internal static JsonArray ForeignPaymentsBody(FrenchPaymentReport report) => new(report.Foreign
        .GroupBy(p => (p.Day, p.InvoiceNumber, p.InvoiceDate))
        .Select(g => (JsonNode)new JsonObject
        {
            ["external_id"] = ExternalId($"argo-b2bint-pay-{g.Key.Day:yyyyMMdd}-", g.Key.InvoiceNumber ?? string.Empty),
            ["role_code"] = "SE",
            ["invoice_number"] = g.Key.InvoiceNumber ?? string.Empty,
            ["issue_date"] = Day(g.Key.InvoiceDate ?? g.Key.Day),
            ["payment_date"] = Day(g.Key.Day),
            ["subtotals"] = new JsonArray(g.Select(p => (JsonNode)new JsonObject
            {
                ["tax_percent"] = Percent(p.Rate), ["amount"] = Money(p.Amount), ["currency_code"] = "EUR"
            }).ToArray())
        }).ToArray());

    public async Task<FrenchCall<bool>> WithdrawRejectedAsync(string declarationId, FrenchReportKind kind, CancellationToken cancellationToken)
    {
        var routes = kind == FrenchReportKind.Transactions ? new[] { "/b2c_transactions", "/b2bint_invoices" } : ["/b2c_payments", "/b2bint_payments"];
        foreach (var route in routes)
        {
            var list = await CallAsync(c => c.GetAsync($"{Api}{route}?limit=1000&ppf_ereporting_id={Uri.EscapeDataString(declarationId)}", cancellationToken),
                a => Items(a.Json?["data"]).Where(d => Text(d["status"]) == "error").Select(d => Text(d["id"])).OfType<string>().ToList());
            if (!list.Ok)
                return list.As<bool>();
            foreach (var id in list.Value!)
            {
                var gone = await CallAsync(c => c.DeleteAsync($"{Api}{route}/{Uri.EscapeDataString(id)}", cancellationToken), _ => true);
                if (!gone.Ok && gone.Outcome != FrenchCallOutcome.NotFound)
                    return gone;
            }
        }
        return FrenchCall<bool>.Done(true);
    }

    public async Task<FrenchCall<FrenchDeclaration?>> DeclareAsync(FrenchReportPeriod period, CancellationToken cancellationToken)
    {
        var kind = period.Kind == FrenchReportKind.Transactions ? "transaction" : "payment";
        var sent = await CallAsync(c => c.PostAsync($"{Api}/ereportings/send?date={Day(period.From)}&kind={kind}&role_code=SE", null, cancellationToken),
            a => a.Status == HttpStatusCode.NoContent || a.Json is not JsonObject found ? null : Declaration(found));
        if (sent.Ok || sent.Outcome != FrenchCallOutcome.Refused)
            return sent;

        // Super PDP declares each period by itself on its schedule and refuses a second one, so the declaration it already made is the answer.
        var known = await DeclarationsAsync(cancellationToken);
        return known.Ok && known.Value!.FirstOrDefault(d => d.Kind == period.Kind && d.From == period.From) is { } made
            ? FrenchCall<FrenchDeclaration?>.Done(made)
            : sent;
    }

    public Task<FrenchCall<IReadOnlyList<FrenchDeclaration>>> DeclarationsAsync(CancellationToken cancellationToken) =>
        CallAsync(c => c.GetAsync($"{Api}/ereportings?role_code=SE&order=desc&limit={Page}", cancellationToken),
            a => (IReadOnlyList<FrenchDeclaration>)Items(a.Json?["data"]).Select(Declaration).OfType<FrenchDeclaration>().ToList());

    /// <summary>A declaration and where it stands: acknowledged by the tax administration, rejected by it, or still on its way.</summary>
    internal static FrenchDeclaration? Declaration(JsonObject item)
    {
        if (Text(item["id"]) is not { } id || !DateOnly.TryParse(Text(item["start_period"]), CultureInfo.InvariantCulture, out var from)
            || !DateOnly.TryParse(Text(item["end_period"]), CultureInfo.InvariantCulture, out var to))
            return null;
        var events = Items(item["events"]).Select(e => (Code: Text(e["status_code"]) ?? string.Empty, At: Time(e["created_at"]))).OrderBy(e => e.At).ToList();
        var last = events.LastOrDefault(e => e.Code is "ppf:ereporting-ack" or "ppf:ereporting-rejected" or "ppf:ereporting-response-ok");
        var state = last.Code switch
        {
            "ppf:ereporting-rejected" => FrenchReportState.Rejected,
            "ppf:ereporting-ack" or "ppf:ereporting-response-ok" => FrenchReportState.Accepted,
            _ => FrenchReportState.Sent
        };
        return new FrenchDeclaration(id, Text(item["kind"]) == "payment" ? FrenchReportKind.Payments : FrenchReportKind.Transactions, from, to, state,
            state == FrenchReportState.Sent ? null : last.At);
    }

    private static FrenchReceivingAddress Address(JsonObject entry)
    {
        var identifier = Text(entry["identifier"]) ?? string.Empty;
        // The French directory names an address by the SIREN alone, where Peppol and the invoice carry it with its 0225 scheme.
        if (identifier.Length > 0 && !identifier.Contains(':'))
            identifier = FrenchIds.DirectoryScheme + ":" + identifier;
        var since = Text(entry["effective_date"]) is { Length: > 0 } effective ? Time(effective) : Time(entry["created_at"]);
        return new FrenchReceivingAddress(identifier, since == DateTime.MinValue ? null : since, Text(entry["status"]) == "created",
            Text(entry["status"]) == "error" ? Text(entry["status_message"]) : null);
    }

    internal static FrenchPlatformInvoice Invoice(JsonObject invoice) => new(
        Text(invoice["id"]) ?? throw new FormatException("An invoice in Super PDP's answer has no id."),
        Text(invoice["external_id"]),
        Time(invoice["created_at"]),
        Text(invoice["processing_rule"]),
        Items(invoice["events"]).Select(Event).ToList());

    /// <summary>One event as the route reads it: fr: codes as the official numbers, and the api: refusals before sending as Rejetée.</summary>
    internal static FrenchPlatformEvent Event(JsonObject item)
    {
        var raw = Text(item["status_code"]) ?? string.Empty;
        int? code = raw.StartsWith("fr:", StringComparison.Ordinal) && int.TryParse(raw[3..], NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? number
            : raw is "api:invalid" or "api:rejected" ? FrenchStatuses.Rejected : null;
        var details = Items(item["details"]).ToList();
        var reported = details.SelectMany(d => Items(d["reported_data"])).ToList();
        var notes = details.SelectMany(d => Items(d["notes"])).SelectMany(n => Items(n["contents"])).Select(c => Text(c["content"]))
            .Where(t => !string.IsNullOrWhiteSpace(t)).ToList();
        var amounts = reported.Where(r => Text(r["type_code"]) is "MEN" or "MPA" && Decimal(r["amount"]) != null).ToList();
        var byRate = amounts.Where(r => Decimal(r["value_percent"]) != null)
            .Select(r => new FrenchRateAmount { Rate = Decimal(r["value_percent"])!.Value, Amount = Decimal(r["amount"])!.Value }).ToList();
        return new FrenchPlatformEvent(
            Text(item["id"]) ?? string.Empty,
            Text(item["invoice_id"]) ?? string.Empty,
            raw,
            code,
            Time(item["created_at"]),
            Text(item["data"]?["reason"]) is { Length: > 0 } said ? said : Text(item["status_text"]),
            details.Select(d => Text(d["reason"])).FirstOrDefault(r => !string.IsNullOrWhiteSpace(r)),
            notes.Count == 0 ? null : string.Join(" ", notes),
            amounts.Count == 0 ? null : amounts.Sum(r => Decimal(r["amount"])!.Value),
            byRate.Count == 0 ? null : byRate);
    }

    private async Task<FrenchCall<T>> CallAsync<T>(Func<SuperPdpClient, Task<SuperPdpAnswer>> send, Func<SuperPdpAnswer, T> read, bool signedIn = true)
    {
        if (signedIn && !Client.HasCredentials)
            return new FrenchCall<T>(FrenchCallOutcome.Credentials);
        try
        {
            var answer = await send(Client);
            settings.ViaEuProxy = Client.ViaProxy;
            var outcome = OutcomeOf(answer);
            if (outcome != FrenchCallOutcome.Done)
                return new FrenchCall<T>(outcome, default, answer.Message, (int)answer.Status);
            try
            {
                return FrenchCall<T>.Done(read(answer));
            }
            catch (Exception ex) when (ex is FormatException or InvalidOperationException or InvalidCastException)
            {
                return new FrenchCall<T>(FrenchCallOutcome.Busy, default, ex.Message, (int)answer.Status);
            }
        }
        catch (SuperPdpUnreachableException ex)
        {
            return new FrenchCall<T>(FrenchCallOutcome.Unreachable, default, ex.Message);
        }
    }

    internal static FrenchCallOutcome OutcomeOf(SuperPdpAnswer answer) => (int)answer.Status switch
    {
        >= 200 and < 300 => FrenchCallOutcome.Done,
        401 => FrenchCallOutcome.Credentials,
        403 => FrenchCallOutcome.NotVerified,
        404 => FrenchCallOutcome.NotFound,
        408 or 409 or 425 or 429 or >= 500 => FrenchCallOutcome.Busy,
        _ => FrenchCallOutcome.Refused
    };

    private static IEnumerable<JsonObject> Items(JsonNode? node) => (node as JsonArray)?.OfType<JsonObject>() ?? [];

    private static string? Text(JsonNode? node) => SuperPdpClient.Text(node);

    private static decimal? Decimal(JsonNode? node) =>
        decimal.TryParse(Text(node), NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static DateTime Time(JsonNode? node) => Time(Text(node));

    private static DateTime Time(string? text) =>
        DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var at) ? at : DateTime.MinValue;

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Money(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);

    private static string Percent(decimal rate) => rate.ToString("0.0##", CultureInfo.InvariantCulture);

    // Super PDP holds external ids to 64 characters, so a long id keeps its start and a hash of the whole.
    private static string ExternalId(string prefix, string id)
    {
        var whole = prefix + id;
        return whole.Length <= 64 ? whole
            : whole[..47] + "-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(whole)))[..16];
    }
}
