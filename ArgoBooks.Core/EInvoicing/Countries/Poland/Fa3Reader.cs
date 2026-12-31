using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Syntax;

namespace ArgoBooks.Core.EInvoicing.Poland;

/// <summary>Reads a KSeF structured invoice FA(3) into the shared model, for supplier invoices fetched from KSeF or added as files.</summary>
public sealed class Fa3Reader : IEInvoiceReader
{
    private static readonly XNamespace Ns = Fa3Codes.Namespace;

    public EInvoiceSourceFormat Format => EInvoiceSourceFormat.KsefFa3;

    public bool CanRead(byte[] content, string? fileName) => EInvoiceXml.RootName(content) == Ns + "Faktura";

    public EInvoiceDocument Read(byte[] content)
    {
        var root = EInvoiceXml.Load(content).Root ?? throw new FormatException("The file has no FA(3) invoice in it.");
        var fa = root.Element(Ns + "Fa") ?? throw new FormatException("The FA(3) file has no Fa section.");
        var kind = fa.Element(Ns + "RodzajFaktury").Value() ?? "VAT";
        var correction = kind.StartsWith("KOR", StringComparison.Ordinal);
        var total = Amount(fa, "P_15");
        var sign = correction && total < 0 ? -1m : 1m;

        var document = new EInvoiceDocument
        {
            Number = fa.Element(Ns + "P_2").Value() ?? string.Empty,
            IssueDate = EInvoiceXml.ParseDate(fa.Element(Ns + "P_1").Value()) ?? default,
            Currency = fa.Element(Ns + "KodWaluty").Value() ?? "PLN",
            TypeCode = !correction ? EInvoiceTypeCodes.Invoice : sign < 0 ? EInvoiceTypeCodes.CreditNote : EInvoiceTypeCodes.DebitNote,
            DueDate = EInvoiceXml.ParseDate(fa.Element(Ns + "Platnosc")?.Element(Ns + "TerminPlatnosci")?.Element(Ns + "Termin").Value()),
            Seller = Seller(root.Element(Ns + "Podmiot1")),
            Buyer = Buyer(root.Element(Ns + "Podmiot2")),
            CorrectionReason = fa.Element(Ns + "PrzyczynaKorekty").Value(),
            Country = new EInvoiceCountryData
            {
                Poland = new EInvoicePolandData
                {
                    Kind = kind,
                    CorrectionReason = fa.Element(Ns + "PrzyczynaKorekty").Value(),
                    SplitPayment = fa.Element(Ns + "Adnotacje")?.Element(Ns + "P_18A").Value() == "1"
                }
            },
            Source = new EInvoiceSource { Format = EInvoiceSourceFormat.KsefFa3, Profile = Fa3Codes.SystemCode, Original = content }
        };

        if (EInvoiceXml.ParseDate(fa.Element(Ns + "P_6").Value()) is { } supplied)
            document.Delivery = new EInvoiceDelivery { Date = supplied };
        if (fa.Element(Ns + "OkresFa") is { } period)
            document.InvoicePeriod = new EInvoicePeriod
            {
                Start = EInvoiceXml.ParseDate(period.Element(Ns + "P_6_Od").Value()),
                End = EInvoiceXml.ParseDate(period.Element(Ns + "P_6_Do").Value())
            };

        foreach (var cited in fa.Elements(Ns + "DaneFaKorygowanej"))
            document.PrecedingInvoices.Add(new EInvoicePrecedingInvoice
            {
                Number = cited.Element(Ns + "NrFaKorygowanej").Value() ?? string.Empty,
                IssueDate = EInvoiceXml.ParseDate(cited.Element(Ns + "DataWystFaKorygowanej").Value()),
                SystemId = cited.Element(Ns + "NrKSeFFaKorygowanej").Value()
            });

        var rows = fa.Elements(Ns + "FaWiersz").Where(r => r.Element(Ns + "StanPrzed").Value() != "1").ToList();
        var rates = rows.Select(r => r.Element(Ns + "P_12").Value()).OfType<string>().ToList();
        foreach (var field in Fa3Codes.FieldOrder)
        {
            if (fa.Element(Ns + "P_13_" + field) == null)
                continue;
            var (category, rate) = FieldCategory(field, rates);
            document.VatBreakdown.Add(new EInvoiceVatBreakdown
            {
                Category = category,
                Rate = rate ?? 0m,
                TaxableAmount = sign * Amount(fa, "P_13_" + field),
                TaxAmount = sign * Amount(fa, "P_14_" + field)
            });
        }

        // An advance or simplified invoice may list its rows without amounts, which leaves the VAT summary to say what was charged.
        var priced = rows.Any(r => r.Element(Ns + "P_11") != null || r.Element(Ns + "P_11A") != null || r.Element(Ns + "P_9A") != null);
        if (correction || (!priced && document.VatBreakdown.Count > 0))
        {
            var name = correction ? "Korekta " + (document.PrecedingInvoices.FirstOrDefault()?.Number ?? document.Number)
                : rows.Count == 1 && rows[0].Element(Ns + "P_7").Value() is { } only ? only
                : (kind == "ZAL" ? "Zaliczka " : "Faktura ") + document.Number;
            foreach (var row in document.VatBreakdown)
                document.Lines.Add(new EInvoiceLine
                {
                    Id = (document.Lines.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Name = name,
                    Quantity = 1m, NetPrice = row.TaxableAmount, NetAmount = row.TaxableAmount, VatCategory = row.Category,
                    VatRate = row.Category == EInvoiceVatCategories.OutOfScope ? null : row.Rate
                });
        }
        else
        {
            foreach (var row in rows)
                document.Lines.Add(Line(row));
        }

        var net = document.VatBreakdown.Sum(v => v.TaxableAmount);
        var vat = document.VatBreakdown.Sum(v => v.TaxAmount);
        document.Totals = new EInvoiceTotals
        {
            LineNetTotal = EInvoiceCalculator.Round(document.Lines.Sum(l => l.NetAmount)),
            TaxExclusive = EInvoiceCalculator.Round(net),
            TaxTotal = EInvoiceCalculator.Round(vat),
            TaxInclusive = sign * total,
            Payable = sign * (EInvoiceXml.ParseDecimal(fa.Element(Ns + "Rozliczenie")?.Element(Ns + "DoZaplaty").Value()) ?? total)
        };

        if (Payment(fa.Element(Ns + "Platnosc")) is { } payment)
            document.PaymentInstructions.Add(payment);
        foreach (var note in root.Element(Ns + "Stopka")?.Elements(Ns + "Informacje").Select(i => i.Element(Ns + "StopkaFaktury").Value()).OfType<string>() ?? [])
            document.Notes.Add(new EInvoiceNote { Text = note });
        return document;
    }

    private static EInvoiceLine Line(XElement row)
    {
        var (category, rate) = Fa3Codes.CategoryOf(row.Element(Ns + "P_12").Value());
        var quantity = EInvoiceXml.ParseDecimal(row.Element(Ns + "P_8B").Value()) ?? 1m;
        var net = EInvoiceXml.ParseDecimal(row.Element(Ns + "P_11").Value());
        if (net == null && EInvoiceXml.ParseDecimal(row.Element(Ns + "P_11A").Value()) is { } gross)
            net = EInvoiceXml.ParseDecimal(row.Element(Ns + "P_11Vat").Value()) is { } tax
                ? gross - tax
                : EInvoiceCalculator.Round(gross / (1m + (rate ?? 0m) / 100m));
        var price = EInvoiceXml.ParseDecimal(row.Element(Ns + "P_9A").Value()) ?? (quantity != 0 && net is { } n ? n / quantity : 0m);
        return new EInvoiceLine
        {
            Id = row.Element(Ns + "NrWierszaFa").Value() ?? string.Empty,
            Name = row.Element(Ns + "P_7").Value() ?? string.Empty,
            SellerItemId = row.Element(Ns + "Indeks").Value(),
            Quantity = quantity,
            UnitCode = Fa3Codes.UnitCodeOf(row.Element(Ns + "P_8A").Value()),
            NetPrice = price,
            NetAmount = net ?? EInvoiceCalculator.Round(quantity * price),
            VatCategory = category,
            VatRate = rate
        };
    }

    /// <summary>The VAT category and rate of a P_13 field, taking the rate from the rows when the field covers two, as P_13_1 covers 23% and 22%.</summary>
    private static (string Category, decimal? Rate) FieldCategory(string field, List<string> rates)
    {
        if (rates.FirstOrDefault(r => Fa3Codes.FieldFor(r) == field) is { } used)
            return Fa3Codes.CategoryOf(used);
        return field switch
        {
            "1" => (EInvoiceVatCategories.Standard, 23m),
            "2" => (EInvoiceVatCategories.Standard, 8m),
            "3" => (EInvoiceVatCategories.Standard, 5m),
            "4" => (EInvoiceVatCategories.Standard, 4m),
            "6_1" => (EInvoiceVatCategories.Zero, 0m),
            "6_2" => (EInvoiceVatCategories.IntraCommunity, 0m),
            "6_3" => (EInvoiceVatCategories.Export, 0m),
            "7" => (EInvoiceVatCategories.Exempt, 0m),
            "10" => (EInvoiceVatCategories.ReverseCharge, 0m),
            _ => (EInvoiceVatCategories.OutOfScope, null)
        };
    }

    private static EInvoiceParty Seller(XElement? subject)
    {
        var id = subject?.Element(Ns + "DaneIdentyfikacyjne");
        var nip = id?.Element(Ns + "NIP").Value();
        return new EInvoiceParty
        {
            Name = id?.Element(Ns + "Nazwa").Value() ?? string.Empty,
            VatId = nip == null ? null : "PL" + nip,
            TaxRegistrationId = nip,
            Address = Address(subject?.Element(Ns + "Adres")),
            Contact = Contact(subject?.Element(Ns + "DaneKontaktowe"))
        };
    }

    private static EInvoiceParty Buyer(XElement? subject)
    {
        var id = subject?.Element(Ns + "DaneIdentyfikacyjne");
        var party = new EInvoiceParty
        {
            Name = id?.Element(Ns + "Nazwa").Value() ?? string.Empty,
            Address = Address(subject?.Element(Ns + "Adres")),
            Contact = Contact(subject?.Element(Ns + "DaneKontaktowe"))
        };
        if (id?.Element(Ns + "NIP").Value() is { } nip)
            party.VatId = "PL" + nip;
        else if (id?.Element(Ns + "NrVatUE").Value() is { } vat)
            party.VatId = (id.Element(Ns + "KodUE").Value() ?? string.Empty) + vat;
        else if (id?.Element(Ns + "NrID").Value() is { } other)
            party.TaxRegistrationId = other;
        else
            party.IsConsumer = true;
        return party;
    }

    private static EInvoiceAddress Address(XElement? address) => new()
    {
        Line1 = address?.Element(Ns + "AdresL1").Value(),
        Line2 = address?.Element(Ns + "AdresL2").Value(),
        CountryCode = address?.Element(Ns + "KodKraju").Value() ?? "PL"
    };

    private static EInvoiceContact? Contact(XElement? contact) =>
        contact == null ? null : EInvoiceXml.Contact(null, contact.Element(Ns + "Telefon").Value(), contact.Element(Ns + "Email").Value());

    private static EInvoicePaymentInstruction? Payment(XElement? payment)
    {
        if (payment == null)
            return null;
        var instruction = new EInvoicePaymentInstruction { MeansCode = Fa3Codes.MeansCodeOf(payment.Element(Ns + "FormaPlatnosci").Value()) };
        foreach (var account in payment.Elements(Ns + "RachunekBankowy"))
        {
            if (account.Element(Ns + "NrRB").Value() is { } number)
                instruction.CreditTransfers.Add(new EInvoiceCreditTransfer
                {
                    AccountId = number, ProviderId = account.Element(Ns + "SWIFT").Value(), AccountName = account.Element(Ns + "NazwaBanku").Value()
                });
        }
        return instruction;
    }

    private static decimal Amount(XElement fa, string name) => EInvoiceXml.ParseDecimal(fa.Element(Ns + name).Value()) ?? 0m;
}
