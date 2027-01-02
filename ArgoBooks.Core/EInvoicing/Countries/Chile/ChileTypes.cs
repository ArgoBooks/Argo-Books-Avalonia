using System.Globalization;

namespace ArgoBooks.Core.EInvoicing.Chilean;

/// <summary>The SII's DTE types Argo issues, with the names the printed copy and the owner's lists use.</summary>
public static class DteTypes
{
    public const int Factura = 33;
    public const int FacturaExenta = 34;
    public const int Boleta = 39;
    public const int BoletaExenta = 41;
    public const int DebitNote = 56;
    public const int CreditNote = 61;

    public static IReadOnlyList<int> Issued { get; } = [Factura, FacturaExenta, Boleta, CreditNote, DebitNote];

    /// <summary>The name in capitals the red box prints, in Spanish only (Manual de Muestras Impresas).</summary>
    public static string BoxName(int type) => type switch
    {
        Factura => "FACTURA ELECTRÓNICA",
        FacturaExenta => "FACTURA NO AFECTA O EXENTA ELECTRÓNICA",
        Boleta => "BOLETA ELECTRÓNICA",
        BoletaExenta => "BOLETA EXENTA ELECTRÓNICA",
        DebitNote => "NOTA DE DÉBITO ELECTRÓNICA",
        _ => "NOTA DE CRÉDITO ELECTRÓNICA"
    };

    public static string Name(int type) => type switch
    {
        Factura => "Factura electrónica",
        FacturaExenta => "Factura exenta electrónica",
        Boleta => "Boleta electrónica",
        BoletaExenta => "Boleta exenta electrónica",
        DebitNote => "Nota de débito electrónica",
        _ => "Nota de crédito electrónica"
    };

    /// <summary>The short letters the app numbers each type's documents with, so a folio is never mistaken for another type's.</summary>
    public static string Prefix(int type) => type switch
    {
        Factura => "FE",
        FacturaExenta => "FEX",
        Boleta => "BE",
        BoletaExenta => "BEX",
        DebitNote => "ND",
        _ => "NC"
    };

    public static string Number(int type, int folio) => $"{Prefix(type)} {folio.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>Folios for documents that give crédito fiscal expire six months after the SII authorised them (Res. Ex. SII 58 of 2017).</summary>
    public static bool FoliosExpire(int type) => type is Factura or DebitNote or CreditNote or 43 or 46;

    /// <summary>Facturas have a cedible copy with the acuse de recibo box; notes and boletas have none.</summary>
    public static bool HasCedibleCopy(int type) => type is Factura or FacturaExenta or 52;

    /// <summary>The documents the buyer accepts or claims in the SII's registro within eight days (Ley 19.983).</summary>
    public static bool BuyerAnswers(int type) => type is Factura or FacturaExenta;

    public static bool IsBoleta(int type) => type is Boleta or BoletaExenta;

    public static bool IsExempt(int type) => type is FacturaExenta or BoletaExenta;
}

/// <summary>A code and its official name, shown together in the app's lists.</summary>
public sealed record ChileCode(string Code, string Name)
{
    public override string ToString() => $"{Code} · {Name}";
}

/// <summary>A CAF, the file of folios the SII authorises for one DTE type, which the business downloads on sii.cl and loads into Argo.</summary>
public class ChileCaf
{
    [JsonPropertyName("type")]
    public int Type { get; set; }

    [JsonPropertyName("from")]
    public int From { get; set; }

    [JsonPropertyName("to")]
    public int To { get; set; }

    /// <summary>The CAF's FA, the day the SII authorised the folios.</summary>
    [JsonPropertyName("authorisedOn")]
    public DateTime AuthorisedOn { get; set; }

    [JsonPropertyName("fileName")]
    public string FileName { get; set; } = string.Empty;

    /// <summary>The next folio Argo gives a document of this type from this CAF.</summary>
    [JsonPropertyName("nextFolio")]
    public int NextFolio { get; set; }

    /// <summary>The name the CAF's XML, with the private key that signs each timbre, is kept under in the encrypted credentials.</summary>
    [JsonIgnore]
    public string Key => KeyOf(Type, From, To);

    public static string KeyOf(int type, int from, int to) =>
        string.Create(CultureInfo.InvariantCulture, $"{type}:{from}-{to}");

    [JsonIgnore]
    public int Left => Math.Max(0, To - Math.Max(NextFolio, From) + 1);

    [JsonIgnore]
    public int Used => Math.Max(0, Math.Min(NextFolio, To + 1) - From);

    [JsonIgnore]
    public DateTime? ExpiresOn => DteTypes.FoliosExpire(Type) ? AuthorisedOn.Date.AddMonths(6) : null;

    public bool IsExpired(DateTime today) => ExpiresOn is { } expires && today.Date >= expires;
}

/// <summary>A document an invoice cites, such as the customer's purchase order (TpoDocRef 801).</summary>
public class ChileReference
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = "801";

    [JsonPropertyName("folio")]
    public string Folio { get; set; } = string.Empty;

    [JsonPropertyName("date")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? Date { get; set; }
}

/// <summary>What the invoice window chose for a Chilean DTE.</summary>
public class ChileInvoiceChoices
{
    [JsonPropertyName("dteType")]
    public int DteType { get; set; } = DteTypes.Factura;

    /// <summary>FmaPago: 1 contado, 2 crédito, 3 sin costo.</summary>
    [JsonPropertyName("paymentForm")]
    public int PaymentForm { get; set; } = 1;

    [JsonPropertyName("references")]
    public List<ChileReference> References { get; set; } = [];
}

/// <summary>The SII's answer to a DTE, as the envío's state and counts give it (Res. Ex. SII 121 of 2026).</summary>
public enum ChileSiiAnswer
{
    None,
    Received,
    Accepted,
    AcceptedWithReparos,
    Rejected
}

/// <summary>One event in the SII's Registro de Aceptación o Reclamo, as the buyer recorded it.</summary>
public class ChileBuyerEvent
{
    /// <summary>ACD, RCD, ERM, RFP or RFT.</summary>
    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("at")]
    public DateTime At { get; set; }

    [JsonPropertyName("rut")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Rut { get; set; }
}

/// <summary>A Chilean DTE's place with the SII and its buyer.</summary>
public class ChileTrack
{
    [JsonPropertyName("dteType")]
    public int DteType { get; set; }

    [JsonPropertyName("folio")]
    public int Folio { get; set; }

    /// <summary>The track ID the SII gave the envío the DTE went in.</summary>
    [JsonPropertyName("trackId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TrackId { get; set; }

    /// <summary>The envío's state code, EPR once the SII has processed it.</summary>
    [JsonPropertyName("envioState")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EnvioState { get; set; }

    [JsonPropertyName("answer")]
    public ChileSiiAnswer Answer { get; set; }

    /// <summary>The SII's reparo or rejection, in its own words.</summary>
    [JsonPropertyName("siiText")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SiiText { get; set; }

    /// <summary>When the SII received the DTE, which starts the buyer's eight days.</summary>
    [JsonPropertyName("siiReceivedAt")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? SiiReceivedAt { get; set; }

    [JsonPropertyName("buyerEvents")]
    public List<ChileBuyerEvent> BuyerEvents { get; set; } = [];

    /// <summary>The timbre electrónico as a PDF417 picture, which SimpleAPI draws from the signed DTE.</summary>
    [JsonPropertyName("timbre")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? Timbre { get; set; }

    /// <summary>The last day the buyer can claim: eight calendar days after the SII received the DTE.</summary>
    [JsonIgnore]
    public DateTime? ClaimDeadline => SiiReceivedAt is { } at ? DateTime.SpecifyKind(at, DateTimeKind.Utc).ToLocalTime().Date.AddDays(8) : null;

    [JsonIgnore]
    public bool IsClaimed => BuyerEvents.Any(e => ChileBuyerActions.IsClaim(e.Code));

    [JsonIgnore]
    public bool IsAcceptedByBuyer => !IsClaimed && BuyerEvents.Any(e => e.Code is "ACD" or "ERM");

    [JsonIgnore]
    public string Number => DteTypes.Number(DteType, Folio);
}

/// <summary>The buyer's actions in the Registro de Aceptación o Reclamo de DTE.</summary>
public static class ChileBuyerActions
{
    public static bool IsClaim(string code) => code is "RCD" or "RFP" or "RFT";

    public static string Name(string code) => code switch
    {
        "ACD" => "Acepta contenido del documento",
        "RCD" => "Reclamo al contenido del documento",
        "ERM" => "Otorga recibo de mercaderías o servicios",
        "RFP" => "Reclamo por falta parcial de mercaderías",
        "RFT" => "Reclamo por falta total de mercaderías",
        _ => code
    };

    /// <summary>CodRef of a credit or debit note: what it does to the document it cites.</summary>
    public static IReadOnlyList<ChileCode> ReferenceCodes { get; } =
    [
        new("1", "Anula documento de referencia"),
        new("2", "Corrige texto documento de referencia"),
        new("3", "Corrige montos")
    ];
}

/// <summary>Reads and writes a Chilean RUT with its módulo 11 check digit.</summary>
public static class ChileRut
{
    public static string CheckDigit(int body)
    {
        var sum = 0;
        var factor = 2;
        for (var n = body; n > 0; n /= 10)
        {
            sum += n % 10 * factor;
            factor = factor == 7 ? 2 : factor + 1;
        }
        var digit = 11 - sum % 11;
        return digit switch { 11 => "0", 10 => "K", _ => digit.ToString(CultureInfo.InvariantCulture) };
    }

    public static bool IsValid(string? rut)
    {
        var clean = Clean(rut);
        return clean.Length >= 3 && int.TryParse(clean[..^1], NumberStyles.None, CultureInfo.InvariantCulture, out var body)
               && CheckDigit(body) == clean[^1..];
    }

    /// <summary>The RUT with thousands points and the hyphen, as the red box prints it: 77.482.913-6.</summary>
    public static string Format(string? rut)
    {
        var clean = Clean(rut);
        if (clean.Length < 2 || !int.TryParse(clean[..^1], NumberStyles.None, CultureInfo.InvariantCulture, out var body))
            return rut ?? string.Empty;
        return body.ToString("#,0", CultureInfo.InvariantCulture).Replace(',', '.') + "-" + clean[^1..];
    }

    private static string Clean(string? rut) => new string((rut ?? string.Empty).Where(c => char.IsAsciiDigit(c) || c is 'k' or 'K').ToArray()).ToUpperInvariant();
}

/// <summary>Chilean pesos as a DTE prints them: whole pesos with points, $ 3.962.700.</summary>
public static class ChileMoney
{
    public static string Format(decimal amount) =>
        "$ " + Math.Round(amount, 0, MidpointRounding.AwayFromZero).ToString("#,0", CultureInfo.InvariantCulture).Replace(',', '.');
}
