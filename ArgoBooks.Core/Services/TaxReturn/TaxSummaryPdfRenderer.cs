using System.Globalization;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.TaxReturn;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using static ArgoBooks.Core.Services.Payroll.PayrollPdf;

namespace ArgoBooks.Core.Services.TaxReturn;

/// <summary>Prints a tax return summary as a worksheet to keep or hand to an accountant.</summary>
public static class TaxSummaryPdfRenderer
{
    public static string FileName(TaxSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        return $"{FormFile(summary.Form)}-{summary.Year.ToString(CultureInfo.InvariantCulture)}.pdf";
    }

    public static byte[] Render(TaxSummary summary, CompanyInfo company)
    {
        ArgumentNullException.ThrowIfNull(summary);
        ArgumentNullException.ThrowIfNull(company);

        QuestPDF.Settings.License = LicenseType.Community;

        using var ms = new MemoryStream();
        string year = summary.Year.ToString(CultureInfo.InvariantCulture);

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
                        left.Item().Text($"{FormName(summary.Form)} {year}")
                            .FontSize(20).SemiBold().FontColor(Colors.Blue.Darken2);
                        left.Item().Text(FormTitle(summary.Form)).FontSize(11);
                    });

                    row.ConstantItem(200).AlignRight().Column(right =>
                    {
                        right.Item().AlignRight().Text(company.Name).SemiBold();
                        right.Item().AlignRight().Text($"Tax year {year}").FontSize(9).FontColor(Colors.Grey.Darken2);
                    });
                });
                col.Item().PaddingVertical(10).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
            });

            page.Content().PaddingVertical(10).Column(col =>
            {
                col.Spacing(14);

                col.Item().Text($"All amounts are in {summary.Currency}.").FontSize(9).FontColor(Colors.Grey.Darken2);

                foreach (var section in summary.Sections)
                {
                    col.Item().Column(c =>
                    {
                        c.Item().Text(section.Title.ToUpperInvariant()).FontSize(9).SemiBold().FontColor(Colors.Grey.Darken2);

                        foreach (var line in section.Lines)
                        {
                            AddLine(c, line);
                        }
                    });
                }

                AddInputs(col, summary);

                if (summary.Notes.Count > 0)
                {
                    col.Item().Column(c =>
                    {
                        c.Item().Text("WORTH KNOWING").FontSize(9).SemiBold().FontColor(Colors.Grey.Darken2);

                        foreach (string note in summary.Notes)
                        {
                            c.Item().PaddingTop(3).Text(note).FontSize(9);
                        }
                    });
                }
            });

            page.Footer().AlignCenter().Text(t =>
            {
                t.Span("Prepared from your books in Argo Books, for entering in your tax software.")
                    .FontSize(8).FontColor(Colors.Grey.Darken1);
            });
        })).GeneratePdf(ms);

        return ms.ToArray();
    }

    private static void AddLine(ColumnDescriptor col, TaxSummaryLine line)
    {
        bool total = line.Line.Kind == TaxLineKind.Total;
        string amount = line.Amount.HasValue ? Money(line.Amount.Value) : "Pending";

        LabelledRow(col, line.Line.Number, line.Line.Name, amount, 40, 110, bold: total);

        if (!string.IsNullOrWhiteSpace(line.Detail))
        {
            col.Item().PaddingLeft(40).Text(line.Detail).FontSize(9).FontColor(Colors.Grey.Darken2);
        }

        foreach (var source in line.Sources)
        {
            col.Item().PaddingLeft(48).Row(r =>
            {
                r.RelativeItem().Text(source.Name).FontSize(9).FontColor(Colors.Grey.Darken2);
                r.ConstantItem(110).AlignRight().Text(Money(source.Amount)).FontSize(9).FontColor(Colors.Grey.Darken2);
            });
        }
    }

    private static void AddInputs(ColumnDescriptor col, TaxSummary summary)
    {
        if (!summary.ShowsVehicle && !summary.ShowsHome)
        {
            return;
        }

        col.Item().Column(c =>
        {
            c.Item().Text("BUSINESS USE").FontSize(9).SemiBold().FontColor(Colors.Grey.Darken2);

            if (summary.ShowsVehicle)
            {
                string vehicle = summary.LogPercent is { } logPercent
                    ? $"{logPercent.ToString("0.##", CultureInfo.InvariantCulture)}% from your mileage log"
                    : Percent(summary.VehiclePercent);
                LabelledRow(c, string.Empty, "Vehicle used for business", vehicle, 0, 160);

                if (summary.UsesStandardRate)
                {
                    LabelledRow(c, string.Empty, "Standard mileage rate", "Used", 0, 160);
                }
            }

            if (!summary.ShowsHome)
            {
                return;
            }

            if (summary.Form == TaxForm.T2125)
            {
                LabelledRow(c, string.Empty, "Home used for business", Percent(summary.Inputs.HomePercent), 0, 160);
            }
            else
            {
                LabelledRow(c, string.Empty, "Your home", Feet(summary.Inputs.HomeSquareFeet), 0, 160);
                LabelledRow(c, string.Empty, "Used for business", Feet(summary.Inputs.BusinessSquareFeet), 0, 160);
            }
        });
    }

    private static string Percent(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture) + "%";

    private static string Feet(decimal value) => value.ToString("#,0.##", CultureInfo.InvariantCulture) + " sq ft";

    private static string FormFile(TaxForm form) => form == TaxForm.T2125 ? "T2125" : "ScheduleC";

    private static string FormName(TaxForm form) => form == TaxForm.T2125 ? "T2125" : "Schedule C";

    private static string FormTitle(TaxForm form) => form == TaxForm.T2125
        ? "Statement of Business or Professional Activities"
        : "Profit or Loss From Business";
}
