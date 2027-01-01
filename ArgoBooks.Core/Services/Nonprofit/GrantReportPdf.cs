using System.Globalization;
using ArgoBooks.Core.Models.Nonprofit;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using static ArgoBooks.Core.Services.Nonprofit.NonprofitPdf;

namespace ArgoBooks.Core.Services.Nonprofit;

/// <summary>Prints the financial report a funder asks for: the grant's budget against what was spent, the money received and unspent, and a signed statement that the figures are true.</summary>
public static class GrantReportPdf
{
    public const string Certification =
        "I confirm that the figures in this report are taken from our accounting records, and that the grant was spent only on the purposes set out in the grant agreement.";

    public static string Title(GrantReport report) => report.Kind == GrantReportKind.Final ? "Final financial report" : "Interim financial report";

    public static string FileName(Grant grant, GrantReport report) =>
        $"{(report.Kind == GrantReportKind.Final ? "Final" : "Interim")}-report-{string.Concat((grant.FunderReference ?? grant.Name).Where(char.IsLetterOrDigit))}-{report.PeriodEnd:yyyy-MM}.pdf";

    public static byte[] Render(ReceiptIssuer issuer, NonprofitLedger ledger, Grant grant, GrantReport report, DateTime prepared)
    {
        ArgumentNullException.ThrowIfNull(issuer);
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(grant);
        ArgumentNullException.ThrowIfNull(report);

        QuestPdfSetup.Apply();
        using var ms = new MemoryStream();

        var funder = ledger.Data.GetCustomer(grant.FunderId)?.Name ?? string.Empty;
        var lines = ledger.BudgetAgainstActual(grant, report.PeriodStart, report.PeriodEnd);
        var received = ledger.Received(grant, report.PeriodEnd);
        var spent = lines.Sum(l => l.ToDate);
        string Percent(decimal? used) => used is { } u ? (u * 100).ToString("0", CultureInfo.InvariantCulture) + "%" : "-";

        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.Letter);
            page.Margin(44);
            page.DefaultTextStyle(t => t.FontSize(10).FontFamily("Helvetica").FontColor(Ink));

            page.Content().Column(col =>
            {
                col.Item().Row(row =>
                {
                    row.RelativeItem().Column(c =>
                    {
                        c.Item().Text(Title(report)).FontSize(18).SemiBold().FontColor(Accent);
                        c.Item().PaddingTop(2).Text(grant.Name).FontSize(12).SemiBold();
                    });
                    row.ConstantItem(230).AlignRight().Column(c =>
                    {
                        c.Item().AlignRight().Text(issuer.Name).SemiBold();
                        foreach (var line in issuer.AddressLines)
                            c.Item().AlignRight().Text(line).FontColor(Muted);
                        if (issuer.RegistrationNumber != null)
                            c.Item().AlignRight().Text($"Registration {issuer.RegistrationNumber}").FontColor(Muted);
                    });
                });

                col.Item().PaddingVertical(12).LineHorizontal(1.5f).LineColor(Accent);

                col.Item().Row(row =>
                {
                    row.RelativeItem().Column(c =>
                    {
                        Field(c, "Funder", funder, 100);
                        Field(c, "Grant reference", grant.FunderReference ?? string.Empty, 100);
                        Field(c, "Grant period", $"{MonthDayYear(grant.StartDate)} to {MonthDayYear(grant.EndDate)}", 100);
                        Field(c, "This report covers", $"{MonthDayYear(report.PeriodStart)} to {MonthDayYear(report.PeriodEnd)}", 100);
                    });
                    row.ConstantItem(16);
                    row.ConstantItem(190).Column(c =>
                    {
                        Figure(c, "Grant amount", Money(issuer, grant.Amount));
                        Figure(c, "Received to date", Money(issuer, received));
                        Figure(c, "Spent to date", Money(issuer, spent));
                        Figure(c, "Unspent funds held", Money(issuer, received - spent), strong: true);
                    });
                });

                col.Item().PaddingTop(18).PaddingBottom(6).Text("Budget against actual").FontSize(12).SemiBold();
                col.Item().Table(table =>
                {
                    table.ColumnsDefinition(cols =>
                    {
                        cols.RelativeColumn();
                        cols.ConstantColumn(78);
                        cols.ConstantColumn(78);
                        cols.ConstantColumn(78);
                        cols.ConstantColumn(78);
                        cols.ConstantColumn(44);
                    });
                    table.Header(h =>
                    {
                        h.Cell().Element(HeaderCell).Text("Budget line");
                        h.Cell().Element(HeaderCell).AlignRight().Text("Budget");
                        h.Cell().Element(HeaderCell).AlignRight().Text("This period");
                        h.Cell().Element(HeaderCell).AlignRight().Text("To date");
                        h.Cell().Element(HeaderCell).AlignRight().Text("Left");
                        h.Cell().Element(HeaderCell).AlignRight().Text("Used");
                    });
                    foreach (var line in lines)
                    {
                        var over = line.Left < 0;
                        table.Cell().Element(BodyCell).Text(line.Label);
                        table.Cell().Element(BodyCell).AlignRight().Text(Money(issuer, line.Budget));
                        table.Cell().Element(BodyCell).AlignRight().Text(Money(issuer, line.InPeriod));
                        table.Cell().Element(BodyCell).AlignRight().Text(Money(issuer, line.ToDate));
                        var left = table.Cell().Element(BodyCell).AlignRight().Text(over ? $"({Money(issuer, -line.Left)})" : Money(issuer, line.Left));
                        var used = table.Cell().Element(BodyCell).AlignRight().Text(Percent(line.Used));
                        if (over)
                        {
                            left.FontColor(Colors.Red.Darken2);
                            used.FontColor(Colors.Red.Darken2);
                        }
                    }
                    var budget = lines.Sum(l => l.Budget);
                    table.Cell().PaddingVertical(5).Text("Total").SemiBold();
                    table.Cell().PaddingVertical(5).AlignRight().Text(Money(issuer, budget)).SemiBold();
                    table.Cell().PaddingVertical(5).AlignRight().Text(Money(issuer, lines.Sum(l => l.InPeriod))).SemiBold();
                    table.Cell().PaddingVertical(5).AlignRight().Text(Money(issuer, spent)).SemiBold();
                    table.Cell().PaddingVertical(5).AlignRight().Text(Money(issuer, budget - spent)).SemiBold();
                    table.Cell().PaddingVertical(5).AlignRight().Text(Percent(budget == 0 ? null : spent / budget)).SemiBold();
                });

                if (!string.IsNullOrWhiteSpace(report.Explanation))
                {
                    col.Item().PaddingTop(18).Text("Notes on the figures").FontSize(12).SemiBold();
                    col.Item().PaddingTop(4).Text(report.Explanation);
                }

                col.Item().PaddingTop(22).Background(Colors.Grey.Lighten4).Padding(12).Column(c =>
                {
                    c.Item().Text(Certification);
                    c.Item().PaddingTop(10).Row(row =>
                    {
                        row.RelativeItem().Column(s => Signature(s, issuer, issuer.Name));
                        row.ConstantItem(150).AlignBottom().Column(d =>
                        {
                            d.Item().Text(MonthDayYear(prepared));
                            d.Item().LineHorizontal(0.75f).LineColor(Ink);
                            d.Item().PaddingTop(3).Text("Date").FontSize(8).FontColor(Muted);
                        });
                    });
                });
            });

            page.Footer().AlignCenter().Text("Prepared from our books in Argo Books.").FontSize(8).FontColor(Muted);
        })).GeneratePdf(ms);

        return ms.ToArray();
    }

    private static void Figure(ColumnDescriptor col, string label, string value, bool strong = false) =>
        col.Item().BorderBottom(0.5f).BorderColor(Rule).PaddingVertical(3).Row(r =>
        {
            var left = r.RelativeItem().Text(label);
            var right = r.ConstantItem(100).AlignRight().Text(value);
            if (strong)
            {
                left.SemiBold();
                right.SemiBold();
            }
        });
}
