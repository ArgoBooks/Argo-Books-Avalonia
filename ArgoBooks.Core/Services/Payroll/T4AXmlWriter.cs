using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Payroll;
using static ArgoBooks.Core.Services.Payroll.PayrollXml;

namespace ArgoBooks.Core.Services.Payroll;

/// <summary>
/// Writes a T4A return as the XML CRA accepts, following the 2027V1 T619 and T4A specification (no T4A changes for 2027).
/// Its facts that shape everything here: a slip's account number must equal the summary's, and an optional element left empty rejects the whole submission.
/// </summary>
public static partial class T4AXmlWriter
{
    private const string NoSin = "000000000";

    private const string NoBusinessNumber = "000000000RC0000";

    [GeneratedRegex(@"^\d{9}[A-Z]{2}\d{4}$")]
    private static partial Regex BusinessNumberPattern();

    /// <summary>Builds the whole submission: the T619 transmittal, then every slip, then the one summary.</summary>
    public static XDocument Build(T4AReturn t4a)
    {
        ArgumentNullException.ThrowIfNull(t4a);

        var details = new T619Details(
            t4a.TaxYear, t4a.PayrollAccountNumber, t4a.PayerName, t4a.PayerAddress.Country,
            t4a.ContactName, t4a.ContactPhone, t4a.ContactEmail, t4a.LanguageCode);

        var root = new XElement("Submission",
            new XAttribute(XNamespace.Xmlns + "xsi", "http://www.w3.org/2001/XMLSchema-instance"),
            T619Writer.Build(details),
            new XElement("Return",
                new XElement("T4A",
                    t4a.Slips.Select(slip => BuildSlip(t4a, slip)),
                    BuildSummary(t4a))));

        return new XDocument(new XDeclaration("1.0", "UTF-8", null), root);
    }

    public static string BuildString(T4AReturn t4a)
    {
        var builder = new StringBuilder();
        using var writer = new Utf8StringWriter(builder);
        Build(t4a).Save(writer, SaveOptions.None);
        return builder.ToString();
    }

    private static XElement BuildSlip(T4AReturn t4a, T4ASlip slip)
    {
        bool person = slip.Kind == ContractorKind.Person;
        var element = new XElement("T4ASlip");

        // CRA wants the recipient's personal name or the corporation's, never both.
        if (person)
        {
            var name = new XElement("RCPNT_NM", Required("snm", Name(slip.Surname, 20)));
            Add(name, "gvn_nm", Name(slip.GivenName, 12));
            Add(name, "init", Initial(slip.Initial));
            element.Add(name);
        }

        element.Add(new XElement("sin", person && Digits(slip.Sin, 9) is { Length: 9 } sin ? sin : NoSin));

        string businessNumber = Upper(slip.BusinessNumber, 15) ?? string.Empty;
        element.Add(new XElement("rcpnt_bn", BusinessNumberPattern().IsMatch(businessNumber) ? businessNumber : NoBusinessNumber));

        if (!person)
        {
            element.Add(new XElement("RCPNT_CORP_NM", Required("l1_nm", Name(slip.BusinessName, 30))));
        }

        XElement address = Address(slip.Address, "RCPNT_ADDR");
        if (address.HasElements)
        {
            element.Add(address);
        }

        element.Add(new XElement("bn", Upper(t4a.PayrollAccountNumber, 15) ?? string.Empty));
        element.Add(new XElement("rpt_tcd", ReportCode(t4a.ReportType)));

        var amounts = new XElement("T4A_AMT");
        Add(amounts, "fee_or_oth_srvc_amt", Money(slip.Fees));
        if (amounts.HasElements)
        {
            element.Add(amounts);
        }

        return element;
    }

    private static XElement BuildSummary(T4AReturn t4a)
    {
        XElement address = Address(t4a.PayerAddress, "PAYR_ADDR");

        // CRA wants the area code separately from the rest, and the rest hyphenated as 3-4.
        string phone = Digits(t4a.ContactPhone, 10) ?? string.Empty;
        var contact = new XElement("CNTC",
            new XElement("cntc_nm", Name(t4a.ContactName, 22) ?? string.Empty),
            new XElement("cntc_area_cd", phone.Length >= 10 ? phone[..3] : string.Empty),
            new XElement("cntc_phn_nbr", phone.Length >= 10 ? $"{phone[3..6]}-{phone[6..10]}" : string.Empty));

        var summary = new XElement("T4ASummary",
            new XElement("bn", Upper(t4a.PayrollAccountNumber, 15) ?? string.Empty),
            new XElement("PAYR_NM", Required("l1_nm", Name(t4a.PayerName, 30))));

        if (address.HasElements)
        {
            summary.Add(address);
        }

        summary.Add(contact);
        summary.Add(new XElement("tx_yr", t4a.TaxYear.ToString(CultureInfo.InvariantCulture)));
        summary.Add(new XElement("slp_cnt", t4a.Slips.Count.ToString(CultureInfo.InvariantCulture)));
        summary.Add(new XElement("rpt_tcd", SummaryReportCode(t4a.ReportType)));

        // CRA accepts this for report type A only, and an optional element with no value rejects the whole submission.
        if (t4a.ReportType == T4ReportType.Amendment)
        {
            Add(summary, "fileramendmentnote", Text(t4a.AmendmentNote, 1309));
        }

        var totals = new XElement("T4A_TAMT");
        Add(totals, "rpt_tot_fee_srvc_amt", Money(t4a.TotalFees));
        if (totals.HasElements)
        {
            summary.Add(totals);
        }

        return summary;
    }

    private static XElement Address(Core.Models.Common.Address source, string container)
    {
        var address = new XElement(container);
        Add(address, "addr_l1_txt", Street(source.Street, 30));
        Add(address, "cty_nm", Street(source.City, 28));
        Add(address, "prov_cd", ProvinceCode(source.State, source.Country));
        Add(address, "cntry_cd", CraFormat.Alpha3Country(source.Country));
        Add(address, "pstl_cd", PostalCode(source.ZipCode, source.Country));
        return address;
    }
}
