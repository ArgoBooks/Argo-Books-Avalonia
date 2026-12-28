using System.Globalization;
using System.Text;

namespace ArgoBooks.Core.Services;

/// <summary>Rupee amounts in the Indian system: in words for documents, and in lakhs and crores for tight spaces.</summary>
public static class IndianNumbers
{
    private const decimal Thousand = 1_000m;
    private const decimal Lakh = 1_00_000m;
    private const decimal Crore = 1_00_00_000m;

    private static readonly string[] Ones =
    [
        "Zero", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine", "Ten",
        "Eleven", "Twelve", "Thirteen", "Fourteen", "Fifteen", "Sixteen", "Seventeen", "Eighteen", "Nineteen"
    ];

    private static readonly string[] Tens = ["", "", "Twenty", "Thirty", "Forty", "Fifty", "Sixty", "Seventy", "Eighty", "Ninety"];

    /// <summary>
    /// The amount as printed under an Indian invoice or payslip total: "Rupees One Lakh Twenty Thousand and Fifty Paise Only".
    /// English whatever the interface language, since GST invoices and payslips carry English words.
    /// </summary>
    public static string InWords(decimal amount)
    {
        var rounded = Math.Round(Math.Abs(amount), 2, MidpointRounding.AwayFromZero);
        var rupees = decimal.Truncate(rounded);
        var paise = (int)((rounded - rupees) * 100);
        var minus = amount < 0 && rounded > 0 ? "Minus " : "";

        if (rupees == 0 && paise > 0)
            return $"{minus}{Words(paise)} Paise Only";

        var text = new StringBuilder(minus).Append("Rupees ").Append(Words(rupees));
        if (paise > 0)
            text.Append(" and ").Append(Words(paise)).Append(" Paise");
        return text.Append(" Only").ToString();
    }

    /// <summary>The whole number in words in the Indian system, such as "Two Crore Fifty Lakh", or "Zero".</summary>
    public static string Words(decimal number)
    {
        number = decimal.Truncate(Math.Abs(number));
        if (number == 0)
            return Ones[0];

        var parts = new List<string>();
        // Above 99 crore the count of crores is itself read out in lakhs and crores, as in "One Lakh Crore".
        var crores = decimal.Truncate(number / Crore);
        if (crores > 0)
            parts.Add(Words(crores) + " Crore");
        number -= crores * Crore;

        AddGroup(parts, ref number, Lakh, "Lakh");
        AddGroup(parts, ref number, Thousand, "Thousand");
        if (number > 0)
            parts.Add(BelowThousand((int)number));
        return string.Join(" ", parts);
    }

    /// <summary>A short form for chart axes and dashboard cards: ₹850, ₹45K, ₹2.5L, ₹1.86Cr.</summary>
    public static string Short(decimal amount, string symbol = "₹")
    {
        var size = Math.Round(Math.Abs(amount), MidpointRounding.AwayFromZero);
        var (scaled, unit) = (size, "");
        // Checked from the largest unit down, after rounding, so ₹99,999 reads ₹1L rather than ₹100K.
        foreach (var (step, name) in new[] { (Crore, "Cr"), (Lakh, "L"), (Thousand, "K") })
        {
            var rounded = Math.Round(size / step, 2, MidpointRounding.AwayFromZero);
            if (rounded >= 1 && (name == "Cr" || rounded < 100))
            {
                (scaled, unit) = (rounded, name);
                break;
            }
        }
        var minus = amount < 0 && size > 0 ? "-" : "";
        return minus + symbol + scaled.ToString("0.##", CultureInfo.InvariantCulture) + unit;
    }

    private static void AddGroup(List<string> parts, ref decimal number, decimal size, string name)
    {
        var count = (int)decimal.Truncate(number / size);
        if (count == 0)
            return;
        parts.Add(BelowHundred(count) + " " + name);
        number -= count * size;
    }

    private static string BelowThousand(int number)
    {
        if (number < 100)
            return BelowHundred(number);
        var hundreds = Ones[number / 100] + " Hundred";
        return number % 100 == 0 ? hundreds : hundreds + " and " + BelowHundred(number % 100);
    }

    private static string BelowHundred(int number) =>
        number < 20 ? Ones[number] : Tens[number / 10] + (number % 10 == 0 ? "" : "-" + Ones[number % 10]);
}
