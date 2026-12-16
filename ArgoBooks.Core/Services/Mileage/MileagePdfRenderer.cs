using System.Globalization;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Mileage;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using static ArgoBooks.Core.Services.Payroll.PayrollPdf;

namespace ArgoBooks.Core.Services.Mileage;

/// <summary>Prints a year of the mileage log to keep or hand to an accountant.</summary>
public static class MileagePdfRenderer
{
    private const string NotEntered = "Not entered";

    public static string FileName(int year) => $"Mileage-{year.ToString(CultureInfo.InvariantCulture)}.pdf";

    public static byte[] Render(MileageSummary summary, MileageYear? readings, IReadOnlyList<Trip> trips, CompanyInfo company)
    {
        ArgumentNullException.ThrowIfNull(summary);
        ArgumentNullException.ThrowIfNull(trips);
        ArgumentNullException.ThrowIfNull(company);

        QuestPDF.Settings.License = LicenseType.Community;

        using var ms = new MemoryStream();
        string year = summary.Year.ToString(CultureInfo.InvariantCulture);
        var unit = summary.Unit;
        var ordered = trips.OrderBy(t => t.Date).ThenBy(t => t.CreatedAt).ToList();

        string Distance(decimal? value) => value.HasValue ? MileageLog.FormatDistance(value.Value, unit) : NotEntered;

        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(40);
            page.DefaultTextStyle(t => t.FontSize(10).FontFamily("Helvetica"));

            page.Header().Column(col =>
            {
                col.Item().Row(row =>
                {
                    row.RelativeItem().Text($"Mileage log {year}")
                        .FontSize(20).SemiBold().FontColor(Colors.Blue.Darken2);

                    row.ConstantItem(200).AlignRight().Text(company.Name).SemiBold();
                });
                col.Item().PaddingVertical(10).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
            });

            page.Content().PaddingVertical(10).Column(col =>
            {
                col.Spacing(14);

                col.Item().Column(c =>
                {
                    string vehicle = string.IsNullOrWhiteSpace(readings?.Vehicle) ? NotEntered : readings!.Vehicle;

                    LabelledRow(c, string.Empty, "Vehicle", vehicle, 0, 260);
                    LabelledRow(c, string.Empty, "Unit", unit == Enums.DistanceUnit.Miles ? "Miles" : "Kilometres", 0, 260);
                    LabelledRow(c, string.Empty, "Odometer at the start of the year", Distance(readings?.OdometerStart), 0, 260);
                    LabelledRow(c, string.Empty, "Odometer at the end of the year", Distance(readings?.OdometerEnd), 0, 260);
                    LabelledRow(c, string.Empty, "Total distance",
                        summary.HasReadings && summary.TotalDistance is null ? "The end reading is not above the start" : Distance(summary.TotalDistance), 0, 260);
                    LabelledRow(c, string.Empty, "Business distance", MileageLog.FormatDistance(summary.BusinessDistance, unit), 0, 260);
                    LabelledRow(c, string.Empty, "Business use",
                        summary.LogPercent is { } percent ? percent.ToString("0.##", CultureInfo.InvariantCulture) + "%"
                            : summary.TripsExceedReadings ? "Trips add up to more than the readings" : NotEntered, 0, 260);
                });

                col.Item().Table(table =>
                {
                    table.ColumnsDefinition(cols =>
                    {
                        cols.ConstantColumn(70);
                        cols.RelativeColumn(2);
                        cols.RelativeColumn(3);
                        cols.ConstantColumn(80);
                    });

                    table.Header(header =>
                    {
                        header.Cell().Element(HeaderCell).Text("Date");
                        header.Cell().Element(HeaderCell).Text("Where to");
                        header.Cell().Element(HeaderCell).Text("Purpose");
                        header.Cell().Element(HeaderCell).AlignRight().Text("Distance");
                    });

                    foreach (var trip in ordered)
                    {
                        table.Cell().Element(BodyCell).Text(trip.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                        table.Cell().Element(BodyCell).Text(trip.WhereTo);
                        table.Cell().Element(BodyCell).Text(trip.Purpose);
                        table.Cell().Element(BodyCell).AlignRight().Text(MileageLog.FormatDistance(trip.Distance, unit));
                    }

                    table.Cell().ColumnSpan(3).Element(BodyCell).Text("Total").SemiBold();
                    table.Cell().Element(BodyCell).AlignRight()
                        .Text(MileageLog.FormatDistance(ordered.Sum(t => t.Distance), unit)).SemiBold();
                });
            });

            page.Footer().AlignCenter().Text(t =>
            {
                t.Span("Prepared from your books in Argo Books.").FontSize(8).FontColor(Colors.Grey.Darken1);
            });
        })).GeneratePdf(ms);

        return ms.ToArray();
    }

    private static IContainer HeaderCell(IContainer c) =>
        c.BorderBottom(1).BorderColor(Colors.Grey.Lighten1).PaddingVertical(4).DefaultTextStyle(t => t.FontSize(9).SemiBold());

    private static IContainer BodyCell(IContainer c) =>
        c.BorderBottom(1).BorderColor(Colors.Grey.Lighten3).PaddingVertical(4);
}
