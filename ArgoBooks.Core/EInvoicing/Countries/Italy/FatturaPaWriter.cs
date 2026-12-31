using System.Text.RegularExpressions;
using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Syntax;
using static ArgoBooks.Core.EInvoicing.Syntax.EInvoiceXml;

namespace ArgoBooks.Core.EInvoicing.Italian;

/// <summary>Writes a FatturaPA FPR12 file (schema 1.2.4) from the shared model with Italy's data filled in.</summary>
public static partial class FatturaPaWriter
{
    public static readonly XNamespace Ns = "http://ivaservizi.agenziaentrate.gov.it/docs/xsd/fatture/v1.2";
    private static readonly XNamespace Ds = "http://www.w3.org/2000/09/xmldsig#";

    public static byte[] Write(EInvoiceDocument document) => Save(Build(document));

    public static XDocument Build(EInvoiceDocument document)
    {
        var italy = document.Country.Italy ?? new EInvoiceItalyData();
        var rows = FatturaPaAmounts.Rows(document);
        var summary = FatturaPaAmounts.Summary(document, rows);
        var total = FatturaPaAmounts.Total(summary);

        var root = new XElement(Ns + "FatturaElettronica",
            new XAttribute("versione", "FPR12"),
            new XAttribute(XNamespace.Xmlns + "p", Ns),
            new XAttribute(XNamespace.Xmlns + "ds", Ds),
            Header(document, italy),
            new XElement("FatturaElettronicaBody",
                General(document, italy, total),
                new XElement("DatiBeniServizi",
                    rows.Select(Row),
                    summary.Select(Summary)),
                Payment(document, total)));
        return new XDocument(new XDeclaration("1.0", "UTF-8", null), root);
    }

    private static XElement Header(EInvoiceDocument document, EInvoiceItalyData italy)
    {
        var codice = string.IsNullOrWhiteSpace(italy.CodiceDestinatario) ? "0000000" : italy.CodiceDestinatario.Trim().ToUpperInvariant();
        var transmitter = SelfBilled(italy) ? SplitVat(document.Buyer.VatId, "IT") : SplitVat(document.Seller.VatId, document.Seller.Address.CountryCode);
        return new XElement("FatturaElettronicaHeader",
            new XElement("DatiTrasmissione",
                new XElement("IdTrasmittente",
                    new XElement("IdPaese", transmitter.Country),
                    new XElement("IdCodice", transmitter.Code)),
                new XElement("ProgressivoInvio", FatturaPaText.Basic(italy.FileProgressive, 10) ?? "00001"),
                new XElement("FormatoTrasmissione", "FPR12"),
                new XElement("CodiceDestinatario", codice),
                codice == "0000000" ? Text("PECDestinatario", FatturaPaText.Latin(italy.PecDestinatario, 256)) : null),
            new XElement("CedentePrestatore",
                new XElement("DatiAnagrafici",
                    Fiscal(document.Seller.VatId, document.Seller.Address.CountryCode),
                    Text("CodiceFiscale", CodiceFiscale(document.Seller.TaxRegistrationId)),
                    Anagrafica(document.Seller.Name),
                    new XElement("RegimeFiscale", SelfBilled(italy) ? "RF18" : italy.RegimeFiscale)),
                Address("Sede", document.Seller.Address),
                Contacts(document.Seller.Contact)),
            new XElement("CessionarioCommittente",
                new XElement("DatiAnagrafici",
                    Fiscal(document.Buyer.VatId, document.Buyer.Address.CountryCode),
                    Text("CodiceFiscale", CodiceFiscale(italy.BuyerCodiceFiscale)),
                    Anagrafica(document.Buyer.Name)),
                Address("Sede", document.Buyer.Address)));
    }

    private static XElement General(EInvoiceDocument document, EInvoiceItalyData italy, decimal total)
    {
        var causale = document.Notes.Select(n => n.Text).Prepend(document.CorrectionReason)
            .Where(t => !string.IsNullOrWhiteSpace(t)).Distinct()
            .SelectMany(t => FatturaPaText.Pieces(t, 200)).Take(20);
        var withholding = italy.Withholding;
        var fund = italy.PensionFund;

        return new XElement("DatiGenerali",
            new XElement("DatiGeneraliDocumento",
                new XElement("TipoDocumento", italy.DocumentType),
                new XElement("Divisa", document.Currency),
                new XElement("Data", Date(document.IssueDate)),
                new XElement("Numero", FatturaPaText.Basic(document.Number, 20)),
                withholding == null ? null : new XElement("DatiRitenuta",
                    new XElement("TipoRitenuta", withholding.Type),
                    new XElement("ImportoRitenuta", Amount(withholding.Amount)),
                    new XElement("AliquotaRitenuta", Rate(withholding.Rate)),
                    new XElement("CausalePagamento", withholding.PaymentReason)),
                italy.StampDuty is { } stamp ? new XElement("DatiBollo",
                    new XElement("BolloVirtuale", "SI"),
                    new XElement("ImportoBollo", Amount(stamp))) : null,
                fund == null ? null : new XElement("DatiCassaPrevidenziale",
                    new XElement("TipoCassa", fund.Type),
                    new XElement("AlCassa", Rate(fund.Rate)),
                    new XElement("ImportoContributoCassa", Amount(fund.Amount)),
                    new XElement("ImponibileCassa", Amount(fund.Base)),
                    new XElement("AliquotaIVA", Rate(fund.VatRate)),
                    withholding != null && fund.Type == "TC22" ? new XElement("Ritenuta", "SI") : null,
                    fund.VatRate == 0 ? Text("Natura", fund.Natura) : null),
                new XElement("ImportoTotaleDocumento", Amount(total)),
                causale.Select(c => new XElement("Causale", c))),
            Reference("DatiOrdineAcquisto", document.OrderReference),
            Reference("DatiContratto", document.ContractReference),
            document.PrecedingInvoices.Select(p => new XElement("DatiFattureCollegate",
                new XElement("IdDocumento", FatturaPaText.Basic(p.Number, 20) ?? "-"),
                p.IssueDate is { } date ? new XElement("Data", Date(date)) : null)));
    }

    private static XElement Row(FatturaPaRow row) =>
        new("DettaglioLinee",
            new XElement("NumeroLinea", row.Number),
            Text("TipoCessionePrestazione", row.Kind),
            row.SellerItemId == null ? null : new XElement("CodiceArticolo",
                new XElement("CodiceTipo", "Codice Art. fornitore"),
                new XElement("CodiceValore", row.SellerItemId)),
            new XElement("Descrizione", row.Description),
            row.Quantity is { } quantity ? new XElement("Quantita", Decimals(quantity)) : null,
            Text("UnitaMisura", row.Unit),
            row.Start is { } start ? new XElement("DataInizioPeriodo", Date(start)) : null,
            row.End is { } end ? new XElement("DataFinePeriodo", Date(end)) : null,
            new XElement("PrezzoUnitario", Decimals(row.UnitPrice)),
            new XElement("PrezzoTotale", Amount(row.Total)),
            new XElement("AliquotaIVA", Rate(row.Rate)),
            row.Withheld ? new XElement("Ritenuta", "SI") : null,
            Text("Natura", row.Natura));

    private static XElement Summary(FatturaPaSummaryRow row) =>
        new("DatiRiepilogo",
            new XElement("AliquotaIVA", Rate(row.Rate)),
            Text("Natura", row.Natura),
            new XElement("ImponibileImporto", Amount(row.Taxable)),
            new XElement("Imposta", Amount(row.Tax)),
            row.Natura == null ? new XElement("EsigibilitaIVA", "I") : null,
            Text("RiferimentoNormativo", row.Reference));

    private static XElement? Payment(EInvoiceDocument document, decimal total)
    {
        var instruction = document.PaymentInstructions.FirstOrDefault();
        if (instruction == null && document.DueDate == null)
            return null;

        var transfer = instruction?.CreditTransfers.FirstOrDefault();
        var iban = transfer?.AccountId.Replace(" ", "").ToUpperInvariant();
        var bic = transfer?.ProviderId?.Replace(" ", "").ToUpperInvariant();
        return new XElement("DatiPagamento",
            new XElement("CondizioniPagamento", "TP02"),
            new XElement("DettaglioPagamento",
                new XElement("ModalitaPagamento", PaymentMeans(instruction?.MeansCode)),
                document.DueDate is { } due ? new XElement("DataScadenzaPagamento", Date(due)) : null,
                new XElement("ImportoPagamento", Amount(FatturaPaAmounts.Payable(document, total))),
                iban != null && IbanPattern().IsMatch(iban) ? new XElement("IBAN", iban) : null,
                bic != null && BicPattern().IsMatch(bic) ? new XElement("BIC", bic) : null));
    }

    /// <summary>The ModalitaPagamento for a UNTDID 4461 payment means code.</summary>
    public static string PaymentMeans(string? code) => code?.Trim() switch
    {
        "10" => "MP01",
        "20" => "MP02",
        "48" or "54" or "55" => "MP08",
        "49" or "59" => "MP19",
        "97" => "MP22",
        _ => "MP05"
    };

    private static XElement? Fiscal(string? vatId, string countryCode)
    {
        if (string.IsNullOrWhiteSpace(vatId))
            return null;

        var (country, code) = SplitVat(vatId, countryCode);
        return new XElement("IdFiscaleIVA", new XElement("IdPaese", country), new XElement("IdCodice", code));
    }

    /// <summary>A VAT number's country prefix and the rest, the prefix taken from the address when the number has none.</summary>
    public static (string Country, string Code) SplitVat(string? vatId, string fallbackCountry)
    {
        var clean = (vatId ?? string.Empty).Replace(" ", "").Replace(".", "").Replace("-", "").ToUpperInvariant();
        var country = clean.Length > 2 && char.IsLetter(clean[0]) && char.IsLetter(clean[1]) ? clean[..2] : null;
        var code = country == null ? clean : clean[2..];
        if (country == "EL")
            country = "GR";
        var fallback = string.IsNullOrWhiteSpace(fallbackCountry) ? "IT" : fallbackCountry.Trim().ToUpperInvariant();
        return (country ?? fallback, FatturaPaText.Basic(code, 28) ?? "0");
    }

    private static string? CodiceFiscale(string? value)
    {
        var clean = value?.Replace(" ", "").ToUpperInvariant();
        return clean != null && CodiceFiscalePattern().IsMatch(clean) ? clean : null;
    }

    private static XElement Anagrafica(string name) =>
        new("Anagrafica", new XElement("Denominazione", FatturaPaText.Latin(name, 80) ?? "-"));

    private static XElement Address(string name, EInvoiceAddress address)
    {
        var country = string.IsNullOrWhiteSpace(address.CountryCode) ? "IT" : address.CountryCode.Trim().ToUpperInvariant();
        var street = string.Join(", ", new[] { address.Line1, address.Line2 }.Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l!.Trim()));
        return new XElement(name,
            new XElement("Indirizzo", FatturaPaText.Latin(street, 60) ?? "-"),
            new XElement("CAP", PostCode(address.PostCode, country)),
            new XElement("Comune", FatturaPaText.Latin(address.City, 60) ?? "-"),
            country == "IT" ? Text("Provincia", Province(address.Subdivision)) : null,
            new XElement("Nazione", country));
    }

    /// <summary>The 5-digit CAP; addresses abroad carry 00000, as the AdE guide says.</summary>
    public static string PostCode(string? postCode, string country)
    {
        var digits = new string((postCode ?? string.Empty).Where(char.IsDigit).ToArray());
        return country == "IT" && digits.Length == 5 ? digits : country == "IT" ? digits.PadLeft(5, '0')[^5..] : "00000";
    }

    /// <summary>The two-letter provincia from an ISO 3166-2 code such as IT-RM, or from the letters alone.</summary>
    public static string? Province(string? subdivision)
    {
        if (string.IsNullOrWhiteSpace(subdivision))
            return null;
        var value = subdivision.Trim().ToUpperInvariant();
        if (value.StartsWith("IT-", StringComparison.Ordinal))
            value = value[3..];
        return value.Length == 2 && value.All(char.IsAsciiLetterUpper) ? value : null;
    }

    private static XElement? Contacts(EInvoiceContact? contact)
    {
        var phone = new string((contact?.Phone ?? string.Empty).Where(c => char.IsDigit(c) || c == '+').ToArray());
        var email = contact?.Email?.Trim();
        var phoneOk = phone.Length is >= 5 and <= 12;
        var emailOk = email is { Length: >= 7 and <= 256 } && email.Contains('@') && email.All(c => c < '\u0080');
        return phoneOk || emailOk
            ? new XElement("Contatti", phoneOk ? new XElement("Telefono", phone) : null, emailOk ? new XElement("Email", email) : null)
            : null;
    }

    private static XElement? Reference(string name, string? id) =>
        FatturaPaText.Latin(id, 20) is { } value ? new XElement(name, new XElement("IdDocumento", value)) : null;

    private static bool SelfBilled(EInvoiceItalyData italy) => italy.DocumentType is "TD17" or "TD18" or "TD19";

    private static string Rate(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    // Quantities and unit prices take two to eight decimals.
    private static string Decimals(decimal value) =>
        Math.Round(value, 8, MidpointRounding.AwayFromZero).ToString("0.00######", System.Globalization.CultureInfo.InvariantCulture);

    [GeneratedRegex("^[a-zA-Z]{2}[0-9]{2}[a-zA-Z0-9]{11,30}$")]
    private static partial Regex IbanPattern();

    [GeneratedRegex("^[A-Z]{6}[A-Z2-9][A-NP-Z0-9]([A-Z0-9]{3})?$")]
    private static partial Regex BicPattern();

    [GeneratedRegex("^[A-Z0-9]{11,16}$")]
    private static partial Regex CodiceFiscalePattern();
}
