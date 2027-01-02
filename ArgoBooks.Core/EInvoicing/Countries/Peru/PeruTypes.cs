using System.Globalization;

namespace ArgoBooks.Core.EInvoicing.Peruvian;

/// <summary>A Peruvian comprobante de pago, numbered as Nubefact's tipo_de_comprobante.</summary>
public enum PeruDocumentType
{
    Factura = 1,
    Boleta = 2,
    CreditNote = 3,
    DebitNote = 4
}

/// <summary>A code and its official name, shown together in the app's lists.</summary>
public sealed record PeruCode(string Code, string Name)
{
    public override string ToString() => $"{Code} · {Name}";
}

/// <summary>A reason from SUNAT's Catálogo 09 or 10, with the number Nubefact takes for it, which differs for some.</summary>
public sealed record PeruNoteReason(string SunatCode, int NubefactCode, string Name)
{
    public override string ToString() => $"{SunatCode} · {Name}";
}

/// <summary>The names, codes and limits SUNAT sets for comprobantes.</summary>
public static class PeruDocuments
{
    /// <summary>A boleta above this total names its buyer's DNI or other document (RS 097-2012 anexo, as RS 114-2019 gives it).</summary>
    public const decimal BoletaIdLimit = 700m;

    /// <summary>Nubefact's cliente_tipo_de_documento for a diner who gives no document.</summary>
    public const string NoDocument = "-";

    public const string Ruc = "6";
    public const string Dni = "1";

    /// <summary>The name printed on the comprobante and in the owner's lists.</summary>
    public static string Name(PeruDocumentType type) => type switch
    {
        PeruDocumentType.Factura => "Factura electrónica",
        PeruDocumentType.Boleta => "Boleta de venta electrónica",
        PeruDocumentType.CreditNote => "Nota de crédito electrónica",
        _ => "Nota de débito electrónica"
    };

    /// <summary>SUNAT's Catálogo 01 code, which the QR code carries.</summary>
    public static string SunatCode(PeruDocumentType type) => type switch
    {
        PeruDocumentType.Factura => "01",
        PeruDocumentType.Boleta => "03",
        PeruDocumentType.CreditNote => "07",
        _ => "08"
    };

    /// <summary>The legend the printed copy carries, fields 62 and 58 of the annexes of RS 097-2012.</summary>
    public static string Legend(PeruDocumentType type) =>
        "Representación impresa de la " + Name(type).ToLower(CultureInfo.GetCultureInfo("es-PE"));

    /// <summary>A comprobante's number as SUNAT writes it, such as F001-482.</summary>
    public static string Number(string serie, int numero) => $"{serie}-{numero.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The first letter every series of the type starts with: F for facturas and their notes, B for boletas and theirs.</summary>
    public static char SeriesLetter(PeruDocumentType type, PeruDocumentType? modifies = null) =>
        (type is PeruDocumentType.CreditNote or PeruDocumentType.DebitNote ? modifies ?? PeruDocumentType.Factura : type) == PeruDocumentType.Boleta ? 'B' : 'F';

    public static IReadOnlyList<PeruCode> IdentityTypes { get; } =
    [
        new(Ruc, "RUC"),
        new(Dni, "DNI"),
        new("4", "Carnet de extranjería"),
        new("7", "Pasaporte"),
        new(NoDocument, "Sin documento")
    ];

    public static string IdentityName(string? code) => IdentityTypes.FirstOrDefault(t => t.Code == code)?.Name ?? "Sin documento";

    /// <summary>The income tax regimes, which decide what a business may issue: under the NRUS only boletas.</summary>
    public static IReadOnlyList<PeruCode> Regimes { get; } =
    [
        new("RG", "Régimen General"),
        new("RMT", "Régimen MYPE Tributario"),
        new("RER", "Régimen Especial de Renta"),
        new("NRUS", "Nuevo Régimen Único Simplificado")
    ];

    /// <summary>Catálogo 09 of RS 193-2020 anexo 3, with Nubefact's own numbering, which swaps 11 and 12.</summary>
    public static IReadOnlyList<PeruNoteReason> CreditReasons { get; } =
    [
        new("01", 1, "Anulación de la operación"),
        new("02", 2, "Anulación por error en el RUC"),
        new("03", 3, "Corrección por error en la descripción"),
        new("04", 4, "Descuento global"),
        new("05", 5, "Descuento por ítem"),
        new("06", 6, "Devolución total"),
        new("07", 7, "Devolución por ítem"),
        new("08", 8, "Bonificación"),
        new("09", 9, "Disminución en el valor"),
        new("10", 10, "Otros conceptos"),
        new("11", 12, "Ajustes de operaciones de exportación"),
        new("12", 11, "Ajustes afectos al IVAP"),
        new("13", 13, "Corrección del monto neto pendiente de pago y/o las fechas de vencimiento")
    ];

    /// <summary>Catálogo 10 as RS 048-2026 leaves it for 2027, with Nubefact's numbering.</summary>
    public static IReadOnlyList<PeruNoteReason> DebitReasons { get; } =
    [
        new("01", 1, "Intereses por mora"),
        new("02", 2, "Aumento en el valor"),
        new("03", 6, "Otros conceptos"),
        new("13", 3, "Penalidades")
    ];
}

/// <summary>Checks the RUC's check digit (módulo 11) and the DNI's length.</summary>
public static class PeruIds
{
    private static readonly int[] Weights = [5, 4, 3, 2, 7, 6, 5, 4, 3, 2];

    public static bool IsRuc(string? ruc)
    {
        var digits = ruc?.Trim();
        if (digits is not { Length: 11 } || !digits.All(char.IsAsciiDigit) || !(digits.StartsWith("10") || digits.StartsWith("15") || digits.StartsWith("17") || digits.StartsWith("20")))
            return false;
        var sum = 0;
        for (var i = 0; i < 10; i++)
            sum += (digits[i] - '0') * Weights[i];
        var check = 11 - sum % 11;
        return digits[10] - '0' == check % 10;
    }

    public static bool IsDni(string? dni) => dni?.Trim() is { Length: 8 } digits && digits.All(char.IsAsciiDigit);

    /// <summary>A RUC or DNI as SUNAT writes it, without the PE an e-invoice's VAT identifier starts with; null when there is none.</summary>
    public static string? Plain(string? id)
    {
        var text = id?.Trim();
        if (text is { Length: > 2 } && text.StartsWith("PE", StringComparison.OrdinalIgnoreCase))
            text = text[2..].Trim();
        return string.IsNullOrEmpty(text) ? null : text;
    }
}

/// <summary>One series a Nubefact account numbers a type of comprobante in.</summary>
public class PeruSeries
{
    [JsonPropertyName("type")]
    public PeruDocumentType Type { get; set; }

    /// <summary>For a note's series, the comprobante its notes modify.</summary>
    [JsonPropertyName("modifies")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PeruDocumentType? Modifies { get; set; }

    [JsonPropertyName("serie")]
    public string Serie { get; set; } = string.Empty;

    [JsonPropertyName("nextNumber")]
    public int NextNumber { get; set; } = 1;
}

/// <summary>One instalment of a factura sold on credit, which SUNAT asks for with its date and amount (RS 193-2020).</summary>
public class PeruInstalment
{
    [JsonPropertyName("dueDate")]
    public DateTime DueDate { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }
}

/// <summary>What the invoice window chose for a Peruvian comprobante.</summary>
public class PeruInvoiceChoices
{
    [JsonPropertyName("type")]
    public PeruDocumentType Type { get; set; } = PeruDocumentType.Factura;

    [JsonPropertyName("serie")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Serie { get; set; }

    /// <summary>True for Crédito, paid after the issue date, which lists its instalments; false for Contado.</summary>
    [JsonPropertyName("onCredit")]
    public bool OnCredit { get; set; }

    [JsonPropertyName("instalments")]
    public List<PeruInstalment> Instalments { get; set; } = [];

    /// <summary>How a cash sale was paid, as Nubefact's medio_de_pago prints it, such as "Tarjeta Visa".</summary>
    [JsonPropertyName("paidWith")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PaidWith { get; set; }

    /// <summary>The table or order the sale came from, printed on a restaurant's ticket.</summary>
    [JsonPropertyName("tableNote")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TableNote { get; set; }
}

/// <summary>SUNAT's answer to a comprobante, as the CDR or Nubefact's sunat_responsecode gives it.</summary>
public enum PeruSunatAnswer
{
    None,
    Accepted,
    AcceptedWithObservations,
    Rejected
}

public enum PeruBajaState
{
    Sent,
    Accepted,
    Rejected
}

/// <summary>A comunicación de baja, which voids a comprobante not yet handed over, within seven days of the day after it was issued.</summary>
public class PeruBaja
{
    [JsonPropertyName("reason")]
    public string Reason { get; set; } = string.Empty;

    [JsonPropertyName("sentAt")]
    public DateTime SentAt { get; set; }

    /// <summary>The ticket SUNAT gives the baja, which the answer is asked for with.</summary>
    [JsonPropertyName("ticket")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Ticket { get; set; }

    [JsonPropertyName("state")]
    public PeruBajaState State { get; set; }

    [JsonPropertyName("answeredAt")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? AnsweredAt { get; set; }

    [JsonPropertyName("sunatDescription")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SunatDescription { get; set; }
}

/// <summary>A Peruvian comprobante's place with SUNAT, as Nubefact reports it.</summary>
public class PeruTrack
{
    [JsonPropertyName("type")]
    public PeruDocumentType Type { get; set; }

    [JsonPropertyName("serie")]
    public string Serie { get; set; } = string.Empty;

    [JsonPropertyName("numero")]
    public int Numero { get; set; }

    [JsonPropertyName("answer")]
    public PeruSunatAnswer Answer { get; set; }

    /// <summary>SUNAT's code: 0 when accepted, 2000 to 3999 when rejected, 4000 and up for observations.</summary>
    [JsonPropertyName("sunatCode")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SunatCode { get; set; }

    [JsonPropertyName("sunatDescription")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SunatDescription { get; set; }

    /// <summary>The observations SUNAT added to a comprobante it accepted.</summary>
    [JsonPropertyName("sunatNote")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SunatNote { get; set; }

    /// <summary>The valor resumen of the signed XML, Nubefact's codigo_hash.</summary>
    [JsonPropertyName("hash")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Hash { get; set; }

    /// <summary>The text the printed QR code holds, Nubefact's cadena_para_codigo_qr.</summary>
    [JsonPropertyName("qrText")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? QrText { get; set; }

    /// <summary>The page where the customer can see and download the comprobante, Nubefact's enlace.</summary>
    [JsonPropertyName("link")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Link { get; set; }

    /// <summary>True for a boleta or its note that waits for the resumen diario Nubefact sends each day.</summary>
    [JsonPropertyName("inDailySummary")]
    public bool InDailySummary { get; set; }

    [JsonPropertyName("baja")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PeruBaja? Baja { get; set; }

    [JsonIgnore]
    public string Number => PeruDocuments.Number(Serie, Numero);
}

/// <summary>SUNAT's deadlines for sending a comprobante and for voiding it.</summary>
public static class PeruDeadlines
{
    /// <summary>A factura or its note reaches SUNAT by the third calendar day after its issue date (RS 003-2023); a boleta's daily summary by the seventh.</summary>
    public static DateTime SendBy(PeruDocumentType type, DateTime issueDate, bool modifiesBoleta = false) =>
        issueDate.Date.AddDays(type == PeruDocumentType.Boleta || modifiesBoleta ? 7 : 3);

    /// <summary>A comunicación de baja goes by the seventh calendar day after the comprobante was issued (RS 048-2026, from 1 January 2027).</summary>
    public static DateTime VoidBy(DateTime issueDate) => issueDate.Date.AddDays(7);
}
