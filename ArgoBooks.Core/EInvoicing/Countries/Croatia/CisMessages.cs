using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;

namespace ArgoBooks.Core.EInvoicing.Croatian;

/// <summary>The Tax Administration's CIS addresses, from the B2C specification v2.7 and the eRačun fiscalisation specification v1.17.</summary>
public static class CisEndpoints
{
    public static string Consumer(EInvoiceEnvironment environment) => environment == EInvoiceEnvironment.Production
        ? "https://cis.porezna-uprava.hr:8449/FiskalizacijaService"
        : "https://cistest.apis-it.hr:8449/FiskalizacijaServiceTest";

    /// <summary>The eFiskalizacija and eIzvještavanje services, which share one address.</summary>
    public static string ERacun(EInvoiceEnvironment environment) => environment == EInvoiceEnvironment.Production
        ? "https://cis.porezna-uprava.hr:8509/FiskalizacijaService"
        : "https://cistest.apis-it.hr:8509/FiskalizacijaServiceEprod";
}

/// <summary>The issuer's protection code (ZKI) and the verification QR code, per chapter 12 and section 7 of the B2C specification.</summary>
public static class CisZki
{
    /// <summary>The text that is signed: OIB, date and time, invoice number, premises, device and total, as the specification's pseudocode joins them.</summary>
    public static string Input(string oib, DateTime issuedAt, string number, string premises, string device, decimal total) =>
        oib + issuedAt.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture) + number + premises + device + CisAmounts.Text(total);

    /// <summary>The MD5 of the RSA-SHA256 signature of the input, written as 32 lower-case hex digits.</summary>
    public static string Compute(string input, RSA key) =>
        Convert.ToHexStringLower(MD5.HashData(key.SignData(Encoding.UTF8.GetBytes(input), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)));

    /// <summary>The porezna.gov.hr address the printed QR code holds: with the JIR once CIS gave one, with the ZKI until then.</summary>
    public static string QrUrl(string? jir, string zki, DateTime issuedAt, decimal total)
    {
        var cents = (long)Math.Round(total * 100m, MidpointRounding.AwayFromZero);
        var key = string.IsNullOrEmpty(jir) ? "zki=" + zki : "jir=" + jir;
        return $"https://porezna.gov.hr/rn?{key}&datv={issuedAt.ToString("yyyyMMdd_HHmm", CultureInfo.InvariantCulture)}&izn={cents.ToString(CultureInfo.InvariantCulture)}";
    }
}

internal static class CisAmounts
{
    public static string Text(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero).ToString("0.00", CultureInfo.InvariantCulture);
}

/// <summary>One error CIS sent back, with its code such as s006 or S008.</summary>
public sealed record CisError(string Code, string Message)
{
    /// <summary>A system error or an outage on the Tax Administration's side, which is tried again rather than shown as a rejection.</summary>
    public bool Transient => Code.Equals("s006", StringComparison.OrdinalIgnoreCase) || Code.Equals("S006", StringComparison.Ordinal);
}

/// <summary>What CIS answered: a JIR for a consumer invoice, or acceptance of a Fiskalizacija 2.0 message, or the errors.</summary>
public sealed class CisAnswer
{
    public string? Jir { get; init; }
    public bool Accepted { get; init; }
    public List<CisError> Errors { get; init; } = [];
    public string Raw { get; init; } = string.Empty;
}

/// <summary>Builds the B2C RacunZahtjev a consumer invoice is fiscalised with, from the B2C specification v2.7 schema (namespace f73).</summary>
public static class CisConsumerInvoice
{
    public static readonly XNamespace Ns = "http://www.apis-it.hr/fin/2012/types/f73";

    /// <summary>The Racun part, written once at issue so its date, time and ZKI never change when it is sent again.</summary>
    public static XElement Racun(EInvoiceDocument d, string oib, bool vatRegistered, DateTime issuedAt, string number, string premises, string device,
        string operatorOib, string paymentMethod, string zki, decimal sign)
    {
        var standard = d.VatBreakdown.Where(v => v.Category is EInvoiceVatCategories.Standard or "AA" && v.Rate > 0).ToList();
        var exempt = d.VatBreakdown.Where(v => v.Category is EInvoiceVatCategories.Exempt or EInvoiceVatCategories.Zero or EInvoiceVatCategories.Export
            or EInvoiceVatCategories.IntraCommunity).Sum(v => v.TaxableAmount);
        var outOfScope = d.VatBreakdown.Where(v => v.Category == EInvoiceVatCategories.OutOfScope).Sum(v => v.TaxableAmount);
        var total = sign * d.Totals.TaxInclusive;
        return new XElement(Ns + "Racun", new XAttribute(XNamespace.Xmlns + "tns", Ns),
            new XElement(Ns + "Oib", oib),
            new XElement(Ns + "USustPdv", vatRegistered ? "true" : "false"),
            new XElement(Ns + "DatVrijeme", Time(issuedAt)),
            new XElement(Ns + "OznSlijed", "N"),
            new XElement(Ns + "BrRac",
                new XElement(Ns + "BrOznRac", number),
                new XElement(Ns + "OznPosPr", premises),
                new XElement(Ns + "OznNapUr", device)),
            standard.Count == 0 ? null : new XElement(Ns + "Pdv", standard.Select(v => new XElement(Ns + "Porez",
                new XElement(Ns + "Stopa", CisAmounts.Text(v.Rate)),
                new XElement(Ns + "Osnovica", CisAmounts.Text(sign * v.TaxableAmount)),
                new XElement(Ns + "Iznos", CisAmounts.Text(sign * v.TaxAmount))))),
            exempt == 0 ? null : new XElement(Ns + "IznosOslobPdv", CisAmounts.Text(sign * exempt)),
            outOfScope == 0 ? null : new XElement(Ns + "IznosNePodlOpor", CisAmounts.Text(sign * outOfScope)),
            new XElement(Ns + "IznosUkupno", CisAmounts.Text(total)),
            new XElement(Ns + "NacinPlac", paymentMethod),
            new XElement(Ns + "OibOper", operatorOib),
            new XElement(Ns + "ZastKod", zki),
            new XElement(Ns + "NakDost", "false"));
    }

    /// <summary>The request around a stored Racun, with a new message id and NakDost set when it goes after the invoice was printed offline.</summary>
    public static string Request(XElement racun, Guid messageId, DateTime sentAt, bool late)
    {
        var copy = new XElement(racun);
        copy.Attributes().Where(a => a.IsNamespaceDeclaration).Remove();
        copy.Element(Ns + "NakDost")!.Value = late ? "true" : "false";
        var request = new XElement(Ns + "RacunZahtjev", new XAttribute(XNamespace.Xmlns + "tns", Ns), new XAttribute("Id", "RacunZahtjev"),
            new XElement(Ns + "Zaglavlje",
                new XElement(Ns + "IdPoruke", messageId.ToString()),
                new XElement(Ns + "DatumVrijeme", Time(sentAt))),
            copy);
        return request.ToString(SaveOptions.DisableFormatting);
    }

    public static string Time(DateTime value) => value.ToString("dd.MM.yyyy'T'HH:mm:ss", CultureInfo.InvariantCulture);

    public static CisAnswer ReadAnswer(string xml)
    {
        var document = XDocument.Parse(xml);
        var errors = document.Descendants(Ns + "Greska")
            .Select(e => new CisError((string?)e.Element(Ns + "SifraGreske") ?? string.Empty, (string?)e.Element(Ns + "PorukaGreske") ?? string.Empty))
            .ToList();
        var jir = (string?)document.Descendants(Ns + "Jir").FirstOrDefault();
        return new CisAnswer { Jir = string.IsNullOrWhiteSpace(jir) ? null : jir.Trim(), Accepted = errors.Count == 0 && jir != null, Errors = errors, Raw = xml };
    }
}

/// <summary>Fiskalizacija 2.0 messages: an eRačun issued (I) or received (U), and the payment and rejection reports, from specification v1.17 and its schemas.</summary>
public static class CisERacun
{
    public static readonly XNamespace Fisk = "http://www.porezna-uprava.gov.hr/fin/2024/types/eFiskalizacija";
    public static readonly XNamespace Report = "http://www.porezna-uprava.gov.hr/fin/2024/types/eIzvjestavanje";

    public static string SentTime(DateTime value) => value.ToString("yyyy-MM-dd'T'HH:mm:ss.ffff", CultureInfo.InvariantCulture);

    /// <summary>EvidentirajERacunZahtjev for one eRačun; outgoing is I, received is U.</summary>
    public static string Record(EInvoiceDocument d, bool outgoing, string operatorOib, DateTime sentAt, bool copy = false)
    {
        var x = Fisk;
        string Oib(EInvoiceParty p) => CroatianOib.Clean(p.VatId) ?? CroatianOib.Clean(p.TaxRegistrationId) ?? CroatianOib.Clean(p.LegalRegistrationId?.Value)
                                       ?? CroatianOib.Clean(p.ElectronicAddress?.Value) ?? p.VatId ?? string.Empty;
        var payment = d.PaymentInstructions.FirstOrDefault();
        var racun = new XElement(x + "ERacun",
            new XElement(x + "brojDokumenta", d.Number),
            new XElement(x + "datumIzdavanja", Date(d.IssueDate)),
            new XElement(x + "vrstaDokumenta", d.TypeCode),
            new XElement(x + "valutaERacuna", d.Currency),
            d.DueDate is { } due ? new XElement(x + "datumDospijecaPlacanja", Date(due)) : null,
            new XElement(x + "vrstaPoslovnogProcesa", d.BusinessProcess ?? d.Country.Croatia?.ProcessType ?? "P1"),
            string.IsNullOrWhiteSpace(d.ContractReference) ? null : new XElement(x + "referencaNaUgovor", d.ContractReference),
            d.Delivery?.Date is { } delivered ? new XElement(x + "datumIsporuke", Date(delivered)) : null,
            d.PrecedingInvoices.Select(p => new XElement(x + "PrethodniERacun",
                new XElement(x + "brojDokumenta", p.Number),
                new XElement(x + "datumIzdavanja", Date(p.IssueDate ?? d.IssueDate)))),
            new XElement(x + "Izdavatelj",
                new XElement(x + "ime", d.Seller.Name),
                new XElement(x + "oibPorezniBroj", Oib(d.Seller)),
                outgoing ? new XElement(x + "oibOperatera", operatorOib) : null),
            new XElement(x + "Primatelj",
                new XElement(x + "ime", d.Buyer.Name),
                new XElement(x + "oibPorezniBroj", Oib(d.Buyer))),
            payment?.CreditTransfers.Select(t => new XElement(x + "PrijenosSredstava",
                new XElement(x + "identifikatorRacunaZaPlacanje", t.AccountId),
                string.IsNullOrWhiteSpace(t.AccountName) ? null : new XElement(x + "nazivRacunaZaPlacanje", t.AccountName),
                string.IsNullOrWhiteSpace(t.ProviderId) ? null : new XElement(x + "identifikatorPruzateljaPlatnihUsluga", t.ProviderId))),
            new XElement(x + "DokumentUkupanIznos",
                new XElement(x + "neto", CisAmounts.Text(d.Totals.LineNetTotal)),
                d.Totals.AllowanceTotal == 0 ? null : new XElement(x + "popust", CisAmounts.Text(d.Totals.AllowanceTotal)),
                d.Totals.ChargeTotal == 0 ? null : new XElement(x + "trosak", CisAmounts.Text(d.Totals.ChargeTotal)),
                new XElement(x + "iznosBezPdv", CisAmounts.Text(d.Totals.TaxExclusive)),
                new XElement(x + "pdv", CisAmounts.Text(d.Totals.TaxTotal)),
                new XElement(x + "iznosSPdv", CisAmounts.Text(d.Totals.TaxInclusive)),
                d.Totals.Prepaid == 0 ? null : new XElement(x + "placeniIznos", CisAmounts.Text(d.Totals.Prepaid)),
                new XElement(x + "iznosKojiDospijevaZaPlacanje", CisAmounts.Text(d.Totals.Payable))),
            d.VatBreakdown.Select(v => new XElement(x + "RaspodjelaPdv",
                new XElement(x + "kategorijaPdv", v.Category),
                new XElement(x + "oporeziviIznos", CisAmounts.Text(v.TaxableAmount)),
                new XElement(x + "iznosPoreza", CisAmounts.Text(v.TaxAmount)),
                new XElement(x + "stopa", CisAmounts.Text(v.Rate)),
                string.IsNullOrWhiteSpace(v.ExemptionReasonCode) ? null : new XElement(x + "razlogOslobodenja", v.ExemptionReasonCode),
                string.IsNullOrWhiteSpace(v.ExemptionReason) ? null : new XElement(x + "tekstRazlogaOslobodenja", v.ExemptionReason),
                string.IsNullOrWhiteSpace(v.CategoryName) ? null : new XElement(x + "hrOznakaKategorijaPdv", v.CategoryName))),
            d.AllowancesCharges.Where(a => !a.IsCharge).Select(a => new XElement(x + "DokumentPopust",
                new XElement(x + "iznosPopust", CisAmounts.Text(a.Amount)),
                new XElement(x + "kategorijaPdv", a.VatCategory ?? EInvoiceVatCategories.Standard),
                a.VatRate is { } rate ? new XElement(x + "stopaPdv", CisAmounts.Text(rate)) : null,
                string.IsNullOrWhiteSpace(a.Reason) ? null : new XElement(x + "tekstRazlogaPopusta", a.Reason),
                string.IsNullOrWhiteSpace(a.ReasonCode) ? null : new XElement(x + "razlogPopusta", a.ReasonCode))),
            d.AllowancesCharges.Where(a => a.IsCharge).Select(a => new XElement(x + "DokumentTrosak",
                new XElement(x + "iznosTrosak", CisAmounts.Text(a.Amount)),
                new XElement(x + "kategorijaPdv", a.VatCategory ?? EInvoiceVatCategories.Standard),
                string.IsNullOrWhiteSpace(a.VatCategoryName) ? null : new XElement(x + "hrOznakaPorezneKategorije", a.VatCategoryName),
                a.VatRate is { } rate ? new XElement(x + "stopaPdv", CisAmounts.Text(rate)) : null)),
            d.Lines.Select(l => new XElement(x + "StavkaERacuna",
                new XElement(x + "kolicina", l.Quantity.ToString("0.########", CultureInfo.InvariantCulture)),
                new XElement(x + "jedinicaMjere", l.UnitCode),
                new XElement(x + "neto", CisAmounts.Text(l.NetAmount)),
                new XElement(x + "artiklNetoCijena", l.NetPrice.ToString("0.00######", CultureInfo.InvariantCulture)),
                l.GrossPrice is { } gross ? new XElement(x + "artiklBrutoCijena", gross.ToString("0.00######", CultureInfo.InvariantCulture)) : null,
                new XElement(x + "artiklKategorijaPdv", l.VatCategory),
                l.VatRate is { } rate ? new XElement(x + "artiklStopaPdv", CisAmounts.Text(rate)) : null,
                new XElement(x + "artiklNaziv", l.Name),
                string.IsNullOrWhiteSpace(l.Description) ? null : new XElement(x + "artiklOpis", l.Description),
                string.IsNullOrWhiteSpace(l.VatCategoryName) ? null : new XElement(x + "artiklHrOznakaKategorijaPdv", l.VatCategoryName),
                l.Classifications.Where(c => c.Scheme == "CG").Select(c => new XElement(x + "ArtiklIdentifikatorKlasifikacija",
                    new XElement(x + "identifikatorKlasifikacije", c.Value),
                    new XElement(x + "identifikatorSheme", "CG"))))),
            new XElement(x + "indikatorKopije", copy ? "true" : "false"));

        var request = new XElement(x + "EvidentirajERacunZahtjev",
            new XAttribute(XNamespace.Xmlns + "efis", x), new XAttribute(x + "id", "EvidentirajERacunZahtjev"),
            new XElement(x + "Zaglavlje",
                new XElement(x + "datumVrijemeSlanja", SentTime(sentAt)),
                new XElement(x + "vrstaERacuna", outgoing ? "I" : "U")),
            racun);
        return request.ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>One payment of an eRačun for the monthly payment report (EvidentirajNaplatu).</summary>
    public sealed record Payment(string Number, DateOnly IssueDate, string SellerOib, string BuyerOib, DateOnly PaidOn, decimal Amount, string Method);

    /// <summary>One received eRačun the business refused, for the rejection report (EvidentirajOdbijanje).</summary>
    public sealed record Rejection(string Number, DateOnly IssueDate, string SellerOib, string BuyerOib, DateOnly RejectedOn, string Kind, string Reason);

    public static string Payments(IEnumerable<Payment> payments, DateTime sentAt)
    {
        var x = Report;
        return new XElement(x + "EvidentirajNaplatuZahtjev", new XAttribute(XNamespace.Xmlns + "eizv", x), new XAttribute(x + "id", "EvidentirajNaplatuZahtjev"),
            new XElement(x + "Zaglavlje", new XElement(x + "datumVrijemeSlanja", SentTime(sentAt))),
            payments.Select(p => new XElement(x + "Naplata",
                new XElement(x + "brojDokumenta", p.Number),
                new XElement(x + "datumIzdavanja", Date(p.IssueDate)),
                new XElement(x + "oibPorezniBrojIzdavatelja", p.SellerOib),
                new XElement(x + "oibPorezniBrojPrimatelja", p.BuyerOib),
                new XElement(x + "datumNaplate", Date(p.PaidOn)),
                new XElement(x + "naplaceniIznos", CisAmounts.Text(p.Amount)),
                new XElement(x + "nacinPlacanja", p.Method))))
            .ToString(SaveOptions.DisableFormatting);
    }

    public static string Rejections(IEnumerable<Rejection> rejections, DateTime sentAt)
    {
        var x = Report;
        return new XElement(x + "EvidentirajOdbijanjeZahtjev", new XAttribute(XNamespace.Xmlns + "eizv", x), new XAttribute(x + "id", "EvidentirajOdbijanjeZahtjev"),
            new XElement(x + "Zaglavlje", new XElement(x + "datumVrijemeSlanja", SentTime(sentAt))),
            rejections.Select(r => new XElement(x + "Odbijanje",
                new XElement(x + "brojDokumenta", r.Number),
                new XElement(x + "datumIzdavanja", Date(r.IssueDate)),
                new XElement(x + "oibPorezniBrojIzdavatelja", r.SellerOib),
                new XElement(x + "oibPorezniBrojPrimatelja", r.BuyerOib),
                new XElement(x + "datumOdbijanja", Date(r.RejectedOn)),
                new XElement(x + "vrstaRazlogaOdbijanja", r.Kind),
                new XElement(x + "razlogOdbijanja", r.Reason))))
            .ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>Reads any Fiskalizacija 2.0 answer: Odgovor with prihvacenZahtjev, and greska with sifra and opis.</summary>
    public static CisAnswer ReadAnswer(string xml)
    {
        var document = XDocument.Parse(xml);
        var answer = document.Descendants().FirstOrDefault(e => e.Name.LocalName == "Odgovor");
        var accepted = string.Equals((string?)answer?.Elements().FirstOrDefault(e => e.Name.LocalName == "prihvacenZahtjev"), "true", StringComparison.OrdinalIgnoreCase);
        var errors = document.Descendants().Where(e => e.Name.LocalName == "greska")
            .Select(e => new CisError((string?)e.Elements().FirstOrDefault(c => c.Name.LocalName == "sifra") ?? string.Empty,
                (string?)e.Elements().FirstOrDefault(c => c.Name.LocalName == "opis") ?? string.Empty))
            .ToList();
        return new CisAnswer { Accepted = accepted && errors.Count == 0, Errors = errors, Raw = xml };
    }

    private static string Date(DateOnly value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
