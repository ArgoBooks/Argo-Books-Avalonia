using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml;
using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing.Records;

namespace ArgoBooks.Core.EInvoicing.Mexican;

/// <summary>A CFDI's receiver as the SAT's register has it: name, RFC, régimen and the postal code of the fiscal address.</summary>
public sealed record CfdiStampedReceiver(string LegalName, string TaxId, string TaxSystem, string Zip);

/// <summary>One tax of a stamped invoice added up over its concepts, or the share of it that one payment carries.</summary>
public sealed record CfdiStampedTax(string Type, string Factor, decimal Rate, bool Withholding, decimal Base);

/// <summary>What a stamped invoice's XML says that its payment complements repeat: the receiver, the currency, the total and the taxes.</summary>
public sealed record CfdiStampedInvoice(CfdiStampedReceiver Receiver, string Currency, decimal Total, IReadOnlyList<CfdiStampedTax> Taxes);

/// <summary>One invoice a payment complement pays: its folio fiscal, which instalment this is, what was owed before it and what it paid.</summary>
public sealed record CfdiPaidDocument(string Uuid, string Currency, int Installment, decimal LastBalance, decimal Amount, IReadOnlyList<CfdiStampedTax> Taxes);

/// <summary>Everything a CFDI de pago says about one payment received.</summary>
public sealed class CfdiComplementRequest
{
    public required CfdiStampedReceiver Receiver { get; init; }

    /// <summary>The c_FormaPago code, never 99.</summary>
    public required string PaymentForm { get; init; }

    /// <summary>When the money arrived, in local time, which becomes FechaPago.</summary>
    public required DateTime PaidAt { get; init; }

    public required string Currency { get; init; }

    /// <summary>Pesos for one unit of the currency, for a payment in anything but MXN.</summary>
    public decimal? Exchange { get; init; }

    /// <summary>The transfer's reference, the cheque number or another number that identifies the payment.</summary>
    public string? OperationNumber { get; init; }

    public required IReadOnlyList<CfdiPaidDocument> Documents { get; init; }

    /// <summary>Facturapi's idempotency_key and external_id, the same for every try of one complement.</summary>
    public required string Key { get; init; }
}

/// <summary>Writes Facturapi's request body for a CFDI de pago (type P, complemento de pagos 2.0) and reads back stamped invoices and earlier bodies.</summary>
public static class CfdiComplement
{
    /// <summary>The kind of the receipt that holds a stamped CFDI's XML.</summary>
    public const string ReceiptKind = "CFDI";

    private static readonly XNamespace Cfdi = "http://www.sat.gob.mx/cfd/4";

    public static byte[] Write(CfdiComplementRequest request)
    {
        var payment = new JsonObject
        {
            ["payment_form"] = request.PaymentForm,
            ["related_documents"] = new JsonArray([.. request.Documents.Select(Document)]),
            ["currency"] = request.Currency,
            ["date"] = request.PaidAt.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture)
        };
        if (request.Exchange is { } exchange)
            payment["exchange"] = Normal(exchange);
        if (request.OperationNumber is { Length: > 0 } operation)
            payment["numOperacion"] = operation;

        var body = new JsonObject
        {
            ["type"] = "P",
            ["customer"] = new JsonObject
            {
                ["legal_name"] = request.Receiver.LegalName,
                ["tax_id"] = request.Receiver.TaxId,
                ["tax_system"] = request.Receiver.TaxSystem,
                ["address"] = new JsonObject { ["zip"] = request.Receiver.Zip }
            },
            ["complements"] = new JsonArray(new JsonObject { ["type"] = "pago", ["data"] = new JsonArray(payment) }),
            ["idempotency_key"] = request.Key,
            ["external_id"] = request.Key
        };
        return Encoding.UTF8.GetBytes(body.ToJsonString());
    }

    private static JsonNode Document(CfdiPaidDocument document) => new JsonObject
    {
        ["uuid"] = document.Uuid,
        ["amount"] = document.Amount,
        ["installment"] = document.Installment,
        ["last_balance"] = document.LastBalance,
        ["currency"] = document.Currency,
        ["taxes"] = new JsonArray([.. document.Taxes.Select(tax => (JsonNode)new JsonObject
        {
            ["base"] = tax.Base,
            ["type"] = tax.Type,
            ["rate"] = Normal(tax.Rate),
            ["factor"] = tax.Factor,
            ["withholding"] = tax.Withholding
        })])
    };

    /// <summary>The receiver, currency, total and taxes of a stamped invoice, from the XML in its "CFDI" receipt, or null when there is none.</summary>
    public static CfdiStampedInvoice? ReadStamped(EInvoiceRecord record)
    {
        if (record.Receipts.LastOrDefault(r => r.Kind == ReceiptKind) is not { Content.Length: > 0 } receipt)
            return null;
        XDocument xml;
        try
        {
            using var reader = XmlReader.Create(new MemoryStream(receipt.Content), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
            xml = XDocument.Load(reader);
        }
        catch (XmlException)
        {
            return null;
        }

        var root = xml.Root;
        if (root?.Name != Cfdi + "Comprobante" || root.Element(Cfdi + "Receptor") is not { } receiver
            || Number(root.Attribute("Total")?.Value) is not { } total)
            return null;

        var taxes = new Dictionary<(string Type, string Factor, decimal Rate, bool Withholding), decimal>();
        foreach (var concept in root.Element(Cfdi + "Conceptos")?.Elements(Cfdi + "Concepto") ?? [])
        {
            var conceptTaxes = concept.Element(Cfdi + "Impuestos");
            Add(conceptTaxes?.Element(Cfdi + "Traslados")?.Elements(Cfdi + "Traslado"), withholding: false);
            Add(conceptTaxes?.Element(Cfdi + "Retenciones")?.Elements(Cfdi + "Retencion"), withholding: true);
        }

        return new CfdiStampedInvoice(
            new CfdiStampedReceiver(
                receiver.Attribute("Nombre")?.Value ?? string.Empty,
                receiver.Attribute("Rfc")?.Value ?? string.Empty,
                receiver.Attribute("RegimenFiscalReceptor")?.Value ?? string.Empty,
                receiver.Attribute("DomicilioFiscalReceptor")?.Value ?? string.Empty),
            root.Attribute("Moneda")?.Value ?? "MXN",
            total,
            [.. taxes.Select(t => new CfdiStampedTax(t.Key.Type, t.Key.Factor, t.Key.Rate, t.Key.Withholding, t.Value))]);

        void Add(IEnumerable<XElement>? lines, bool withholding)
        {
            foreach (var line in lines ?? [])
            {
                var type = line.Attribute("Impuesto")?.Value switch { "001" => "ISR", "002" => "IVA", "003" => "IEPS", _ => null };
                if (type == null || Number(line.Attribute("Base")?.Value) is not { } amount)
                    continue;
                var factor = line.Attribute("TipoFactor")?.Value ?? "Tasa";
                var key = (type, factor, Normal(Number(line.Attribute("TasaOCuota")?.Value) ?? 0m), withholding);
                taxes[key] = taxes.GetValueOrDefault(key) + amount;
            }
        }
    }

    /// <summary>The share of each invoice tax a payment carries, since the SAT applies a payment to the concepts in proportion and BaseDR must be above zero.</summary>
    public static IReadOnlyList<CfdiStampedTax> Prorate(CfdiStampedInvoice invoice, decimal amount) =>
        invoice.Total <= 0m
            ? []
            : [.. invoice.Taxes.Select(t => t with { Base = Math.Round(t.Base * amount / invoice.Total, 2, MidpointRounding.AwayFromZero) }).Where(t => t.Base > 0m)];

    /// <summary>The idempotency key a body was written with.</summary>
    public static string? KeyOf(byte[]? body) => FacturapiAnswer.Text(Parse(body)?["idempotency_key"]);

    /// <summary>The folios fiscales of the invoices a body pays.</summary>
    public static IReadOnlyList<string> UuidsIn(byte[]? body) => [.. Documents(body).Select(d => FacturapiAnswer.Text(d["uuid"])).OfType<string>()];

    /// <summary>The instalment and the balance before it that a body gave the invoice with this folio fiscal, or null when it doesn't pay it.</summary>
    public static (int Installment, decimal LastBalance)? PlaceIn(byte[]? body, string uuid)
    {
        foreach (var document in Documents(body))
        {
            if (!string.Equals(FacturapiAnswer.Text(document["uuid"]), uuid, StringComparison.OrdinalIgnoreCase))
                continue;
            if (document["installment"] is JsonValue installment && installment.TryGetValue<int>(out var number)
                && document["last_balance"] is JsonValue balance && balance.TryGetValue<decimal>(out var before))
                return (number, before);
        }
        return null;
    }

    private static IEnumerable<JsonObject> Documents(byte[]? body) =>
        (Parse(body)?["complements"] as JsonArray ?? [])
        .OfType<JsonObject>()
        .SelectMany(c => c["data"] as JsonArray ?? [])
        .OfType<JsonObject>()
        .SelectMany(p => p["related_documents"] as JsonArray ?? [])
        .OfType<JsonObject>();

    private static JsonNode? Parse(byte[]? body)
    {
        if (body is not { Length: > 0 })
            return null;
        try
        {
            return JsonNode.Parse(body);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    private static decimal? Number(string? text) =>
        decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : null;

    // Dividing by one written with many decimals drops a rate's trailing zeros, so 0.160000 goes out as 0.16.
    private static decimal Normal(decimal value) => value / 1.000000000000000000000000000000000m;
}
