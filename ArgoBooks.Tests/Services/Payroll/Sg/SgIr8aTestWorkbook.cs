using ArgoBooks.Core.Models.Payroll.Sg.Rates;
using ArgoBooks.Core.Services.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Sg.Rates;
using ClosedXML.Excel;

namespace ArgoBooks.Tests.Services.Payroll.Sg;

/// <summary>A workbook laid out like IRAS's IR8A import template, built in the test so the fill is checked without a download.</summary>
internal static class SgIr8aTestWorkbook
{
    private static readonly Lazy<SgIr8aRules> BuiltIn = new(() => new SgPayrollRateService().GetEmbedded("SG-2026")!.Ir8a);

    /// <summary>The built-in 2026 edition's IR8A rules, which the tests fill against.</summary>
    public static SgIr8aRules Rules => BuiltIn.Value;

    public static readonly string[] AccommodationHeaders =
    [
        "*ID Type [Choose option]", "*ID No.", "Accommodation ID", "1. Address Details", "Occupation From (YYYY-MM-DD)", "Occupation to (YYYY-MM-DD)",
        "No.of Days", "No.of employees sharing the premises(excluding family members who are not employees) Max up to 999",
        "2a. Annual Value of Premises for the Period Provided", "2b. Value of Furniture &Fittings", "Value of Furniture &Fittings (2a* 2b)",
        "2c. Rent Paid to Landlord including Rental of Furiniture & Fittings(apportioned amount, if applicable)", "2d. Taxable Value of Residence (a + b) or (c) ",
        "2e. Total Rent Paid by Employee for Place of Residence", "2f. Total Taxable Value of Place of Residence (2d - 2e)",
        "2g. Utilities/ Telephone/ Pager/ Suitcase/ Golf Bag & Accessories/ Camera/ Electronic Gadgets(e.g. Tablet, Laptop)", "2h. Driver", "2i. Servant",
        "2j. Taxable Value of Utilities and Housekeeping Costs (2g + 2h + 2i)", "Overwrite computed value in 2a & 2b",
    ];

    public static readonly string[] HotelHeaders =
    [
        "*ID Type [Choose option]", "*ID No.", "Hotel Accommodation", "3a. Actual Cost of Hotel Accommodation/ Serviced Apartment within Hotel Building",
        "3b. Amount Paid by Employee", "3c. Taxable Value of Hotel Accommodation (3a - 3b)", "4a. Cost of Home Leave Passages and Incidental Benefits Provided to Employee and his/ her Family",
        "4b. Interest payment made by the employer to a third party on behalf of an employee", "4c. insurance Premiums Paid by the Employer",
        "4d. Free or Subsidised Holidays including Air Passages etc", "4e.Educational Expenses including Tutor Provided",
        "4f. Entrance/ Transfer Fees and Annual Subscription to Social or Recreational Clubs", "4g. Gains from Assets", "4h. Full Cost of Motor Vehicles Given to Employee",
        "4i. Car Benefits", "4j. Other non - monetary awards/ benefits which do not fall within the previous items", "Total Value of Benefits in kind(items 2 to 4)",
    ];

    /// <summary>IRAS's sheet names, "version 1.0" in IR8A!A1, the edition's 44 headers in row 5, the Appendix 8A headers, and the ID type list on IR8A!B6:B205.</summary>
    /// <param name="change">Edits the workbook before it is saved, for the tests of a changed layout.</param>
    public static byte[] Build(Action<XLWorkbook>? change = null)
    {
        SgIr8aRules rules = Rules;
        using var book = new XLWorkbook();
        book.AddWorksheet("Instructions(Read Me)").Cell("A2").Value = "Things to note in preparing IR8A template:";

        IXLWorksheet ir8a = book.AddWorksheet(SgIr8aTemplate.Ir8aSheet);
        ir8a.Cell("A1").Value = rules.TemplateVersion;
        for (int row = 2; row <= 4; row++)
        {
            ir8a.Cell(row, 1).Value = "-";
        }

        for (int i = 0; i < rules.Headers.Count; i++)
        {
            ir8a.Cell(5, i + 1).Value = rules.Headers[i];
        }

        IXLWorksheet accommodation = book.AddWorksheet(SgIr8aTemplate.AccommodationSheet);
        for (int i = 0; i < AccommodationHeaders.Length; i++)
        {
            accommodation.Cell(1, i + 1).Value = AccommodationHeaders[i];
        }

        IXLWorksheet hotel = book.AddWorksheet(SgIr8aTemplate.HotelSheet);
        for (int i = 0; i < HotelHeaders.Length; i++)
        {
            hotel.Cell(1, i + 1).Value = HotelHeaders[i];
        }

        book.AddWorksheet("Appendix 8B").Cell("A1").Value = "*ID Type [Choose option]";

        IXLWorksheet lists = book.AddWorksheet("DropDownList");
        lists.Cell("D1").Value = "ID_Type";
        string[] idTypes = ["NRIC", "FIN", "Work Permit No", "Malaysian IC", "Passport No"];
        for (int i = 0; i < idTypes.Length; i++)
        {
            lists.Cell(i + 3, 4).Value = idTypes[i];
        }

        lists.Visibility = XLWorksheetVisibility.Hidden;
        book.DefinedNames.Add("ID_Type", "DropDownList!$D$2:$D$7");
        ir8a.Range("B6:B205").CreateDataValidation().List("ID_Type", true);

        change?.Invoke(book);
        using var stream = new MemoryStream();
        book.SaveAs(stream);
        return stream.ToArray();
    }
}
