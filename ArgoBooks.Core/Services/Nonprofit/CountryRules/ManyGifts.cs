using System.Globalization;
using ArgoBooks.Core.Models.Transactions;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using static ArgoBooks.Core.Services.Nonprofit.NonprofitPdf;

namespace ArgoBooks.Core.Services.Nonprofit.CountryRules;

/// <summary>Lists a long run of gifts, such as a year of weekly ones, as dates and amounts in four columns so the receipt stays on one page.</summary>
internal static class ManyGifts
{
    /// <summary>More gifts than this print in the grid instead of one row each.</summary>
    public const int Limit = 12;

    private const int Across = 4;

    public static void Grid(ColumnDescriptor col, IReadOnlyList<Revenue> gifts, Func<Revenue, decimal> amount, Func<decimal, string> money,
        string totalLabel, decimal total)
    {
        var rows = (gifts.Count + Across - 1) / Across;
        col.Item().PaddingTop(6).Table(table =>
        {
            table.ColumnsDefinition(cols =>
            {
                for (var c = 0; c < Across; c++)
                {
                    if (c > 0)
                        cols.ConstantColumn(14);
                    cols.RelativeColumn();
                    cols.ConstantColumn(58);
                }
            });
            table.Header(h =>
            {
                for (var c = 0; c < Across; c++)
                {
                    if (c > 0)
                        h.Cell();
                    h.Cell().Element(HeaderCell).Text("Date").FontSize(9);
                    h.Cell().Element(HeaderCell).AlignRight().Text("Amount").FontSize(9);
                }
            });
            // Gifts run down each column and then on to the next, so they read in date order.
            for (var r = 0; r < rows; r++)
            {
                for (var c = 0; c < Across; c++)
                {
                    if (c > 0)
                        table.Cell();
                    var i = c * rows + r;
                    if (i >= gifts.Count)
                    {
                        table.Cell();
                        table.Cell();
                        continue;
                    }
                    table.Cell().Element(Compact).Text(gifts[i].Date.ToString("d/MM/yyyy", CultureInfo.InvariantCulture)).FontSize(9);
                    table.Cell().Element(Compact).AlignRight().Text(money(amount(gifts[i]))).FontSize(9);
                }
            }
            table.Cell().ColumnSpan(Across * 3 - 3).PaddingVertical(6).Text(totalLabel).SemiBold();
            table.Cell().ColumnSpan(2).PaddingVertical(6).AlignRight().Text(money(total)).SemiBold().FontSize(12);
        });
    }

    private static IContainer Compact(IContainer c) => c.BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten3).PaddingVertical(2);
}
