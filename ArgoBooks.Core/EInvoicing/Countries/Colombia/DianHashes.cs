using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace ArgoBooks.Core.EInvoicing.Colombian;

/// <summary>The unique codes of Anexo Técnico 1.9 sections 11.1 to 11.3 and of the nómina electrónica annex: each a SHA-384 of the document's particulars run together.</summary>
public static class DianHashes
{
    public const string SearchAddress = "https://catalogo-vpfe.dian.gov.co/document/searchqr?documentkey=";

    /// <summary>The CUFE of a factura electrónica de venta, worked out with the numbering range's clave técnica.</summary>
    public static string Cufe(string number, DateTimeOffset issued, decimal beforeTax, decimal iva, decimal inc, decimal ica, decimal total,
        string sellerNit, string buyerId, string technicalKey, bool production) =>
        Hash(number + Date(issued) + Time(issued) + Amount(beforeTax) + "01" + Amount(iva) + "04" + Amount(inc) + "03" + Amount(ica)
             + Amount(total) + DianIds.Digits(sellerNit) + DianIds.Digits(buyerId) + technicalKey + Environment(production));

    /// <summary>The CUDE of a nota crédito or débito, worked out with the software's PIN instead of the clave técnica.</summary>
    public static string Cude(string number, DateTimeOffset issued, decimal beforeTax, decimal iva, decimal inc, decimal ica, decimal total,
        string sellerNit, string buyerId, string softwarePin, bool production) =>
        Cufe(number, issued, beforeTax, iva, inc, ica, total, sellerNit, buyerId, softwarePin, production);

    /// <summary>
    /// The CUDS of a documento soporte, which only carries IVA: the seller not required to invoice comes before the buyer who issues it
    /// (Anexo Técnico Documento Soporte 1.1, §14.1.1.2 and §14.1.1.3).
    /// </summary>
    public static string Cuds(string number, DateTimeOffset issued, decimal beforeTax, decimal iva, decimal total,
        string buyerNit, string sellerId, string softwarePin, bool production) =>
        Hash(number + Date(issued) + Time(issued) + Amount(beforeTax) + "01" + Amount(iva) + Amount(total)
             + DianIds.Digits(sellerId) + DianIds.Digits(buyerNit) + softwarePin + Environment(production));

    /// <summary>The CUNE of a nómina electrónica: 102 for an individual document, 103 for a nota de ajuste.</summary>
    public static string Cune(string number, DateTimeOffset issued, decimal earned, decimal deductions, decimal net,
        string employerNit, string employeeId, bool adjustment, string softwarePin, bool production) =>
        Hash(number + Date(issued) + Time(issued) + Amount(earned) + Amount(deductions) + Amount(net)
             + DianIds.Digits(employerNit) + DianIds.Digits(employeeId) + (adjustment ? "103" : "102") + softwarePin + Environment(production));

    /// <summary>The text an invoice's QR code holds (Anexo 1.9 section 11.7).</summary>
    public static string InvoiceQr(string number, DateTimeOffset issued, string sellerNit, string buyerId, decimal beforeTax, decimal iva,
        decimal otherTaxes, decimal total, string cufe) =>
        string.Join("\n",
            "NumFac: " + number,
            "FecFac: " + Date(issued),
            "HorFac: " + Time(issued),
            "NitFac: " + DianIds.Digits(sellerNit),
            "DocAdq: " + DianIds.Digits(buyerId),
            "ValFac: " + Amount(beforeTax),
            "ValIva: " + Amount(iva),
            "ValOtroIm: " + Amount(otherTaxes),
            "ValTolFac: " + Amount(total),
            "CUFE: " + cufe,
            "QRCode: " + SearchAddress + cufe);

    public static string Date(DateTimeOffset when) => when.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string Time(DateTimeOffset when) => when.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + when.ToString("zzz", CultureInfo.InvariantCulture);

    public static string Amount(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    private static string Environment(bool production) => production ? "1" : "2";

    private static string Hash(string text) => Convert.ToHexStringLower(SHA384.HashData(Encoding.UTF8.GetBytes(text)));
}
