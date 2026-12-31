using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Syntax;
using static ArgoBooks.Core.EInvoicing.Nav.NavXml;

namespace ArgoBooks.Core.EInvoicing.Nav;

/// <summary>Reads NAV's invoiceData 3.0 back into the shared model, as a supplier's data report arrives from queryInvoiceData.</summary>
public sealed class NavInvoiceDataReader : IEInvoiceReader
{
    public EInvoiceSourceFormat Format => EInvoiceSourceFormat.NavInvoiceData;

    public bool CanRead(byte[] content, string? fileName) => EInvoiceXml.RootName(content) == DataNs + "InvoiceData";

    public EInvoiceDocument Read(byte[] content)
    {
        var root = EInvoiceXml.Load(content).Root ?? throw new FormatException("The file has no root element.");
        var main = root.Element(DataNs + "invoiceMain");
        // One change document may modify several invoices, each in a part of its own with its own lines and summary.
        List<XElement> parts = main?.Element(DataNs + "invoice") is { } single ? [single]
            : [.. main?.Elements(DataNs + "batchInvoice").Select(b => b.Element(DataNs + "invoice")).OfType<XElement>() ?? []];
        var invoice = parts.FirstOrDefault() ?? throw new FormatException("The file holds no invoice.");
        var head = invoice.Element(DataNs + "invoiceHead");
        var detail = head?.Element(DataNs + "invoiceDetail");
        var reference = invoice.Element(DataNs + "invoiceReference");
        var customer = head?.Element(DataNs + "customerInfo");
        var status = customer?.Element(DataNs + "customerVatStatus").Value() ?? "DOMESTIC";

        var document = new EInvoiceDocument
        {
            Number = root.Element(DataNs + "invoiceNumber").Value() ?? string.Empty,
            IssueDate = EInvoiceXml.ParseDate(root.Element(DataNs + "invoiceIssueDate").Value()) ?? default,
            Currency = detail?.Element(DataNs + "currencyCode").Value() ?? "HUF",
            DueDate = EInvoiceXml.ParseDate(detail?.Element(DataNs + "paymentDate").Value()),
            Seller = Supplier(head?.Element(DataNs + "supplierInfo")),
            Buyer = Customer(customer, status),
            Source = new EInvoiceSource { Format = EInvoiceSourceFormat.NavInvoiceData, Original = content },
            Country = new EInvoiceCountryData
            {
                Hungary = new EInvoiceHungaryData
                {
                    Category = detail?.Element(DataNs + "invoiceCategory").Value() ?? "NORMAL",
                    Appearance = detail?.Element(DataNs + "invoiceAppearance").Value() ?? "UNKNOWN",
                    Operation = reference == null ? "CREATE" : "MODIFY",
                    ModificationIndex = int.TryParse(reference?.Element(DataNs + "modificationIndex").Value(), out var index) ? index : null,
                    ModifyWithoutMaster = reference?.Element(DataNs + "modifyWithoutMaster").Value() == "true",
                    CustomerVatStatus = status
                }
            }
        };

        if (document.Currency != "HUF")
        {
            document.TaxCurrency = "HUF";
            document.TaxCurrencyRate = EInvoiceXml.ParseDecimal(detail?.Element(DataNs + "exchangeRate").Value());
        }

        if (EInvoiceXml.ParseDate(detail?.Element(DataNs + "invoiceDeliveryDate").Value()) is { } delivered)
            document.Delivery = new EInvoiceDelivery { Date = delivered };
        if (detail?.Element(DataNs + "paymentMethod").Value() is { } method)
            document.PaymentInstructions.Add(new EInvoicePaymentInstruction { MeansCode = MeansCode(method) });
        if (head?.Element(DataNs + "supplierInfo")?.Element(DataNs + "supplierBankAccountNumber").Value() is { } account)
        {
            var instruction = document.PaymentInstructions.FirstOrDefault() ?? new EInvoicePaymentInstruction();
            if (document.PaymentInstructions.Count == 0)
                document.PaymentInstructions.Add(instruction);
            instruction.CreditTransfers.Add(new EInvoiceCreditTransfer { AccountId = account });
        }

        if (reference != null)
            document.TypeCode = EInvoiceTypeCodes.Corrected;

        var gross = 0m;
        foreach (var part in parts)
        {
            if (part.Element(DataNs + "invoiceReference")?.Element(DataNs + "originalInvoiceNumber").Value() is { } original)
                document.PrecedingInvoices.Add(new EInvoicePrecedingInvoice { Number = original });
            foreach (var line in part.Element(DataNs + "invoiceLines")?.Elements(DataNs + "line") ?? [])
                document.Lines.Add(Line(line));
            gross += Summary(part.Element(DataNs + "invoiceSummary"), document);
        }

        document.Totals.LineNetTotal = document.Lines.Sum(l => l.NetAmount);
        document.Totals.TaxInclusive = gross;
        document.Totals.Payable = gross;
        return document;
    }

    private static EInvoiceParty Supplier(XElement? info) => new()
    {
        Name = info?.Element(DataNs + "supplierName").Value() ?? string.Empty,
        TaxRegistrationId = TaxNumber(info?.Element(DataNs + "supplierTaxNumber"))?.ToString(),
        VatId = info?.Element(DataNs + "communityVatNumber").Value(),
        Address = Address(info?.Element(DataNs + "supplierAddress"))
    };

    private static EInvoiceParty Customer(XElement? info, string status)
    {
        var vat = info?.Element(DataNs + "customerVatData");
        return new EInvoiceParty
        {
            Name = info?.Element(DataNs + "customerName").Value() ?? string.Empty,
            TaxRegistrationId = TaxNumber(vat?.Element(DataNs + "customerTaxNumber"))?.ToString(),
            VatId = vat?.Element(DataNs + "communityVatNumber").Value() ?? vat?.Element(DataNs + "thirdStateTaxId").Value(),
            Address = Address(info?.Element(DataNs + "customerAddress")),
            IsConsumer = status == "PRIVATE_PERSON"
        };
    }

    private static NavTaxNumber? TaxNumber(XElement? element)
    {
        var id = element?.Element(BaseNs + "taxpayerId").Value();
        return id == null ? null : new NavTaxNumber(id, element!.Element(BaseNs + "vatCode").Value(), element.Element(BaseNs + "countyCode").Value());
    }

    private static EInvoiceAddress Address(XElement? element)
    {
        var simple = element?.Element(BaseNs + "simpleAddress");
        var detailed = element?.Element(BaseNs + "detailedAddress");
        var address = simple ?? detailed;
        if (address == null)
            return new EInvoiceAddress();
        var street = simple != null
            ? simple.Element(BaseNs + "additionalAddressDetail").Value()
            : string.Join(" ", new[] { "streetName", "publicPlaceCategory", "number", "building", "staircase", "floor", "door" }
                .Select(n => address.Element(BaseNs + n).Value()).Where(v => v != null));
        return new EInvoiceAddress
        {
            Line1 = string.IsNullOrWhiteSpace(street) ? null : street,
            City = address.Element(BaseNs + "city").Value(),
            PostCode = address.Element(BaseNs + "postalCode").Value(),
            Subdivision = address.Element(BaseNs + "region").Value(),
            CountryCode = address.Element(BaseNs + "countryCode").Value() ?? string.Empty
        };
    }

    private static EInvoiceLine Line(XElement line)
    {
        var normal = line.Element(DataNs + "lineAmountsNormal");
        var simplified = line.Element(DataNs + "lineAmountsSimplified");
        var (category, rate) = Category(normal?.Element(DataNs + "lineVatRate") ?? simplified?.Element(DataNs + "lineVatRate"));
        var quantity = EInvoiceXml.ParseDecimal(line.Element(DataNs + "quantity").Value()) ?? 1m;
        var net = EInvoiceXml.ParseDecimal(normal?.Element(DataNs + "lineNetAmountData")?.Element(DataNs + "lineNetAmount").Value());
        if (net == null && simplified != null)
        {
            var gross = EInvoiceXml.ParseDecimal(simplified.Element(DataNs + "lineGrossAmountSimplified").Value()) ?? 0m;
            net = Math.Round(gross / (1m + (rate ?? 0m) / 100m), 2, MidpointRounding.AwayFromZero);
        }

        var unit = line.Element(DataNs + "unitOfMeasure").Value();
        return new EInvoiceLine
        {
            Id = line.Element(DataNs + "lineNumber").Value() ?? string.Empty,
            Name = line.Element(DataNs + "lineDescription").Value() ?? string.Empty,
            Quantity = quantity,
            UnitCode = UnitCode(unit, line.Element(DataNs + "unitOfMeasureOwn").Value()),
            NetPrice = EInvoiceXml.ParseDecimal(line.Element(DataNs + "unitPrice").Value()) ?? (quantity == 0 ? 0m : (net ?? 0m) / quantity),
            NetAmount = net ?? 0m,
            VatCategory = category,
            VatRate = rate
        };
    }

    /// <summary>Adds one part's VAT rows and totals to the document and returns that part's gross amount.</summary>
    private static decimal Summary(XElement? summary, EInvoiceDocument document)
    {
        decimal net, vat;
        var normal = summary?.Element(DataNs + "summaryNormal");
        if (normal != null)
        {
            foreach (var group in normal.Elements(DataNs + "summaryByVatRate"))
            {
                var (category, rate) = Category(group.Element(DataNs + "vatRate"));
                var vatRate = group.Element(DataNs + "vatRate");
                document.VatBreakdown.Add(new EInvoiceVatBreakdown
                {
                    Category = category,
                    Rate = rate ?? 0m,
                    TaxableAmount = EInvoiceXml.ParseDecimal(group.Element(DataNs + "vatRateNetData")?.Element(DataNs + "vatRateNetAmount").Value()) ?? 0m,
                    TaxAmount = EInvoiceXml.ParseDecimal(group.Element(DataNs + "vatRateVatData")?.Element(DataNs + "vatRateVatAmount").Value()) ?? 0m,
                    ExemptionReason = vatRate?.Descendants(DataNs + "reason").FirstOrDefault().Value(),
                    ExemptionReasonCode = vatRate?.Descendants(DataNs + "case").FirstOrDefault().Value()
                });
            }

            net = EInvoiceXml.ParseDecimal(normal.Element(DataNs + "invoiceNetAmount").Value()) ?? 0m;
            vat = EInvoiceXml.ParseDecimal(normal.Element(DataNs + "invoiceVatAmount").Value()) ?? 0m;
            if (document.TaxCurrency != null && EInvoiceXml.ParseDecimal(normal.Element(DataNs + "invoiceVatAmountHUF").Value()) is { } forints)
                document.Totals.TaxTotalInTaxCurrency = (document.Totals.TaxTotalInTaxCurrency ?? 0m) + forints;
        }
        else
        {
            var rows = new List<EInvoiceVatBreakdown>();
            foreach (var group in summary?.Elements(DataNs + "summarySimplified") ?? [])
            {
                var (category, rate) = Category(group.Element(DataNs + "vatRate"));
                var gross = EInvoiceXml.ParseDecimal(group.Element(DataNs + "vatContentGrossAmount").Value()) ?? 0m;
                var rowNet = Math.Round(gross / (1m + (rate ?? 0m) / 100m), 2, MidpointRounding.AwayFromZero);
                rows.Add(new EInvoiceVatBreakdown { Category = category, Rate = rate ?? 0m, TaxableAmount = rowNet, TaxAmount = gross - rowNet });
            }

            document.VatBreakdown.AddRange(rows);
            net = rows.Sum(b => b.TaxableAmount);
            vat = rows.Sum(b => b.TaxAmount);
        }

        document.Totals.TaxExclusive += net;
        document.Totals.TaxTotal += vat;
        return EInvoiceXml.ParseDecimal(summary?.Element(DataNs + "summaryGrossData")?.Element(DataNs + "invoiceGrossAmount").Value()) ?? net + vat;
    }

    /// <summary>The EN 16931 category and percentage for one of NAV's VAT rate choices.</summary>
    private static (string Category, decimal? Rate) Category(XElement? vatRate)
    {
        var choice = vatRate?.Elements().FirstOrDefault();
        if (choice == null)
            return (EInvoiceVatCategories.Standard, null);
        var fraction = EInvoiceXml.ParseDecimal(choice.Value());
        return choice.Name.LocalName switch
        {
            "vatPercentage" => fraction is > 0 ? (EInvoiceVatCategories.Standard, fraction * 100m) : (EInvoiceVatCategories.Zero, 0m),
            "vatContent" => fraction is > 0 and < 1 ? (EInvoiceVatCategories.Standard, Math.Round(fraction.Value / (1m - fraction.Value) * 100m, 0)) : (EInvoiceVatCategories.Zero, 0m),
            "vatAmountMismatch" => (EInvoiceVatCategories.Standard, (EInvoiceXml.ParseDecimal(choice.Element(DataNs + "vatRate").Value()) ?? 0m) * 100m),
            "vatDomesticReverseCharge" => (EInvoiceVatCategories.ReverseCharge, 0m),
            "vatExemption" => choice.Element(DataNs + "case").Value() switch
            {
                "KBAET" or "KBAUK" => (EInvoiceVatCategories.IntraCommunity, 0m),
                "EAM" => (EInvoiceVatCategories.Export, 0m),
                _ => (EInvoiceVatCategories.Exempt, 0m)
            },
            "vatOutOfScope" => choice.Element(DataNs + "case").Value() switch
            {
                "EUFAD37" or "EUFADE" or "EUE" => (EInvoiceVatCategories.ReverseCharge, 0m),
                _ => (EInvoiceVatCategories.OutOfScope, 0m)
            },
            _ => (EInvoiceVatCategories.OutOfScope, 0m)
        };
    }

    private static string MeansCode(string method) => method switch
    {
        "CASH" => "10",
        "TRANSFER" => "30",
        "CARD" => "48",
        _ => "ZZZ"
    };

    private static string UnitCode(string? unit, string? own) => unit switch
    {
        "PIECE" => "C62",
        "KILOGRAM" => "KGM",
        "TON" => "TNE",
        "KWH" => "KWH",
        "DAY" => "DAY",
        "HOUR" => "HUR",
        "MINUTE" => "MIN",
        "MONTH" => "MON",
        "LITER" => "LTR",
        "KILOMETER" => "KMT",
        "CUBIC_METER" => "MTQ",
        "METER" => "MTR",
        "LINEAR_METER" => "LM",
        "CARTON" => "XCT",
        "PACK" => "XPK",
        _ => string.IsNullOrWhiteSpace(own) ? "C62" : own.Trim()
    };
}
