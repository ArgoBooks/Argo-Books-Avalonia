using System.Globalization;
using System.Xml.Linq;
using static ArgoBooks.Core.Services.Payroll.PayrollXml;

namespace ArgoBooks.Core.Services.Payroll;

/// <summary>What the T619 transmittal needs from whichever return is being sent.</summary>
public sealed record T619Details(
    int TaxYear,
    string AccountNumber,
    string TransmitterName,
    string? TransmitterCountry,
    string ContactName,
    string ContactPhone,
    string ContactEmail,
    string LanguageCode);

/// <summary>Writes the T619 transmittal record that opens every CRA submission, the same for a T4 and a T4A.</summary>
public static class T619Writer
{
    /// <summary>
    /// The T619. Says who is sending the submission and where CRA should write back.
    ///
    /// For this app's employer the transmitter and the employer are the same person, so the
    /// account number is the payroll account number from the return. CRA requires it to match
    /// the credentials used to sign in, which for a small employer filing their own return it
    /// does by definition.
    ///
    /// The field ORDER is the specification's own sequence rather than anything chosen here. It
    /// is an ordered schema, so a correct set of fields in a different order still rejects.
    /// </summary>
    public static XElement Build(T619Details details)
    {
        ArgumentNullException.ThrowIfNull(details);

        string account = Upper(details.AccountNumber, 15) ?? string.Empty;
        string phone = Digits(details.ContactPhone, 10) ?? string.Empty;

        var contact = new XElement("CNTC",
            new XElement("cntc_nm", Name(details.ContactName, 35) ?? string.Empty),
            new XElement("cntc_area_cd", phone.Length >= 10 ? phone[..3] : string.Empty),
            new XElement("cntc_phn_nbr", phone.Length >= 10 ? $"{phone[3..6]}-{phone[6..10]}" : string.Empty),
            new XElement("cntc_email_area", Text(details.ContactEmail, 60) ?? string.Empty));

        var transmittal = new XElement("T619",
            new XElement("TransmitterAccountNumber", new XElement("bn15", account)),
            new XElement("sbmt_ref_id", SubmissionReference(details)),

            // One return per submission, so one summary. This counts summaries and not slips:
            // sending the slip count would tell CRA to expect that many returns inside.
            new XElement("summ_cnt", "1"),
            new XElement("lang_cd", LanguageCode(details.LanguageCode)),
            new XElement("TransmitterName", Required("l1_nm", Name(details.TransmitterName, 35))),
            new XElement("TransmitterCountryCode", TransmitterCountry(details)),
            contact);

        return transmittal;
    }

    /// <summary>
    /// A short reference the transmitter makes up to tell one submission from another. CRA caps
    /// it at eight characters and rejects spaces, hyphens and punctuation, so it is built from
    /// the tax year and the account number rather than from anything free-form.
    /// </summary>
    private static string SubmissionReference(T619Details details)
    {
        string digits = new(details.AccountNumber.Where(char.IsAsciiDigit).ToArray());
        string tail = digits.Length >= 4 ? digits[^4..] : digits.PadLeft(4, '0');

        return $"{details.TaxYear.ToString(CultureInfo.InvariantCulture)}{tail}";
    }

    /// <summary>E or F, and nothing else. Anything unrecognised is English.</summary>
    private static string LanguageCode(string? value) =>
        string.Equals(value?.Trim(), "F", StringComparison.OrdinalIgnoreCase) ? "F" : "E";

    /// <summary>
    /// Three letter ISO country code for where the transmitter is. Taken from the employer
    /// address, since they are the same party, and defaulting to Canada because an employer
    /// filing a T4 has a Canadian payroll account by definition.
    /// </summary>
    private static string TransmitterCountry(T619Details details) =>
        CraFormat.Alpha3Country(details.TransmitterCountry) ?? "CAN";
}
