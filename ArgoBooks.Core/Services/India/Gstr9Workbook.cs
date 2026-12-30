using ArgoBooks.Core.Data;
using ClosedXML.Excel;

namespace ArgoBooks.Core.Services.India;

/// <summary>GSTR-9 as an Excel workbook whose sheets follow GSTN's GSTR-9 offline tool, with every row in the form's order and Central tax first, so each figure can be copied into the tool's sheet of the same name.</summary>
public static class Gstr9Workbook
{
    /// <summary>Each row's wording on Form GSTR-9 (notification 13/2025-Central Tax).</summary>
    private static readonly Dictionary<string, string> Rows = new(StringComparer.Ordinal)
    {
        ["4A"] = "Supplies made to un-registered persons (B2C)",
        ["4B"] = "Supplies made to registered persons (B2B)",
        ["4C"] = "Zero rated supply (Export) on payment of tax (except supplies to SEZs)",
        ["4D"] = "Supply to SEZs on payment of tax",
        ["4E"] = "Deemed Exports",
        ["4F"] = "Advances on which tax has been paid but invoice has not been issued (not covered under (A) to (E) above)",
        ["4G"] = "Inward supplies on which tax is to be paid on reverse charge basis",
        ["4G1"] = "Supplies on which e-commerce operator is required to pay tax as per section 9(5) (including amendments, if any) [E-commerce operator to report]",
        ["4H"] = "Sub-total (A to G1 above)",
        ["4I"] = "Credit Notes issued in respect of transactions specified in (B) to (E) above (-)",
        ["4J"] = "Debit Notes issued in respect of transactions specified in (B) to (E) above (+)",
        ["4K"] = "Supplies / tax declared through Amendments (+)",
        ["4L"] = "Supplies / tax reduced through Amendments (-)",
        ["4M"] = "Sub-total (I to L above)",
        ["4N"] = "Supplies and advances on which tax is to be paid (H + M) above",
        ["5A"] = "Zero rated supply (Export) without payment of tax",
        ["5B"] = "Supply to SEZs without payment of tax",
        ["5C"] = "Supplies on which tax is to be paid by the recipient on reverse charge basis",
        ["5C1"] = "Supplies on which tax is to be paid by e-commerce operators as per section 9(5) [Supplier to report]",
        ["5D"] = "Exempted",
        ["5E"] = "Nil Rated",
        ["5F"] = "Non-GST supply (includes 'no supply')",
        ["5G"] = "Sub-total (A to F above)",
        ["5H"] = "Credit Notes issued in respect of transactions specified in A to F above (-)",
        ["5I"] = "Debit Notes issued in respect of transactions specified in A to F above (+)",
        ["5J"] = "Supplies declared through Amendments (+)",
        ["5K"] = "Supplies reduced through Amendments (-)",
        ["5L"] = "Sub-Total (H to K above)",
        ["5M"] = "Turnover on which tax is not to be paid (G + L above)",
        ["5N"] = "Total Turnover (including advances) (4N + 5M - 4G - 4G1 above)",
        ["6A"] = "Total amount of input tax credit availed through FORM GSTR-3B (sum total of Table 4A of FORM GSTR-3B)",
        ["6A1"] = "ITC of preceding financial year availed in the financial year (which is included in 6A above) other than ITC reclaimed under rule 37 and rule 37A",
        ["6A2"] = "Net ITC of the financial year =(A-A1)",
        ["6B"] = "Inward supplies (other than imports and inward supplies liable to reverse charge but includes services received from SEZs)",
        ["6C"] = "Inward supplies received from unregistered persons liable to reverse charge (other than B above) on which tax is paid & ITC availed",
        ["6D"] = "Inward supplies received from registered persons liable to reverse charge (other than B above) on which tax is paid and ITC availed",
        ["6E"] = "Import of goods (including supplies from SEZs)",
        ["6F"] = "Import of services (excluding inward supplies from SEZs)",
        ["6G"] = "Input Tax credit received from ISD",
        ["6H"] = "Amount of ITC reclaimed under the provisions of the Act",
        ["6I"] = "Sub-total (B to H above)",
        ["6J"] = "Difference (I-A2 above)",
        ["6K"] = "Transition Credit through TRAN-I (including revisions if any)",
        ["6L"] = "Transition Credit through TRAN-II",
        ["6M"] = "ITC availed through ITC-01, ITC 02 and ITC-02A (other than GSTR-3B and TRAN Forms)",
        ["6N"] = "Sub-total (K to M above)",
        ["6O"] = "Total ITC availed (I + N above)",
        ["7A"] = "As per Rule 37",
        ["7A1"] = "As per Rule 37A",
        ["7A2"] = "As per rule 38",
        ["7B"] = "As per Rule 39",
        ["7C"] = "As per Rule 42",
        ["7D"] = "As per Rule 43",
        ["7E"] = "As per section 17(5)",
        ["7F"] = "Reversal of TRAN-I credit",
        ["7G"] = "Reversal of TRAN-II credit",
        ["7H"] = "Other reversals (pl. specify)",
        ["7I"] = "Total ITC Reversed (Sum of A to H above)",
        ["7J"] = "Net ITC Available for Utilization (6O - 7I)",
        ["8A"] = "ITC as per GSTR-2A (Table 3 & 5 thereof)",
        ["8B"] = "ITC as per 6(B) above",
        ["8C"] = "ITC on inward supplies (other than imports and inward supplies liable to reverse charge but includes services received from SEZs) received during the financial year but availed in the next financial year up to specified period",
        ["8D"] = "Difference [A-(B+C)]",
        ["8E"] = "ITC available but not availed",
        ["8F"] = "ITC available but ineligible",
        ["8G"] = "IGST paid on import of goods (including supplies from SEZ)",
        ["8H"] = "IGST credit availed on import of goods (as per 6(E) above) in the financial year",
        ["8H1"] = "IGST Credit availed on Import of goods in next financial year",
        ["8I"] = "Difference [G-(H+H1)]",
        ["8J"] = "ITC available but not availed on import of goods (Equal to I)",
        ["8K"] = "Total ITC to be lapsed in current financial year (E + F + J)",
        ["10"] = "Supplies / tax declared through Invoices / Debit Note / Amendments (+)",
        ["11"] = "Supplies / tax reduced through Amendments / Credit Note (-)",
        ["12"] = "ITC of the financial year reversed in the next financial year",
        ["13"] = "ITC of the financial year availed in the next financial year",
    };

    private static readonly Dictionary<string, string> Kinds = new(StringComparer.Ordinal)
    {
        ["inputs"] = "Inputs", ["capital"] = "Capital Goods", ["services"] = "Input Services"
    };

    private static readonly string[] TaxColumns = ["Central tax", "State/UT tax", "Integrated tax", "Cess"];

    // The offline tool takes a row the form marks (-) as an amount above zero and subtracts it itself.
    private static readonly HashSet<string> Subtracted = new(StringComparer.Ordinal) { "4I", "4L", "5H", "5K", "11" };

    /// <param name="guide">A line on the first sheet saying how to use the file, in the user's language.</param>
    public static byte[] Write(Gstr9Return ret, string guide)
    {
        ArgumentNullException.ThrowIfNull(ret);
        using var workbook = new XLWorkbook();

        var home = workbook.Worksheets.Add("Home");
        home.Cell(1, 1).Value = "GSTIN";
        home.Cell(1, 2).Value = ret.Gstin;
        home.Cell(2, 1).Value = "Financial Year";
        home.Cell(2, 2).Value = DueDates.IndiaFinancialYear.NameOf(ret.YearStart);
        home.Cell(4, 1).Value = guide;
        home.Range(1, 1, 2, 1).Style.Font.Bold = true;

        var sales = Sheet(workbook, "4 Outward", ["Table", "Nature of supplies", "Taxable value", .. TaxColumns]);
        foreach (string id in Gstr9.SalesRows)
            Add(sales, [id, Rows[id], .. Amounts(Filed(ret, id), taxable: true)]);

        var untaxed = Sheet(workbook, "5 Outward", ["Table", "Nature of supplies", "Taxable value"]);
        foreach (string id in Gstr9.UntaxedRows)
            Add(untaxed, id, Rows[id], Filed(ret, id).Taxable);

        var credit = Sheet(workbook, "6 ITC availed", ["Table", "Description", "Type", .. TaxColumns]);
        foreach (string id in Gstr9.CreditRows)
        {
            int colon = id.IndexOf(':');
            string table = colon < 0 ? id : id[..colon];
            string kind = colon < 0 ? string.Empty : Kinds[id[(colon + 1)..]];
            Add(credit, [table, Rows[table], kind, .. Amounts(ret.Row(id).Filed, taxable: false)]);
        }

        Taxes(Sheet(workbook, "7 ITC Rev", ["Table", "Description", .. TaxColumns]), Gstr9.ReversedRows, ret);
        Taxes(Sheet(workbook, "8 Other ITC", ["Table", "Description", .. TaxColumns]), Gstr9.OtherCreditRows, ret);

        var paid = Sheet(workbook, "9 Tax Paid",
            ["Description", "Tax payable", "Paid through cash", "Paid through ITC: Central tax", "Paid through ITC: State/UT tax", "Paid through ITC: Integrated tax",
                "Paid through ITC: Cess"]);
        foreach (var (name, payment) in new[] { ("Integrated tax", ret.Paid.Igst), ("Central tax", ret.Paid.Cgst), ("State/UT tax", ret.Paid.Sgst) })
            Add(paid, name, payment.Payable, payment.Cash, payment.FromCgst, payment.FromSgst, payment.FromIgst, 0m);
        foreach (string name in new[] { "Cess", "Interest", "Late fee", "Penalty", "Other" })
            Add(paid, name);

        var nextYear = Sheet(workbook, "10 PY trans in current FY", ["Table", "Description", "Taxable value", .. TaxColumns]);
        foreach (string id in Gstr9.NextYearRows.Where(id => id != "14"))
            Add(nextYear, [id, Rows[id], .. Amounts(Filed(ret, id), taxable: id is "10" or "11")]);

        var differential = Sheet(workbook, "14 Differential tax", ["Description", "Payable", "Paid"]);
        var tax = ret.Row("14").Filed.Tax;
        foreach (var (name, amount) in new[] { ("Integrated tax", tax.Igst), ("Central tax", tax.Cgst), ("State/UT tax", tax.Sgst) })
            Add(differential, name, amount);
        Add(differential, "Cess");
        Add(differential, "Interest");

        var hsn = Sheet(workbook, "17 HSN Outward",
            ["HSN code", "Description", "UQC", "Total quantity", "Total taxable value", "Is supply applicable for concessional rate", "Rate of tax (%)", "Integrated tax",
                "Central tax", "State/UT tax", "Cess", "Action"]);
        // The tool stops on a UQC of NA, wants no unit or quantity for a service, and greys out the concessional-rate column from 2024-25.
        string concessional = ret.YearStart.Year >= 2024 ? string.Empty : "No";
        foreach (var row in ret.Hsn)
        {
            bool service = row.IsService || row.Unit == GstUnits.ForServices;
            Add(hsn, row.Hsn, row.Description, service ? string.Empty : Gstr1Workbook.Unit(row.Unit), service ? string.Empty : (double)row.Quantity, row.Taxable,
                concessional, (double)row.Rate, row.Tax.Igst, row.Tax.Cgst, row.Tax.Sgst, 0m, "Add");
        }

        foreach (IXLWorksheet sheet in workbook.Worksheets)
            sheet.Columns().AdjustToContents(8d, 80d);

        using var ms = new MemoryStream();
        workbook.SaveAs(ms);
        return ms.ToArray();
    }

    // The portal fills rows from GSTR-2B, so they stay blank here rather than showing a zero that isn't one.
    private static void Taxes(IXLWorksheet sheet, IEnumerable<string> ids, Gstr9Return ret)
    {
        foreach (string id in ids)
        {
            object[] cells = Gstr9.PortalRows.Contains(id) ? [id, Rows[id]] : [id, Rows[id], .. Amounts(ret.Row(id).Filed, taxable: false)];
            Add(sheet, cells);
        }
    }

    private static Gstr9Amounts Filed(Gstr9Return ret, string id) => Subtracted.Contains(id) ? default(Gstr9Amounts) - ret.Row(id).Filed : ret.Row(id).Filed;

    private static object[] Amounts(Gstr9Amounts amounts, bool taxable) => taxable
        ? [amounts.Taxable, amounts.Tax.Cgst, amounts.Tax.Sgst, amounts.Tax.Igst, 0m]
        : [amounts.Tax.Cgst, amounts.Tax.Sgst, amounts.Tax.Igst, 0m];

    private static IXLWorksheet Sheet(XLWorkbook workbook, string name, string[] columns)
    {
        var sheet = workbook.Worksheets.Add(name);
        for (int i = 0; i < columns.Length; i++)
        {
            var cell = sheet.Cell(1, i + 1);
            cell.Value = columns[i];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.LightBlue;
        }

        return sheet;
    }

    private static void Add(IXLWorksheet sheet, params object[] values)
    {
        int row = (sheet.LastRowUsed()?.RowNumber() ?? 1) + 1;
        for (int i = 0; i < values.Length; i++)
        {
            var cell = sheet.Cell(row, i + 1);
            switch (values[i])
            {
                case decimal amount:
                    cell.Value = amount;
                    cell.Style.NumberFormat.Format = "0.00";
                    break;
                case double number:
                    cell.Value = number;
                    cell.Style.NumberFormat.Format = "0.##";
                    break;
                default:
                    cell.Value = values[i].ToString();
                    break;
            }
        }
    }
}
