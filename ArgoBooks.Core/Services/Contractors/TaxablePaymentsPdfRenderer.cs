using System.Globalization;
using ArgoBooks.Core.Models.Contractors;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using static ArgoBooks.Core.Services.Payroll.PayrollPdf;

namespace ArgoBooks.Core.Services.Contractors;

/// <summary>Prints the taxable payments annual report as a summary to type into Online services for business or hand to an agent.</summary>
public static class TaxablePaymentsPdfRenderer
{
    public static byte[] Render(TaxablePaymentsReport r)
    {
        ArgumentNullException.ThrowIfNull(r);

        QuestPdfSetup.Apply();

        using var ms = new MemoryStream();
        var label = TaxablePaymentsService.YearLabel(r.YearEnding);
        var yearEnd = r.End.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);

        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4.Landscape());
            page.Margin(36);
            page.DefaultTextStyle(t => t.FontSize(9).FontFamily("Helvetica"));

            page.Header().Column(col =>
            {
                col.Item().Row(row =>
                {
                    row.RelativeItem().Text("Taxable payments annual report").FontSize(18).SemiBold().FontColor(Colors.Blue.Darken2);
                    row.ConstantItem(220).AlignRight().Text($"Year ending {yearEnd} ({label})").FontSize(11).SemiBold();
                });
                col.Item().PaddingVertical(8).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
            });

            page.Content().Column(col =>
            {
                col.Spacing(14);

                col.Item().Row(row =>
                {
                    row.RelativeItem().Column(p =>
                    {
                        p.Item().Text("PAYER").FontSize(8).SemiBold().FontColor(Colors.Grey.Darken2);
                        p.Item().PaddingTop(3).Text(r.PayerName).SemiBold();
                        p.Item().Text($"ABN: {Abn(r.PayerAbn)}");
                        foreach (var line in AddressLines(r.PayerAddress))
                        {
                            p.Item().Text(line);
                        }
                    });

                    row.RelativeItem().Column(p =>
                    {
                        p.Item().Text("CONTACT").FontSize(8).SemiBold().FontColor(Colors.Grey.Darken2);
                        p.Item().PaddingTop(3).Text(Shown(r.ContactName));
                        p.Item().Text(Shown(TaxablePaymentsService.LocalPhone(r.ContactPhone)));
                    });
                });

                col.Item().Table(table =>
                {
                    table.ColumnsDefinition(cols =>
                    {
                        cols.RelativeColumn(3);
                        cols.RelativeColumn(3);
                        cols.ConstantColumn(90);
                        cols.ConstantColumn(85);
                        cols.ConstantColumn(85);
                        cols.ConstantColumn(85);
                        cols.ConstantColumn(90);
                    });

                    table.Header(header =>
                    {
                        header.Cell().Element(HeaderCell).Text("Payee name");
                        header.Cell().Element(HeaderCell).Text("Address");
                        header.Cell().Element(HeaderCell).Text("ABN");
                        header.Cell().Element(HeaderCell).Text("Phone");
                        header.Cell().Element(HeaderCell).AlignRight().Text("Tax withheld where ABN not quoted");
                        header.Cell().Element(HeaderCell).AlignRight().Text("Total GST");
                        header.Cell().Element(HeaderCell).AlignRight().Text("Gross amount paid");
                    });

                    foreach (var p in r.Payees)
                    {
                        table.Cell().Element(BodyCell).Column(c =>
                        {
                            c.Item().Text(PayeeName(p)).SemiBold();
                            c.Item().Text(p.IsPerson ? "Individual" : "Business").FontSize(8).FontColor(Colors.Grey.Darken1);
                        });
                        table.Cell().Element(BodyCell).Column(c =>
                        {
                            var lines = AddressLines(p.Address).ToList();
                            if (lines.Count == 0)
                            {
                                c.Item().Text("not provided").FontColor(Colors.Grey.Darken1);
                            }
                            foreach (var line in lines)
                            {
                                c.Item().Text(line);
                            }
                        });
                        table.Cell().Element(BodyCell).Text(Abn(p.Abn));
                        table.Cell().Element(BodyCell).Text(Shown(TaxablePaymentsService.LocalPhone(p.Phone)));
                        table.Cell().Element(BodyCell).AlignRight().Text(Dollars(p.TaxWithheld));
                        table.Cell().Element(BodyCell).AlignRight().Text(Dollars(p.Gst));
                        table.Cell().Element(BodyCell).AlignRight().Text(Dollars(p.GrossPaid)).SemiBold();
                    }

                    table.Cell().ColumnSpan(4).Element(TotalCell)
                        .Text($"Total for {r.Payees.Count.ToString(CultureInfo.InvariantCulture)} {(r.Payees.Count == 1 ? "payee" : "payees")}").SemiBold();
                    table.Cell().Element(TotalCell).AlignRight().Text(Dollars(r.TotalTaxWithheld)).SemiBold();
                    table.Cell().Element(TotalCell).AlignRight().Text(Dollars(r.TotalGst)).SemiBold();
                    table.Cell().Element(TotalCell).AlignRight().Text(Dollars(r.TotalGrossPaid)).SemiBold();
                });

                col.Item().Text(
                        "Payments made from 1 July to 30 June, counted on the day they were paid. Amounts are in whole Australian dollars, "
                        + "and the gross amount includes GST.")
                    .FontSize(8).FontColor(Colors.Grey.Darken2);

                col.Item().Text(
                        "Argo Books doesn't lodge this report. Type these figures into Online services for business, "
                        + "or give this summary to your tax or BAS agent. It is due by 28 August.")
                    .FontSize(8).FontColor(Colors.Grey.Darken2);
            });

            page.Footer().AlignCenter().Text(t =>
            {
                t.DefaultTextStyle(s => s.FontSize(8).FontColor(Colors.Grey.Darken1));
                t.Span("Page ");
                t.CurrentPageNumber();
                t.Span(" of ");
                t.TotalPages();
            });
        })).GeneratePdf(ms);

        return ms.ToArray();
    }

    internal static string PayeeName(TaxablePaymentsPayee p)
    {
        var business = TaxablePaymentsService.BusinessName(p);
        if (business.Length > 0) return business;
        var given = p.GivenName.Trim();
        return string.IsNullOrWhiteSpace(p.Surname) ? given : given.Length == 0 ? p.Surname : $"{p.Surname}, {given}";
    }

    private static string Abn(string abn) => abn.Length == 0 ? "not quoted" : ContractorDetails.FormatAbn(abn);

    private static string Shown(string value) => string.IsNullOrWhiteSpace(value) ? "not provided" : value;

    private static string Dollars(decimal value) => MoneyFormat.Format(value, "$", 0);

    private static IContainer HeaderCell(IContainer c) =>
        c.BorderBottom(1).BorderColor(Colors.Grey.Lighten1).PaddingVertical(4).PaddingRight(6)
            .DefaultTextStyle(t => t.FontSize(8).SemiBold());

    private static IContainer BodyCell(IContainer c) =>
        c.BorderBottom(1).BorderColor(Colors.Grey.Lighten3).PaddingVertical(4).PaddingRight(6);

    private static IContainer TotalCell(IContainer c) =>
        c.BorderTop(1).BorderColor(Colors.Grey.Darken1).PaddingVertical(5).PaddingRight(6);
}
