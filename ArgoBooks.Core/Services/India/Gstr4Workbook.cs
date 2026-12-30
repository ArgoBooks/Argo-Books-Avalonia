using ArgoBooks.Core.Data;
using ClosedXML.Excel;

namespace ArgoBooks.Core.Services.India;

/// <summary>GSTR-4 as an Excel workbook whose sheets and columns follow GSTN's GSTR-4 (Annual) offline tool, so each row can be copied into the tool's sheet of the same name.</summary>
public static class Gstr4Workbook
{
    /// <summary>The outward rows of the tool's table 6, rows 1 to 5.</summary>
    public static readonly IReadOnlyList<decimal> OutwardRates = [0m, 1m, 2m, 5m, 6m];

    private static readonly string[] SupplierColumns =
        ["GSTIN of supplier", "Place of supply", "Supply type", "Taxable value", "Rate", "Integrated tax", "Central tax", "State/UT tax", "Cess", "Action", "Supplier"];

    /// <param name="home">The dealer's state, the place of supply of what it buys.</param>
    /// <param name="guide">A line on the first sheet saying how to use the file, in the user's language.</param>
    public static byte[] Write(Gstr4Return annual, string? gstin, GstState? home, string guide)
    {
        ArgumentNullException.ThrowIfNull(annual);
        using var workbook = new XLWorkbook();
        string place = home?.PlaceOfSupply ?? string.Empty;

        var first = workbook.Worksheets.Add("Home");
        first.Cell(1, 1).Value = "GSTIN";
        first.Cell(1, 2).Value = gstin ?? string.Empty;
        first.Cell(2, 1).Value = "Financial year";
        first.Cell(2, 2).Value = DueDates.IndiaFinancialYear.NameOf(annual.YearStart);
        first.Cell(4, 1).Value = guide;
        first.Range(1, 1, 2, 1).Style.Font.Bold = true;

        var registered = Sheet(workbook, "4A. B2B", SupplierColumns);
        var registeredReverse = Sheet(workbook, "4B. B2BRC", SupplierColumns);
        var unregistered = Sheet(workbook, "4C. URP",
            ["PAN", "Reverse charge", "Place of supply", "Supply type", "Taxable value", "Rate", "Integrated tax", "Central tax", "State/UT tax", "Cess", "Action", "Supplier"]);
        var imported = Sheet(workbook, "4D. IMPS", ["Place of supply", "Taxable value", "Rate", "Integrated tax", "Cess", "Action", "Supplier"]);

        foreach (Gstr4Purchase row in annual.Purchases)
        {
            string supplyType = row.InterState ? "Inter-State" : "Intra-State";
            GstHeads tax = row.Amount.Tax;
            switch (row.Table)
            {
                case Gstr4Table.Registered or Gstr4Table.RegisteredReverse:
                    Add(row.Table == Gstr4Table.Registered ? registered : registeredReverse,
                        row.Gstin ?? string.Empty, place, supplyType, row.Amount.Value, Rate(row.Rate), tax.Igst, tax.Cgst, tax.Sgst, 0m, "Add", row.Supplier);
                    break;
                case Gstr4Table.Unregistered when row.ReverseCharge:
                    Add(unregistered, row.Pan ?? string.Empty, "Yes", place, supplyType, row.Amount.Value, Rate(row.Rate), tax.Igst, tax.Cgst, tax.Sgst, 0m, "Add", row.Supplier);
                    break;
                case Gstr4Table.Unregistered:
                    // Purchases without reverse charge go in as one total, with no rate or tax.
                    Add(unregistered, string.Empty, "No", place, "Intra-State", row.Amount.Value, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, "Add",
                        string.Empty);
                    break;
                case Gstr4Table.ImportedServices:
                    Add(imported, place, row.Amount.Value, Rate(row.Rate), tax.Igst, 0m, "Add", row.Supplier);
                    break;
            }
        }

        var statements = Sheet(workbook, "5. CMP-08", ["Sr no", "Description", "Value", "Integrated tax", "Central tax", "State/UT tax", "Cess"]);
        var ended = annual.Quarters.Where(q => q.State != Gstr4QuarterState.NotYet).ToList();
        GstValue outward = ended.Aggregate(default(GstValue), (sum, q) => sum + q.Outward);
        GstValue reverse = ended.Aggregate(default(GstValue), (sum, q) => sum + q.Reverse);
        GstHeads paid = outward.Tax + reverse.Tax;
        Add(statements, 1, "Outward supplies (including exempt supplies)", outward.Value, outward.Tax.Igst, outward.Tax.Cgst, outward.Tax.Sgst, 0m);
        Add(statements, 2, "Inward supplies attracting reverse charge including import of services", reverse.Value, reverse.Tax.Igst, reverse.Tax.Cgst,
            reverse.Tax.Sgst, 0m);
        Add(statements, 3, "Tax paid (1+2)", string.Empty, paid.Igst, paid.Cgst, paid.Sgst, 0m);
        Add(statements, 4, "Interest paid, if any", string.Empty, 0m, 0m, 0m, 0m);

        var supplies = Sheet(workbook, "6. Inward outward supplies",
            ["Sr. No.", "Type of supply", "Rate of tax (%)", "Value", "Integrated tax", "Central tax", "State/UT tax", "Cess"]);
        int number = 1;
        foreach (decimal rate in OutwardRates)
        {
            GstValue sales = annual.Sales.Where(s => s.Rate == rate).Aggregate(default(GstValue), (sum, s) => sum + s.Amount);
            Add(supplies, number++, "Outward", Rate(rate), sales.Value, 0m, sales.Tax.Cgst, sales.Tax.Sgst, 0m);
        }

        foreach (var rate in annual.Purchases.Where(p => p.ReverseCharge).GroupBy(p => p.Rate).OrderBy(g => g.Key))
        {
            GstValue inward = rate.Aggregate(default(GstValue), (sum, p) => sum + p.Amount);
            Add(supplies, number++, "Inward", Rate(rate.Key), inward.Value, inward.Tax.Igst, inward.Tax.Cgst, inward.Tax.Sgst, 0m);
        }

        foreach (IXLWorksheet sheet in workbook.Worksheets)
        {
            sheet.Columns().AdjustToContents();
        }

        using var ms = new MemoryStream();
        workbook.SaveAs(ms);
        return ms.ToArray();
    }

    // A rate prints as the tool lists it, such as 5 or 0.25, not as an amount.
    private static double Rate(decimal rate) => (double)rate;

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
                case int whole:
                    cell.Value = whole;
                    break;
                case double rate:
                    cell.Value = rate;
                    cell.Style.NumberFormat.Format = "0.##";
                    break;
                default:
                    cell.Value = values[i].ToString();
                    break;
            }
        }
    }
}
