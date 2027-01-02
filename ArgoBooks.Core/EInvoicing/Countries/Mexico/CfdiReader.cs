using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Syntax;

namespace ArgoBooks.Core.EInvoicing.Mexican;

/// <summary>
/// Reads a supplier's stamped CFDI 4.0 or 3.3 XML file into the shared model, so it can become an expense.
/// Only a CFDI de ingreso or egreso is read as a document; a CFDI de pago, nómina or traslado is no bill, and <see cref="Facts"/> gives its details instead.
/// </summary>
public sealed partial class CfdiReader : IEInvoiceReader
{
    public const string Namespace40 = "http://www.sat.gob.mx/cfd/4";
    public const string Namespace33 = "http://www.sat.gob.mx/cfd/3";
    private const string StampNamespace = "http://www.sat.gob.mx/TimbreFiscalDigital";
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public EInvoiceSourceFormat Format => EInvoiceSourceFormat.Cfdi;

    public bool CanRead(byte[] content, string? fileName) => Facts(content) is { IsBill: true };

    public EInvoiceDocument Read(byte[] content)
    {
        var facts = Parse(Clean(content)) ?? throw new InvalidDataException("The file is not a CFDI 4.0 or 3.3.");
        if (!facts.IsBill)
            throw new InvalidDataException("Only a CFDI de ingreso or egreso is a bill.");
        return Document(facts, content);
    }

    /// <summary>The CFDI's own details, or null when the file is not a CFDI 4.0 or 3.3.</summary>
    public static CfdiFacts? Facts(byte[]? content)
    {
        if (content is not { Length: > 0 })
            return null;
        var xml = Clean(content);
        if (!IsComprobante(xml))
            return null;
        try
        {
            return Parse(xml);
        }
        catch (Exception e) when (e is XmlException or FormatException or InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>The CFDI in the shared model: IEPS joins each line's cost, IVA is the VAT, and withheld taxes come off what is payable.</summary>
    public static EInvoiceDocument Document(CfdiFacts facts, byte[] content)
    {
        var currency = facts.Currency is "XXX" or "" ? "MXN" : facts.Currency;
        var foreign = currency != "MXN" && facts.ExchangeRate is > 0;
        var document = new EInvoiceDocument
        {
            Number = facts.Number,
            IssueDate = DateOnly.FromDateTime(facts.IssuedAt),
            IssueTime = TimeOnly.FromDateTime(facts.IssuedAt),
            TypeCode = facts.Type == CfdiTypes.Egreso ? EInvoiceTypeCodes.CreditNote
                : facts.Relations.Any(r => r.Relationship == DebitNoteRelation) ? EInvoiceTypeCodes.DebitNote
                : EInvoiceTypeCodes.Invoice,
            Currency = currency,
            TaxCurrency = foreign ? "MXN" : null,
            TaxCurrencyRate = foreign ? facts.ExchangeRate : null,
            Seller = new EInvoiceParty
            {
                Name = facts.IssuerName.Length > 0 ? facts.IssuerName : facts.IssuerRfc,
                VatId = facts.IssuerRfc,
                AdditionalLegalInfo = facts.IssuerRegimen is { } regimen
                    ? string.Join(" ", new[] { regimen, SatCatalogs.RegimenName(regimen) }.Where(p => p != null))
                    : null,
                Address = new EInvoiceAddress { PostCode = facts.PlaceOfIssue, CountryCode = "MX" }
            },
            Buyer = new EInvoiceParty
            {
                Name = facts.ReceiverName ?? facts.ReceiverRfc,
                VatId = facts.ReceiverRfc,
                Address = new EInvoiceAddress { PostCode = facts.ReceiverPostalCode, CountryCode = "MX" }
            },
            Source = new EInvoiceSource { Format = EInvoiceSourceFormat.Cfdi, Profile = ProfileOf(facts), Original = content }
        };
        document.DueDate = DueDate(facts);
        document.PaymentTerms = PaymentTerms(facts, document.DueDate != null);

        var preceding = facts.Type == CfdiTypes.Egreso
            ? facts.Relations
            : facts.Relations.Where(r => r.Relationship == DebitNoteRelation);
        foreach (var uuid in preceding.SelectMany(r => r.Uuids).Distinct(StringComparer.OrdinalIgnoreCase))
            document.PrecedingInvoices.Add(new EInvoicePrecedingInvoice { Number = uuid, SystemId = uuid });

        foreach (var (concept, index) in facts.Concepts.Select((c, i) => (c, i)))
            document.Lines.Add(Line(concept, index));

        foreach (var iva in facts.Transferred.Where(t => t.Tax == CfdiTax.Iva))
        {
            document.VatBreakdown.Add(new EInvoiceVatBreakdown
            {
                TaxableAmount = iva.Base,
                TaxAmount = iva.Amount,
                Category = CategoryOf(iva),
                Rate = RateOf(iva) ?? 0m
            });
        }
        var untaxed = document.Lines.Where(l => l.VatCategory == EInvoiceVatCategories.OutOfScope).ToList();
        if (untaxed.Count > 0)
        {
            document.VatBreakdown.Add(new EInvoiceVatBreakdown
            {
                TaxableAmount = Math.Round(untaxed.Sum(l => l.NetAmount), 2, MidpointRounding.AwayFromZero),
                Category = EInvoiceVatCategories.OutOfScope
            });
        }

        var totals = document.Totals;
        var ieps = facts.Transferred.Where(t => t.Tax == CfdiTax.Ieps).Sum(t => t.Amount);
        totals.LineNetTotal = facts.SubTotal - facts.Discount + ieps;
        totals.TaxExclusive = totals.LineNetTotal;
        totals.TaxTotal = facts.Transferred.Where(t => t.Tax == CfdiTax.Iva).Sum(t => t.Amount);
        totals.TaxInclusive = totals.TaxExclusive + totals.TaxTotal;
        // State and local taxes and any cent the supplier rounded differently land here, so the expense still adds up to the CFDI.
        totals.Rounding = facts.Total + facts.WithheldTotal - totals.TaxInclusive;
        totals.Payable = facts.Total;
        if (foreign)
            totals.TaxTotalInTaxCurrency = Math.Round(totals.TaxTotal * facts.ExchangeRate!.Value, 2, MidpointRounding.AwayFromZero);
        return document;
    }

    /// <summary>The VAT category of a line or a total from its IVA: none means the IVA doesn't apply.</summary>
    public static string CategoryOf(CfdiTax? iva) => iva switch
    {
        null => EInvoiceVatCategories.OutOfScope,
        { IsExempt: true } => EInvoiceVatCategories.Exempt,
        { Rate: null or 0m } => EInvoiceVatCategories.Zero,
        _ => EInvoiceVatCategories.Standard
    };

    /// <summary>The rate as a percentage, such as 16 for a TasaOCuota of 0.160000.</summary>
    public static decimal? RateOf(CfdiTax? tax) => tax switch
    {
        null => null,
        { IsExempt: true } => 0m,
        { Factor: CfdiTax.Cuota } => null,
        _ => Math.Round((tax.Rate ?? 0m) * 100m, 4)
    };

    /// <summary>CFDI 4.0 or CFDI 3.3.</summary>
    public static string ProfileOf(CfdiFacts facts) => "CFDI " + facts.Version;

    // c_TipoRelacion 02: a debit note on the related CFDIs.
    private const string DebitNoteRelation = "02";

    private static EInvoiceLine Line(CfdiConcept concept, int index)
    {
        var iva = concept.Transferred.FirstOrDefault(t => t.Tax == CfdiTax.Iva);
        var ieps = concept.Transferred.Where(t => t.Tax == CfdiTax.Ieps && !t.IsExempt).Sum(t => t.Amount);
        var line = new EInvoiceLine
        {
            Id = (index + 1).ToString(Invariant),
            Name = concept.Description,
            Quantity = concept.Quantity,
            UnitCode = concept.UnitKey.Length > 0 ? concept.UnitKey : "C62",
            NetPrice = concept.UnitValue,
            NetAmount = concept.Amount - concept.Discount + ieps,
            SellerItemId = concept.ItemNumber,
            VatCategory = CategoryOf(iva),
            VatRate = RateOf(iva)
        };
        if (concept.ProductKey.Length > 0)
            line.Classifications.Add(new EInvoiceId(concept.ProductKey, "SAT"));
        if (concept.Discount != 0)
            line.AllowancesCharges.Add(new EInvoiceAllowanceCharge { Amount = concept.Discount, Reason = "Descuento" });
        if (ieps != 0)
            line.AllowancesCharges.Add(new EInvoiceAllowanceCharge { IsCharge = true, Amount = ieps, Reason = "IEPS" });
        return line;
    }

    // CondicionesDePago is free text; a count of days such as "Crédito 15 días" is the one form that gives a due date.
    private static DateOnly? DueDate(CfdiFacts facts) =>
        facts.PaymentConditions is { } conditions && DaysPattern().Match(conditions) is { Success: true } match
            ? DateOnly.FromDateTime(facts.IssuedAt).AddDays(int.Parse(match.Groups[1].Value, Invariant))
            : null;

    private static string? PaymentTerms(CfdiFacts facts, bool hasDueDate)
    {
        var parts = new List<string>();
        if (facts.PaymentMethod != null)
            parts.Add(facts.PaymentMethod);
        if (facts.PaymentForm != null)
            parts.Add($"{FormName(facts.PaymentForm)} ({facts.PaymentForm})".TrimStart());
        if (!hasDueDate && facts.PaymentConditions != null)
            parts.Add(facts.PaymentConditions);
        return parts.Count == 0 ? null : string.Join(", ", parts);
    }

    // The short names people use for the common forms; any other shows the SAT's name.
    private static string FormName(string code) => code switch
    {
        "01" => "efectivo",
        "02" => "cheque",
        "03" => "transferencia",
        _ => SatCatalogs.PaymentFormName(code) is { Length: > 0 } name ? char.ToLowerInvariant(name[0]) + name[1..] : string.Empty
    };

    [GeneratedRegex(@"(\d{1,3})\s*d[ií]as?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DaysPattern();

    private static bool IsComprobante(byte[] xml) =>
        EInvoiceXml.RootName(xml) is { LocalName: "Comprobante" } root && root.NamespaceName is Namespace40 or Namespace33;

    private static CfdiFacts? Parse(byte[] xml)
    {
        var root = EInvoiceXml.Load(xml).Root;
        var version = root.AttributeValue("Version");
        if (root == null || version is not ("4.0" or "3.3"))
            return null;

        var issuer = Child(root, "Emisor");
        var receiver = Child(root, "Receptor");
        var complements = Children(root, "Complemento").SelectMany(c => c.Elements()).ToList();
        var stamp = complements.FirstOrDefault(e => e.Name == XName.Get("TimbreFiscalDigital", StampNamespace));
        var uuid = stamp.AttributeValue("UUID")?.ToUpperInvariant();
        var series = root.AttributeValue("Serie");
        var folio = root.AttributeValue("Folio");
        var seal = root.AttributeValue("Sello");
        var concepts = Children(Child(root, "Conceptos"), "Concepto").Select(Concept).ToList();
        var taxes = Child(root, "Impuestos");
        var local = complements.FirstOrDefault(e => e.Name.LocalName == "ImpuestosLocales");
        var payments = complements.FirstOrDefault(e => e.Name.LocalName == "Pagos");

        return new CfdiFacts
        {
            Version = version,
            Type = root.AttributeValue("TipoDeComprobante") ?? CfdiTypes.Ingreso,
            Series = series,
            Folio = folio,
            Number = (series, folio) switch
            {
                ({ } s, { } f) => $"{s}-{f}",
                (null, { } f) => f,
                ({ } s, null) => s,
                _ => uuid ?? string.Empty
            },
            IssuedAt = Time(root.AttributeValue("Fecha")) ?? default,
            Uuid = uuid,
            StampedAt = Time(stamp.AttributeValue("FechaTimbrado")),
            SealTail = seal is { Length: >= 8 } ? seal[^8..] : seal,
            IssuerRfc = issuer.AttributeValue("Rfc")?.ToUpperInvariant() ?? string.Empty,
            IssuerName = issuer.AttributeValue("Nombre") ?? string.Empty,
            IssuerRegimen = issuer.AttributeValue("RegimenFiscal"),
            ReceiverRfc = receiver.AttributeValue("Rfc")?.ToUpperInvariant() ?? string.Empty,
            ReceiverName = receiver.AttributeValue("Nombre"),
            ReceiverPostalCode = receiver.AttributeValue("DomicilioFiscalReceptor"),
            ReceiverRegimen = receiver.AttributeValue("RegimenFiscalReceptor"),
            ReceiverUse = receiver.AttributeValue("UsoCFDI"),
            Currency = root.AttributeValue("Moneda")?.ToUpperInvariant() ?? "MXN",
            ExchangeRate = EInvoiceXml.ParseDecimal(root.AttributeValue("TipoCambio")),
            PaymentMethod = root.AttributeValue("MetodoPago"),
            PaymentForm = root.AttributeValue("FormaPago"),
            PaymentConditions = root.AttributeValue("CondicionesDePago"),
            PlaceOfIssue = root.AttributeValue("LugarExpedicion"),
            SubTotal = Number(root, "SubTotal"),
            Discount = Number(root, "Descuento"),
            Total = Number(root, "Total"),
            Concepts = concepts,
            Transferred = Transferred(concepts, Children(Child(taxes, "Traslados"), "Traslado")),
            Withheld = Withheld(concepts, Children(Child(taxes, "Retenciones"), "Retencion")),
            LocalTransferred = Number(local, "TotaldeTraslados"),
            LocalWithheld = Number(local, "TotaldeRetenciones"),
            Relations = Children(root, "CfdiRelacionados")
                .Select(r => new CfdiRelation(r.AttributeValue("TipoRelacion") ?? string.Empty,
                    Children(r, "CfdiRelacionado").Select(u => u.AttributeValue("UUID")?.ToUpperInvariant()).OfType<string>().ToList()))
                .Where(r => r.Uuids.Count > 0)
                .ToList(),
            PaymentsTotal = payments == null ? null : PaymentsTotal(payments),
            PaymentsCurrency = payments == null ? null : Child(payments, "Totales") != null ? "MXN" : Children(payments, "Pago").Select(p => p.AttributeValue("MonedaP")).FirstOrDefault()
        };
    }

    private static CfdiConcept Concept(XElement concept)
    {
        var taxes = Child(concept, "Impuestos");
        return new CfdiConcept
        {
            ProductKey = concept.AttributeValue("ClaveProdServ") ?? string.Empty,
            ItemNumber = concept.AttributeValue("NoIdentificacion"),
            Quantity = Number(concept, "Cantidad"),
            UnitKey = concept.AttributeValue("ClaveUnidad") ?? string.Empty,
            Description = concept.AttributeValue("Descripcion") ?? string.Empty,
            UnitValue = Number(concept, "ValorUnitario"),
            Amount = Number(concept, "Importe"),
            Discount = Number(concept, "Descuento"),
            TaxObject = concept.AttributeValue("ObjetoImp"),
            Transferred = Children(Child(taxes, "Traslados"), "Traslado").Select(Tax).ToList(),
            Withheld = Children(Child(taxes, "Retenciones"), "Retencion").Select(Tax).ToList()
        };
    }

    private static CfdiTax Tax(XElement tax) => new(
        tax.AttributeValue("Impuesto") ?? string.Empty,
        tax.AttributeValue("TipoFactor") ?? CfdiTax.Tasa,
        EInvoiceXml.ParseDecimal(tax.AttributeValue("TasaOCuota")),
        Number(tax, "Base"),
        Number(tax, "Importe"));

    // The document's totals are rounded to the currency, so they win over the concepts' sums; CFDI 3.3 gives no base or exempt rows there, so the concepts fill those in.
    private static List<CfdiTax> Transferred(IEnumerable<CfdiConcept> concepts, IEnumerable<XElement> totals)
    {
        var rows = concepts.SelectMany(c => c.Transferred)
            .GroupBy(t => (t.Tax, t.Factor, Rate: t.Rate is { } r ? Math.Round(r, 6) : (decimal?)null))
            .Select(g => new CfdiTax(g.Key.Tax, g.Key.Factor, g.Key.Rate,
                g.Key.Factor == CfdiTax.Cuota ? g.Sum(t => t.Base) : Round(g.Sum(t => t.Base)), Round(g.Sum(t => t.Amount))))
            .ToList();
        foreach (var total in totals)
        {
            var tax = Tax(total);
            var key = tax.Rate is { } rate ? Math.Round(rate, 6) : (decimal?)null;
            var at = rows.FindIndex(r => r.Tax == tax.Tax && r.Factor == tax.Factor && r.Rate == key);
            if (at < 0)
            {
                rows.Add(tax);
                continue;
            }
            rows[at] = rows[at] with
            {
                Base = total.Attribute("Base") != null ? tax.Base : rows[at].Base,
                Amount = total.Attribute("Importe") != null ? tax.Amount : rows[at].Amount
            };
        }
        return rows;
    }

    private static List<CfdiTax> Withheld(IEnumerable<CfdiConcept> concepts, IEnumerable<XElement> totals)
    {
        var rows = concepts.SelectMany(c => c.Withheld)
            .GroupBy(t => t.Tax)
            .Select(g => new CfdiTax(g.Key, CfdiTax.Tasa, null, Round(g.Sum(t => t.Base)), Round(g.Sum(t => t.Amount))))
            .ToList();
        foreach (var total in totals)
        {
            var tax = Tax(total);
            var at = rows.FindIndex(r => r.Tax == tax.Tax);
            if (at < 0)
                rows.Add(tax with { Factor = CfdiTax.Tasa, Rate = null });
            else
                rows[at] = rows[at] with { Amount = tax.Amount };
        }
        return rows;
    }

    // Pagos 2.0 totals every payment in pesos; Pagos 1.0, which CFDI 3.3 carries, only lists each payment.
    private static decimal PaymentsTotal(XElement payments) =>
        Child(payments, "Totales") is { } totals
            ? Number(totals, "MontoTotalPagos")
            : Children(payments, "Pago").Sum(p => Number(p, "Monto"));

    /// <summary>The bytes from the first XML character on: some systems write a byte order mark twice or a blank line before the declaration, which XML readers refuse.</summary>
    internal static byte[] Clean(byte[] content)
    {
        var start = 0;
        while (start < content.Length)
        {
            if (content.Length - start >= 3 && content[start] == 0xEF && content[start + 1] == 0xBB && content[start + 2] == 0xBF)
                start += 3;
            else if (content[start] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
                start++;
            else
                break;
        }
        return start == 0 ? content : content[start..];
    }

    private static DateTime? Time(string? text) =>
        DateTime.TryParseExact(text, "yyyy-MM-dd'T'HH:mm:ss", Invariant, DateTimeStyles.None, out var time) ? time
        : DateTime.TryParse(text, Invariant, DateTimeStyles.None, out time) ? time
        : null;

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private static decimal Number(XElement? element, string attribute) => EInvoiceXml.ParseDecimal(element.AttributeValue(attribute)) ?? 0m;

    // Elements are matched by their local name, so any prefix works, and only direct children are read, so nothing in an Addenda ever is.
    private static XElement? Child(XElement? parent, string name) => parent?.Elements().FirstOrDefault(e => e.Name.LocalName == name);

    private static IEnumerable<XElement> Children(XElement? parent, string name) => parent?.Elements().Where(e => e.Name.LocalName == name) ?? [];
}
