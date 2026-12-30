using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace ArgoBooks.Core.Services.India;

/// <summary>One printed row of a CMP-08 or GSTR-4 table, already formatted.</summary>
public sealed record CompositionPrintLine(string Number, string Label, string Detail, string Value, string Igst, string Cgst, string Sgst, bool IsTotal);

/// <summary>One printed table, with its headings or none.</summary>
public sealed record CompositionPrintTable(string Number, string Title, bool HasHeadings, bool ShowsIgst, IReadOnlyList<CompositionPrintLine> Lines, string Note);

/// <summary>CMP-08 or GSTR-4 as the window shows it, in the user's language.</summary>
public sealed record CompositionPrint(
    string Title,
    string Subtitle,
    string Company,
    string ValueHeading,
    IReadOnlyList<CompositionPrintTable> Tables,
    string? ResultLabel,
    string? ResultAmount,
    IReadOnlyList<string> Notes,
    string Footer);

/// <summary>Prints a composition dealer's CMP-08 or GSTR-4 in the form's table layout, to keep with the books or copy from on the portal.</summary>
public static class CompositionReturnPdf
{
    public static byte[] Render(CompositionPrint print)
    {
        ArgumentNullException.ThrowIfNull(print);
        QuestPdfSetup.Apply();

        using var ms = new MemoryStream();
        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(40);
            page.DefaultTextStyle(t => t.FontSize(10).FontFamily("Helvetica"));

            page.Header().Column(col =>
            {
                col.Item().Row(row =>
                {
                    row.RelativeItem().Column(left =>
                    {
                        left.Item().Text(print.Title).FontSize(18).SemiBold().FontColor(Colors.Blue.Darken2);
                        left.Item().Text(print.Subtitle).FontSize(10).FontColor(Colors.Grey.Darken2);
                    });
                    row.ConstantItem(180).AlignRight().Text(print.Company).SemiBold();
                });
                col.Item().PaddingVertical(10).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
            });

            page.Content().PaddingVertical(6).Column(col =>
            {
                col.Spacing(14);
                foreach (CompositionPrintTable table in print.Tables)
                {
                    col.Item().Column(c => Table(c, table, print.ValueHeading));
                }

                if (print.ResultLabel != null)
                {
                    col.Item().PaddingTop(4).BorderTop(1).BorderColor(Colors.Grey.Lighten1).PaddingTop(8).Row(r =>
                    {
                        r.RelativeItem().Text(print.ResultLabel).FontSize(12).SemiBold();
                        r.ConstantItem(160).AlignRight().Text(print.ResultAmount ?? string.Empty).FontSize(12).SemiBold();
                    });
                }

                if (print.Notes.Count > 0)
                {
                    col.Item().Column(c =>
                    {
                        foreach (string note in print.Notes)
                        {
                            c.Item().PaddingTop(3).Text(note).FontSize(9).FontColor(Colors.Grey.Darken2);
                        }
                    });
                }
            });

            page.Footer().AlignCenter().Text(print.Footer).FontSize(8).FontColor(Colors.Grey.Darken1);
        })).GeneratePdf(ms);

        return ms.ToArray();
    }

    private static void Table(ColumnDescriptor c, CompositionPrintTable table, string valueHeading)
    {
        string title = string.IsNullOrEmpty(table.Number) ? table.Title : $"{table.Number}  {table.Title}";
        c.Item().PaddingBottom(2).Text(title.ToUpperInvariant()).FontSize(9).SemiBold().FontColor(Colors.Grey.Darken2);

        void Amounts(RowDescriptor r, string value, string igst, string cgst, string sgst, bool bold, bool heading)
        {
            var cells = table.ShowsIgst ? new[] { (value, 90f), (igst, 70f), (cgst, 70f), (sgst, 70f) } : [(value, 90f), (cgst, 70f), (sgst, 70f)];
            foreach (var (text, width) in cells)
            {
                var cell = r.ConstantItem(width).AlignRight().Text(text);
                if (heading)
                {
                    cell.FontSize(8.5f).SemiBold().FontColor(Colors.Grey.Darken2);
                }
                else if (bold)
                {
                    cell.SemiBold();
                }
            }
        }

        if (table.HasHeadings)
        {
            c.Item().PaddingTop(2).Row(r =>
            {
                r.ConstantItem(34);
                r.RelativeItem();
                Amounts(r, valueHeading, "IGST", "CGST", "SGST", bold: false, heading: true);
            });
        }

        foreach (CompositionPrintLine line in table.Lines)
        {
            c.Item().PaddingTop(3).Row(r =>
            {
                r.ConstantItem(34).Text(line.Number).FontSize(9).FontColor(Colors.Grey.Darken2);
                r.RelativeItem().Column(label =>
                {
                    var text = label.Item().Text(line.Label);
                    if (line.IsTotal)
                    {
                        text.SemiBold();
                    }

                    if (!string.IsNullOrEmpty(line.Detail))
                    {
                        label.Item().Text(line.Detail).FontSize(8).FontColor(Colors.Grey.Darken1);
                    }
                });
                Amounts(r, line.Value, line.Igst, line.Cgst, line.Sgst, line.IsTotal, heading: false);
            });
        }

        if (!string.IsNullOrEmpty(table.Note))
        {
            c.Item().PaddingTop(4).Text(table.Note).FontSize(8.5f).FontColor(Colors.Grey.Darken1);
        }
    }
}
