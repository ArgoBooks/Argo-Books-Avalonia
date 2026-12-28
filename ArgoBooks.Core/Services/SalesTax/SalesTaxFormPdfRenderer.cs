using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using static ArgoBooks.Core.Services.Payroll.PayrollPdf;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>One amount behind a printed line, already named and formatted.</summary>
public sealed record SalesTaxFormPrintSource(string Name, string Amount);

/// <summary>One printed line of a sales tax return, already formatted.</summary>
public sealed record SalesTaxFormPrintLine(string Number, string Label, string Amount, string Formula, bool IsTotal, IReadOnlyList<SalesTaxFormPrintSource> Sources);

public sealed record SalesTaxFormPrintSection(string Title, IReadOnlyList<SalesTaxFormPrintLine> Lines);

/// <summary>A sales tax return as the app shows it, in the user's language with the government's own line wording.</summary>
public sealed record SalesTaxFormPrint(
    string Title,
    string Subtitle,
    string Company,
    IReadOnlyList<SalesTaxFormPrintSection> Sections,
    string ResultLabel,
    string ResultAmount,
    IReadOnlyList<string> Notes,
    string Footer);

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
                col.Spacing(14);
                foreach (SalesTaxFormPrintSection section in print.Sections)
                {
                    col.Item().Column(c =>
                    {
                        if (!string.IsNullOrEmpty(section.Title))
                        {
                            c.Item().PaddingBottom(2).Text(section.Title.ToUpperInvariant()).FontSize(9).SemiBold().FontColor(Colors.Grey.Darken2);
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
}
