using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ArgoBooks.Core.EInvoicing.Records;

namespace ArgoBooks.Core.EInvoicing.Spanish;

/// <summary>The parts of a VERI*FACTU record that are the same for every business: its fingerprint, the QR code's address and the words printed beside it.</summary>
public static class Verifactu
{
    /// <summary>The words above the QR code, as Orden HAC/1177/2024 article 21 asks.</summary>
    public const string QrHeading = "QR tributario:";

    /// <summary>The words under the QR code of an invoice whose record went to the AEAT.</summary>
    public const string QrMark = "VERI*FACTU";

    /// <summary>The name the declaración responsable and every record give the invoicing system.</summary>
    public const string SystemName = "Argo Books";

    /// <summary>The two-character code the records give the system (IdSistemaInformatico).</summary>
    public const string SystemId = "AB";

    private const string LiveQrHost = "https://www2.agenciatributaria.gob.es";
    private const string TestQrHost = "https://prewww2.aeat.es";

    /// <summary>The fingerprint of an invoice record (RegistroAlta), chained to the record before it.</summary>
    public static string AltaHuella(string nif, string number, DateTime issueDate, string invoiceType, decimal cuotaTotal, decimal importeTotal,
        string? previousHuella, string recordTime) =>
        Sha256($"IDEmisorFactura={nif.Trim()}&NumSerieFactura={number.Trim()}&FechaExpedicionFactura={Date(issueDate)}&TipoFactura={invoiceType}"
               + $"&CuotaTotal={Amount(cuotaTotal)}&ImporteTotal={Amount(importeTotal)}&Huella={previousHuella}&FechaHoraHusoGenRegistro={recordTime}");

    /// <summary>The fingerprint of a cancellation record (RegistroAnulacion), chained the same way.</summary>
    public static string AnulacionHuella(string nif, string number, DateTime issueDate, string? previousHuella, string recordTime) =>
        Sha256($"IDEmisorFacturaAnulada={nif.Trim()}&NumSerieFacturaAnulada={number.Trim()}&FechaExpedicionFacturaAnulada={Date(issueDate)}"
               + $"&Huella={previousHuella}&FechaHoraHusoGenRegistro={recordTime}");

    /// <summary>The address the printed QR code holds, which opens the AEAT's check of the invoice.</summary>
    public static string QrUrl(string nif, string number, DateTime issueDate, decimal importeTotal, EInvoiceEnvironment environment) =>
        $"{(environment == EInvoiceEnvironment.Production ? LiveQrHost : TestQrHost)}/wlpl/TIKE-CONT/ValidarQR"
        + $"?nif={Uri.EscapeDataString(nif.Trim())}&numserie={Uri.EscapeDataString(number.Trim())}&fecha={Date(issueDate)}&importe={Amount(importeTotal)}";

    /// <summary>A record's time as FechaHoraHusoGenRegistro takes it, with the offset of Spain's peninsular time on that day.</summary>
    public static string RecordTime(DateTime localTime)
    {
        var zone = MadridTime();
        var offset = zone.GetUtcOffset(localTime);
        return new DateTimeOffset(DateTime.SpecifyKind(localTime, DateTimeKind.Unspecified), offset).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);
    }

    /// <summary>A date as the records and the QR code write it, DD-MM-AAAA.</summary>
    public static string Date(DateTime date) => date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);

    /// <summary>An amount as the records write it, with a point and two decimals.</summary>
    public static string Amount(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>The first and last eight characters of a fingerprint, enough to tell records apart on screen.</summary>
    public static string Short(string? huella) => huella is { Length: > 16 } ? $"{huella[..8]}…{huella[^8..]}" : huella ?? string.Empty;

    private static string Sha256(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static TimeZoneInfo MadridTime()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Europe/Madrid");
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Romance Standard Time");
        }
    }
}
