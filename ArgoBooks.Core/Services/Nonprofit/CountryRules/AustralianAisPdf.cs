using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using static ArgoBooks.Core.Services.Nonprofit.NonprofitPdf;

namespace ArgoBooks.Core.Services.Nonprofit.CountryRules;

/// <summary>Prints the Annual Information Statement figures in the order and wording of the ACNC's guide, each in the whole dollars the Charity Portal takes.</summary>
public static class AustralianAisPdf
{
    public static byte[] Render(AisFigures figures)
    {
        ArgumentNullException.ThrowIfNull(figures);
        var year = figures.To.Year;
        QuestPdfSetup.Apply();
        using var ms = new MemoryStream();
        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(40);
            page.DefaultTextStyle(s => s.FontSize(9.5f).FontFamily("Helvetica").FontColor(Ink));

            page.Content().Column(col =>
            {
                col.Item().Text($"{year} Annual Information Statement").FontSize(16).SemiBold().FontColor(Accent);
                col.Item().Text("Income, expenses and balance sheet: the figures to enter in the ACNC Charity Portal").FontColor(Muted);
                col.Item().PaddingVertical(10).LineHorizontal(1.5f).LineColor(Accent);

                col.Item().Row(row =>
                {
                    row.RelativeItem().Column(c =>
                    {
                        c.Item().Text(figures.Organization).SemiBold();
                        if (figures.Abn != null)
                            c.Item().Text($"ABN {figures.Abn}").FontColor(Muted);
                    });
                    row.RelativeItem().Column(c =>
                    {
                        Field(c, "Reporting period", $"{DayMonthYear(figures.From)} to {DayMonthYear(figures.To)}", 100);
                        Field(c, "Due", DayMonthYear(figures.DueDate), 100);
                        Field(c, "Charity size", figures.Size switch
                        {
                            "Small" => "Small: revenue under $500,000",
                            "Medium" => "Medium: revenue from $500,000 to under $3 million",
                            _ => "Large: revenue of $3 million or more"
                        }, 100);
                    });
                });

                col.Item().PaddingTop(12).Text("Enter each amount in whole Australian dollars, rounded to the nearest dollar, with no dollar signs, commas or decimal places. "
                                               + "Enter 0 where there is nothing. The portal adds up the totals itself.").FontColor(Muted);

                col.Item().PaddingTop(10).Table(table =>
                {
                    table.ColumnsDefinition(cols =>
                    {
                        cols.ConstantColumn(26);
                        cols.RelativeColumn(5);
                        cols.ConstantColumn(86);
                        cols.ConstantColumn(64);
                        cols.RelativeColumn(3);
                    });
                    table.Header(h =>
                    {
                        h.Cell().Element(HeaderCell).Text(string.Empty);
                        h.Cell().Element(HeaderCell).Text("Question");
                        h.Cell().Element(HeaderCell).AlignRight().Text("In the books");
                        h.Cell().Element(HeaderCell).AlignRight().Text("Enter");
                        h.Cell().Element(HeaderCell).PaddingLeft(10).Text("Taken from");
                    });

                    foreach (var answer in figures.Answers)
                    {
                        var heading = answer.Question.Letter switch
                        {
                            "a" => "Revenue and receipts",
                            "i" => "Expenses/payments",
                            "v" => "Balance sheet",
                            _ => null
                        };
                        if (heading != null)
                            table.Cell().ColumnSpan(5).PaddingTop(8).PaddingBottom(2).Text(heading).SemiBold().FontColor(Accent);

                        var total = answer.Question.IsTotal;
                        table.Cell().Element(BodyCell).Text(answer.Question.Letter + ".").SemiBold();
                        var label = table.Cell().Element(BodyCell).Text(answer.Question.Label);
                        if (total)
                            label.SemiBold();
                        table.Cell().Element(BodyCell).AlignRight().Text(Books(answer.Books)).FontColor(Muted);
                        var enter = table.Cell().Element(BodyCell).AlignRight().Text(answer.Dollars.ToString(CultureInfo.InvariantCulture)).SemiBold();
                        if (total)
                            enter.FontColor(Muted);
                        table.Cell().Element(BodyCell).PaddingLeft(10).Text(total ? "Added up by the portal" : string.Join(", ", answer.From))
                            .FontSize(8.5f).FontColor(Muted);
                    }
                });

                col.Item().PaddingTop(14).Text("How the lines are filled").SemiBold();
                foreach (var note in new[]
                         {
                             "Line a counts money from customers and grant funders tagged Government.",
                             "Line b counts gifts and grants from other funders, which the ACNC treats as grants without a defined performance obligation; a grant that pays for a specific service belongs in line c.",
                             "Tickets, auction sales and other payments where the buyer received something go in line c, even where part of a ticket is deductible.",
                             "Line i counts pay runs and expense categories for wages and superannuation; k and l count expense categories for grants and donations made, in line l when the recipient is outside Australia.",
                             "Net assets are what the funds hold at the end of the year; total assets are net assets with what is owed added back."
                         })
                    col.Item().PaddingTop(3).Text("• " + note).FontSize(8.5f).FontColor(Muted);
                if (figures.Size != "Small")
                    col.Item().PaddingTop(8).Text("A medium or large charity answers more questions, splits its balance sheet into current and non-current, and attaches a financial report.")
                        .FontSize(8.5f).SemiBold();
                col.Item().PaddingTop(8).Text($"Questions as worded in the ACNC's {AisForm.For(year).Year} Annual Information Statement Guide.").FontSize(8).FontColor(Muted);
            });
        })).GeneratePdf(ms);
        return ms.ToArray();
    }

    private static string Books(decimal value) =>
        value < 0 ? "(" + (-value).ToString("#,##0.00", CultureInfo.InvariantCulture) + ")" : value.ToString("#,##0.00", CultureInfo.InvariantCulture);
}
