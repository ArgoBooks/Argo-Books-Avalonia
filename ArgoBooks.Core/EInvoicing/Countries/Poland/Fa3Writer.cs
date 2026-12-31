using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Syntax;

namespace ArgoBooks.Core.EInvoicing.Poland;

/// <summary>What the FA(3) writer needs besides the document.</summary>
public sealed class Fa3WriteOptions
{
    /// <summary>DataWytworzeniaFa, the moment the file is made.</summary>
    public DateTime CreatedAt { get; init; }

    /// <summary>The P_12 rate of a line, charge or VAT row from its tax code, category and rate.</summary>
    public Func<string?, string, decimal?, string>? RateCode { get; init; }

    /// <summary>The original invoice as issued, which a KOR that restates the whole invoice shows as its rows before the correction.</summary>
    public EInvoiceDocument? Before { get; init; }

    /// <summary>The lines carrying goods from annex 15 of the VAT Act, marked P_12_Zal_15.</summary>
    public Func<string?, bool>? Annex15 { get; init; }
}

/// <summary>
/// Writes an invoice or corrective invoice as KSeF's structured invoice FA(3), schema 1-0E (namespace
/// http://crd.gov.pl/wzor/2025/06/25/13775/), following the Ministry of Finance's information sheet on the FA(3) structure.
/// </summary>
public static partial class Fa3Writer
{
    private static readonly XNamespace Ns = Fa3Codes.Namespace;
    private static readonly HashSet<string> EuPrefixes =
        ["AT", "BE", "BG", "CY", "CZ", "DK", "EE", "FI", "FR", "DE", "EL", "HR", "HU", "IE", "IT", "LV", "LT", "LU", "MT", "NL", "PT", "RO", "SK", "SI", "ES", "SE", "XI"];

    [GeneratedRegex(@"^([1-9]((\d[1-9])|([1-9]\d))\d{7}|M\d{9}|[A-Z]{3}\d{7})-(20[2-9][0-9]|2[1-9][0-9]{2}|[3-9][0-9]{3})(0[1-9]|1[0-2])(0[1-9]|[1-2][0-9]|3[0-1])-([0-9A-F]{6})-?([0-9A-F]{6})-([0-9A-F]{2})$")]
    private static partial Regex KsefNumberPattern();

    [GeneratedRegex(@"^[A-Z]{6}[A-Z0-9]{2}([A-Z0-9]{3})?$")]
    private static partial Regex SwiftPattern();

    /// <summary>Whether the text is a KSeF number as the schema's TNumerKSeF type allows.</summary>
    public static bool IsKsefNumber(string? value) => value != null && KsefNumberPattern().IsMatch(value.Trim());

    public static byte[] Write(EInvoiceDocument document, Fa3WriteOptions options) => EInvoiceXml.Save(Build(document, options));

    public static XDocument Build(EInvoiceDocument document, Fa3WriteOptions options)
    {
        var rate = options.RateCode ?? ((_, category, r) => Fa3Codes.RateFor(category, r));
        var kind = KindOf(document);
        var correction = kind.StartsWith("KOR", StringComparison.Ordinal);
        var difference = correction && document.TypeCode is EInvoiceTypeCodes.CreditNote or EInvoiceTypeCodes.DebitNote;
        var sign = difference && document.TypeCode == EInvoiceTypeCodes.CreditNote ? -1m : 1m;
        var restated = correction && !difference;

        var rows = new List<XElement>();
        if (restated)
            rows.AddRange(BeforeRows(document, options, rate));
        rows.AddRange(Rows(document, sign, before: false, rate, options.Annex15));
        for (var i = 0; i < rows.Count; i++)
            rows[i].AddFirst(new XElement(Ns + "NrWierszaFa", i + 1));

        var sums = Sums(document, rate, sign);
        var total = sign * document.Totals.TaxInclusive;
        if (restated)
        {
            foreach (var (field, amounts) in BeforeSums(document, options, rate))
            {
                var now = sums.GetValueOrDefault(field);
                sums[field] = (now.Net - amounts.Net, now.Vat - amounts.Vat);
            }
            total -= BeforeTotal(document, options);
        }

        var root = new XElement(Ns + "Faktura",
            new XAttribute(XNamespace.Xmlns + "etd", Fa3Codes.TypesNamespace),
            Header(options.CreatedAt),
            Seller(document.Seller),
            Buyer(document.Buyer),
            Fa(document, kind, correction, sums, total, rows, rate),
            Footer(document));
        return new XDocument(new XDeclaration("1.0", "UTF-8", null), root);
    }

    /// <summary>The FA(3) invoice kind (RodzajFaktury): KOR for any corrective document unless the document names its own.</summary>
    public static string KindOf(EInvoiceDocument document)
    {
        var kind = document.Country.Poland?.Kind;
        if (document.IsCorrection && (string.IsNullOrWhiteSpace(kind) || kind == "VAT"))
            return "KOR";
        return string.IsNullOrWhiteSpace(kind) ? "VAT" : kind.Trim();
    }

    private static XElement Header(DateTime createdAt) => new(Ns + "Naglowek",
        new XElement(Ns + "KodFormularza", new XAttribute("kodSystemowy", Fa3Codes.SystemCode), new XAttribute("wersjaSchemy", Fa3Codes.SchemaVersion), "FA"),
        new XElement(Ns + "WariantFormularza", 3),
        new XElement(Ns + "DataWytworzeniaFa", DateTime.SpecifyKind(createdAt, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)),
        new XElement(Ns + "SystemInfo", "Argo Books"));

    private static XElement Seller(EInvoiceParty seller) => new(Ns + "Podmiot1",
        new XElement(Ns + "DaneIdentyfikacyjne",
            new XElement(Ns + "NIP", PolishNip.Clean(seller.VatId) ?? PolishNip.Clean(seller.TaxRegistrationId) ?? string.Empty),
            new XElement(Ns + "Nazwa", Cut(seller.Name, 512))),
        Address("Adres", seller.Address, required: true),
        Contact(seller.Contact));

    private static XElement Buyer(EInvoiceParty buyer)
    {
        var id = new XElement(Ns + "DaneIdentyfikacyjne");
        var (scheme, prefix, value) = BuyerId(buyer);
        switch (scheme)
        {
            case "NIP":
                id.Add(new XElement(Ns + "NIP", value));
                break;
            case "UE":
                id.Add(new XElement(Ns + "KodUE", prefix), new XElement(Ns + "NrVatUE", value));
                break;
            case "ID":
                id.Add(EInvoiceXml.Text(Ns + "KodKraju", prefix), new XElement(Ns + "NrID", Cut(value, 50)));
                break;
            default:
                id.Add(new XElement(Ns + "BrakID", 1));
                break;
        }
        if (!string.IsNullOrWhiteSpace(buyer.Name))
            id.Add(new XElement(Ns + "Nazwa", Cut(buyer.Name, 512)));

        return new XElement(Ns + "Podmiot2",
            id,
            Address("Adres", buyer.Address, required: false),
            Contact(buyer.Contact),
            new XElement(Ns + "JST", 2),
            new XElement(Ns + "GV", 2));
    }

    /// <summary>How the buyer is identified: a Polish NIP, an EU VAT number, another country's tax number, or none (BrakID).</summary>
    public static (string Scheme, string? Prefix, string? Value) BuyerId(EInvoiceParty buyer)
    {
        var country = string.IsNullOrWhiteSpace(buyer.Address.CountryCode) ? "PL" : buyer.Address.CountryCode.Trim().ToUpperInvariant();
        var raw = buyer.VatId ?? buyer.TaxRegistrationId;
        if (string.IsNullOrWhiteSpace(raw))
            return ("NONE", null, null);

        var clean = new string(raw.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        var prefix = clean.Length > 2 && char.IsLetter(clean[0]) && char.IsLetter(clean[1]) ? clean[..2] : null;
        if ((prefix == "PL" || (prefix == null && country == "PL")) && PolishNip.Clean(clean) is { } nip)
            return ("NIP", null, nip);
        if (prefix != null && EuPrefixes.Contains(prefix) && clean.Length - 2 <= 12)
            return ("UE", prefix, clean[2..]);
        var own = country == "GR" ? "EL" : country;
        return ("ID", country.Length == 2 ? country : null, prefix == own ? clean[2..] : clean);
    }

    private static XElement? Address(string name, EInvoiceAddress address, bool required)
    {
        var street = string.Join(", ", new[] { address.Line1, address.Line2, address.Line3 }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()));
        var town = string.Join(" ", new[] { address.PostCode, address.City }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()));
        if (street.Length == 0)
            (street, town) = (town, string.Empty);
        if (street.Length == 0 && !required)
            return null;
        return new XElement(Ns + name,
            new XElement(Ns + "KodKraju", string.IsNullOrWhiteSpace(address.CountryCode) ? "PL" : address.CountryCode.Trim().ToUpperInvariant()),
            new XElement(Ns + "AdresL1", Cut(street.Length == 0 ? "-" : street, 512)),
            EInvoiceXml.Text(Ns + "AdresL2", Cut(town, 512)));
    }

    private static XElement? Contact(EInvoiceContact? contact)
    {
        if (contact == null)
            return null;
        var email = contact.Email?.Trim() is { Length: >= 3 and <= 255 } e && e.Contains('@') ? e : null;
        var phone = contact.Phone?.Trim() is { Length: > 0 and <= 16 } p ? p : null;
        return EInvoiceXml.Group(Ns + "DaneKontaktowe", EInvoiceXml.Text(Ns + "Email", email), EInvoiceXml.Text(Ns + "Telefon", phone));
    }

    private static XElement Fa(EInvoiceDocument document, string kind, bool correction, Dictionary<string, (decimal Net, decimal Vat)> sums,
        decimal total, List<XElement> rows, Func<string?, string, decimal?, string> rate)
    {
        var fa = new XElement(Ns + "Fa",
            new XElement(Ns + "KodWaluty", document.Currency.Trim().ToUpperInvariant()),
            new XElement(Ns + "P_1", EInvoiceXml.Date(document.IssueDate)),
            new XElement(Ns + "P_2", Cut(document.Number, 256)));

        if (document.InvoicePeriod is { Start: { } from, End: { } to })
            fa.Add(new XElement(Ns + "OkresFa", new XElement(Ns + "P_6_Od", EInvoiceXml.Date(from)), new XElement(Ns + "P_6_Do", EInvoiceXml.Date(to))));
        else if (document.Delivery?.Date is { } supplied)
            fa.Add(new XElement(Ns + "P_6", EInvoiceXml.Date(supplied)));

        var ratio = TaxCurrencyRatio(document);
        foreach (var field in Fa3Codes.FieldOrder)
        {
            if (!sums.TryGetValue(field, out var amounts))
                continue;
            fa.Add(new XElement(Ns + "P_13_" + field, EInvoiceXml.Amount(amounts.Net)));
            if (!Fa3Codes.HasTax(field))
                continue;
            fa.Add(new XElement(Ns + "P_14_" + field, EInvoiceXml.Amount(amounts.Vat)));
            if (ratio is { } r)
                fa.Add(new XElement(Ns + "P_14_" + field + "W", EInvoiceXml.Amount(amounts.Vat * r)));
        }
        fa.Add(new XElement(Ns + "P_15", EInvoiceXml.Amount(total)));
        fa.Add(Annotations(document, rate));
        fa.Add(new XElement(Ns + "RodzajFaktury", kind));

        if (correction)
        {
            fa.Add(EInvoiceXml.Text(Ns + "PrzyczynaKorekty", Cut(document.Country.Poland?.CorrectionReason ?? document.CorrectionReason, 256)));
            foreach (var preceding in document.PrecedingInvoices)
            {
                var cited = new XElement(Ns + "DaneFaKorygowanej",
                    new XElement(Ns + "DataWystFaKorygowanej", EInvoiceXml.Date(preceding.IssueDate ?? document.IssueDate)),
                    new XElement(Ns + "NrFaKorygowanej", Cut(preceding.Number, 256)));
                if (IsKsefNumber(preceding.SystemId))
                    cited.Add(new XElement(Ns + "NrKSeF", 1), new XElement(Ns + "NrKSeFFaKorygowanej", preceding.SystemId!.Trim()));
                else
                    cited.Add(new XElement(Ns + "NrKSeFN", 1));
                fa.Add(cited);
            }
        }

        fa.Add(rows);
        if (document.Totals.Prepaid != 0 && !correction)
        {
            fa.Add(new XElement(Ns + "Rozliczenie",
                new XElement(Ns + "Odliczenia", new XElement(Ns + "Kwota", EInvoiceXml.Amount(document.Totals.Prepaid)), new XElement(Ns + "Powod", "Wpłacono przed wystawieniem faktury")),
                new XElement(Ns + "SumaOdliczen", EInvoiceXml.Amount(document.Totals.Prepaid)),
                new XElement(Ns + "DoZaplaty", EInvoiceXml.Amount(document.Totals.Payable))));
        }
        fa.Add(Payment(document));
        fa.Add(EInvoiceXml.Group(Ns + "WarunkiTransakcji",
            EInvoiceXml.Group(Ns + "Umowy", EInvoiceXml.Text(Ns + "NrUmowy", Cut(document.ContractReference, 256))),
            EInvoiceXml.Group(Ns + "Zamowienia", EInvoiceXml.Text(Ns + "NrZamowienia", Cut(document.OrderReference, 256)))));
        return fa;
    }

    private static XElement Annotations(EInvoiceDocument document, Func<string?, string, decimal?, string> rate)
    {
        var codes = document.Lines.Select(l => rate(l.TaxCodeId, l.VatCategory, l.VatRate)).ToList();
        var exempt = document.VatBreakdown.FirstOrDefault(v => v.Category == EInvoiceVatCategories.Exempt);
        var reverse = codes.Contains("oo");
        var exemption = codes.Contains("zw")
            ? new XElement(Ns + "Zwolnienie", new XElement(Ns + "P_19", 1), new XElement(Ns + "P_19A", Cut(exempt?.ExemptionReason ?? "art. 43 ust. 1 ustawy o VAT", 256)))
            : new XElement(Ns + "Zwolnienie", new XElement(Ns + "P_19N", 1));
        return new XElement(Ns + "Adnotacje",
            new XElement(Ns + "P_16", 2),
            new XElement(Ns + "P_17", document.TypeCode == EInvoiceTypeCodes.SelfBilled ? 1 : 2),
            new XElement(Ns + "P_18", reverse ? 1 : 2),
            new XElement(Ns + "P_18A", document.Country.Poland?.SplitPayment == true ? 1 : 2),
            exemption,
            new XElement(Ns + "NoweSrodkiTransportu", new XElement(Ns + "P_22N", 1)),
            new XElement(Ns + "P_23", 2),
            new XElement(Ns + "PMarzy", new XElement(Ns + "P_PMarzyN", 1)));
    }

    private static IEnumerable<XElement> Rows(EInvoiceDocument document, decimal sign, bool before, Func<string?, string, decimal?, string> rate, Func<string?, bool>? annex15)
    {
        foreach (var line in document.Lines)
            yield return Row(line, sign, before, rate, annex15);
        foreach (var ac in document.AllowancesCharges)
            yield return ChargeRow(ac, sign, before, rate);
    }

    private static XElement Row(EInvoiceLine line, decimal sign, bool before, Func<string?, string, decimal?, string> rate, Func<string?, bool>? annex15)
    {
        var perUnit = line.BaseQuantity is { } b and not 0 ? line.NetPrice / b : line.NetPrice;
        var discount = line.AllowancesCharges.Sum(a => a.IsCharge ? -a.Amount : a.Amount);
        return new XElement(Ns + "FaWiersz",
            new XElement(Ns + "P_7", Cut(string.IsNullOrWhiteSpace(line.Name) ? "-" : line.Name, 512)),
            EInvoiceXml.Text(Ns + "Indeks", Cut(line.SellerItemId, 50)),
            new XElement(Ns + "P_8A", Cut(Fa3Codes.UnitName(line.UnitCode), 256)),
            new XElement(Ns + "P_8B", EInvoiceXml.Quantity(sign * line.Quantity)),
            new XElement(Ns + "P_9A", Price(perUnit)),
            sign > 0 && discount > 0 ? new XElement(Ns + "P_10", Price(discount)) : null,
            new XElement(Ns + "P_11", EInvoiceXml.Amount(sign * line.NetAmount)),
            new XElement(Ns + "P_12", rate(line.TaxCodeId, line.VatCategory, line.VatRate)),
            annex15?.Invoke(line.TaxCodeId) == true ? new XElement(Ns + "P_12_Zal_15", 1) : null,
            before ? new XElement(Ns + "StanPrzed", 1) : null);
    }

    // FA(3) has no document-level discount or charge, so each is a row of its own and the P_13 sums still match the rows.
    private static XElement ChargeRow(EInvoiceAllowanceCharge ac, decimal sign, bool before, Func<string?, string, decimal?, string> rate)
    {
        var net = sign * (ac.IsCharge ? ac.Amount : -ac.Amount);
        var category = ac.VatCategory ?? EInvoiceVatCategories.Standard;
        return new XElement(Ns + "FaWiersz",
            new XElement(Ns + "P_7", Cut(ac.Reason ?? (ac.IsCharge ? "Opłata" : "Rabat"), 512)),
            new XElement(Ns + "P_8A", "szt."),
            new XElement(Ns + "P_8B", "1"),
            new XElement(Ns + "P_9A", Price(net)),
            new XElement(Ns + "P_11", EInvoiceXml.Amount(net)),
            new XElement(Ns + "P_12", rate(ac.TaxCodeId, category, ac.VatRate)),
            before ? new XElement(Ns + "StanPrzed", 1) : null);
    }

    private static IEnumerable<XElement> BeforeRows(EInvoiceDocument document, Fa3WriteOptions options, Func<string?, string, decimal?, string> rate)
    {
        if (options.Before is { } original)
            return Rows(original, 1m, before: true, rate, options.Annex15);
        return document.Lines.Where(l => l.Before != null).Select(l => Row(l.Before!, 1m, before: true, rate, options.Annex15));
    }

    /// <summary>The P_13 and P_14 sums of the document's VAT breakdown, by field.</summary>
    private static Dictionary<string, (decimal Net, decimal Vat)> Sums(EInvoiceDocument document, Func<string?, string, decimal?, string> rate, decimal sign)
    {
        var sums = new Dictionary<string, (decimal Net, decimal Vat)>();
        foreach (var row in document.VatBreakdown)
        {
            var taxCode = row.TaxCodeId ?? document.Lines.FirstOrDefault(l => l.VatCategory == row.Category && (l.VatRate ?? 0m) == row.Rate)?.TaxCodeId;
            var field = Fa3Codes.FieldFor(rate(taxCode, row.Category, row.Category == EInvoiceVatCategories.OutOfScope ? null : row.Rate));
            var now = sums.GetValueOrDefault(field);
            sums[field] = (now.Net + sign * row.TaxableAmount, now.Vat + sign * row.TaxAmount);
        }
        return sums;
    }

    private static Dictionary<string, (decimal Net, decimal Vat)> BeforeSums(EInvoiceDocument document, Fa3WriteOptions options, Func<string?, string, decimal?, string> rate)
    {
        if (options.Before is { } original)
            return Sums(original, rate, 1m);

        var sums = new Dictionary<string, (decimal Net, decimal Vat)>();
        foreach (var group in document.Lines.Select(l => l.Before).OfType<EInvoiceLine>().GroupBy(l => rate(l.TaxCodeId, l.VatCategory, l.VatRate)))
        {
            var net = EInvoiceCalculator.Round(group.Sum(l => l.NetAmount));
            var field = Fa3Codes.FieldFor(group.Key);
            var now = sums.GetValueOrDefault(field);
            sums[field] = (now.Net + net, now.Vat + EInvoiceCalculator.VatOn(net, group.First().VatRate));
        }
        return sums;
    }

    private static decimal BeforeTotal(EInvoiceDocument document, Fa3WriteOptions options)
    {
        if (options.Before is { } original)
            return original.Totals.TaxInclusive;
        var lines = document.Lines.Select(l => l.Before).OfType<EInvoiceLine>().ToList();
        return lines.GroupBy(l => (l.VatCategory, l.VatRate))
            .Sum(g => EInvoiceCalculator.Round(g.Sum(l => l.NetAmount)) + EInvoiceCalculator.VatOn(EInvoiceCalculator.Round(g.Sum(l => l.NetAmount)), g.Key.VatRate));
    }

    /// <summary>PLN per unit of the invoice currency, from the tax total in PLN, for P_14_xW on an invoice in another currency.</summary>
    private static decimal? TaxCurrencyRatio(EInvoiceDocument document)
    {
        if (document.Currency.Equals("PLN", StringComparison.OrdinalIgnoreCase) || document.Totals.TaxTotalInTaxCurrency is not { } inPln || document.Totals.TaxTotal == 0)
            return null;
        return inPln / document.Totals.TaxTotal;
    }

    private static XElement? Payment(EInvoiceDocument document)
    {
        var instruction = document.PaymentInstructions.FirstOrDefault();
        var accounts = instruction?.CreditTransfers
            .Select(t => (Account: new string(t.AccountId.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant(), Swift: t.ProviderId?.Trim().ToUpperInvariant()))
            .Where(t => t.Account.Length is >= 10 and <= 34)
            .Select(t => new XElement(Ns + "RachunekBankowy",
                new XElement(Ns + "NrRB", t.Account),
                t.Swift != null && SwiftPattern().IsMatch(t.Swift) ? new XElement(Ns + "SWIFT", t.Swift) : null))
            .ToList() ?? [];
        return EInvoiceXml.Group(Ns + "Platnosc",
            document.DueDate is { } due ? new XElement(Ns + "TerminPlatnosci", new XElement(Ns + "Termin", EInvoiceXml.Date(due))) : null,
            EInvoiceXml.Text(Ns + "FormaPlatnosci", Fa3Codes.PaymentForm(instruction?.MeansCode)),
            accounts);
    }

    private static XElement? Footer(EInvoiceDocument document)
    {
        var notes = document.Notes.Select(n => n.Text?.Trim()).Where(t => !string.IsNullOrEmpty(t)).Take(3)
            .Select(t => new XElement(Ns + "Informacje", new XElement(Ns + "StopkaFaktury", Cut(t, 3500))))
            .ToList();
        return notes.Count == 0 ? null : new XElement(Ns + "Stopka", notes);
    }

    private static string Price(decimal value) =>
        (Math.Round(value, 8, MidpointRounding.AwayFromZero) is var rounded && rounded == 0 ? 0m : rounded).ToString("0.00######", CultureInfo.InvariantCulture);

    private static string Cut(string? value, int max)
    {
        var text = string.Join(' ', (value ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length <= max ? text : text[..max];
    }
}
