using ArgoBooks.Core.Models.Nonprofit;
using ClosedXML.Excel;

namespace ArgoBooks.Core.Services.Nonprofit;

/// <summary>A grant's budget against actual for a period as a spreadsheet, for a funder who asks for the figures in their own template.</summary>
public static class GrantBudgetWorkbook
{
    public static string FileName(Grant grant, DateTime periodEnd) =>
        $"Budget-against-actual-{string.Concat((grant.FunderReference ?? grant.Name).Where(char.IsLetterOrDigit))}-{periodEnd:yyyy-MM}.xlsx";

    public static byte[] Write(NonprofitLedger ledger, Grant grant, DateTime periodStart, DateTime periodEnd, string organization)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(grant);

        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Budget against actual");
        const string money = "#,##0.00;(#,##0.00);-";

        sheet.Cell(1, 1).Value = grant.Name;
        sheet.Cell(1, 1).Style.Font.Bold = true;
        sheet.Cell(1, 1).Style.Font.FontSize = 14;
        var details = new (string Label, XLCellValue Value)[]
        {
            ("Organization", organization),
            ("Funder", ledger.Data.GetCustomer(grant.FunderId)?.Name ?? string.Empty),
            ("Funder's reference", grant.FunderReference ?? string.Empty),
            ("Grant period", $"{grant.StartDate:yyyy-MM-dd} to {grant.EndDate:yyyy-MM-dd}"),
            ("Period covered", $"{periodStart:yyyy-MM-dd} to {periodEnd:yyyy-MM-dd}"),
            ("Grant amount", grant.Amount)
        };
        for (var i = 0; i < details.Length; i++)
        {
            sheet.Cell(2 + i, 1).Value = details[i].Label;
            sheet.Cell(2 + i, 2).Value = details[i].Value;
        }
        sheet.Cell(7, 2).Style.NumberFormat.Format = money;

        const int head = 9;
        string[] headings = ["Budget line", "Budget", "This period", "To date", "Left", "Used"];
        for (var c = 0; c < headings.Length; c++)
        {
            var cell = sheet.Cell(head, c + 1);
            cell.Value = headings[c];
            cell.Style.Font.Bold = true;
            cell.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
        }

        var lines = ledger.BudgetAgainstActual(grant, periodStart, periodEnd);
        var row = head + 1;
        foreach (var line in lines)
        {
            sheet.Cell(row, 1).Value = line.Label;
            if (line.CategoryId != null)
                sheet.Cell(row, 2).Value = line.Budget;
            sheet.Cell(row, 3).Value = line.InPeriod;
            sheet.Cell(row, 4).Value = line.ToDate;
            if (line.CategoryId != null)
                sheet.Cell(row, 5).Value = line.Left;
            if (line.Used is { } used)
                sheet.Cell(row, 6).Value = used;
            row++;
        }
        var budget = lines.Sum(l => l.Budget);
        var toDate = lines.Sum(l => l.ToDate);
        sheet.Cell(row, 1).Value = "Total";
        sheet.Cell(row, 2).Value = budget;
        sheet.Cell(row, 3).Value = lines.Sum(l => l.InPeriod);
        sheet.Cell(row, 4).Value = toDate;
        sheet.Cell(row, 5).Value = budget - toDate;
        if (budget != 0)
            sheet.Cell(row, 6).Value = toDate / budget;
        sheet.Range(row, 1, row, 6).Style.Font.Bold = true;
        sheet.Range(row, 1, row, 6).Style.Border.TopBorder = XLBorderStyleValues.Thin;
        sheet.Range(head + 1, 2, row, 5).Style.NumberFormat.Format = money;
        sheet.Range(head + 1, 6, row, 6).Style.NumberFormat.Format = "0%";

        var received = ledger.Received(grant, periodEnd);
        row += 2;
        foreach (var (label, value) in new[] { ("Received from the funder", received), ("Spent to date", toDate), ("Unspent, held in the fund", received - toDate) })
        {
            sheet.Cell(row, 1).Value = label;
            sheet.Cell(row, 2).Value = value;
            sheet.Cell(row, 2).Style.NumberFormat.Format = money;
            row++;
        }

        sheet.Column(1).Width = 34;
        sheet.Columns(2, 6).Width = 15;
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }
}
