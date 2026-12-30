using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Validation;

namespace ArgoBooks.Core.Services.India;

/// <summary>Whether the place of supply is the seller's own state, another state, or outside India.</summary>
public enum IndiaSupplyKind
{
    SameState,
    OtherState,
    Export
}

/// <summary>Whether an invoice's goods need an e-way bill: their value with tax, the limit it is held against, and whether that limit is confirmed.</summary>
public sealed record EwayBillCheck(bool HasGoods, decimal GoodsValue, decimal Limit, bool LimitChecked, bool Needed);

/// <summary>What an Indian company's invoice prints and asks for: its document kind, place of supply, line codes, e-way bill and the particulars the law requires.</summary>
public static class IndiaInvoices
{
    private const string Country = "IN";

    public const string ExportCodeId = "export";

    public const string ReverseChargeCodeId = "reverse-charge-sale";

    /// <summary>Rule 46(e): from this taxable value a consumer's invoice must carry their name, address and state.</summary>
    public const decimal ConsumerDetailsAmount = 50_000m;

    /// <summary>SAC codes for services all start with 99, so any other code is goods.</summary>
    private const string ServicePrefix = "99";

    public static string CodeId(string id) => $"{Country}:{id}";

    /// <summary>The state the business is registered in: its GSTIN's, or its address's when it has no GSTIN.</summary>
    public static GstState? HomeState(CompanyData data) =>
        GstStates.ForGstin(IndiaCompany.Gstin(data)) ?? GstStates.ForRegion(data.Settings.Company.ProvinceState);

    /// <summary>The customer's GSTIN, in capitals without spaces, or null when their tax number is not one.</summary>
    public static string? CustomerGstin(Customer? customer)
    {
        var number = IndianIds.Clean(customer?.TaxNumber);
        return number.Length == 15 && GstStates.ForGstin(number) != null ? number : null;
    }

    public static bool IsAbroad(Address? address) =>
        address != null && !string.IsNullOrWhiteSpace(address.Country) && !CraFormat.IsIndia(address.Country);

    /// <summary>The customer's state: their GSTIN's, or their address's; null for a customer abroad or one with no state.</summary>
    public static GstState? CustomerState(Customer? customer) =>
        GstStates.ForGstin(CustomerGstin(customer)) ?? (IsAbroad(customer?.Address) ? null : GstStates.ForRegion(customer?.Address?.State));

    public static GstState ExportPlace => GstStates.ByCode(GstStates.OtherCountryCode)!;

    /// <summary>Where a sale is supplied unless the owner picks otherwise: a registered buyer's own state, then the ship-to address, then the customer's, outside India for a customer abroad, and the business's own state when nothing says.</summary>
    public static GstState DefaultPlaceOfSupply(Customer? customer, Address? shipTo, GstState home)
    {
        // Goods sent elsewhere on a registered buyer's instruction are supplied where that buyer is (IGST Act section 10(1)(b)).
        if (GstStates.ForGstin(CustomerGstin(customer)) is { } buyerState)
            return buyerState;
        if (shipTo != null && IsAbroad(shipTo))
            return ExportPlace;
        if (shipTo != null && GstStates.ForRegion(shipTo.State) is { } shipState)
            return shipState;
        if (IsAbroad(customer?.Address))
            return ExportPlace;
        return CustomerState(customer) ?? home;
    }

    /// <summary>The invoice's place of supply: the one saved on it, the place its tax was worked out for, or the default.</summary>
    public static GstState PlaceOfSupply(Invoice invoice, Customer? customer, GstState home)
    {
        if (GstStates.ByCode(invoice.India?.PlaceOfSupply) is { } saved)
            return saved;
        if (invoice.SupplyPlace is { Country.Length: > 0 } place)
        {
            if (!string.Equals(place.Country, Country, StringComparison.OrdinalIgnoreCase))
                return ExportPlace;
            if (GstStates.ForRegion(place.Region) is { } region)
                return region;
        }
        return DefaultPlaceOfSupply(customer, invoice.India?.ShipTo, home);
    }

    public static IndiaSupplyKind SupplyKind(GstState place, GstState home) =>
        place.Code == GstStates.OtherCountryCode ? IndiaSupplyKind.Export
        : place.Code == home.Code ? IndiaSupplyKind.SameState
        : IndiaSupplyKind.OtherState;

    /// <summary>Where the tax chooser places a sale supplied in <paramref name="place"/>.</summary>
    public static SupplyPlace SupplyPlaceOf(GstState place) =>
        place.IsoCode is { } iso ? new SupplyPlace { Country = Country, Region = iso } : new SupplyPlace { Country = "ZZ" };

    /// <summary>The document a sale starts as: an invoice without GST registration, a bill of supply for a composition dealer or exempt lines alone, otherwise a tax invoice.</summary>
    public static IndiaDocumentKind DefaultKind(CompanyData data, IEnumerable<string?> lineCodeIds, SalesTaxRulesService rules)
    {
        if (IndiaCompany.GstRegistration(data) == null)
            return IndiaDocumentKind.Invoice;
        var agency = rules.For(Country)?.Agency(IndiaCompany.GstAgencyId);
        return agency != null && InvoiceParticulars.DocumentKind(data, agency, lineCodeIds, rules) == "billOfSupply"
            ? IndiaDocumentKind.BillOfSupply
            : IndiaDocumentKind.TaxInvoice;
    }

    /// <summary>True when the code charges GST on the invoice, which a bill of supply cannot do.</summary>
    public static bool ChargesGst(string? codeId) =>
        RateInCode(codeId) is > 0;

    /// <summary>The GST rate a CGST and SGST or IGST code charges, 0 for an exempt or nil-rated code, and null for any other.</summary>
    public static decimal? RateInCode(string? codeId)
    {
        if (codeId == null || !codeId.StartsWith(Country + ":", StringComparison.Ordinal))
            return null;
        var id = codeId[(Country.Length + 1)..];
        if (id is IndiaGstRates.ExemptCodeId or IndiaGstRates.NilRatedCodeId)
            return 0m;
        var number = id.StartsWith("cgst-sgst-", StringComparison.Ordinal) ? id["cgst-sgst-".Length..]
            : id.StartsWith("igst-", StringComparison.Ordinal) ? id["igst-".Length..]
            : null;
        return number != null && decimal.TryParse(number, NumberStyles.Number, CultureInfo.InvariantCulture, out var rate) ? rate : null;
    }

    /// <summary>True for a code of an exempt supply as CGST Act s.2(47) defines it: exempt or nil-rated, or outside GST like alcoholic liquor.</summary>
    public static bool IsExemptSupply(string? codeId) =>
        RateInCode(codeId) == 0m
        || codeId != null && codeId.StartsWith(Country + ":", StringComparison.Ordinal)
        && (codeId.EndsWith("-exempt", StringComparison.Ordinal) || codeId == Country + ":alcohol");

    /// <summary>A line's GST rate: its code's, else the one kept on the line, else its product's.</summary>
    public static decimal GstRate(LineItem line, Product? product) =>
        RateInCode(line.TaxCodeId) ?? line.GstRate ?? product?.India?.GstRate ?? 0m;

    public static string Hsn(LineItem line, Product? product) =>
        line.HsnCode ?? product?.India?.HsnCode ?? string.Empty;

    public static string? GstUnit(LineItem line, Product? product) =>
        line.GstUnit ?? product?.India?.GstUnit;

    /// <summary>True for a line of goods: its HSN code is not a service code, or with no code its product is not a service.</summary>
    public static bool IsGoods(LineItem line, Product? product)
    {
        var hsn = Hsn(line, product).Trim();
        if (hsn.Length > 0)
            return !hsn.StartsWith(ServicePrefix, StringComparison.Ordinal);
        return product != null && product.ItemType != "Service";
    }

    /// <summary>The line's amount before GST, taking the tax out when prices include it.</summary>
    public static decimal Taxable(LineItem line, decimal rate, bool pricesIncludeTax) =>
        pricesIncludeTax && rate > 0 ? Math.Round(line.Subtotal * 100m / (100m + rate), 2, MidpointRounding.AwayFromZero) : line.Subtotal;

    /// <summary>One tax's share of the GST inside a price that includes it: CGST and SGST each take half, IGST takes all.</summary>
    public static decimal TaxInside(decimal gross, decimal rate, decimal share) =>
        Math.Round(gross * rate * share / (100m + rate), 2, MidpointRounding.AwayFromZero);

    /// <summary>Each line's amount before GST, for an invoice whose taxes take <paramref name="shares"/> of the rate.</summary>
    public static decimal[] Taxables(IReadOnlyList<(LineItem Line, decimal Rate)> lines, bool pricesIncludeTax, IReadOnlyList<decimal> shares)
    {
        var taxables = lines.Select(l => Taxable(l.Line, l.Rate, pricesIncludeTax)).ToArray();
        if (!pricesIncludeTax)
            return taxables;
        // The books take the tax out of each rate's whole amount, so the paisa the lines lose to rounding goes on the rate's largest line.
        foreach (var rate in Enumerable.Range(0, lines.Count).GroupBy(i => lines[i].Rate).Where(g => g.Key != 0))
        {
            var gross = rate.Sum(i => lines[i].Line.Subtotal);
            var leftover = gross - shares.Sum(s => TaxInside(gross, rate.Key, s)) - rate.Sum(i => taxables[i]);
            taxables[rate.MaxBy(i => taxables[i])] += leftover;
        }
        return taxables;
    }

    /// <summary>Whether the goods on an invoice need an e-way bill: goods with tax over the limit, which inside one state is that state's own where it set one.</summary>
    public static EwayBillCheck EwayBill(IEnumerable<(LineItem Line, Product? Product)> lines, bool pricesIncludeTax, bool chargesGst,
        GstState home, GstState destination, EwayBillRule rule)
    {
        var goods = lines.Where(l => IsGoods(l.Line, l.Product)).ToList();
        // The value leaves out exempt goods sold with taxable ones (CGST Rules, rule 138(1), Explanation 2).
        var value = goods.Where(l => !IsExemptSupply(l.Line.TaxCodeId)).Sum(l =>
        {
            // The consignment value counts only the GST the document charges (CGST Rules, rule 138(1), Explanation 2).
            var rate = chargesGst ? GstRate(l.Line, l.Product) : 0m;
            var taxable = Taxable(l.Line, rate, pricesIncludeTax);
            return taxable + Math.Round(taxable * rate / 100m, 2, MidpointRounding.AwayFromZero);
        });
        var withinState = destination.Code == home.Code;
        var limit = rule.LimitFor(withinState, home.IsoCode);
        return new EwayBillCheck(goods.Count > 0, value, limit.Limit, limit.Checked && rule.Checked, goods.Count > 0 && value > limit.Limit);
    }

    /// <summary>The first line, counted from 1, that has no HSN code on an invoice to a business, or null when every line has one.</summary>
    public static int? LineMissingHsn(IReadOnlyList<(LineItem Line, Product? Product)> lines, bool toBusiness)
    {
        if (!toBusiness)
            return null;
        for (var i = 0; i < lines.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(Hsn(lines[i].Line, lines[i].Product)))
                return i + 1;
        }
        return null;
    }

    /// <summary>True when a sale to a consumer of ₹50,000 or more lacks the address and state the invoice must then print.</summary>
    public static bool NeedsConsumerAddress(Customer? customer, decimal taxableRupees, IndiaSupplyKind supply)
    {
        if (customer == null || CustomerGstin(customer) != null || supply == IndiaSupplyKind.Export || taxableRupees < ConsumerDetailsAmount)
            return false;
        var address = customer.Address;
        return address == null || string.IsNullOrWhiteSpace(address.Street) || GstStates.ForRegion(address.State) == null;
    }

    /// <summary>
    /// What an Indian company's invoice prints besides the invoice itself, or null for any other company and for one whose state is unknown.
    /// </summary>
    public static IndiaInvoiceDetails? Details(Invoice invoice, CompanyData data, SalesTaxRulesService rules, Func<string, string, DateTime, decimal?> rate)
    {
        if (!IndiaCompany.Is(data) || HomeState(data) is not { } home || HasWholeInvoiceCharges(invoice))
            return null;

        var registration = IndiaCompany.GstRegistration(data);
        var customer = data.GetCustomer(invoice.CustomerId);
        var products = invoice.LineItems.Select(l => l.ProductId is { Length: > 0 } id ? data.GetProduct(id) : null).ToList();
        var place = PlaceOfSupply(invoice, customer, home);
        var export = place.Code == GstStates.OtherCountryCode;
        var kind = registration == null ? IndiaDocumentKind.Invoice
            : invoice.India?.Kind ?? DefaultKind(data, invoice.LineItems.Select(l => l.TaxCodeId), rules);
        var currency = string.IsNullOrEmpty(invoice.OriginalCurrency) ? "INR" : invoice.OriginalCurrency;
        var gstin = CustomerGstin(customer);
        var transport = invoice.India;
        var tcs = SalesTcs.Marks(data, customer, invoice.LineItems.Select((l, i) => (l, products[i])).ToList(), currency, kind);

        return new IndiaInvoiceDetails
        {
            Kind = kind,
            Gstin = IndiaCompany.Gstin(data),
            State = home,
            IsComposition = registration != null && IndiaCompany.IsComposition(registration),
            PartyGstin = gstin,
            PartyPan = gstin == null && IndianIds.IsPan(customer?.TaxNumber) ? IndianIds.Clean(customer?.TaxNumber) : null,
            PartyState = export ? null : CustomerState(customer),
            PlaceOfSupply = place,
            ReverseCharge = transport?.ReverseCharge
                            ?? (invoice.LineItems.Count > 0 && invoice.LineItems.All(l => l.TaxCodeId == CodeId(ReverseChargeCodeId))),
            Lines = invoice.LineItems.Select((l, i) => new IndiaLineDetails(Hsn(l, products[i]), GstUnit(l, products[i]), GstRate(l, products[i]), Tcs: tcs[i])).ToList(),
            UpiId = data.Settings.Company.India?.UpiId is { Length: > 0 } upi ? upi.Trim() : null,
            EwayBillNumber = Blank(transport?.EwayBillNumber),
            VehicleNumber = Blank(transport?.VehicleNumber),
            LutNumber = export && registration != null ? IndiaCompany.LutFor(registration, invoice.IssueDate) : null,
            PortCode = export ? Blank(transport?.PortCode) : null,
            ShippingBillNumber = export ? Blank(transport?.ShippingBillNumber) : null,
            ShippingBillDate = export ? transport?.ShippingBillDate : null,
            ShipTo = transport?.ShipTo,
            RupeeRate = export && !MoneyFormat.IsRupees(currency) ? rate(currency, "INR", invoice.IssueDate) : null
        };
    }

    /// <summary>What is left of each line once the whole invoice's discount comes off, as a share of the line: 1 with no discount.</summary>
    public static decimal AfterDiscount(decimal subtotal, decimal discountAmount, bool discountIsPercent) =>
        subtotal > 0 ? (subtotal - InvoiceMath.Discount(subtotal, discountAmount, discountIsPercent)) / subtotal : 1m;

    /// <summary>True for a discount, fee, shipping or deposit on the whole invoice, which the line-by-line Indian layout cannot add up, so the standard layout prints it.</summary>
    public static bool HasWholeInvoiceCharges(Invoice invoice) =>
        invoice.DiscountAmount != 0 || invoice.CustomFeeAmount != 0 || invoice.ShippingAmount != 0 || invoice.SecurityDeposit != 0;

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
