using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using static ArgoBooks.Core.Services.Payroll.PayrollPdf;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>One amount behind a printed line, already named and formatted.</summary>
public sealed record SalesTaxFormPrintSource(string Name, string Amount)
{
    /// <summary>One amount for each of its section's columns, printed in place of <see cref="Amount"/> when the section has them.</summary>
    public IReadOnlyList<string> Columns { get; init; } = [];
}

/// <summary>One printed line of a sales tax return, already formatted.</summary>
public sealed record SalesTaxFormPrintLine(string Number, string Label, string Amount, string Formula, bool IsTotal, IReadOnlyList<SalesTaxFormPrintSource> Sources)
{
    /// <summary>One amount for each of its section's columns, printed in place of <see cref="Amount"/> when the section has them.</summary>
    public IReadOnlyList<string> Columns { get; init; } = [];
}

public sealed record SalesTaxFormPrintSection(string Title, IReadOnlyList<SalesTaxFormPrintLine> Lines)
{
    /// <summary>The headings of the section's amount columns, such as IGST, CGST and SGST; with none each line prints its one amount.</summary>
    public IReadOnlyList<string> Headings { get; init; } = [];
}

/// <summary>A sales tax return as the app shows it, in the user's language with the government's own line wording.</summary>
public sealed record SalesTaxFormPrint(
    string Title,
    string Subtitle,
    string Company,
    IReadOnlyList<SalesTaxFormPrintSection> Sections,
    string ResultLabel,
    string ResultAmount,
    IReadOnlyList<string> Notes,
    string Footer)
{
    public float SectionSpacing { get; init; } = 14;
}

/// <summary>Prints a period laid out on the government's sales tax return, to keep with the books or copy from later.</summary>
public static class SalesTaxFormPdfRenderer
{
    public static byte[] Render(SalesTaxFormPrint print)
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
                col.Spacing(print.SectionSpacing);
                foreach (SalesTaxFormPrintSection section in print.Sections)
                {
                    col.Item().Column(c =>
                    {
                        if (!string.IsNullOrEmpty(section.Title))
                        {
                            c.Item().PaddingBottom(2).Text(section.Title.ToUpperInvariant()).FontSize(9).SemiBold().FontColor(Colors.Grey.Darken2);
                        }

                        if (section.Headings.Count > 0)
                        {
                            ColumnsSection(c, section);
                            return;
                        }

                        foreach (SalesTaxFormPrintLine line in section.Lines)
                        {
                            LabelledRow(c, line.Number, line.Label, line.Amount, 44, 110, bold: line.IsTotal);
                            if (!string.IsNullOrEmpty(line.Formula))
                            {
                                c.Item().PaddingLeft(44).Text(line.Formula).FontSize(8).FontColor(Colors.Grey.Darken1);
                            }

                            foreach (SalesTaxFormPrintSource source in line.Sources)
                            {
                                c.Item().PaddingLeft(52).Row(r =>
                                {
                                    r.RelativeItem().Text(source.Name).FontSize(8.5f).FontColor(Colors.Grey.Darken2);
                                    r.ConstantItem(110).AlignRight().Text(source.Amount).FontSize(8.5f).FontColor(Colors.Grey.Darken2);
                                });
                            }
                        }
                    });
                }

                col.Item().PaddingTop(4).BorderTop(1).BorderColor(Colors.Grey.Lighten1).PaddingTop(8).Row(r =>
                {
                    r.RelativeItem().Text(print.ResultLabel).FontSize(12).SemiBold();
                    r.ConstantItem(160).AlignRight().Text(print.ResultAmount).FontSize(12).SemiBold();
                });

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

    /// <summary>A section with one amount per column under its headings, each line's sources indented under it.</summary>
    private static void ColumnsSection(ColumnDescriptor c, SalesTaxFormPrintSection section)
    {
        int count = section.Headings.Count;
        float width = count > 3 ? 64 : 90;

        void Cells(RowDescriptor row, IReadOnlyList<string> cells, float size, bool bold, string colour)
        {
            for (int i = 0; i < count; i++)
            {
                var text = row.ConstantItem(width).AlignRight().Text(i < cells.Count ? cells[i] : "").FontSize(size).FontColor(colour);
                if (bold)
                {
                    text.SemiBold();
                }
            }
        }

        c.Item().Row(r =>
        {
            r.ConstantItem(36);
            r.RelativeItem();
            Cells(r, section.Headings, 8, true, Colors.Grey.Darken2);
        });
        foreach (SalesTaxFormPrintLine line in section.Lines)
        {
            c.Item().PaddingVertical(2).Row(r =>
            {
                r.ConstantItem(36).Text(line.Number).FontSize(9).FontColor(Colors.Grey.Darken2);
                var label = r.RelativeItem().Text(line.Label).FontSize(9);
                if (line.IsTotal)
                {
                    label.SemiBold();
                }

                Cells(r, line.Columns, 9, line.IsTotal, Colors.Black);
            });
            if (!string.IsNullOrEmpty(line.Formula))
            {
                c.Item().PaddingLeft(36).Text(line.Formula).FontSize(8).FontColor(Colors.Grey.Darken1);
            }

            foreach (SalesTaxFormPrintSource source in line.Sources)
            {
                c.Item().Row(r =>
                {
                    r.ConstantItem(44);
                    r.RelativeItem().Text(source.Name).FontSize(8).FontColor(Colors.Grey.Darken2);
                    Cells(r, source.Columns, 8, false, Colors.Grey.Darken2);
                });
            }
        }
    }
}
