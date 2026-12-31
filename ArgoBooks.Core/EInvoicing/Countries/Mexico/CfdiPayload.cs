using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Text.Unicode;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Codes;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.EInvoicing.Mexican;

/// <summary>The customer a CFDI names, as the SAT's register has them.</summary>
/// <param name="ForeignCountry">The ISO 3166 alpha-3 country of a customer outside Mexico, which Facturapi gives the foreign generic RFC.</param>
public sealed record CfdiReceiver(string LegalName, string? Rfc, string Regimen, string? PostalCode, string? Email, string? ForeignCountry)
{
    public bool IsGeneralPublic => Rfc == SatCatalogs.GeneralPublicRfc;

    public bool IsForeign => ForeignCountry != null;

    /// <summary>True for a customer with their own RFC, whose régimen, postal code and use the SAT checks.</summary>
    public bool IsNamed => !IsGeneralPublic && !IsForeign;
}

/// <summary>Builds the JSON Facturapi stamps a CFDI de ingreso or egreso from.</summary>
public static partial class CfdiPayload
{
    /// <summary>The scheme a line's c_ClaveProdServ key is kept under among its classifications.</summary>
    public const string ProductKeyScheme = "SAT";

    /// <summary>The SAT's key for something its catalogue has no key for, which a line typed in without a product gets.</summary>
    public const string NotInCatalogue = "01010101";

    /// <summary>Servicios de facturación, the key Anexo 20's appendix 5 gives a credit note's lines.</summary>
    public const string CreditNoteKey = "84111506";

    public const string GeneralPublicRegimen = "616";
    public const string NoTaxEffects = "S01";
    public const string ReturnsAndDiscounts = "G02";
    public const string GeneralExpenses = "G03";
    public const string Pardoned = "15";

    private const string GeneralPublicName = "PUBLICO EN GENERAL";

    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };

    // Names from c_ClaveUnidad for the units Argo offers; other units go without a name, which the CFDI allows.
    private static readonly Dictionary<string, string> UnitNames = new()
    {
        ["H87"] = "Pieza", ["E48"] = "Unidad de servicio", ["ACT"] = "Actividad", ["KGM"] = "Kilogramo", ["LTR"] = "Litro", ["HUR"] = "Hora",
        ["XBX"] = "Caja", ["C62"] = "Uno", ["EA"] = "Elemento", ["XUN"] = "Unidad", ["XPK"] = "Paquete", ["SET"] = "Conjunto", ["KT"] = "Kit",
        ["PR"] = "Par", ["DAY"] = "Día", ["WEE"] = "Semana", ["MON"] = "Mes", ["ANN"] = "Año", ["MIN"] = "Minuto", ["MTR"] = "Metro",
        ["MTK"] = "Metro cuadrado", ["MTQ"] = "Metro cúbico", ["GRM"] = "Gramo", ["A9"] = "Tarifa", ["E51"] = "Trabajo"
    };

    /// <summary>Nothing to add: the shared builder already gives each line its product's SAT key.</summary>
    public static void Prepare(CompanyData data, EInvoiceDocument document)
    {
    }

    /// <summary>Writes the body of Facturapi's create-invoice request, which is the file the outbox sends.</summary>
    public static EInvoiceFile Write(CompanyData data, EInvoiceDocument document, EInvoiceRecord record, IReadOnlyList<CfdiRelation> related) => new()
    {
        Content = JsonSerializer.SerializeToUtf8Bytes(Body(data, document, record, related), Json),
        FileName = SafeFileName(document.Number) + ".json",
        Format = EInvoiceFormat.Cfdi40,
        MediaType = "application/json"
    };

    private static JsonObject Body(CompanyData data, EInvoiceDocument document, EInvoiceRecord record, IReadOnlyList<CfdiRelation> related)
    {
        var kind = MexicoDocuments.KindOf(data, document);
        var (invoice, note) = Origin(data, document);
        var customer = CustomerOf(data, invoice, note);
        var receiver = Receiver(data, document, customer);
        var details = invoice?.EInvoiceDetails;
        var credit = kind == CfdiKind.CreditNote;

        var body = new JsonObject
        {
            ["type"] = credit ? "E" : "I",
            ["customer"] = CustomerBody(receiver),
            ["items"] = Items(data, document, credit),
            ["payment_form"] = PaymentForm(details, credit),
            ["payment_method"] = credit ? SatCatalogs.PaidInOne : PaymentMethod(details),
            ["use"] = Use(receiver, details, customer, credit),
            ["currency"] = document.Currency
        };
        if (document.Currency != "MXN" && document.TaxCurrency == "MXN" && document.TaxCurrencyRate is > 0 and var rate)
            body["exchange"] = Math.Round(rate, 6, MidpointRounding.AwayFromZero);
        body["date"] = IssuedAt(document, record);
        if (Settings(data)?.PostalCode?.Trim() is { Length: > 0 } zip)
            body["address"] = new JsonObject { ["zip"] = zip };

        var (series, folio) = Numbering(document.Number);
        if (series != null)
            body["series"] = series;
        if (folio != null)
            body["folio_number"] = folio;
        var externalId = note?.Id ?? invoice?.Id ?? document.Number;
        body["external_id"] = externalId;
        body["idempotency_key"] = IdempotencyKey(externalId, record.FileCount);

        if (related.Count > 0)
            body["related_documents"] = new JsonArray(related.Select(r => (JsonNode)new JsonObject
            {
                ["relationship"] = r.Relationship,
                ["documents"] = new JsonArray(r.Uuids.Select(u => (JsonNode)JsonValue.Create(u)).ToArray())
            }).ToArray());

        // Facturapi takes the general public's own name for a single sale, and asks for the period only under the SAT's "PUBLICO EN GENERAL".
        if (!credit && receiver.IsGeneralPublic && receiver.LegalName == GeneralPublicName)
            body["global"] = new JsonObject
            {
                ["periodicity"] = "day",
                ["months"] = document.IssueDate.Month.ToString("00", CultureInfo.InvariantCulture),
                ["year"] = document.IssueDate.Year
            };
        return body;
    }

    /// <summary>The key that stops a repeated request stamping twice: one per written file, so a file sent again after a rejection gets a new one.</summary>
    public static string IdempotencyKey(string externalId, int fileCount) => $"argo-{externalId}-{fileCount}";

    /// <summary>The invoice a document was built from, and the credit or debit note when it is one.</summary>
    public static (Invoice? Invoice, CorrectionNote? Note) Origin(CompanyData data, EInvoiceDocument document)
    {
        var note = MexicoDocuments.NoteOf(data, document);
        var invoice = note != null
            ? data.Invoices.FirstOrDefault(i => i.Id == note.InvoiceId)
            : data.Invoices.FirstOrDefault(i => EInvoiceBuilder.CleanNumber(i.InvoiceNumber) == document.Number);
        return (invoice, note);
    }

    public static Customer? CustomerOf(CompanyData data, Invoice? invoice, CorrectionNote? note)
    {
        var id = note?.CustomerId is { Length: > 0 } noteCustomer ? noteCustomer : invoice?.CustomerId;
        return string.IsNullOrEmpty(id) ? null : data.Customers.FirstOrDefault(c => c.Id == id);
    }

    public static MexicoEInvoiceSettings? Settings(CompanyData data) => data.Settings.EInvoicing?.Mexico;

    /// <summary>The customer the CFDI names: their RFC, régimen and fiscal postal code, the general public, or a customer abroad.</summary>
    public static CfdiReceiver Receiver(CompanyData data, EInvoiceDocument document, Customer? customer)
    {
        var name = LegalName(document.Buyer.Name);
        var email = Clean(document.Buyer.Contact?.Email)
                    ?? (document.Buyer.ElectronicAddress is { Scheme: "EM" } address ? Clean(address.Value) : null);
        var country = document.Buyer.Address.CountryCode.Trim().ToUpperInvariant();
        if (!string.IsNullOrEmpty(country) && country != "MX")
            return new CfdiReceiver(name, Clean(customer?.TaxNumber), GeneralPublicRegimen, Clean(customer?.Address.ZipCode), email,
                Countries.GetAlpha3Code(country) ?? country);

        var rfc = Rfc(customer?.TaxNumber);
        if (rfc == null || rfc == SatCatalogs.GeneralPublicRfc || customer?.EInvoicing?.IsConsumer == true)
            return new CfdiReceiver(name.Length == 0 ? GeneralPublicName : name, SatCatalogs.GeneralPublicRfc, GeneralPublicRegimen,
                Clean(Settings(data)?.PostalCode), email, null);

        var details = customer!.EInvoicing;
        return new CfdiReceiver(name, rfc, Clean(details?.MexicoRegimenFiscal) ?? string.Empty,
            Clean(details?.MexicoPostalCode) ?? Clean(customer.Address.ZipCode), email, null);
    }

    private static JsonObject CustomerBody(CfdiReceiver receiver)
    {
        var customer = new JsonObject { ["legal_name"] = receiver.LegalName };
        if (receiver.IsForeign)
        {
            if (receiver.Rfc != null)
                customer["tax_id"] = receiver.Rfc;
            var abroad = new JsonObject { ["country"] = receiver.ForeignCountry };
            if (receiver.PostalCode != null)
                abroad["zip"] = receiver.PostalCode;
            customer["address"] = abroad;
        }
        else
        {
            customer["tax_id"] = receiver.Rfc;
            customer["tax_system"] = receiver.Regimen;
            customer["address"] = new JsonObject { ["zip"] = receiver.PostalCode };
        }

        if (receiver.Email != null)
            customer["email"] = receiver.Email;
        return customer;
    }

    /// <summary>The use the CFDI declares: the invoice's choice, else the customer's usual one; the SAT fixes S01 for the general public and abroad.</summary>
    public static string Use(CfdiReceiver receiver, InvoiceEInvoiceDetails? details, Customer? customer, bool credit) =>
        !receiver.IsNamed ? NoTaxEffects
        : credit ? ReturnsAndDiscounts
        : Clean(details?.MexicoUsoCfdi) ?? Clean(customer?.EInvoicing?.MexicoUsoCfdi) ?? GeneralExpenses;

    public static string PaymentMethod(InvoiceEInvoiceDetails? details) => Clean(details?.MexicoMetodoPago) ?? SatCatalogs.PaidInOne;

    // Anexo 20 has a credit note repeat its invoice's forma de pago, and take 15 (Condonación) while that invoice is unpaid.
    private static string? PaymentForm(InvoiceEInvoiceDetails? details, bool credit)
    {
        var form = Clean(details?.MexicoFormaPago);
        if (credit)
            return form == null || form == SatCatalogs.NotYetKnown ? Pardoned : form;
        return form ?? (PaymentMethod(details) == SatCatalogs.PaidLater ? SatCatalogs.NotYetKnown : null);
    }

    private static JsonArray Items(CompanyData data, EInvoiceDocument document, bool credit)
    {
        var items = new JsonArray();
        var discounts = Discounts(document);
        for (var i = 0; i < document.Lines.Count; i++)
        {
            var line = document.Lines[i];
            var key = ProductKeyOf(line) ?? (credit ? CreditNoteKey : NotInCatalogue);
            var product = ProductBody(data, document, Describe(line), key, line.NetPrice, line.UnitCode, line.TaxCodeId, line.VatCategory, line.VatRate);
            if (Clean(line.SellerItemId) is { } sku)
                product["sku"] = sku;
            var item = new JsonObject { ["quantity"] = line.Quantity, ["product"] = product };
            if (discounts[i] > 0)
                item["discount"] = discounts[i];
            items.Add(item);
        }

        // A CFDI has no charges on the whole document, so the invoice's fee and shipping go as concepts of their own.
        foreach (var charge in document.AllowancesCharges.Where(c => c.IsCharge && c.Amount > 0))
        {
            var description = charge.ReasonCode == "FC" ? "Envío" : charge.Reason is null or "Fee" ? "Cargo adicional" : charge.Reason.Trim();
            var product = ProductBody(data, document, description, credit ? CreditNoteKey : NotInCatalogue, charge.Amount, "E48", charge.TaxCodeId,
                charge.VatCategory ?? EInvoiceVatCategories.Standard, charge.VatRate);
            items.Add(new JsonObject { ["quantity"] = 1m, ["product"] = product });
        }

        return items;
    }

    private static JsonObject ProductBody(CompanyData data, EInvoiceDocument document, string description, string key, decimal price, string unitCode,
        string? taxCodeId, string category, decimal? rate)
    {
        var taxability = ObjetoImp(data, document, taxCodeId, category);
        var unit = unitCode.Trim().ToUpperInvariant();
        return new JsonObject
        {
            ["description"] = description,
            ["product_key"] = key,
            ["price"] = price,
            ["tax_included"] = false,
            ["taxability"] = taxability,
            ["taxes"] = Taxes(taxability, category, rate),
            ["unit_key"] = unit,
            ["unit_name"] = UnitNames.GetValueOrDefault(unit)
        };
    }

    /// <summary>The line's c_ObjetoImp: from its tax code's e-invoice codes, else 01 for a sale outside IVA and 02 for the rest.</summary>
    public static string ObjetoImp(CompanyData data, EInvoiceDocument document, string? taxCodeId, string category)
    {
        if (category == EInvoiceVatCategories.OutOfScope)
            return "01";
        var date = document.IssueDate.ToDateTime(TimeOnly.MinValue);
        return Clean(TaxCodeEInvoices.For(data, taxCodeId, date)?.MexicoObjetoImp) is { } chosen
               && EInvoiceCodeLists.Contains(EInvoiceCodeLists.MexicoObjetoImp, chosen)
            ? chosen
            : "02";
    }

    // Facturapi adds IVA at 16% to a line sent without taxes, so every line names its taxes, even when there are none.
    private static JsonArray Taxes(string taxability, string category, decimal? rate)
    {
        if (taxability != "02")
            return new JsonArray();
        if (category == EInvoiceVatCategories.Exempt)
            return new JsonArray(new JsonObject { ["type"] = "IVA", ["factor"] = "Exento", ["rate"] = 0m });
        return new JsonArray(new JsonObject { ["type"] = "IVA", ["factor"] = "Tasa", ["rate"] = Math.Round((rate ?? 0m) / 100m, 6) });
    }

    // CFDI 4.0 has no discount on the whole document, so each document discount is spread over the lines it was split across.
    private static decimal[] Discounts(EInvoiceDocument document)
    {
        var lines = document.Lines;
        var discounts = lines.Select(l => l.AllowancesCharges.Where(a => !a.IsCharge).Sum(a => a.Amount)).ToArray();
        foreach (var allowance in document.AllowancesCharges.Where(a => !a.IsCharge && a.Amount > 0))
        {
            var matching = Enumerable.Range(0, lines.Count).Where(i => lines[i].VatCategory == allowance.VatCategory && lines[i].VatRate == allowance.VatRate).ToList();
            if (matching.Count == 0)
                matching = [.. Enumerable.Range(0, lines.Count)];
            var room = matching.Select(i => Math.Max(0m, lines[i].Quantity * lines[i].NetPrice - discounts[i])).ToList();
            if (room.Sum() <= 0)
                continue;
            var shares = EInvoiceCalculator.Split(Math.Min(allowance.Amount, room.Sum()), room);
            for (var k = 0; k < matching.Count; k++)
                discounts[matching[k]] += Math.Min(shares[k], room[k]);
        }

        return [.. discounts.Select(d => Math.Round(d, 2, MidpointRounding.AwayFromZero))];
    }

    private static string Describe(EInvoiceLine line) =>
        Clean(line.Description) is { } more && more != line.Name.Trim() ? $"{line.Name.Trim()} {more}" : line.Name.Trim();

    /// <summary>The line's c_ClaveProdServ key, from its product, or null when it has none.</summary>
    public static string? ProductKeyOf(EInvoiceLine line) =>
        Clean(line.Classifications.FirstOrDefault(c => c.Scheme == ProductKeyScheme)?.Value);

    /// <summary>The CFDI's Fecha: the time of issue on the invoice's own date, or the end of that day when it is dated earlier.</summary>
    private static string IssuedAt(EInvoiceDocument document, EInvoiceRecord record)
    {
        var utc = record.IssuedAt ?? Issuing.EInvoiceIssuer.Clock.GetUtcNow().UtcDateTime;
        var issued = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), TimeZoneInfo.Local);
        var time = DateOnly.FromDateTime(issued) == document.IssueDate ? TimeOnly.FromDateTime(issued) : new TimeOnly(23, 59, 59);
        var at = document.IssueDate.ToDateTime(new TimeOnly(time.Hour, time.Minute, time.Second));
        return new DateTimeOffset(at, TimeZoneInfo.Local.GetUtcOffset(at)).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);
    }

    /// <summary>The CFDI's series and folio from the invoice number: A-0045 is series A, folio 45.</summary>
    public static (string? Series, long? Folio) Numbering(string number)
    {
        var match = NumberParts().Match(number.Trim());
        if (!match.Success)
            return (null, null);
        var series = match.Groups["series"].Value.TrimEnd('-', '/', '_', '.', ' ');
        return (series.Length == 0 ? null : series, long.Parse(match.Groups["folio"].Value, CultureInfo.InvariantCulture));
    }

    /// <summary>The name the SAT's register gives a business, without the company type such as S.A. de C.V., in capitals.</summary>
    public static string LegalName(string? name)
    {
        var trimmed = name?.Trim() ?? string.Empty;
        var match = CompanyType().Match(trimmed);
        return (match.Success ? match.Groups["name"].Value.TrimEnd(',', ' ') : trimmed).ToUpper(CultureInfo.GetCultureInfo("es-MX"));
    }

    /// <summary>An RFC as the SAT writes it, without spaces, hyphens or dots, or null when none is given.</summary>
    public static string? Rfc(string? value)
    {
        var clean = new string((value ?? string.Empty).Where(c => char.IsLetterOrDigit(c) || c == '&').ToArray()).ToUpperInvariant();
        return clean.Length == 0 ? null : clean;
    }

    /// <summary>True when the RFC has the SAT's form: three or four letters, a date and a three-character homoclave.</summary>
    public static bool IsRfc(string? rfc) => rfc != null && RfcForm().IsMatch(rfc);

    private static string SafeFileName(string number)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var safe = new string(number.Select(c => invalid.Contains(c) ? '-' : c).ToArray()).Trim();
        return safe.Length == 0 ? "cfdi" : safe;
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    [GeneratedRegex(@"^(?<series>.*?)(?<folio>\d{1,15})$")]
    private static partial Regex NumberParts();

    [GeneratedRegex(@"^[A-Z&Ñ]{3,4}[0-9]{2}(0[1-9]|1[012])(0[1-9]|[12][0-9]|3[01])[A-Z0-9]{2}[0-9A]$")]
    private static partial Regex RfcForm();

    // Only a type written after a comma, or one that says "de C.V." or "de R.L.", is taken off, so a name that just ends in letters such as "Sa" is left alone.
    [GeneratedRegex(@"^(?<name>.+?)(\s*,\s*(S\.?\s*A\.?\s*(P\.?\s*I\.?\s*|B\.?\s*|S\.?\s*)?(de\s+C\.?\s*V\.?)?|S\.?\s*(de\s+)?R\.?\s*L\.?\s*(de\s+C\.?\s*V\.?)?|S\.?\s*C\.?(\s*(de\s+)?(R\.?\s*L\.?|C\.?|P\.?))?|A\.?\s*C\.?)|\s+(S\.?\s*A\.?\s*(P\.?\s*I\.?\s*|B\.?\s*|S\.?\s*)?de\s+C\.?\s*V\.?|S\.?\s*de\s+R\.?\s*L\.?(\s*de\s+C\.?\s*V\.?)?))\.?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex CompanyType();
}
