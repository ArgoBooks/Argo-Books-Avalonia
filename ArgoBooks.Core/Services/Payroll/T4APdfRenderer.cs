using System.Globalization;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services.Contractors;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using static ArgoBooks.Core.Services.Payroll.PayrollPdf;

namespace ArgoBooks.Core.Services.Payroll;

/// <summary>Renders T4A slips for contractors and the T4A Summary as readable PDFs, not CRA's pre-printed form.</summary>
public static class T4APdfRenderer
{
    /// <summary>One contractor's slip.</summary>
    public static byte[] RenderSlip(T4AReturn t4a, T4ASlip slip)
    {
        ArgumentNullException.ThrowIfNull(t4a);
        ArgumentNullException.ThrowIfNull(slip);

        QuestPDF.Settings.License = LicenseType.Community;

        using var ms = new MemoryStream();

        string status = t4a.ReportType switch
        {
            T4ReportType.Amendment => "Amended",
            T4ReportType.Cancel => "Cancelled",
            _ => string.Empty,
        };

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
                        left.Item().Text(t =>
                        {
                            t.Span($"T4A {t4a.TaxYear.ToString(CultureInfo.InvariantCulture)}")
                                .FontSize(22).SemiBold().FontColor(Colors.Blue.Darken2);

                            if (status.Length > 0)
                            {
                                t.Span($"  {status}").FontSize(14).SemiBold().FontColor(Colors.Red.Darken2);
                            }
                        });
                        left.Item().Text("Statement of Pension, Retirement, Annuity, and Other Income").FontSize(11);
                    });

                    row.ConstantItem(160).AlignRight().Column(right =>
                    {
                        right.Item().AlignRight().Text(t4a.TaxYear.ToString(CultureInfo.InvariantCulture))
                            .FontSize(22).SemiBold();
                        right.Item().AlignRight().Text("Tax year").FontSize(9).FontColor(Colors.Grey.Darken2);
                    });
                });
                col.Item().PaddingVertical(10).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
            });

            page.Content().PaddingVertical(10).Column(col =>
            {
                col.Spacing(16);

                col.Item().Row(row =>
                {
                    row.RelativeItem().Column(e =>
                    {
                        e.Item().Text("RECIPIENT").FontSize(9).SemiBold().FontColor(Colors.Grey.Darken2);
                        e.Item().PaddingTop(4).Text(RecipientName(slip)).SemiBold();

                        foreach (string line in AddressLines(slip.Address))
                        {
                            e.Item().Text(line);
                        }

                        e.Item().PaddingTop(4).Text($"Box 012  Social insurance number: {Number(slip.Sin, slip.Kind, ContractorKind.Person)}").FontSize(9);
                        e.Item().Text($"Box 013  Business number: {Number(slip.BusinessNumber, slip.Kind, ContractorKind.Business)}").FontSize(9);
                    });

                    row.ConstantItem(220).Column(d =>
                    {
                        d.Item().Text("PAYER").FontSize(9).SemiBold().FontColor(Colors.Grey.Darken2);
                        d.Item().PaddingTop(4).Text(t4a.PayerName).SemiBold();

                        foreach (string line in AddressLines(t4a.PayerAddress))
                        {
                            d.Item().Text(line);
                        }
                    });
                });

                col.Item().Column(c =>
                {
                    c.Item().Text("AMOUNTS").FontSize(9).SemiBold().FontColor(Colors.Grey.Darken2);
                    c.Item().PaddingTop(6).Column(rows =>
                        LabelledRow(rows, "Box 048", "Fees for services", Money(slip.Fees), 46, 120, bold: true));
                });

                col.Item().PaddingTop(8).Text(
                        "Keep this slip for your records. The amount above is reported to the Canada "
                        + "Revenue Agency and should match what you enter on your tax return.")
                    .FontSize(9).FontColor(Colors.Grey.Darken2);
            });

            page.Footer().AlignCenter().Text(t =>
            {
                t.Span("Produced by Argo Books. Not a substitute for the return filed with CRA.")
                    .FontSize(8).FontColor(Colors.Grey.Darken1);
            });
        })).GeneratePdf(ms);

        return ms.ToArray();
    }

    /// <summary>The payer's T4A Summary: one page, every slip totalled.</summary>
    public static byte[] RenderSummary(T4AReturn t4a)
    {
        ArgumentNullException.ThrowIfNull(t4a);

        QuestPDF.Settings.License = LicenseType.Community;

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
                        left.Item().Text($"T4A Summary {t4a.TaxYear.ToString(CultureInfo.InvariantCulture)}")
                            .FontSize(20).SemiBold().FontColor(Colors.Blue.Darken2);
                        left.Item().Text("Summary of Pension, Retirement, Annuity, and Other Income").FontSize(11);
                    });

                    row.ConstantItem(160).AlignRight().Column(right =>
                    {
                        right.Item().AlignRight().Text(t4a.TaxYear.ToString(CultureInfo.InvariantCulture))
                            .FontSize(20).SemiBold();
                        right.Item().AlignRight().Text("Tax year").FontSize(9).FontColor(Colors.Grey.Darken2);
                    });
                });
                col.Item().PaddingVertical(10).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
            });

            page.Content().PaddingVertical(10).Column(col =>
            {
                col.Spacing(16);

                col.Item().Column(e =>
                {
                    e.Item().Text("PAYER").FontSize(9).SemiBold().FontColor(Colors.Grey.Darken2);
                    e.Item().PaddingTop(4).Text(t4a.PayerName).SemiBold();

                    foreach (string line in AddressLines(t4a.PayerAddress))
                    {
                        e.Item().Text(line);
                    }

                    e.Item().PaddingTop(4).Text($"Box 061  Payroll account number: {t4a.PayrollAccountNumber}").FontSize(9);
                    e.Item().Text($"Contact: {t4a.ContactName}  {t4a.ContactPhone}").FontSize(9);
                    e.Item().Text($"Report type: {ReportTypeText(t4a.ReportType)}").FontSize(9);
                });

                col.Item().Column(c =>
                {
                    c.Item().Text("TOTALS").FontSize(9).SemiBold().FontColor(Colors.Grey.Darken2);
                    c.Item().PaddingTop(6).Column(rows =>
                    {
                        LabelledRow(rows, "Box 088", "Total number of T4A slips filed",
                            t4a.Slips.Count.ToString(CultureInfo.InvariantCulture), 46, 120);
                        LabelledRow(rows, "Box 048", "Total fees for services", Money(t4a.TotalFees), 46, 120, bold: true);
                    });
                });
            });

            page.Footer().AlignCenter().Text(t =>
            {
                t.Span("Produced by Argo Books. Not a substitute for the return filed with CRA.")
                    .FontSize(8).FontColor(Colors.Grey.Darken1);
            });
        })).GeneratePdf(ms);

        return ms.ToArray();
    }

    private static string RecipientName(T4ASlip slip) => slip.Kind == ContractorKind.Person
        ? $"{slip.Surname}, {slip.GivenName} {slip.Initial}".Replace("  ", " ").Trim().Trim(',').Trim()
        : slip.BusinessName;

    /// <summary>A SIN belongs only to a person and a business number only to a business or corporation, so the other kind prints blank.</summary>
    private static string Number(string number, ContractorKind actual, ContractorKind field)
    {
        bool applies = field == ContractorKind.Person ? actual == ContractorKind.Person : actual != ContractorKind.Person;
        return applies && !string.IsNullOrWhiteSpace(number)
            ? ContractorDetails.Format(number, actual, unitedStates: false)
            : string.Empty;
    }

    private static string ReportTypeText(T4ReportType type) => type switch
    {
        T4ReportType.Amendment => "Amended",
        T4ReportType.Cancel => "Cancelled",
        _ => "Original",
    };
}
