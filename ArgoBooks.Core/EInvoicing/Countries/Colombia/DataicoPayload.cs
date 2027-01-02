using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Unicode;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.EInvoicing.Colombian;

/// <summary>
/// Builds the JSON Dataico's API takes for a factura electrónica de venta, a nota crédito, a nota débito or a documento soporte,
/// following the request schemas of Dataico's published API description. The body is the file the outbox sends.
/// </summary>
public static class DataicoPayload
{
    public const string CreditPrefix = "NC";
    public const string DebitPrefix = "ND";

    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };

    public static EInvoiceFile Write(CompanyData data, EInvoiceDocument document, EInvoiceRecord record)
    {
        var body = ColombiaDocuments.KindOf(data, document) switch
        {
            DianDocumentKind.CreditNote => Note(data, document, record, credit: true),
            DianDocumentKind.DebitNote => Note(data, document, record, credit: false),
            DianDocumentKind.SupportDocument => Support(data, document, record),
            _ => Invoice(data, document, record)
        };
        return new EInvoiceFile
        {
            Content = JsonSerializer.SerializeToUtf8Bytes(body, Json),
            FileName = SafeFileName(document.Number) + ".json",
            Format = EInvoiceFormat.DianUbl21,
            MediaType = "application/json"
        };
    }

    /// <summary>The body of POST /invoices.</summary>
    public static JsonObject Invoice(CompanyData data, EInvoiceDocument document, EInvoiceRecord record)
    {
        var (invoice, _) = ColombiaDocuments.Origin(data, document);
        var customer = ColombiaDocuments.CustomerOf(data, invoice, null);
        var (prefix, consecutive) = ColombiaDocuments.Split(document.Number);
        var resolution = ColombiaDocuments.ResolutionOf(data, DianResolutionKind.Invoice, document.Number, document.IssueDate.ToDateTime(TimeOnly.MinValue));
        var credit = document.DueDate is { } due && due > document.IssueDate;
        var abroad = IsAbroad(customer, document);
        var means = invoice?.EInvoiceDetails?.PaymentMeansCode is { Length: > 0 } code ? code : credit ? "47" : "10";

        var body = new JsonObject
        {
            ["env"] = Environment(record),
            ["dataico_account_id"] = ColombiaDocuments.Settings(data)?.AccountId?.Trim(),
            ["number"] = consecutive,
            ["numbering"] = Numbering(resolution?.Number, prefix),
            ["issue_date"] = DateTime(document.IssueDate, record),
            ["invoice_type_code"] = Contingency(invoice) ? "FACTURA_CONTINGENCIA" : abroad ? "FACTURA_EXPORTACION" : "FACTURA_VENTA",
            ["payment_means_type"] = credit ? "CREDITO" : "DEBITO",
            ["payment_means"] = PaymentMeans(means),
            ["customer"] = Party(customer, document.Buyer),
            ["items"] = Items(document, hyphens: true),
        };
        if (credit)
            body["payment_date"] = Date(document.DueDate!.Value);
        Currency(body, document);
        Notes(body, document, invoice?.Notes);
        if (!string.IsNullOrWhiteSpace(document.OrderReference))
            body["order_reference"] = document.OrderReference.Trim();
        return new JsonObject { ["actions"] = Actions(record, customer), ["invoice"] = body };
    }

    /// <summary>The body of POST /credit_notes or /debit_notes, citing the invoice by its Dataico id, or by number, date and CUFE.</summary>
    public static JsonObject Note(CompanyData data, EInvoiceDocument document, EInvoiceRecord record, bool credit)
    {
        var (invoice, note) = ColombiaDocuments.Origin(data, document);
        var customer = ColombiaDocuments.CustomerOf(data, invoice, note);
        var (_, consecutive) = ColombiaDocuments.Split(document.Number);
        var body = new JsonObject
        {
            ["env"] = Environment(record),
            ["dataico_account_id"] = ColombiaDocuments.Settings(data)?.AccountId?.Trim(),
            ["number"] = consecutive,
            ["numbering"] = new JsonObject { ["prefix"] = credit ? CreditPrefix : DebitPrefix, ["flexible"] = true },
            ["issue_date"] = DateTime(document.IssueDate, record),
            ["reason"] = credit ? CreditReason(note?.DianConcept) : DebitReason(note?.DianConcept),
            ["customer"] = Party(customer, document.Buyer),
            ["items"] = Items(document, hyphens: false),
        };
        if (credit)
            body["sin_factura_referenciada"] = false;
        if (invoice?.EInvoice?.Ids.DataicoId is { Length: > 0 } dataicoId)
            body["invoice_id"] = dataicoId;
        else if (invoice != null)
        {
            body["invoice_number"] = invoice.InvoiceNumber;
            body["invoice_issue_date"] = Date(DateOnly.FromDateTime(invoice.IssueDate));
            body["invoice_cufe"] = invoice.EInvoice?.Ids.Cufe ?? note?.OriginalSystemId;
        }
        Notes(body, document, note?.ReasonText is { Length: > 0 } reason ? reason : null);
        return new JsonObject { ["actions"] = Actions(record, customer), [credit ? "credit_note" : "debit_note"] = body };
    }

    /// <summary>The body of POST /support_docs: the seller, who isn't required to invoice, stands where a customer would.</summary>
    public static JsonObject Support(CompanyData data, EInvoiceDocument document, EInvoiceRecord record)
    {
        var (prefix, consecutive) = ColombiaDocuments.Split(document.Number);
        var resolution = ColombiaDocuments.ResolutionOf(data, DianResolutionKind.SupportDocument, document.Number, document.IssueDate.ToDateTime(TimeOnly.MinValue));
        var purchase = ColombiaDocuments.PurchaseOf(data, document.Number);
        var supplier = purchase?.SupplierId is { } id ? data.GetSupplier(id) : null;
        var abroad = supplier != null && Countries.Find(supplier.Address.Country)?.Code is { } country && country != "CO";
        var body = new JsonObject
        {
            ["env"] = Environment(record),
            ["issue_date"] = DateTime(document.IssueDate, record),
            ["resident_type"] = abroad ? "NO_RESIDENTE" : "RESIDENTE",
            ["prefix"] = prefix,
            ["number"] = long.TryParse(consecutive, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0,
            ["numbering"] = Numbering(resolution?.Number, prefix, flexible: false),
            ["generation_type"] = "POR_OPERACION",
            ["payment_means_type"] = "DEBITO",
            ["payment_means"] = PaymentMeans(purchase == null ? "10" : ColombiaDocuments.MeansOf(purchase.PaymentMethod)),
            ["customer"] = Seller(supplier, document.Seller),
            ["items"] = Items(document, hyphens: true),
        };
        Notes(body, document, purchase?.Notes);
        return new JsonObject { ["support_doc"] = body };
    }

    /// <summary>The customer as DIAN names them: a company by its name and NIT, a person by names and surnames and their document.</summary>
    internal static JsonObject Party(Customer? customer, EInvoiceParty fallback)
    {
        var details = customer?.EInvoicing;
        var person = details?.ColombiaPersonType == "2";
        var abroad = IsAbroad(customer, null) || (customer == null && fallback.Address.CountryCode is { Length: 2 } cc && cc != "CO");
        var party = new JsonObject
        {
            ["party_type"] = person ? "PERSONA_NATURAL" : "PERSONA_JURIDICA",
            ["party_identification_type"] = IdType(details?.ColombiaIdType, abroad),
            ["party_identification"] = abroad ? Clean(customer?.TaxNumber ?? fallback.TaxRegistrationId) : DianIds.Digits(customer?.TaxNumber ?? fallback.TaxRegistrationId),
            ["tax_level_code"] = TaxLevel(person, details?.ColombiaResponsibilities),
            ["regimen"] = Regimen(details?.ColombiaResponsibilities),
            ["country_code"] = abroad ? Countries.Find(customer?.Address.Country)?.Code ?? fallback.Address.CountryCode : "CO",
        };
        if (person)
        {
            var (first, family) = Names(customer?.Name ?? fallback.Name);
            party["first_name"] = first;
            party["family_name"] = family;
        }
        else
            party["company_name"] = string.IsNullOrWhiteSpace(customer?.CompanyName) ? customer?.Name ?? fallback.Name : customer.CompanyName.Trim();

        if (!abroad && details?.ColombiaMunicipality is { Length: 5 } dane)
        {
            party["department"] = dane[..2];
            party["city"] = dane[2..];
        }
        if (customer?.Address.Street is { Length: > 0 } street)
            party["address_line"] = street.Trim();
        if ((Trimmed(customer?.Email) ?? Trimmed(fallback.Contact?.Email)) is { } email)
            party["email"] = email;
        if (Trimmed(customer?.Phone) is { } phone)
            party["phone"] = phone;
        return party;
    }

    /// <summary>The seller of a documento soporte: a person by names and surnames and their cédula, or a company by its NIT.</summary>
    internal static JsonObject Seller(Supplier? supplier, EInvoiceParty fallback)
    {
        var person = supplier?.ContractorKind != ContractorKind.Business;
        var abroad = supplier != null && Countries.Find(supplier.Address.Country)?.Code is { } country && country != "CO";
        var party = new JsonObject
        {
            ["party_type"] = person ? "PERSONA_NATURAL" : "PERSONA_JURIDICA",
            ["party_identification_type"] = abroad ? "NIT_OTRO_PAIS" : person ? "CC" : "NIT",
            ["party_identification"] = abroad ? Clean(supplier?.TaxNumber) : DianIds.Digits(supplier?.TaxNumber ?? fallback.TaxRegistrationId),
            ["tax_level_code"] = "NO_RESPONSABLE_DE_IVA",
            ["regimen"] = "ORDINARIO",
            ["country_code"] = abroad ? Countries.Find(supplier!.Address.Country)!.Code : "CO",
        };
        if (person)
        {
            var (first, family) = Names(Trimmed(supplier?.TaxGivenName) is { } given && Trimmed(supplier?.TaxSurname) is { } surname
                ? given + " " + surname : supplier?.Name ?? fallback.Name, surnameCount: Trimmed(supplier?.TaxSurname)?.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length);
            party["first_name"] = first;
            party["family_name"] = family;
        }
        else
            party["company_name"] = Trimmed(supplier?.TaxLegalName) ?? supplier?.Name ?? fallback.Name;
        // A postal code starts with the department's DANE code, and Dataico takes the city by name.
        if (!abroad && supplier?.Address.ZipCode is { Length: 6 } zip && zip.All(char.IsAsciiDigit))
            party["department"] = zip[..2];
        if (Trimmed(supplier?.Address.City) is { } city)
            party["city"] = city;
        if (Trimmed(supplier?.Address.Street) is { } street)
            party["address_line"] = street;
        if (Trimmed(supplier?.Email) is { } email)
            party["email"] = email;
        return party;
    }

    /// <summary>The lines with their taxes: excluded goods carry no IVA, exempt ones IVA at 0%, the consumption tax is IMP_CONSUMO.</summary>
    internal static JsonArray Items(EInvoiceDocument document, bool hyphens)
    {
        var items = new JsonArray();
        var documentDiscounts = DocumentDiscountRates(document);
        for (var i = 0; i < document.Lines.Count; i++)
        {
            var line = document.Lines[i];
            var price = line.NetPrice;
            var gross = price * line.Quantity;
            var lineDiscount = line.AllowancesCharges.Where(a => !a.IsCharge).Sum(a => a.Amount) - line.AllowancesCharges.Where(a => a.IsCharge).Sum(a => a.Amount);
            var kept = gross == 0 ? 1m : (gross - lineDiscount) / gross;
            if (documentDiscounts.TryGetValue(Group(line), out var share))
                kept *= 1m - share;
            var rate = Math.Round((1m - kept) * 100m, 4, MidpointRounding.AwayFromZero);

            var item = new JsonObject
            {
                ["sku"] = Trimmed(line.SellerItemId) ?? "ITEM-" + (i + 1).ToString(CultureInfo.InvariantCulture),
                ["description"] = Trimmed(line.Name) ?? Trimmed(line.Description) ?? "-",
                ["quantity"] = line.Quantity,
                ["price"] = price,
            };
            if (hyphens && UnitCode(line.UnitCode) is { } unit)
                item["measuring-unit"] = unit;
            if (rate > 0)
                item[hyphens ? "discount-rate" : "discount_rate"] = rate;
            if (Tax(line) is { } tax)
                item["taxes"] = new JsonArray(new JsonObject { [hyphens ? "tax-category" : "tax_category"] = tax.Category, [hyphens ? "tax-rate" : "tax_rate"] = tax.Rate });
            items.Add(item);
        }
        AddDocumentCharges(document, items, hyphens);
        return items;
    }

    /// <summary>The DIAN tax a line carries, or null for one excluded from IVA or outside it.</summary>
    public static (string Category, decimal Rate)? Tax(EInvoiceLine line)
    {
        var id = line.TaxCodeId is { } full ? full[(full.LastIndexOf(':') + 1)..] : null;
        return id switch
        {
            "restaurant-inc" => ("IMP_CONSUMO", line.VatRate ?? 8m),
            "none" or "excluded" or "medicine" or "healthcare" or "education" or "residential-rent" => null,
            "exempt" or "books" or "newspapers" or "export" => ("IVA", 0m),
            _ => line.VatCategory switch
            {
                EInvoiceVatCategories.Exempt or EInvoiceVatCategories.OutOfScope => null,
                EInvoiceVatCategories.Zero or EInvoiceVatCategories.Export => ("IVA", 0m),
                _ => ("IVA", line.VatRate ?? 0m)
            }
        };
    }

    public static string CreditReason(string? concept) => concept switch
    {
        "2" => "ANULACION",
        "3" => "REBAJA",
        "4" => "AJUSTE",
        "5" => "DESCUENTO-PRONTO-PAGO",
        "6" => "DESCUENTO-VOLUMEN",
        _ => "DEVOLUCION"
    };

    public static string DebitReason(string? concept) => concept switch
    {
        "1" => "INTERESES",
        "3" => "CAMBIO_VALOR",
        "4" => "OTROS",
        _ => "GASTOS"
    };

    /// <summary>Dataico's name for a medio de pago of table 13.3.4.2.</summary>
    public static string PaymentMeans(string code) => code switch
    {
        "10" => "CASH",
        "20" => "CHEQUE",
        "30" => "CREDIT_TRANSFER",
        "31" => "DEBIT_TRANSFER",
        "42" => "BANK_TRANSFER",
        "45" => "CREDIT_BANK_TRANSFER",
        "46" => "DEBIT_INTERBANK_TRANSFER",
        "47" => "DEBIT_BANK_TRANSFER",
        "48" => "CREDIT_CARD",
        "49" => "DEBIT_CARD",
        "ZZZ" => "MUTUAL_AGREEMENT",
        _ => "DEBIT_BANK_TRANSFER"
    };

    /// <summary>Dataico's name for a document type of table 13.2.1.</summary>
    public static string IdType(string? code, bool abroad) => code switch
    {
        "13" => "CC",
        "22" => "CE",
        "41" => "PASAPORTE",
        "42" => "IE",
        "47" => "PEP",
        "48" => "PPT",
        "50" => "NIT_OTRO_PAIS",
        "31" => abroad ? "NIT_OTRO_PAIS" : "NIT",
        _ => abroad ? "NIT_OTRO_PAIS" : "NIT"
    };

    /// <summary>The régimen Dataico sends for the responsibilities in box 53 of the RUT, the strongest first.</summary>
    public static string Regimen(IReadOnlyCollection<string>? responsibilities) =>
        responsibilities is null ? "ORDINARIO"
        : responsibilities.Contains("O-13") ? "GRAN_CONTRIBUYENTE"
        : responsibilities.Contains("O-15") ? "AUTORRETENEDOR"
        : responsibilities.Contains("O-23") ? "AGENTE_RETENCION_IVA"
        : responsibilities.Contains("O-47") ? "SIMPLE"
        : "ORDINARIO";

    public static string TaxLevel(bool person, IReadOnlyCollection<string>? responsibilities) =>
        responsibilities?.Contains("O-49") == true || (person && responsibilities?.Contains("O-48") != true) ? "NO_RESPONSABLE_DE_IVA" : "RESPONSABLE_DE_IVA";

    /// <summary>A Colombian name split into given names and surnames: the last two words are the surnames when there are three or more.</summary>
    public static (string First, string Family) Names(string name, int? surnameCount = null)
    {
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length <= 1)
            return (words.FirstOrDefault() ?? string.Empty, words.FirstOrDefault() ?? string.Empty);
        var surnames = Math.Clamp(surnameCount ?? (words.Length >= 3 ? 2 : 1), 1, words.Length - 1);
        return (string.Join(' ', words[..^surnames]), string.Join(' ', words[^surnames..]));
    }

    public static string Environment(EInvoiceRecord record) => record.Environment == EInvoiceEnvironment.Production ? "PRODUCCION" : "PRUEBAS";

    /// <summary>The issue date with the time the document was generated in Bogotá, as dd/MM/yyyy HH:mm:ss.</summary>
    public static string DateTime(DateOnly day, EInvoiceRecord record)
    {
        var at = ColombiaDocuments.Bogota(record.IssuedAt ?? System.DateTime.UtcNow);
        return day.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) + " " + at.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
    }

    public static string Date(DateOnly day) => day.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    private static JsonObject Actions(EInvoiceRecord record, Customer? customer)
    {
        // A test document never reaches DIAN's real register, so it isn't emailed to a real customer either.
        var email = record.Environment == EInvoiceEnvironment.Production ? Trimmed(customer?.Email) : null;
        var actions = new JsonObject { ["send_dian"] = true, ["send_email"] = email != null };
        if (email != null)
            actions["email"] = email;
        return actions;
    }

    private static JsonObject Numbering(string? resolution, string prefix, bool flexible = true)
    {
        var numbering = new JsonObject();
        if (!string.IsNullOrWhiteSpace(resolution))
            numbering["resolution_number"] = resolution.Trim();
        numbering["prefix"] = prefix;
        // Argo numbers every document from the resolution itself, so Dataico takes the number it is given.
        if (flexible)
            numbering["flexible"] = true;
        return numbering;
    }

    private static void Currency(JsonObject body, EInvoiceDocument document)
    {
        if (string.Equals(document.Currency, "COP", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(document.Currency))
            return;
        body["currency"] = document.Currency.ToUpperInvariant();
        if (document.TaxCurrencyRate is { } rate)
            body["currency_exchange_rate"] = rate;
    }

    private static void Notes(JsonObject body, EInvoiceDocument document, string? extra)
    {
        var notes = document.Notes.Select(n => n.Text.Trim()).Append(extra?.Trim()).Where(t => !string.IsNullOrEmpty(t)).Distinct().ToList();
        if (notes.Count > 0)
            body["notes"] = new JsonArray([.. notes.Select(n => (JsonNode)n!)]);
    }

    private static bool Contingency(Invoice? invoice) => invoice?.EInvoiceDetails?.ColombiaContingency == true;

    private static bool IsAbroad(Customer? customer, EInvoiceDocument? document)
    {
        var code = Countries.Find(customer?.Address.Country)?.Code ?? document?.Buyer.Address.CountryCode;
        return code is { Length: 2 } && code != "CO";
    }

    // The invoice-wide discount, as a share of each VAT group's lines, so it reaches DIAN inside the taxed amounts it lowers.
    private static Dictionary<(string, decimal?), decimal> DocumentDiscountRates(EInvoiceDocument document)
    {
        var shares = new Dictionary<(string, decimal?), decimal>();
        foreach (var group in document.AllowancesCharges.Where(a => !a.IsCharge).GroupBy(a => (a.VatCategory ?? EInvoiceVatCategories.Standard, a.VatRate)))
        {
            var net = document.Lines.Where(l => Group(l) == group.Key).Sum(l => l.NetAmount);
            if (net > 0)
                shares[group.Key] = Math.Min(1m, group.Sum(a => a.Amount) / net);
        }
        return shares;
    }

    private static (string, decimal?) Group(EInvoiceLine line) => (line.VatCategory, line.VatRate);

    // A fee or shipping charged on the whole invoice goes as a line of its own, taxed like the lines it was split over.
    private static void AddDocumentCharges(EInvoiceDocument document, JsonArray items, bool hyphens)
    {
        var n = 0;
        foreach (var charge in document.AllowancesCharges.Where(a => a.IsCharge && a.Amount > 0))
        {
            var item = new JsonObject
            {
                ["sku"] = "CARGO-" + (++n).ToString(CultureInfo.InvariantCulture),
                ["description"] = charge.ReasonCode == "FC" ? "Envío" : Trimmed(charge.Reason) ?? "Cargo",
                ["quantity"] = 1,
                ["price"] = charge.Amount,
            };
            var line = new EInvoiceLine { VatCategory = charge.VatCategory ?? EInvoiceVatCategories.Standard, VatRate = charge.VatRate, TaxCodeId = charge.TaxCodeId };
            if (Tax(line) is { } tax)
                item["taxes"] = new JsonArray(new JsonObject { [hyphens ? "tax-category" : "tax_category"] = tax.Category, [hyphens ? "tax-rate" : "tax_rate"] = tax.Rate });
            items.Add(item);
        }
    }

    // UN/ECE's "one", which EN 16931 writes C62, is DIAN's 94.
    private static string? UnitCode(string? code) => code switch
    {
        null or "" => null,
        "C62" or "H87" or "EA" or "NIU" => "94",
        _ => code
    };

    private static string? Trimmed(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static string? Clean(string? id) => id == null ? null : new string(id.Where(char.IsAsciiLetterOrDigit).ToArray()).ToUpperInvariant();

    private static string SafeFileName(string number)
    {
        var safe = new string(number.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' ? c : '_').ToArray()).Trim('_');
        return safe.Length == 0 ? "documento" : safe;
    }
}
