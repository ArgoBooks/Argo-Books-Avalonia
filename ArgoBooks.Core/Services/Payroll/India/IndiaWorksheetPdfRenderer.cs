using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>Renders payroll worksheets, such as the yearly salary statements or a state return, to one PDF with each worksheet on its own page.</summary>
public static class IndiaWorksheetPdfRenderer
{
    public static byte[] Render(IReadOnlyList<IndiaWorksheet> worksheets)
    {
        QuestPdfSetup.Apply();
        using var ms = new MemoryStream();
        Document.Create(container =>
        {
            foreach (IndiaWorksheet worksheet in worksheets)
            {
                container.Page(page => Compose(page, worksheet));
            }
        }).GeneratePdf(ms);
        return ms.ToArray();
    }

    /// <summary>The worksheet's text, one string per row, for tests to read.</summary>
    public static IReadOnlyList<string> Lines(IndiaWorksheet worksheet)
    {
        var result = new List<string>(worksheet.Header) { worksheet.Title, worksheet.Subtitle };
        result.AddRange(worksheet.Fields.Select(f => $"{f.Label} | {f.Value}"));
        foreach (IndiaWorksheetSection section in worksheet.Sections)
        {
            result.Add(section.Title);
            result.AddRange(section.Rows.Select(r => string.Join(" | ", new[] { r.Number, r.Label }.Concat(r.Values).Where(s => s.Length > 0))));
            if (section.Note != null)
            {
                result.Add(section.Note);
            }
        }

        result.Add(worksheet.Footer);
        return result;
    }

    private static void Compose(PageDescriptor page, IndiaWorksheet sheet)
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
                    if (sheet.Header.Count > 0)
                    {
                        left.Item().Text(sheet.Header[0]).FontSize(16).SemiBold();
                    }

                    foreach (string text in sheet.Header.Skip(1))
                    {
                        left.Item().Text(text).FontSize(9);
                    }
                });

                row.ConstantItem(260).AlignRight().Column(right =>
                {
                    right.Item().AlignRight().Text(sheet.Title).FontSize(13).SemiBold().FontColor(Colors.Blue.Darken2);
                    right.Item().AlignRight().Text(sheet.Subtitle).FontSize(9).FontColor(Colors.Grey.Darken1);
                });
            });
            col.Item().PaddingVertical(10).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
        });

        page.Content().PaddingVertical(6).Column(col =>
        {
            col.Spacing(14);

            if (sheet.Fields.Count > 0)
            {
                col.Item().Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.ConstantColumn(130);
                        columns.RelativeColumn();
                        columns.ConstantColumn(110);
                        columns.RelativeColumn();
                    });

                    foreach (IndiaWorksheetField field in sheet.Fields)
                    {
                        table.Cell().PaddingVertical(2).Text(field.Label).FontColor(Colors.Grey.Darken1);
                        table.Cell().PaddingVertical(2).Text(field.Value);
                    }
                });
            }

            foreach (IndiaWorksheetSection section in sheet.Sections)
            {
                col.Item().Column(c => Section(c, section));
            }
        });

        page.Footer().Column(f =>
        {
            f.Item().AlignCenter().Text(sheet.Footer).FontSize(8).FontColor(Colors.Grey.Darken1);
            f.Item().AlignRight().Text(t =>
            {
                t.DefaultTextStyle(s => s.FontSize(8).FontColor(Colors.Grey.Darken1));
                t.CurrentPageNumber();
                t.Span(" / ");
                t.TotalPages();
            });
        });
    }

    private static void Section(ColumnDescriptor c, IndiaWorksheetSection section)
    {
        int values = Math.Max(section.Columns.Count, section.Rows.Select(r => r.Values.Count).DefaultIfEmpty(0).Max());
        bool numbered = section.Rows.Any(r => r.Number.Length > 0);
        float width = values > 3 ? 72 : 95;

        c.Item().Text(section.Title).FontSize(9).SemiBold().FontColor(Colors.Grey.Darken2);
        c.Item().PaddingTop(4).Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                if (numbered)
                {
                    columns.ConstantColumn(34);
                }

                columns.RelativeColumn();
                for (int i = 0; i < values; i++)
                {
                    columns.ConstantColumn(width);
                }
            });

            if (section.Columns.Count > 0)
            {
                table.Header(header =>
                {
                    if (numbered)
                    {
                        header.Cell();
                    }

                    header.Cell();
                    for (int i = 0; i < values; i++)
                    {
                        header.Cell().AlignRight().Text(i < section.Columns.Count ? section.Columns[i] : "").FontSize(8).FontColor(Colors.Grey.Darken1);
                    }
                });
            }

            foreach (IndiaWorksheetRow row in section.Rows)
            {
                if (numbered)
                {
                    Cell(table.Cell().BorderTop(row.Bold ? 1 : 0).BorderColor(Colors.Grey.Lighten2).PaddingVertical(2).Text(row.Number), row.Bold, label: true);
                }

                Cell(table.Cell().BorderTop(row.Bold ? 1 : 0).BorderColor(Colors.Grey.Lighten2).PaddingVertical(2).Text(row.Label), row.Bold, label: true);
                for (int i = 0; i < values; i++)
                {
                    Cell(table.Cell().BorderTop(row.Bold ? 1 : 0).BorderColor(Colors.Grey.Lighten2).PaddingVertical(2).AlignRight()
                        .Text(i < row.Values.Count ? row.Values[i] : ""), row.Bold);
                }
            }
        });

        if (section.Note != null)
        {
            c.Item().PaddingTop(6).Text(section.Note).FontSize(9).FontColor(Colors.Grey.Darken2);
        }
    }

    private static void Cell(TextBlockDescriptor text, bool bold, bool label = false)
    {
        if (bold)
        {
            text.SemiBold();
        }
        else if (label)
        {
            text.FontColor(Colors.Grey.Darken3);
        }
    }
}
