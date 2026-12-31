using System.Xml.Linq;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Codes;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Syntax;
using ArgoBooks.Core.Services.InvoiceTemplates;
using static ArgoBooks.Core.EInvoicing.Nav.NavXml;

namespace ArgoBooks.Core.EInvoicing.Nav;

/// <summary>One of NAV's VAT rate choices (VatRateType), as a line and the summary carry it.</summary>
public sealed record NavVatRate(string Kind, decimal? Percent, string? Case, string? Reason)
{
    public const string Percentage = "percentage";
    public const string Exemption = "vatExemption";
    public const string OutOfScope = "vatOutOfScope";
    public const string DomesticReverseCharge = "vatDomesticReverseCharge";
    public const string NoVatCharge = "noVatCharge";

    public string Key => $"{Kind}|{Percent}|{Case}";

    public XElement Element(XName name) => Kind switch
    {
        Exemption or OutOfScope => new XElement(name, new XElement(DataNs + Kind, new XElement(DataNs + "case", Case), new XElement(DataNs + "reason", Reason))),
        DomesticReverseCharge or NoVatCharge => new XElement(name, new XElement(DataNs + Kind, "true")),
        _ => new XElement(name, new XElement(DataNs + "vatPercentage", Fraction(Percent ?? 0m)))
    };

    /// <summary>The rate for a tax code's navCase, or for the EN 16931 category when the code has none.</summary>
    public static NavVatRate For(CompanyData? data, DateOnly date, string? taxCodeId, string category, decimal? rate, string? reason, bool domesticBuyer)
    {
        var block = data == null ? null : TaxCodeEInvoices.For(data, taxCodeId, date.ToDateTime(TimeOnly.MinValue));
        var navCase = block?.NavCase ?? DefaultCase(category, domesticBuyer);
        var parts = navCase.Split(':', 2);
        var text = Cut(block?.VatexReason ?? reason, 200);
        return parts[0] switch
        {
            Exemption => new NavVatRate(Exemption, null, parts.Length > 1 ? parts[1] : "TAM", text ?? ExemptText),
            OutOfScope => new NavVatRate(OutOfScope, null, parts.Length > 1 ? parts[1] : "ATK", text ?? OutOfScopeText),
            DomesticReverseCharge => new NavVatRate(DomesticReverseCharge, null, null, null),
            NoVatCharge => new NavVatRate(NoVatCharge, null, null, null),
            _ => new NavVatRate(Percentage, rate ?? 0m, null, null)
        };
    }

    private static string DefaultCase(string category, bool domesticBuyer) => category switch
    {
        EInvoiceVatCategories.Exempt => "vatExemption:TAM",
        EInvoiceVatCategories.ReverseCharge => domesticBuyer ? DomesticReverseCharge : "vatOutOfScope:EUFAD37",
        EInvoiceVatCategories.IntraCommunity => "vatExemption:KBAET",
        EInvoiceVatCategories.Export => "vatExemption:EAM",
        EInvoiceVatCategories.OutOfScope => "vatOutOfScope:ATK",
        _ => Percentage
    };

    // NAV's reason texts are Hungarian legal wording that the tax office reads, so they are not translated.
    private const string ExemptText = "Adómentes";
    private const string OutOfScopeText = "Áfa tárgyát nem képező";
}

/// <summary>Writes NAV's invoiceData 3.0 (invoiceData.xsd), the XML a Hungarian invoice, modification or cancellation is reported in.</summary>
public static class NavInvoiceDataWriter
{
    public static byte[] Write(CompanyData? data, EInvoiceDocument document) => EInvoiceXml.Save(Build(data, document));

    public static XDocument Build(CompanyData? data, EInvoiceDocument d)
    {
        var hu = d.Country.Hungary ?? new EInvoiceHungaryData();
        var rate = ExchangeRate(d);
        var domestic = hu.CustomerVatStatus == "DOMESTIC";
        var lines = Lines(data, d, hu, rate, domestic).ToList();

        var invoice = new XElement(DataNs + "invoice",
            Reference(d, hu),
            new XElement(DataNs + "invoiceHead", Supplier(d), Customer(d, hu), Detail(data, d, hu, rate)),
            lines.Count == 0 ? null : new XElement(DataNs + "invoiceLines", new XElement(DataNs + "mergedItemIndicator", "false"), lines),
            Summary(data, d, rate, domestic));

        return new XDocument(new XDeclaration("1.0", "UTF-8", null),
            new XElement(DataNs + "InvoiceData",
                new XAttribute(XNamespace.Xmlns + "base", BaseNs.NamespaceName),
                new XAttribute(XNamespace.Xmlns + "common", CommonNs.NamespaceName),
                new XElement(DataNs + "invoiceNumber", Cut(d.Number, 50)),
                new XElement(DataNs + "invoiceIssueDate", EInvoiceXml.Date(d.IssueDate)),
                new XElement(DataNs + "completenessIndicator", "false"),
                new XElement(DataNs + "invoiceMain", invoice)));
    }

    /// <summary>The rate exchangeRate carries: 1 for a forint invoice, otherwise the MNB rate the invoice's forint VAT was worked out with.</summary>
    public static decimal ExchangeRate(EInvoiceDocument d)
    {
        if (string.Equals(d.Currency, "HUF", StringComparison.OrdinalIgnoreCase))
            return 1m;
        if (d.TaxCurrencyRate is > 0 and var rate)
            return rate;
        return d.Totals.TaxTotal != 0 && d.Totals.TaxTotalInTaxCurrency is { } huf ? Math.Round(huf / d.Totals.TaxTotal, 6) : 1m;
    }

    /// <summary>How many line elements a document's report holds, which the next modification's line references continue from.</summary>
    public static int LineCount(EInvoiceDocument d) => d.Lines.Count + d.AllowancesCharges.Count;

    private static XElement? Reference(EInvoiceDocument d, EInvoiceHungaryData hu)
    {
        if (hu.Operation == "CREATE" || d.PrecedingInvoices.Count == 0)
            return null;
        return new XElement(DataNs + "invoiceReference",
            new XElement(DataNs + "originalInvoiceNumber", Cut(d.PrecedingInvoices[0].Number, 50)),
            new XElement(DataNs + "modifyWithoutMaster", hu.ModifyWithoutMaster ? "true" : "false"),
            new XElement(DataNs + "modificationIndex", hu.ModificationIndex ?? 1));
    }

    private static XElement Supplier(EInvoiceDocument d)
    {
        var seller = d.Seller;
        var number = NavTaxNumber.Parse(seller.TaxRegistrationId) ?? NavTaxNumber.Parse(seller.VatId) ?? new NavTaxNumber("00000000", null, null);
        var community = CommunityVat(seller.VatId) ?? (number.IsFull ? "HU" + number.TaxpayerId : null);
        return new XElement(DataNs + "supplierInfo",
            new XElement(DataNs + "supplierTaxNumber", number.Elements()),
            community == null ? null : new XElement(DataNs + "communityVatNumber", community),
            new XElement(DataNs + "supplierName", Cut(seller.Name, 512) ?? "-"),
            new XElement(DataNs + "supplierAddress", Address(seller.Address, "HU")),
            BankAccount(d) is { } account ? new XElement(DataNs + "supplierBankAccountNumber", account) : null);
    }

    private static XElement? Customer(EInvoiceDocument d, EInvoiceHungaryData hu)
    {
        var buyer = d.Buyer;
        if (hu.CustomerVatStatus == "PRIVATE_PERSON")
            return new XElement(DataNs + "customerInfo", new XElement(DataNs + "customerVatStatus", "PRIVATE_PERSON"));

        XElement? vatData = null;
        if (hu.CustomerVatStatus == "DOMESTIC")
        {
            if ((NavTaxNumber.Parse(buyer.TaxRegistrationId) ?? NavTaxNumber.Parse(buyer.VatId)) is { } number)
                vatData = new XElement(DataNs + "customerVatData", new XElement(DataNs + "customerTaxNumber", number.Elements()));
        }
        else if (CommunityVat(buyer.VatId) is { } community && !community.StartsWith("HU", StringComparison.Ordinal) && IsEu(community[..2]))
        {
            vatData = new XElement(DataNs + "customerVatData", new XElement(DataNs + "communityVatNumber", community));
        }
        else if (Cut(buyer.VatId ?? buyer.TaxRegistrationId, 50) is { } foreign)
        {
            vatData = new XElement(DataNs + "customerVatData", new XElement(DataNs + "thirdStateTaxId", foreign));
        }

        return new XElement(DataNs + "customerInfo",
            new XElement(DataNs + "customerVatStatus", hu.CustomerVatStatus),
            vatData,
            Cut(buyer.Name, 512) is { } name ? new XElement(DataNs + "customerName", name) : null,
            string.IsNullOrWhiteSpace(buyer.Address.City) ? null : new XElement(DataNs + "customerAddress", Address(buyer.Address, null)));
    }

    private static XElement Detail(CompanyData? data, EInvoiceDocument d, EInvoiceHungaryData hu, decimal rate)
    {
        var period = d.InvoicePeriod is { Start: { } start, End: { } end } ? (Start: start, End: end) : ((DateOnly Start, DateOnly End)?)null;
        var cashBasis = data != null && InvoiceParticulars.CashBasisNotes(data).Any();
        return new XElement(DataNs + "invoiceDetail",
            new XElement(DataNs + "invoiceCategory", hu.Category),
            new XElement(DataNs + "invoiceDeliveryDate", EInvoiceXml.Date(DeliveryDate(d))),
            period == null ? null : new XElement(DataNs + "invoiceDeliveryPeriodStart", EInvoiceXml.Date(period.Value.Start)),
            period == null ? null : new XElement(DataNs + "invoiceDeliveryPeriodEnd", EInvoiceXml.Date(period.Value.End)),
            new XElement(DataNs + "currencyCode", d.Currency.Trim().ToUpperInvariant()),
            new XElement(DataNs + "exchangeRate", Rate(rate)),
            PaymentMethod(d) is { } method ? new XElement(DataNs + "paymentMethod", method) : null,
            d.DueDate is { } due && hu.Operation == "CREATE" ? new XElement(DataNs + "paymentDate", EInvoiceXml.Date(due)) : null,
            cashBasis ? new XElement(DataNs + "cashAccountingIndicator", "true") : null,
            new XElement(DataNs + "invoiceAppearance", hu.Appearance),
            Conventional(d));
    }

    /// <summary>The day of supply: the delivery date, the tax point, the original's date for a change, or the issue date.</summary>
    public static DateOnly DeliveryDate(EInvoiceDocument d) =>
        d.Delivery?.Date ?? d.TaxPointDate ?? (d.PrecedingInvoices.Count > 0 ? d.PrecedingInvoices[0].IssueDate : null) ?? d.IssueDate;

    private static XElement? Conventional(EInvoiceDocument d)
    {
        var order = Cut(d.OrderReference, 100);
        var contract = Cut(d.ContractReference, 100);
        if (order == null && contract == null)
            return null;
        return new XElement(DataNs + "conventionalInvoiceInfo",
            order == null ? null : new XElement(DataNs + "orderNumbers", new XElement(DataNs + "orderNumber", order)),
            contract == null ? null : new XElement(DataNs + "contractNumbers", new XElement(DataNs + "contractNumber", contract)));
    }

    private static IEnumerable<XElement> Lines(CompanyData? data, EInvoiceDocument d, EInvoiceHungaryData hu, decimal rate, bool domestic)
    {
        var number = 0;
        var modification = hu.Operation != "CREATE";
        foreach (var line in d.Lines)
        {
            number++;
            var vat = NavVatRate.For(data, d.IssueDate, line.TaxCodeId, line.VatCategory, line.VatRate, ReasonFor(d, line.VatCategory, line.VatRate, line.TaxCodeId), domestic);
            var description = Cut(line.Name, 512) ?? Cut(line.Description, 512);
            var discount = line.AllowancesCharges.Where(a => !a.IsCharge).Sum(a => a.Amount);
            var (unit, own) = Unit(line.UnitCode);
            yield return new XElement(DataNs + "line",
                new XElement(DataNs + "lineNumber", number),
                modification ? LineReference(hu, number) : null,
                new XElement(DataNs + "lineExpressionIndicator", "true"),
                description == null ? null : new XElement(DataNs + "lineDescription", description),
                new XElement(DataNs + "quantity", Quantity(line.Quantity)),
                new XElement(DataNs + "unitOfMeasure", unit),
                own == null ? null : new XElement(DataNs + "unitOfMeasureOwn", own),
                new XElement(DataNs + "unitPrice", Quantity(line.NetPrice)),
                discount == 0 ? null : new XElement(DataNs + "lineDiscountData",
                    Cut(line.AllowancesCharges.FirstOrDefault(a => !a.IsCharge)?.Reason, 255) is { } why ? new XElement(DataNs + "discountDescription", why) : null,
                    new XElement(DataNs + "discountValue", Money(discount))),
                Amounts(line.NetAmount, vat, rate));
        }

        foreach (var ac in d.AllowancesCharges)
        {
            number++;
            var category = ac.VatCategory ?? EInvoiceVatCategories.Standard;
            var vat = NavVatRate.For(data, d.IssueDate, ac.TaxCodeId, category, ac.VatRate, ReasonFor(d, category, ac.VatRate, ac.TaxCodeId), domestic);
            yield return new XElement(DataNs + "line",
                new XElement(DataNs + "lineNumber", number),
                modification ? LineReference(hu, number) : null,
                new XElement(DataNs + "lineExpressionIndicator", "false"),
                new XElement(DataNs + "lineDescription", Cut(ac.Reason, 512) ?? (ac.IsCharge ? ChargeText : DiscountText)),
                Amounts(ac.IsCharge ? ac.Amount : -ac.Amount, vat, rate));
        }
    }

    /// <summary>The exemption reason the VAT breakdown gives a line's category, so each line and the summary carry the same text.</summary>
    private static string? ReasonFor(EInvoiceDocument d, string category, decimal? rate, string? taxCodeId) =>
        d.VatBreakdown.Where(b => b.Category == category && b.Rate == (rate ?? 0m))
            .OrderByDescending(b => b.TaxCodeId == taxCodeId)
            .Select(b => b.ExemptionReason).FirstOrDefault(r => !string.IsNullOrWhiteSpace(r));

    private static XElement LineReference(EInvoiceHungaryData hu, int number) =>
        new(DataNs + "lineModificationReference",
            new XElement(DataNs + "lineNumberReference", hu.LineNumberBase + number),
            new XElement(DataNs + "lineOperation", "CREATE"));

    private static XElement Amounts(decimal net, NavVatRate vat, decimal rate)
    {
        net = Math.Round(net, 2, MidpointRounding.AwayFromZero);
        var tax = vat.Kind == NavVatRate.Percentage ? Math.Round(net * (vat.Percent ?? 0m) / 100m, 2, MidpointRounding.AwayFromZero) : 0m;
        return new XElement(DataNs + "lineAmountsNormal",
            new XElement(DataNs + "lineNetAmountData",
                new XElement(DataNs + "lineNetAmount", Money(net)),
                new XElement(DataNs + "lineNetAmountHUF", Money(Huf(net, rate)))),
            vat.Element(DataNs + "lineVatRate"),
            new XElement(DataNs + "lineVatData",
                new XElement(DataNs + "lineVatAmount", Money(tax)),
                new XElement(DataNs + "lineVatAmountHUF", Money(Huf(tax, rate)))),
            new XElement(DataNs + "lineGrossAmountData",
                new XElement(DataNs + "lineGrossAmountNormal", Money(net + tax)),
                new XElement(DataNs + "lineGrossAmountNormalHUF", Money(Huf(net, rate) + Huf(tax, rate)))));
    }

    private static XElement Summary(CompanyData? data, EInvoiceDocument d, decimal rate, bool domestic)
    {
        var groups = d.VatBreakdown
            .Select(b => (Rate: NavVatRate.For(data, d.IssueDate, b.TaxCodeId, b.Category, b.Rate, b.ExemptionReason, domestic), b.TaxableAmount, b.TaxAmount))
            .GroupBy(g => g.Rate.Key)
            .Select(g => (g.First().Rate, Net: g.Sum(x => x.TaxableAmount), Tax: g.Sum(x => x.TaxAmount)))
            .ToList();
        if (groups.Count == 0)
            groups.Add((new NavVatRate(NavVatRate.Percentage, 0m, null, null), 0m, 0m));

        var byRate = groups.Select(g =>
        {
            var (netHuf, taxHuf) = (Huf(g.Net, rate), Huf(g.Tax, rate));
            return (Element: new XElement(DataNs + "summaryByVatRate",
                g.Rate.Element(DataNs + "vatRate"),
                new XElement(DataNs + "vatRateNetData",
                    new XElement(DataNs + "vatRateNetAmount", Money(g.Net)),
                    new XElement(DataNs + "vatRateNetAmountHUF", Money(netHuf))),
                new XElement(DataNs + "vatRateVatData",
                    new XElement(DataNs + "vatRateVatAmount", Money(g.Tax)),
                    new XElement(DataNs + "vatRateVatAmountHUF", Money(taxHuf))),
                new XElement(DataNs + "vatRateGrossData",
                    new XElement(DataNs + "vatRateGrossAmount", Money(g.Net + g.Tax)),
                    new XElement(DataNs + "vatRateGrossAmountHUF", Money(netHuf + taxHuf)))), netHuf, taxHuf);
        }).ToList();

        var net = groups.Sum(g => g.Net);
        var tax = groups.Sum(g => g.Tax);
        var netTotalHuf = byRate.Sum(b => b.netHuf);
        var taxTotalHuf = byRate.Sum(b => b.taxHuf);
        return new XElement(DataNs + "invoiceSummary",
            new XElement(DataNs + "summaryNormal",
                byRate.Select(b => b.Element),
                new XElement(DataNs + "invoiceNetAmount", Money(net)),
                new XElement(DataNs + "invoiceNetAmountHUF", Money(netTotalHuf)),
                new XElement(DataNs + "invoiceVatAmount", Money(tax)),
                new XElement(DataNs + "invoiceVatAmountHUF", Money(taxTotalHuf))),
            new XElement(DataNs + "summaryGrossData",
                new XElement(DataNs + "invoiceGrossAmount", Money(net + tax)),
                new XElement(DataNs + "invoiceGrossAmountHUF", Money(netTotalHuf + taxTotalHuf))));
    }

    private static decimal Huf(decimal amount, decimal rate) => Math.Round(amount * rate, 2, MidpointRounding.AwayFromZero);

    private static IEnumerable<XElement> Address(EInvoiceAddress address, string? fallbackCountry)
    {
        var country = (string.IsNullOrWhiteSpace(address.CountryCode) ? fallbackCountry ?? "HU" : address.CountryCode).Trim().ToUpperInvariant();
        var detail = Cut(string.Join(" ", new[] { address.Line1, address.Line2, address.Line3 }.Where(l => !string.IsNullOrWhiteSpace(l))), 255);
        yield return new XElement(BaseNs + "simpleAddress",
            new XElement(BaseNs + "countryCode", country),
            new XElement(BaseNs + "postalCode", PostalCode(address.PostCode)),
            new XElement(BaseNs + "city", Cut(address.City, 255) ?? "-"),
            new XElement(BaseNs + "additionalAddressDetail", detail ?? "-"));
    }

    /// <summary>The post code in PostalCodeType's form, or 0000 when there is none, as the specification allows for addresses without one.</summary>
    private static string PostalCode(string? text)
    {
        var code = new string((text ?? string.Empty).ToUpperInvariant().Where(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '-').ToArray()).Trim(' ', '-');
        return code.Length is >= 3 and <= 10 ? code : "0000";
    }

    private static string? CommunityVat(string? vatId)
    {
        var value = new string((vatId ?? string.Empty).ToUpperInvariant().Where(char.IsAsciiLetterOrDigit).ToArray());
        return value.Length is >= 4 and <= 15 && char.IsAsciiLetter(value[0]) && char.IsAsciiLetter(value[1]) ? value : null;
    }

    private static readonly HashSet<string> EuPrefixes =
        ["AT", "BE", "BG", "CY", "CZ", "DE", "DK", "EE", "EL", "ES", "FI", "FR", "HR", "HU", "IE", "IT", "LT", "LU", "LV", "MT", "NL", "PL", "PT", "RO", "SE", "SI", "SK", "XI"];

    public static bool IsEu(string prefix) => EuPrefixes.Contains(prefix.ToUpperInvariant());

    private static string? BankAccount(EInvoiceDocument d)
    {
        var account = d.PaymentInstructions.SelectMany(p => p.CreditTransfers).Select(t => t.AccountId.Replace(" ", string.Empty).ToUpperInvariant())
            .FirstOrDefault(a => a.Length > 0);
        if (account == null)
            return null;
        return System.Text.RegularExpressions.Regex.IsMatch(account, @"^([0-9]{8}-[0-9]{8}-[0-9]{8}|[0-9]{8}-[0-9]{8}|[A-Z]{2}[0-9]{2}[0-9A-Z]{11,30})$") ? account : null;
    }

    /// <summary>NAV's paymentMethod for the UNTDID 4461 code, or null when there is no payment instruction.</summary>
    private static string? PaymentMethod(EInvoiceDocument d) => d.PaymentInstructions.FirstOrDefault()?.MeansCode.Trim() switch
    {
        null => null,
        "10" => "CASH",
        "30" or "31" or "42" or "58" => "TRANSFER",
        "48" or "54" or "55" => "CARD",
        _ => "OTHER"
    };

    /// <summary>NAV's unit for a UN/ECE Recommendation 20 code, or OWN with the code itself.</summary>
    public static (string Unit, string? Own) Unit(string? code) => (code ?? string.Empty).Trim().ToUpperInvariant() switch
    {
        "C62" or "H87" or "EA" or "XPP" => ("PIECE", null),
        "KGM" => ("KILOGRAM", null),
        "TNE" => ("TON", null),
        "KWH" => ("KWH", null),
        "DAY" => ("DAY", null),
        "HUR" => ("HOUR", null),
        "MIN" => ("MINUTE", null),
        "MON" => ("MONTH", null),
        "LTR" => ("LITER", null),
        "KMT" => ("KILOMETER", null),
        "MTQ" => ("CUBIC_METER", null),
        "MTR" => ("METER", null),
        "LM" => ("LINEAR_METER", null),
        "CT" or "XCT" => ("CARTON", null),
        "PK" or "XPK" => ("PACK", null),
        "" => ("PIECE", null),
        var other => ("OWN", Cut(other, 50))
    };

    // Line texts for the document-level discount and charges; NAV shows them to the tax office in the report.
    private const string DiscountText = "Engedmény";
    private const string ChargeText = "Díj";
}
