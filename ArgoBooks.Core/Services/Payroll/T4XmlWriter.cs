using System.Globalization;
using System.Text;
using System.Xml.Linq;
using ArgoBooks.Core.Models.Payroll;
using static ArgoBooks.Core.Services.Payroll.PayrollXml;

namespace ArgoBooks.Core.Services.Payroll;

/// <summary>
/// Writes a T4 return as the XML CRA accepts for electronic filing, following the **T619 2027V1 and T4 2027V2**
/// specifications: T619 for the transmittal and T4 for the return.
///
/// That version is year-stamped and revised within the year, and both halves changed in ways
/// that would reject a previously working file: the T619 language code became required, and the
/// T4 gained a validation that the account number on the slip and on the summary must match.
/// Re-read the "What's new" section of both when preparing a January rate edition, and update
/// the version named here so the next person can tell whether anyone has. See
/// docs/PayrollRateUpdates.md, "What else needs a look each year".
///
/// Two of CRA's rules shape almost every decision here:
///
/// An optional element carrying no value causes the whole submission to be REJECTED, a
/// validation added in October 2025. So nothing is written speculatively: every optional
/// element is omitted unless it has content. Only the elements CRA marks required are always
/// present, and those are filled with a defined empty value rather than left blank.
///
/// The payroll account number on every slip must equal the one on the summary. It is
/// therefore taken from the return and written to both, never from anything per-employee.
/// </summary>
public static class T4XmlWriter
{
    /// <summary>
    /// Builds the whole submission: the T619 transmittal record, then the return.
    ///
    /// The T619 was left out once, on the reasoning that a transmittal belongs to whoever
    /// transmits rather than to the return. CRA's specification says otherwise in as many words,
    /// "T619 applicable to all return types", and shows it as the first child of Submission with
    /// the returns after it. A file without one is rejected on upload, which is a failure that
    /// arrives at the February deadline against a document whose every slip is correct.
    /// </summary>
    public static XDocument Build(T4Return t4)
    {
        ArgumentNullException.ThrowIfNull(t4);

        var slips = t4.Slips.Select(slip => BuildSlip(t4, slip));

        var root = new XElement("Submission",
            new XAttribute(XNamespace.Xmlns + "xsi", "http://www.w3.org/2001/XMLSchema-instance"),
            T619Writer.Build(ToDetails(t4)),
            new XElement("Return",
                new XElement("T4",
                    slips,
                    BuildSummary(t4))));

        return new XDocument(new XDeclaration("1.0", "UTF-8", null), root);
    }

    private static T619Details ToDetails(T4Return t4) => new(
        t4.TaxYear, t4.PayrollAccountNumber, t4.EmployerName, t4.EmployerAddress.Country,
        t4.ContactName, t4.ContactPhone, t4.ContactEmail, t4.LanguageCode);

    public static string BuildString(T4Return t4)
    {
        var builder = new StringBuilder();
        using var writer = new Utf8StringWriter(builder);
        Build(t4).Save(writer, SaveOptions.None);
        return builder.ToString();
    }

    private static XElement BuildSlip(T4Return t4, T4Slip slip)
    {
        var name = new XElement("EMPE_NM", Required("snm", Name(slip.Surname, 20)));
        Add(name, "gvn_nm", Name(slip.GivenName, 12));
        Add(name, "init", Initial(slip.Initial));

        var address = new XElement("EMPE_ADDR");
        Add(address, "addr_l1_txt", Street(slip.Address.Street, 30));
        Add(address, "cty_nm", Street(slip.Address.City, 28));
        Add(address, "prov_cd", ProvinceCode(slip.Address.State, slip.Address.Country));
        Add(address, "cntry_cd", CraFormat.Alpha3Country(slip.Address.Country));
        Add(address, "pstl_cd", PostalCode(slip.Address.ZipCode, slip.Address.Country));

        var amounts = new XElement("T4_AMT");

        // Boxes 24 and 26 are required even when nil, which is why they are added unconditionally while the others are not.
        Add(amounts, "empt_incamt", Money(slip.EmploymentIncome));

        // CRA does not allow CPP and QPP on one slip, so a Quebec employee's money goes in boxes 17 and 17A and the CPP elements are left out.
        if (slip.IsQuebec)
        {
            Add(amounts, "qpp_cntrb_amt", Money(slip.CppContributions));
            Add(amounts, "qppe_cntrb_amt", Money(slip.Cpp2Contributions));
        }
        else
        {
            Add(amounts, "cpp_cntrb_amt", Money(slip.CppContributions));
            Add(amounts, "cppe_cntrb_amt", Money(slip.Cpp2Contributions));
        }

        Add(amounts, "empe_eip_amt", Money(slip.EiPremiums));
        Add(amounts, "itx_ddct_amt", Money(slip.IncomeTaxDeducted));
        amounts.Add(new XElement("ei_insu_ern_amt", Money(slip.InsurableEarnings) ?? "0.00"));
        amounts.Add(new XElement("cpp_qpp_ern_amt", Money(slip.PensionableEarnings) ?? "0.00"));

        // Boxes 55 and 56, Quebec only. Optional, so omitted rather than zeroed elsewhere.
        Add(amounts, "prov_pip_amt", Money(slip.QpipPremiums));
        Add(amounts, "prov_insu_ern_amt", Money(slip.QpipInsurableEarnings));

        var element = new XElement("T4Slip", name);

        if (address.HasElements)
        {
            element.Add(address);
        }

        // All zeroes is CRA's defined value for a missing SIN. It is accepted and it is also a
        // flag: the guide warns that it stops the employee's CPP being credited to them.
        element.Add(new XElement("sin", Digits(slip.Sin, 9) is { Length: 9 } sin ? sin : "000000000"));
        Add(element, "empe_nbr", Text(slip.EmployeeNumber, 20));
        element.Add(new XElement("bn", Upper(t4.PayrollAccountNumber, 15) ?? string.Empty));
        element.Add(new XElement("cpp_qpp_xmpt_cd", slip.CppExemptAllYear ? "1" : "0"));
        element.Add(new XElement("ei_xmpt_cd", slip.EiExemptAllYear ? "1" : "0"));

        // Box 28's QPIP exemption. Only meaningful in Quebec, and optional, so it is written
        // only where it says something.
        if (slip.IsQuebec)
        {
            element.Add(new XElement("prov_pip_xmpt_cd", slip.QpipPremiums > 0 ? "0" : "1"));
        }
        element.Add(new XElement("rpt_tcd", ReportCode(t4.ReportType)));
        element.Add(new XElement("empt_prov_cd", Upper(slip.ProvinceOfEmployment, 2) ?? string.Empty));
        element.Add(new XElement("empr_dntl_ben_rpt_cd", ((int)slip.DentalBenefit).ToString(CultureInfo.InvariantCulture)));
        element.Add(amounts);

        return element;
    }

    private static XElement BuildSummary(T4Return t4)
    {
        var name = new XElement("EMPR_NM", Required("l1_nm", Name(t4.EmployerName, 30)));

        var address = new XElement("EMPR_ADDR");
        Add(address, "addr_l1_txt", Street(t4.EmployerAddress.Street, 30));
        Add(address, "cty_nm", Street(t4.EmployerAddress.City, 28));
        Add(address, "prov_cd", ProvinceCode(t4.EmployerAddress.State, t4.EmployerAddress.Country));
        Add(address, "cntry_cd", CraFormat.Alpha3Country(t4.EmployerAddress.Country));
        Add(address, "pstl_cd", PostalCode(t4.EmployerAddress.ZipCode, t4.EmployerAddress.Country));

        // CRA wants the area code separately from the rest, and the rest hyphenated as 3-4.
        string phone = Digits(t4.ContactPhone, 10) ?? string.Empty;
        var contact = new XElement("CNTC",
            new XElement("cntc_nm", Name(t4.ContactName, 22) ?? string.Empty),
            new XElement("cntc_area_cd", phone.Length >= 10 ? phone[..3] : string.Empty),
            new XElement("cntc_phn_nbr", phone.Length >= 10 ? $"{phone[3..6]}-{phone[6..10]}" : string.Empty));

        var totals = new XElement("T4_TAMT");
        Add(totals, "tot_empt_incamt", Money(t4.TotalEmploymentIncome));
        Add(totals, "tot_empe_cpp_amt", Money(t4.TotalEmployeeCpp));
        Add(totals, "tot_empe_cppe_amt", Money(t4.TotalEmployeeCpp2));
        Add(totals, "tot_empe_eip_amt", Money(t4.TotalEmployeeEi));
        Add(totals, "tot_itx_ddct_amt", Money(t4.TotalIncomeTax));
        Add(totals, "tot_empr_cpp_amt", Money(t4.TotalEmployerCpp));
        Add(totals, "tot_empr_cppe_amt", Money(t4.TotalEmployerCpp2));
        Add(totals, "tot_empr_eip_amt", Money(t4.TotalEmployerEi));

        var summary = new XElement("T4Summary",
            new XElement("bn", Upper(t4.PayrollAccountNumber, 15) ?? string.Empty),
            name);

        if (address.HasElements)
        {
            summary.Add(address);
        }

        summary.Add(contact);
        summary.Add(new XElement("tx_yr", t4.TaxYear.ToString(CultureInfo.InvariantCulture)));
        summary.Add(new XElement("slp_cnt", t4.Slips.Count.ToString(CultureInfo.InvariantCulture)));
        summary.Add(new XElement("rpt_tcd", SummaryReportCode(t4.ReportType)));

        // CRA accepts this for report type A only, and an optional element with no value rejects the whole submission.
        if (t4.ReportType == T4ReportType.Amendment)
        {
            Add(summary, "fileramendmentnote", Text(t4.AmendmentNote, 1309));
        }

        summary.Add(totals);

        return summary;
    }
}
