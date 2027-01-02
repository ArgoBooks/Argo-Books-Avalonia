using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing.Records;

namespace ArgoBooks.Core.EInvoicing.Mexican;

/// <summary>The SAT's stamp on a CFDI and the particulars its printed copy repeats, read from the stamped XML kept in the record's "CFDI" receipt.</summary>
public sealed partial class CfdiStamp
{
    /// <summary>The kind of the receipt that holds the stamped XML Facturapi returns.</summary>
    public const string ReceiptKind = "CFDI";

    /// <summary>The SAT's Verifica CFDI page, which Anexo 20 rubro I.D puts at the start of the QR code.</summary>
    public const string VerificationPage = "https://verificacfdi.facturaelectronica.sat.gob.mx/default.aspx";

    private static readonly XNamespace Tfd = "http://www.sat.gob.mx/TimbreFiscalDigital";

    private CfdiStamp()
    {
    }

    /// <summary>The TimbreFiscalDigital version, 1.1 (Anexo 20 rubro III.B).</summary>
    public string Version { get; private init; } = string.Empty;

    /// <summary>The folio fiscal.</summary>
    public string Uuid { get; private init; } = string.Empty;

    /// <summary>FechaTimbrado as the XML gives it, in the time of Mexico's central zone.</summary>
    public string StampedAt { get; private init; } = string.Empty;

    /// <summary>The RFC of the provider that stamped it (RfcProvCertif).</summary>
    public string ProviderRfc { get; private init; } = string.Empty;

    /// <summary>The optional Leyenda the SAT gives users of the CFDI.</summary>
    public string? Legend { get; private init; }

    /// <summary>SelloCFD: the issuer's digital seal of the CFDI that was stamped.</summary>
    public string CfdSeal { get; private init; } = string.Empty;

    public string SatCertificateNumber { get; private init; } = string.Empty;

    /// <summary>SelloSAT: the SAT's digital seal of the stamp.</summary>
    public string SatSeal { get; private init; } = string.Empty;

    /// <summary>NoCertificado: the serial number of the issuer's CSD.</summary>
    public string? IssuerCertificateNumber { get; private init; }

    /// <summary>Fecha: when the CFDI was issued, as the XML gives it.</summary>
    public string? IssuedAt { get; private init; }

    /// <summary>The Comprobante's own Sello, the same seal SelloCFD repeats.</summary>
    public string? Seal { get; private init; }

    /// <summary>TipoDeComprobante: I for an ingreso, E for an egreso, P for a payment.</summary>
    public string? Type { get; private init; }

    public string? Total { get; private init; }
    public string? Currency { get; private init; }
    public string? ExchangeRate { get; private init; }
    public string? PaymentForm { get; private init; }
    public string? PaymentMethod { get; private init; }

    /// <summary>LugarExpedicion: the postal code it was issued from.</summary>
    public string? PlaceOfIssue { get; private init; }

    public string? IssuerRfc { get; private init; }
    public string? IssuerRegimen { get; private init; }
    public string? ReceiverRfc { get; private init; }
    public string? ReceiverRegimen { get; private init; }
    public string? ReceiverPostalCode { get; private init; }
    public string? Use { get; private init; }

    /// <summary>The CFDIs this one relates to, such as the invoice a credit note corrects.</summary>
    public IReadOnlyList<CfdiRelation> Relations { get; private init; } = [];

    /// <summary>The stamp time, or null when the XML holds no valid one.</summary>
    public DateTime? StampedOn =>
        DateTime.TryParseExact(StampedAt, "yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at : null;

    /// <summary>The cadena original del complemento de certificación digital del SAT, formed by Anexo 20 rubro III.B.b.</summary>
    public string OriginalString
    {
        get
        {
            var data = new List<string> { Version, Uuid, StampedAt, ProviderRfc };
            // An optional field the stamp leaves out takes no place and no separator in the string.
            if (!string.IsNullOrWhiteSpace(Legend))
                data.Add(Legend);
            data.Add(CfdSeal);
            data.Add(SatCertificateNumber);
            return "||" + string.Join("|", data.Select(Collapse)) + "||";
        }
    }

    /// <summary>The address the printed copy's QR code holds, formed by Anexo 20 rubro I.D.</summary>
    public string VerificationUrl
    {
        get
        {
            var seal = Seal ?? CfdSeal;
            var last8 = seal.Length > 8 ? seal[^8..] : seal;
            return $"{VerificationPage}?id={Uuid}&re={Escape(IssuerRfc)}&rr={Escape(ReceiverRfc)}&tt={QrTotal(Total)}&fe={last8}";
        }
    }

    /// <summary>The total as the QR code writes it: up to six decimals with the zeros that carry no value left off.</summary>
    // Anexo 20 gives &tt= a seven character minimum, which is "&tt=0.0", so one decimal always stays.
    public static string QrTotal(string? total) =>
        decimal.TryParse(total, NumberStyles.Number, CultureInfo.InvariantCulture, out var value)
            ? Math.Round(value, 6, MidpointRounding.AwayFromZero).ToString("0.0#####", CultureInfo.InvariantCulture)
            : total?.Trim() ?? string.Empty;

    /// <summary>The receipt that holds the record's stamped XML, or null before stamping.</summary>
    public static EInvoiceReceipt? Receipt(EInvoiceRecord? record) =>
        record?.Receipts.LastOrDefault(r => r.Kind == ReceiptKind && r.Content.Length > 0);

    /// <summary>The record's stamp, or null when it has no stamped XML yet.</summary>
    public static CfdiStamp? Of(EInvoiceRecord? record) => Receipt(record) is { } receipt ? Read(receipt.Content) : null;

    /// <summary>The name the stamped XML is saved under: the receipt's own, or the folio fiscal.</summary>
    public static string FileNameOf(EInvoiceRecord record, EInvoiceReceipt receipt) =>
        string.IsNullOrWhiteSpace(receipt.FileName) ? (record.Ids.Uuid ?? "CFDI") + ".xml" : receipt.FileName;

    /// <summary>Reads a stamped CFDI, or returns null for anything that isn't a CFDI with a complete TimbreFiscalDigital.</summary>
    public static CfdiStamp? Read(byte[] xml)
    {
        XDocument document;
        try
        {
            using var stream = new MemoryStream(xml);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            document = XDocument.Load(reader);
        }
        catch (XmlException)
        {
            return null;
        }

        var root = document.Root;
        if (root?.Name.LocalName != "Comprobante" || root.Descendants(Tfd + "TimbreFiscalDigital").FirstOrDefault() is not { } tfd)
            return null;

        string? Of(XElement? element, string name) => element?.Attribute(name)?.Value;
        var stampFields = new[] { "UUID", "FechaTimbrado", "RfcProvCertif", "SelloCFD", "NoCertificadoSAT", "SelloSAT" };
        if (stampFields.Any(name => string.IsNullOrWhiteSpace(Of(tfd, name))))
            return null;

        var cfdi = root.Name.Namespace;
        var issuer = root.Element(cfdi + "Emisor");
        var receiver = root.Element(cfdi + "Receptor");
        return new CfdiStamp
        {
            Version = Of(tfd, "Version") ?? "1.1",
            Uuid = Of(tfd, "UUID")!,
            StampedAt = Of(tfd, "FechaTimbrado")!,
            ProviderRfc = Of(tfd, "RfcProvCertif")!,
            Legend = Of(tfd, "Leyenda"),
            CfdSeal = Of(tfd, "SelloCFD")!,
            SatCertificateNumber = Of(tfd, "NoCertificadoSAT")!,
            SatSeal = Of(tfd, "SelloSAT")!,
            IssuerCertificateNumber = Of(root, "NoCertificado"),
            IssuedAt = Of(root, "Fecha"),
            Seal = Of(root, "Sello"),
            Type = Of(root, "TipoDeComprobante"),
            Total = Of(root, "Total"),
            Currency = Of(root, "Moneda"),
            ExchangeRate = Of(root, "TipoCambio"),
            PaymentForm = Of(root, "FormaPago"),
            PaymentMethod = Of(root, "MetodoPago"),
            PlaceOfIssue = Of(root, "LugarExpedicion"),
            IssuerRfc = Of(issuer, "Rfc"),
            IssuerRegimen = Of(issuer, "RegimenFiscal"),
            ReceiverRfc = Of(receiver, "Rfc"),
            ReceiverRegimen = Of(receiver, "RegimenFiscalReceptor"),
            ReceiverPostalCode = Of(receiver, "DomicilioFiscalReceptor"),
            Use = Of(receiver, "UsoCFDI"),
            Relations = root.Elements(cfdi + "CfdiRelacionados")
                .Select(group => new CfdiRelation(Of(group, "TipoRelacion") ?? string.Empty,
                    group.Elements(cfdi + "CfdiRelacionado").Select(r => Of(r, "UUID")).OfType<string>().ToList()))
                .Where(r => r.Uuids.Count > 0)
                .ToList()
        };
    }

    // Anexo 20's whitespace rule: tabs and line breaks become spaces, each value is trimmed, and any run of spaces becomes one.
    private static string Collapse(string value) => Spaces().Replace(value, " ").Trim();

    // An RFC may hold & or Ñ, which would otherwise break the address.
    private static string Escape(string? rfc) => Uri.EscapeDataString(rfc?.Trim() ?? string.Empty);

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
