using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Validation;

namespace ArgoBooks.Core.Services.India;

/// <summary>Why an invoice can't go in the e-way bill portal's upload file yet.</summary>
public enum EwayBillProblem
{
    None,
    /// <summary>An export's e-way bill runs to the port, which is picked on the portal.</summary>
    Export,
    HasNumber,
    NoCompanyPin,
    NoPartyPin,
    NoHsn,
    /// <summary>Neither a vehicle number nor the GSTIN of a transporter who will add it.</summary>
    NoVehicle
}

/// <summary>
/// The upload file for the e-way bill portal's bulk generation: one bill for each invoice, laid out as the portal's own Excel tool writes it.
/// </summary>
public static partial class EwayBillFile
{
    /// <summary>The format version the portal's bulk generation tool writes at the top of its files.</summary>
    public const string Version = "1.0.0621";

    private const int RoadTransport = 1;
    private const string Unregistered = "URP";
    private const string AddressCharacters = "@#-/,&.(*) ";
    private const int MaxDistanceKm = 4000;

    /// <summary>What keeps <paramref name="invoice"/> out of the file, or <see cref="EwayBillProblem.None"/>.</summary>
    public static EwayBillProblem ProblemWith(CompanyData data, Invoice invoice)
    {
        if (IndiaInvoices.HomeState(data) is not { } home || Sale.Of(data, invoice, home, (_, _, _) => 1m) is not { } sale)
            return EwayBillProblem.None;
        if (sale.IsExport)
            return EwayBillProblem.Export;
        if (!string.IsNullOrWhiteSpace(invoice.India?.EwayBillNumber))
            return EwayBillProblem.HasNumber;
        if (Pin(data.Settings.Company.PostalCode) == null)
            return EwayBillProblem.NoCompanyPin;
        if (Pin((sale.ShipTo ?? sale.Customer?.Address)?.ZipCode) == null)
            return EwayBillProblem.NoPartyPin;
        if (Goods(sale).Any(l => Hsn(l.Line, l.Product) == null))
            return EwayBillProblem.NoHsn;
        if (Vehicle(invoice.India?.VehicleNumber).Length == 0 && TransporterId(invoice.India?.Transporter).Length == 0)
            return EwayBillProblem.NoVehicle;
        return EwayBillProblem.None;
    }

    /// <summary>The file for <paramref name="invoices"/>, which should each have no problem; any in another currency count at <paramref name="rate"/>.</summary>
    public static string Build(CompanyData data, IEnumerable<Invoice> invoices, Func<string, string, DateTime, decimal?> rate)
    {
        var home = IndiaInvoices.HomeState(data) ?? throw new InvalidOperationException("The company's state is not known.");
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            json.WriteStartObject();
            json.WriteString("version", Version);
            json.WriteStartArray("billLists");
            foreach (var invoice in invoices)
            {
                if (Sale.Of(data, invoice, home, rate) is { } sale)
                    WriteBill(json, data, sale);
            }
            json.WriteEndArray();
            json.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteBill(Utf8JsonWriter json, CompanyData data, Sale sale)
    {
        var company = data.Settings.Company;
        var gstin = IndiaCompany.Gstin(data) ?? string.Empty;
        var invoice = sale.Invoice;
        var india = invoice.India;
        var date = invoice.IssueDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        var chargesGst = sale.Kind == IndiaDocumentKind.TaxInvoice && !sale.IsExport && india?.ReverseCharge != true;
        var sameState = sale.Place.Code == sale.Home.Code;
        var inclusive = invoice.PricesIncludeTax && chargesGst;
        var items = Goods(sale).Select(l =>
        {
            var rate = chargesGst ? IndiaInvoices.GstRate(l.Line, l.Product) : 0m;
            var taxable = Round(IndiaInvoices.Taxable(l.Line, rate, inclusive) * sale.ToRupees);
            var igstRate = sameState ? 0m : rate;
            var halfRate = sameState ? rate / 2 : 0m;
            return new Item(l.Line, l.Product, l.Number, taxable, halfRate, igstRate,
                Round(taxable * halfRate / 100), Round(taxable * igstRate / 100));
        }).ToList();

        var totalValue = items.Sum(i => i.Taxable);
        var cgst = items.Sum(i => i.HalfTax);
        var igst = items.Sum(i => i.Igst);
        var invoiceValue = Round(invoice.Total * sale.ToRupees);
        var to = sale.ShipTo ?? sale.Customer?.Address;
        var (fromAddr1, fromAddr2) = SplitAddress(company.Address);
        var (toAddr1, toAddr2) = SplitAddress(to?.Street);
        var fromPin = Pin(company.PostalCode) ?? 0;
        var toPin = Pin(to?.ZipCode) ?? 0;
        var km = india?.DistanceKm is > 0 and < MaxDistanceKm ? india.DistanceKm.Value : 0;
        // The portal can't measure a trip within one PIN code, so it needs a distance there.
        if (km == 0 && fromPin == toPin)
            km = 1;
        var transporterId = TransporterId(india?.Transporter);
        var transportDocument = Clean(india?.TransportDocument, 15, "-/. ");

        json.WriteStartObject();
        json.WriteString("userGstin", gstin);
        json.WriteString("supplyType", "O");
        json.WriteNumber("subSupplyType", 1);
        json.WriteString("subSupplyDesc", "");
        json.WriteString("docType", sale.Kind == IndiaDocumentKind.TaxInvoice ? "INV" : "BIL");
        json.WriteString("docNo", Clean(invoice.InvoiceNumber, 16, "/-"));
        json.WriteString("docDate", date);
        json.WriteNumber("transType", sale.ShipTo != null ? 2 : 1);
        json.WriteString("fromGstin", gstin);
        json.WriteString("fromTrdName", Clean(IndiaCompany.GstRegistration(data)?.India?.TradeName ?? company.Name, 100, AddressCharacters));
        json.WriteString("fromAddr1", fromAddr1);
        json.WriteString("fromAddr2", fromAddr2);
        json.WriteString("fromPlace", Clean(company.City, 50, AddressCharacters));
        json.WriteNumber("fromPincode", fromPin);
        json.WriteNumber("fromStateCode", StateNumber(sale.Home));
        json.WriteNumber("actualFromStateCode", StateNumber(sale.Home));
        json.WriteString("toGstin", IndiaInvoices.CustomerGstin(sale.Customer) ?? Unregistered);
        json.WriteString("toTrdName", Clean(sale.Customer?.Name, 100, AddressCharacters));
        json.WriteString("toAddr1", toAddr1);
        json.WriteString("toAddr2", toAddr2);
        json.WriteString("toPlace", Clean(string.IsNullOrWhiteSpace(to?.City) ? sale.Destination.Name : to.City, 50, AddressCharacters));
        json.WriteNumber("toPincode", toPin);
        json.WriteNumber("toStateCode", StateNumber(sale.Place));
        json.WriteNumber("actualToStateCode", StateNumber(sale.Destination));
        json.WriteNumber("totalValue", Plain(totalValue));
        json.WriteNumber("cgstValue", Plain(cgst));
        json.WriteNumber("sgstValue", Plain(cgst));
        json.WriteNumber("igstValue", Plain(igst));
        json.WriteNumber("cessValue", 0);
        json.WriteNumber("TotNonAdvolVal", 0);
        // The services and the round off on the invoice are its other value, so the figures add up to the invoice total.
        json.WriteNumber("OthValue", Plain(invoiceValue - totalValue - 2 * cgst - igst));
        json.WriteNumber("totInvValue", Plain(invoiceValue));
        json.WriteNumber("transMode", RoadTransport);
        json.WriteNumber("transDistance", km);
        json.WriteString("transporterName", transporterId.Length > 0 ? "" : Clean(india?.Transporter, 100, AddressCharacters));
        json.WriteString("transporterId", transporterId);
        json.WriteString("transDocNo", transportDocument);
        // The invoice keeps no date for the transport document, and the portal takes none earlier than the invoice.
        json.WriteString("transDocDate", transportDocument.Length > 0 ? date : "");
        json.WriteString("vehicleNo", Vehicle(india?.VehicleNumber));
        json.WriteString("vehicleType", "R");
        json.WriteNumber("mainHsnCode", items.Select(i => Hsn(i.Line, i.Product)).FirstOrDefault(h => h != null) ?? 0);
        json.WriteStartArray("itemList");
        foreach (var item in items)
        {
            var name = item.Product?.Name ?? item.Line.Description;
            json.WriteStartObject();
            json.WriteNumber("itemNo", item.Number);
            json.WriteString("productName", Clean(name, 100, AddressCharacters));
            json.WriteString("productDesc", Clean(string.IsNullOrWhiteSpace(item.Line.Description) ? name : item.Line.Description, 100, AddressCharacters));
            json.WriteNumber("hsnCode", Hsn(item.Line, item.Product) ?? 0);
            json.WriteNumber("quantity", Plain(Math.Round(item.Line.Quantity, 3, MidpointRounding.AwayFromZero)));
            json.WriteString("qtyUnit", GstUnits.ByCode(IndiaInvoices.GstUnit(item.Line, item.Product))?.Code ?? GstUnits.Others);
            json.WriteNumber("taxableAmount", Plain(item.Taxable));
            json.WriteNumber("sgstRate", Plain(item.HalfRate));
            json.WriteNumber("cgstRate", Plain(item.HalfRate));
            json.WriteNumber("igstRate", Plain(item.IgstRate));
            json.WriteNumber("cessRate", 0);
            json.WriteNumber("cessNonAdvol", 0);
            json.WriteEndObject();
        }
        json.WriteEndArray();
        json.WriteEndObject();
    }

    private sealed record Item(LineItem Line, Models.Entities.Product? Product, int Number, decimal Taxable, decimal HalfRate, decimal IgstRate,
        decimal HalfTax, decimal Igst);

    private static IEnumerable<(LineItem Line, Models.Entities.Product? Product, int Number)> Goods(Sale sale) =>
        sale.Lines.Where(l => IndiaInvoices.IsGoods(l.Line, l.Product));

    /// <summary>A six-digit Indian PIN code as a number, or null when the text isn't one.</summary>
    internal static int? Pin(string? text)
    {
        var digits = (text ?? string.Empty).Replace(" ", string.Empty);
        return PinPattern().IsMatch(digits) ? int.Parse(digits, CultureInfo.InvariantCulture) : null;
    }

    /// <summary>The line's HSN code as the number the portal takes, or null when it has none.</summary>
    private static long? Hsn(LineItem line, Models.Entities.Product? product)
    {
        var code = IndiaInvoices.Hsn(line, product).Replace(" ", string.Empty).Replace(".", string.Empty);
        return HsnPattern().IsMatch(code) ? long.Parse(code, CultureInfo.InvariantCulture) : null;
    }

    /// <summary>The vehicle number in capitals with no spaces, as the portal's formats write it.</summary>
    internal static string Vehicle(string? number)
    {
        var plain = new string((number ?? string.Empty).Where(char.IsAsciiLetterOrDigit).ToArray()).ToUpperInvariant();
        return plain.Length > 15 ? plain[..15] : plain;
    }

    /// <summary>The transporter's GSTIN or enrolment ID when that is what was typed, or empty when it was their name.</summary>
    private static string TransporterId(string? transporter)
    {
        var id = IndianIds.Clean(transporter);
        return TransporterIdPattern().IsMatch(id) ? id : string.Empty;
    }

    private static int StateNumber(GstState state) => int.Parse(state.Code, CultureInfo.InvariantCulture);

    private static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    // Dividing by one with many decimal places drops the trailing zeros a calculation leaves, so 9.0 is written as 9.
    private static decimal Plain(decimal value) => value / 1.0000000000000000000000000000m;

    /// <summary>An address up to two lines of 120 characters, split between words.</summary>
    private static (string Line1, string Line2) SplitAddress(string? address)
    {
        var text = Clean(address, 240, AddressCharacters);
        if (text.Length <= 120)
            return (text, string.Empty);
        var cut = text.LastIndexOf(' ', 120);
        if (cut <= 0)
            cut = 120;
        return (text[..cut].TrimEnd(' ', ','), text[cut..].Trim(' ', ',') is var rest && rest.Length > 120 ? rest[..120] : rest);
    }

    /// <summary>Text with accents taken off its letters and only the letters, digits and <paramref name="allowed"/> characters the portal takes.</summary>
    internal static string Clean(string? text, int max, string allowed)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;
        var kept = new StringBuilder();
        foreach (var c in text.Replace("\r\n", ", ").Replace('\n', ',').Replace('\r', ',').Normalize(NormalizationForm.FormD))
        {
            if (char.IsAsciiLetterOrDigit(c) || allowed.Contains(c))
                kept.Append(c);
            else if (char.IsWhiteSpace(c))
                kept.Append(' ');
        }
        var cleaned = SpacesPattern().Replace(kept.ToString(), " ").Replace(" ,", ",").Trim(' ', ',');
        return cleaned.Length > max ? cleaned[..max].TrimEnd() : cleaned;
    }

    [GeneratedRegex("^[1-9][0-9]{5}$")]
    private static partial Regex PinPattern();

    [GeneratedRegex("^[0-9]{4,8}$")]
    private static partial Regex HsnPattern();

    [GeneratedRegex("^[0-9]{2}[0-9A-Z]{13}$")]
    private static partial Regex TransporterIdPattern();

    [GeneratedRegex(" {2,}")]
    private static partial Regex SpacesPattern();
}
