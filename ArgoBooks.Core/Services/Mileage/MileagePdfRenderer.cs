using System.Globalization;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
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

    public static byte[] Render(MileageLogReport report, CompanyInfo company)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(company);

        QuestPDF.Settings.License = LicenseType.Community;

        using var ms = new MemoryStream();
        string year = report.Year.ToString(CultureInfo.InvariantCulture);
        var summary = report.Summary;
        var unit = summary.Unit;

        string Distance(decimal? value) => value.HasValue ? MileageLog.FormatDistance(value.Value, unit) : NotEntered;
        string Percent(decimal? value) => value.HasValue ? value.Value.ToString("0.##", CultureInfo.InvariantCulture) + "%" : NotEntered;
        string Day(DateTime date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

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
                    LabelledRow(c, string.Empty, "Unit", unit == Enums.DistanceUnit.Miles ? "Miles" : "Kilometres", 0, 260);
                });

                foreach (var car in report.BusinessCars)
                {
                    var readings = report.Readings?.FirstOrDefault(y => y.CarId == car.Car.Id);
                    col.Item().Column(c =>
                    {
                        c.Item().Text(car.Car.Name).SemiBold();
                        LabelledRow(c, string.Empty, "Odometer at the start of the year", Distance(readings?.OdometerStart), 0, 260);
                        LabelledRow(c, string.Empty, "Odometer at the end of the year", Distance(readings?.OdometerEnd), 0, 260);
                        LabelledRow(c, string.Empty, "Total distance",
                            car.ReadingsBackwards ? "The end reading is not above the start" : Distance(car.TotalDistance), 0, 260);
                        LabelledRow(c, string.Empty, "Business distance", MileageLog.FormatDistance(car.BusinessDistance, unit), 0, 260);
                        LabelledRow(c, string.Empty, "Business use",
                            car.TripsExceedReadings ? "Trips add up to more than the readings" : Percent(car.BusinessPercent), 0, 260);
                    });
                }

                if (summary.BusinessCarCount >= 2)
                {
                    col.Item().Column(c =>
                    {
                        c.Item().Text("Combined business use").SemiBold();
                        LabelledRow(c, string.Empty, "Total distance", Distance(summary.TotalDistance), 0, 260);
                        LabelledRow(c, string.Empty, "Business distance", MileageLog.FormatDistance(summary.BusinessDistance, unit), 0, 260);
                        LabelledRow(c, string.Empty, "Business use",
                            summary.TripsExceedReadings ? "Trips add up to more than the readings" : Percent(summary.LogPercent), 0, 260);
                    });
                }

                col.Item().Table(table =>
                {
                    table.ColumnsDefinition(cols =>
                    {
                        cols.ConstantColumn(65);
                        if (report.ShowCar)
                            cols.RelativeColumn(2);
                        if (report.ShowDriver)
                            cols.RelativeColumn(2);
                        cols.RelativeColumn(2);
                        cols.RelativeColumn(3);
                        cols.ConstantColumn(75);
                    });

                    table.Header(header =>
                    {
                        header.Cell().Element(HeaderCell).Text("Date");
                        if (report.ShowCar)
                            header.Cell().Element(HeaderCell).Text("Car");
                        if (report.ShowDriver)
                            header.Cell().Element(HeaderCell).Text("Driver");
                        header.Cell().Element(HeaderCell).Text("Where to");
                        header.Cell().Element(HeaderCell).Text("Purpose");
                        header.Cell().Element(HeaderCell).AlignRight().Text("Distance");
                    });

                    foreach (var trip in report.BusinessTrips)
                    {
                        table.Cell().Element(BodyCell).Text(Day(trip.Date));
                        if (report.ShowCar)
                            table.Cell().Element(BodyCell).Text(trip.Car);
                        if (report.ShowDriver)
                            table.Cell().Element(BodyCell).Text(trip.Driver);
                        table.Cell().Element(BodyCell).Text(trip.WhereTo);
                        table.Cell().Element(BodyCell).Text(trip.Purpose);
                        table.Cell().Element(BodyCell).AlignRight().Text(MileageLog.FormatDistance(trip.Distance, unit));
                    }

                    table.Cell().ColumnSpan((uint)(3 + (report.ShowCar ? 1 : 0) + (report.ShowDriver ? 1 : 0)))
                        .Element(BodyCell).Text("Total").SemiBold();
                    table.Cell().Element(BodyCell).AlignRight()
                        .Text(MileageLog.FormatDistance(report.BusinessTrips.Sum(t => t.Distance), unit)).SemiBold();
                });

                foreach (var person in report.People)
                {
                    col.Item().Column(c =>
                    {
                        c.Item().PaddingBottom(4).Text($"Paid back to {person.Name}").SemiBold();
                        c.Item().Table(table =>
                        {
                            table.ColumnsDefinition(cols =>
                            {
                                cols.ConstantColumn(65);
                                cols.RelativeColumn(2);
                                cols.RelativeColumn(3);
                                cols.ConstantColumn(65);
                                cols.ConstantColumn(60);
                                cols.ConstantColumn(80);
                            });

                            table.Header(header =>
                            {
                                header.Cell().Element(HeaderCell).Text("Date");
                                header.Cell().Element(HeaderCell).Text("Where to");
                                header.Cell().Element(HeaderCell).Text("Purpose");
                                header.Cell().Element(HeaderCell).AlignRight().Text("Distance");
                                header.Cell().Element(HeaderCell).AlignRight().Text("Amount");
                                header.Cell().Element(HeaderCell).AlignRight().Text("Status");
                            });

                            foreach (var trip in person.Trips)
                            {
                                table.Cell().Element(BodyCell).Text(Day(trip.Date));
                                table.Cell().Element(BodyCell).Text(trip.WhereTo);
                                table.Cell().Element(BodyCell).Text(trip.Purpose);
                                table.Cell().Element(BodyCell).AlignRight().Text(MileageLog.FormatDistance(trip.Distance, unit));
                                table.Cell().Element(BodyCell).AlignRight().Text(trip.Amount is { } amount ? Money(report, amount) : "-");
                                table.Cell().Element(BodyCell).AlignRight().Text(trip.PaidOn is { } paidOn ? $"Paid {Day(paidOn)}" : "Owed");
                            }
                        });
                    });
                }
            });

            page.Footer().AlignCenter().Text(t =>
            {
                t.Span("Prepared from your books in Argo Books.").FontSize(8).FontColor(Colors.Grey.Darken1);
            });
        })).GeneratePdf(ms);

        return ms.ToArray();
    }

    /// <summary>An amount with the company currency's symbol, since the PDF goes to an accountant who may not know the currency.</summary>
    internal static string Money(MileageLogReport report, decimal value) => CurrencyInfo.FormatAmount(value, report.Currency);

    private static IContainer HeaderCell(IContainer c) =>
        c.BorderBottom(1).BorderColor(Colors.Grey.Lighten1).PaddingVertical(4).DefaultTextStyle(t => t.FontSize(9).SemiBold());

    private static IContainer BodyCell(IContainer c) =>
        c.BorderBottom(1).BorderColor(Colors.Grey.Lighten3).PaddingVertical(4);
}
