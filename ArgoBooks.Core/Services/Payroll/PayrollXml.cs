using System.Globalization;
using System.Xml.Linq;
using ArgoBooks.Core.Models.Payroll;

namespace ArgoBooks.Core.Services.Payroll;

/// <summary>Field helpers shared by the T4, T4A and ROE XML writers.</summary>
internal static class PayrollXml
{
    /// <summary>Adds the element only when there is something to put in it.</summary>
    public static void Add(XElement parent, string element, string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            parent.Add(new XElement(element, value));
        }
    }

    /// <summary>The value trimmed and cut to the field width, or null when it is blank.</summary>
    public static string? Text(string? value, int max)
    {
        string trimmed = (value ?? string.Empty).Trim();
        return trimmed.Length == 0 ? null : trimmed[..Math.Min(trimmed.Length, max)];
    }

    /// <summary>Only the value's digits, cut to the field width, or null when it has none.</summary>
    public static string? Digits(string? value, int max)
    {
        string digits = new((value ?? string.Empty).Where(char.IsAsciiDigit).ToArray());
        return digits.Length == 0 ? null : digits[..Math.Min(digits.Length, max)];
    }

    public static XElement Required(string element, string? value) =>
        new(element, value ?? string.Empty);

    /// <summary>The slip's code. O, A or C.</summary>
    public static string ReportCode(T4ReportType type) => type switch
    {
        T4ReportType.Amendment => "A",
        T4ReportType.Cancel => "C",
        _ => "O",
    };

    /// <summary>
    /// The summary's code, which is NOT the same set. CRA lists only O and A for the summary
    /// while the slip also takes C, so a cancellation return carries C on its slips and A on
    /// the summary: the return as a whole is a correction to what was already filed.
    /// </summary>
    public static string SummaryReportCode(T4ReportType type) =>
        type == T4ReportType.Original ? "O" : "A";

    /// <summary>
    /// Dollars and cents, no separators. Negatives are not permitted by the specification, so
    /// anything below zero is written as nil rather than silently sign-flipped: a negative
    /// total means a voided run was mishandled upstream and should be found, not papered over.
    /// </summary>
    public static string? Money(decimal value) =>
        value <= 0 ? null : value.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>
    /// A name in the characters CRA lists, truncated to the field width.
    ///
    /// The cleaning is a last resort rather than the intended fix: the employee form refuses a
    /// character CRA will not take, and year end validation lists any employee entered before it
    /// did. This is here so that a file is never written containing one, since a single comma in
    /// a name rejects the entire submission and the employer finds out at the deadline.
    /// </summary>
    public static string? Name(string? value, int max) => Text(CraFormat.CleanName(value), max);

    /// <summary>As <see cref="Name"/>, for the fields that may also carry / and #.</summary>
    public static string? Street(string? value, int max) => Text(CraFormat.CleanAddress(value), max);

    /// <summary>
    /// One alpha, as the specification requires. Taken from the second given name, which may
    /// begin with something that is not a letter once a name has been split on spaces.
    /// </summary>
    public static string? Initial(string? value)
    {
        string cleaned = CraFormat.CleanName(value);
        char? letter = cleaned.FirstOrDefault(char.IsLetter);

        return letter is > '\0' ? letter.Value.ToString() : null;
    }

    /// <summary>
    /// The address province.
    ///
    /// CRA: "when the employee's country code is neither CAN nor USA, enter ZZ in this field".
    /// A country the app cannot identify is left alone rather than forced to ZZ, since the most
    /// common reason for one is that no country was recorded at all and the address is Canadian.
    /// </summary>
    public static string? ProvinceCode(string? province, string? country)
    {
        if (CraFormat.Alpha3Country(country) is { } code && code is not ("CAN" or "USA"))
        {
            return "ZZ";
        }

        return Upper(province, 2);
    }

    /// <summary>
    /// The postal code with its separators removed, because a Canadian one is six characters and
    /// the specification allows a dash only for a USA or foreign code. Nearly everyone types the
    /// space.
    /// </summary>
    public static string? PostalCode(string? value, string? country) =>
        Upper(CraFormat.NormalizePostalCode(value, country), 10);

    public static string? Upper(string? value, int max) => Text(value, max)?.ToUpperInvariant();
}
