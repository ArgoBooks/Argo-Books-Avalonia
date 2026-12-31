using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing.Codes;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Syntax;

namespace ArgoBooks.Core.EInvoicing.Italian;

/// <summary>Reads a FatturaPA file, plain or signed as .p7m, into the shared model; a batch file gives each of its invoices.</summary>
public sealed class FatturaPaReader : IEInvoiceBatchReader
{
    public EInvoiceSourceFormat Format => EInvoiceSourceFormat.FatturaPa;

    public bool CanRead(byte[] content, string? fileName) =>
        EInvoiceXml.RootName(SignedFiles.Unwrap(content)) is { LocalName: "FatturaElettronica" };

    /// <summary>The file's first invoice.</summary>
    public EInvoiceDocument Read(byte[] content) => ReadAll(content)[0];

    /// <summary>Each invoice in the file, one for every FatturaElettronicaBody, in the file's order.</summary>
    public IReadOnlyList<EInvoiceDocument> ReadAll(byte[] content)
    {
        var xml = SignedFiles.Unwrap(content);
        var root = EInvoiceXml.Load(xml).Root ?? throw new InvalidDataException("The file has no FatturaElettronica element.");
        var header = Child(root, "FatturaElettronicaHeader");
        List<XElement?> bodies = [.. Children(root, "FatturaElettronicaBody")];
        if (bodies.Count == 0)
            bodies.Add(null);
        return bodies.Select(body => Read(content, xml, header, body)).ToList();
    }

    private static EInvoiceDocument Read(byte[] content, byte[] xml, XElement? header, XElement? body)
    {
        var general = Child(Child(body, "DatiGenerali"), "DatiGeneraliDocumento");
        var transmission = Child(header, "DatiTrasmissione");
        var seller = Child(header, "CedentePrestatore");
        var buyer = Child(header, "CessionarioCommittente");

        var type = Text(general, "TipoDocumento") ?? "TD01";
        var italy = new EInvoiceItalyData
        {
            DocumentType = type,
            RegimeFiscale = Text(Child(seller, "DatiAnagrafici"), "RegimeFiscale") ?? "RF01",
            CodiceDestinatario = Text(transmission, "CodiceDestinatario") ?? "0000000",
            PecDestinatario = Text(transmission, "PECDestinatario"),
            FileProgressive = Text(transmission, "ProgressivoInvio"),
            StampDuty = EInvoiceXml.ParseDecimal(Text(Child(general, "DatiBollo"), "ImportoBollo")),
            BuyerCodiceFiscale = Text(Child(buyer, "DatiAnagrafici"), "CodiceFiscale")
        };
        if (Child(general, "DatiBollo") != null)
            italy.StampDuty ??= 0m;

        if (Child(general, "DatiRitenuta") is { } ritenuta)
        {
            italy.Withholding = new EInvoiceItalyWithholding
            {
                Type = Text(ritenuta, "TipoRitenuta") ?? "RT01",
                Amount = Number(ritenuta, "ImportoRitenuta"),
                Rate = Number(ritenuta, "AliquotaRitenuta"),
                PaymentReason = Text(ritenuta, "CausalePagamento") ?? "A"
            };
        }

        if (Child(general, "DatiCassaPrevidenziale") is { } cassa)
        {
            italy.PensionFund = new EInvoiceItalyPensionFund
            {
                Type = Text(cassa, "TipoCassa") ?? "TC22",
                Rate = Number(cassa, "AlCassa"),
                Amount = Number(cassa, "ImportoContributoCassa"),
                Base = Number(cassa, "ImponibileCassa"),
                VatRate = Number(cassa, "AliquotaIVA"),
                Natura = Text(cassa, "Natura")
            };
        }

        var document = new EInvoiceDocument
        {
            Number = Text(general, "Numero") ?? string.Empty,
            IssueDate = EInvoiceXml.ParseDate(Text(general, "Data")) ?? default,
            Currency = Text(general, "Divisa") ?? "EUR",
            TypeCode = type switch
            {
                "TD04" => EInvoiceTypeCodes.CreditNote,
                "TD05" => EInvoiceTypeCodes.DebitNote,
                _ => EInvoiceTypeCodes.Invoice
            },
            Seller = Party(seller),
            Buyer = Party(buyer),
            Country = new EInvoiceCountryData { Italy = italy },
            Source = new EInvoiceSource { Format = EInvoiceSourceFormat.FatturaPa, Original = content, EmbeddedXml = xml == content ? null : xml }
        };

        document.Notes.AddRange(Children(general, "Causale")
            .Select(e => e.Value.Trim()).Where(t => t.Length > 0).Select(t => new EInvoiceNote { Text = t }));
        document.OrderReference = Text(Child(Child(body, "DatiGenerali"), "DatiOrdineAcquisto"), "IdDocumento");
        document.ContractReference = Text(Child(Child(body, "DatiGenerali"), "DatiContratto"), "IdDocumento");
        foreach (var linked in Children(Child(body, "DatiGenerali"), "DatiFattureCollegate"))
        {
            document.PrecedingInvoices.Add(new EInvoicePrecedingInvoice
            {
                Number = Text(linked, "IdDocumento") ?? string.Empty,
                IssueDate = EInvoiceXml.ParseDate(Text(linked, "Data"))
            });
        }

        var goods = Child(body, "DatiBeniServizi");
        foreach (var row in Children(goods, "DettaglioLinee"))
            document.Lines.Add(Line(row));

        foreach (var summary in Children(goods, "DatiRiepilogo"))
        {
            var rate = Number(summary, "AliquotaIVA");
            var natura = Text(summary, "Natura");
            document.VatBreakdown.Add(new EInvoiceVatBreakdown
            {
                Rate = rate,
                Category = CategoryFor(rate, natura),
                CategoryName = natura,
                TaxableAmount = Number(summary, "ImponibileImporto"),
                TaxAmount = Number(summary, "Imposta"),
                ExemptionReason = Text(summary, "RiferimentoNormativo")
            });
        }

        Payment(body, document);
        var totals = document.Totals;
        totals.LineNetTotal = document.Lines.Sum(l => l.NetAmount);
        totals.TaxExclusive = document.VatBreakdown.Sum(v => v.TaxableAmount);
        totals.TaxTotal = document.VatBreakdown.Sum(v => v.TaxAmount);
        totals.TaxInclusive = EInvoiceXml.ParseDecimal(Text(general, "ImportoTotaleDocumento")) ?? totals.TaxExclusive + totals.TaxTotal;
        totals.Rounding = EInvoiceXml.ParseDecimal(Text(general, "Arrotondamento")) ?? 0m;
        var payments = Children(Child(body, "DatiPagamento"), "DettaglioPagamento").Select(p => Number(p, "ImportoPagamento")).ToList();
        totals.Payable = payments.Count > 0 ? payments.Sum() : totals.TaxInclusive - (italy.Withholding?.Amount ?? 0m);
        return document;
    }

    private static EInvoiceLine Line(XElement row)
    {
        var quantity = EInvoiceXml.ParseDecimal(Text(row, "Quantita"));
        var rate = Number(row, "AliquotaIVA");
        var natura = Text(row, "Natura");
        return new EInvoiceLine
        {
            Id = Text(row, "NumeroLinea") ?? string.Empty,
            Name = Text(row, "Descrizione") ?? string.Empty,
            Quantity = quantity ?? 1m,
            UnitCode = UnitCodes.For(Text(row, "UnitaMisura"), null) ?? UnitCodes.One,
            NetPrice = Number(row, "PrezzoUnitario"),
            NetAmount = Number(row, "PrezzoTotale"),
            VatRate = rate,
            VatCategory = CategoryFor(rate, natura),
            VatCategoryName = natura,
            SellerItemId = Text(Child(row, "CodiceArticolo"), "CodiceValore"),
            Period = Text(row, "DataInizioPeriodo") != null || Text(row, "DataFinePeriodo") != null
                ? new EInvoicePeriod { Start = EInvoiceXml.ParseDate(Text(row, "DataInizioPeriodo")), End = EInvoiceXml.ParseDate(Text(row, "DataFinePeriodo")) }
                : null
        };
    }

    private static void Payment(XElement? body, EInvoiceDocument document)
    {
        var detail = Children(Child(body, "DatiPagamento"), "DettaglioPagamento").FirstOrDefault();
        if (detail == null)
            return;

        document.DueDate = EInvoiceXml.ParseDate(Text(detail, "DataScadenzaPagamento"));
        var instruction = new EInvoicePaymentInstruction
        {
            MeansCode = Text(detail, "ModalitaPagamento") switch
            {
                "MP01" => "10",
                "MP02" => "20",
                "MP08" => "48",
                "MP19" => "59",
                _ => "58"
            }
        };
        if (Text(detail, "IBAN") is { } iban)
            instruction.CreditTransfers.Add(new EInvoiceCreditTransfer { AccountId = iban, ProviderId = Text(detail, "BIC"), AccountName = Text(detail, "Beneficiario") });
        document.PaymentInstructions.Add(instruction);
    }

    private static EInvoiceParty Party(XElement? element)
    {
        var details = Child(element, "DatiAnagrafici");
        var fiscal = Child(details, "IdFiscaleIVA");
        var registry = Child(details, "Anagrafica");
        var name = Text(registry, "Denominazione")
                   ?? string.Join(" ", new[] { Text(registry, "Nome"), Text(registry, "Cognome") }.Where(n => n != null));
        var sede = Child(element, "Sede");
        var street = string.Join(" ", new[] { Text(sede, "Indirizzo"), Text(sede, "NumeroCivico") }.Where(s => s != null));
        var contacts = Child(element, "Contatti");
        return new EInvoiceParty
        {
            Name = name,
            VatId = fiscal == null ? null : $"{Text(fiscal, "IdPaese")}{Text(fiscal, "IdCodice")}",
            TaxRegistrationId = Text(details, "CodiceFiscale"),
            IsConsumer = fiscal == null,
            Address = new EInvoiceAddress
            {
                Line1 = street.Length == 0 ? null : street,
                PostCode = Text(sede, "CAP"),
                City = Text(sede, "Comune"),
                Subdivision = Text(sede, "Provincia") is { } province ? $"IT-{province}" : null,
                CountryCode = Text(sede, "Nazione") ?? "IT"
            },
            Contact = contacts == null ? null : EInvoiceXml.Contact(null, Text(contacts, "Telefono"), Text(contacts, "Email"))
        };
    }

    /// <summary>The EN 16931 category closest to a FatturaPA rate and Natura.</summary>
    public static string CategoryFor(decimal rate, string? natura) => natura switch
    {
        null or "" => rate > 0 ? EInvoiceVatCategories.Standard : EInvoiceVatCategories.Zero,
        "N3.1" => EInvoiceVatCategories.Export,
        "N3.2" => EInvoiceVatCategories.IntraCommunity,
        _ when natura.StartsWith("N3", StringComparison.Ordinal) => EInvoiceVatCategories.Zero,
        _ when natura.StartsWith("N4", StringComparison.Ordinal) => EInvoiceVatCategories.Exempt,
        _ when natura.StartsWith("N6", StringComparison.Ordinal) || natura == "N2.1" => EInvoiceVatCategories.ReverseCharge,
        _ => EInvoiceVatCategories.OutOfScope
    };

    private static XElement? Child(XElement? parent, string name) => parent?.Elements().FirstOrDefault(e => e.Name.LocalName == name);

    private static IEnumerable<XElement> Children(XElement? parent, string name) =>
        parent?.Elements().Where(e => e.Name.LocalName == name) ?? [];

    private static string? Text(XElement? parent, string name) => Child(parent, name).Value();

    private static decimal Number(XElement? parent, string name) => EInvoiceXml.ParseDecimal(Text(parent, name)) ?? 0m;
}
