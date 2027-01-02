using System.Globalization;

namespace ArgoBooks.Core.EInvoicing.Peruvian;

/// <summary>Amounts in Spanish words, as the "SON:" line of a Peruvian comprobante writes them.</summary>
public static class PeruWords
{
    private static readonly string[] UpToTwentyNine =
    [
        "CERO", "UNO", "DOS", "TRES", "CUATRO", "CINCO", "SEIS", "SIETE", "OCHO", "NUEVE", "DIEZ",
        "ONCE", "DOCE", "TRECE", "CATORCE", "QUINCE", "DIECISÉIS", "DIECISIETE", "DIECIOCHO", "DIECINUEVE", "VEINTE",
        "VEINTIUNO", "VEINTIDÓS", "VEINTITRÉS", "VEINTICUATRO", "VEINTICINCO", "VEINTISÉIS", "VEINTISIETE", "VEINTIOCHO", "VEINTINUEVE"
    ];

    private static readonly string[] Tens = ["", "", "", "TREINTA", "CUARENTA", "CINCUENTA", "SESENTA", "SETENTA", "OCHENTA", "NOVENTA"];

    private static readonly string[] Hundreds =
        ["", "CIENTO", "DOSCIENTOS", "TRESCIENTOS", "CUATROCIENTOS", "QUINIENTOS", "SEISCIENTOS", "SETECIENTOS", "OCHOCIENTOS", "NOVECIENTOS"];

    /// <summary>"SON: MIL DOSCIENTOS NOVENTA Y NUEVE CON 50/100 SOLES" for 1,299.50 in soles.</summary>
    public static string Amount(decimal amount, string currency = "PEN")
    {
        var rounded = Math.Round(Math.Abs(amount), 2, MidpointRounding.AwayFromZero);
        var whole = (long)Math.Truncate(rounded);
        var cents = (int)((rounded - whole) * 100);
        var name = currency == "USD" ? "DÓLARES AMERICANOS" : "SOLES";
        return $"SON: {Number(whole)} CON {cents.ToString("00", CultureInfo.InvariantCulture)}/100 {name}";
    }

    public static string Number(long value)
    {
        if (value < 1000)
            return BelowThousand((int)value, before: false);
        if (value < 1_000_000)
        {
            var thousands = (int)(value / 1000);
            var rest = (int)(value % 1000);
            var head = thousands == 1 ? "MIL" : BelowThousand(thousands, before: true) + " MIL";
            return rest == 0 ? head : head + " " + BelowThousand(rest, before: false);
        }
        var millions = (int)Math.Min(value / 1_000_000, 999);
        var remainder = value % 1_000_000;
        var start = millions == 1 ? "UN MILLÓN" : BelowThousand(millions, before: true) + " MILLONES";
        return remainder == 0 ? start : start + " " + Number(remainder);
    }

    // Before a noun such as MIL, uno shortens to un and veintiuno to veintiún.
    private static string BelowThousand(int value, bool before)
    {
        if (value == 100)
            return "CIEN";
        var hundreds = value / 100;
        var rest = value % 100;
        var words = new List<string>();
        if (hundreds > 0)
            words.Add(Hundreds[hundreds]);
        if (rest > 0 || hundreds == 0)
        {
            string tail;
            if (rest < 30)
                tail = UpToTwentyNine[rest];
            else
                tail = rest % 10 == 0 ? Tens[rest / 10] : $"{Tens[rest / 10]} Y {UpToTwentyNine[rest % 10]}";
            if (before && tail.EndsWith("VEINTIUNO", StringComparison.Ordinal))
                tail = tail[..^9] + "VEINTIÚN";
            else if (before && tail.EndsWith("UNO", StringComparison.Ordinal))
                tail = tail[..^3] + "UN";
            words.Add(tail);
        }
        return string.Join(" ", words);
    }
}
