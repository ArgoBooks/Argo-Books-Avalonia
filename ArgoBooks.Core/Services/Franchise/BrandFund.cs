using System.Globalization;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Franchise;
using QuestPDF.Fluent;
using QuestPDF.Helpers;

namespace ArgoBooks.Core.Services.Franchise;

/// <summary>The brand fund's year: what it started with, what the locations paid in, what it spent and what is left.</summary>
public sealed record BrandFundYear(int Year, decimal Opening, decimal Collected, decimal Spent, IReadOnlyDictionary<int, decimal> ByLocation)
{
    public decimal Closing => Opening + Collected - Spent;
}

/// <summary>The yearly report on the brand fund's spending that the disclosure document promises every location.</summary>
public static class BrandFund
{
    public const string Title = "Brand fund report";
    public const string OpeningHead = "Balance at the start of the year";
    public const string CollectedHead = "Paid in by the locations";
    public const string SpentHead = "Spent";
    public const string ClosingHead = "Balance at the end of the year";
    public const string SpendingHead = "What the fund paid for";
    public const string LocationsHead = "Paid in by each location";
    public const string FooterFormat = "Prepared {0} by {1} in Argo Books from the brand fund on each location's monthly reports.";

    private const string Ink = "#1F2937";
    private const string Muted = "#6B7280";
    private const string Rule = "#D1D5DB";
    private const string Accent = "#0F6E6E";
    private const string Band = "#F3F4F6";

    /// <summary>The year's figures from the brand fund on every report head office holds for a month of that year.</summary>
    public static BrandFundYear YearOf(FranchiseBooks books, BrandFundReport report)
    {
        var byLocation = books.Reports.Where(r => r.Report.Month.Year == report.Year)
            .GroupBy(r => r.Report.Location)
            .ToDictionary(g => g.Key, g => g.Sum(r => r.Report.Fee(FranchiseFeeKeys.AdFund)));
        return new BrandFundYear(report.Year, report.OpeningBalance, byLocation.Values.Sum(), report.Spending.Sum(s => s.Amount), byLocation);
    }

    /// <summary>The report for a year, added empty the first time, with the last year's closing balance as its opening.</summary>
    public static BrandFundReport ReportFor(FranchiseBooks books, int year)
    {
        var report = books.BrandFundReports.FirstOrDefault(r => r.Year == year);
        if (report != null)
            return report;
        var before = books.BrandFundReports.FirstOrDefault(r => r.Year == year - 1);
        report = new BrandFundReport { Year = year, OpeningBalance = before == null ? 0m : YearOf(books, before).Closing };
        books.BrandFundReports.Add(report);
        return report;
    }

    /// <summary>Why the report can't go yet, or null when it can.</summary>
    public static string? Problem(BrandFundReport report)
    {
        if (report.Spending.Count == 0)
            return "Add what the fund paid for this year.";
        if (report.Spending.Any(s => string.IsNullOrWhiteSpace(s.Purpose)))
            return "Every line needs what it paid for.";
        if (report.Spending.Any(s => s.Amount <= 0m))
            return "Every line needs an amount above zero.";
        return null;
    }

    public static string FileName(int year) => $"Brand-fund-report-{year}.pdf";

    public static byte[] Render(FranchiseBooks books, BrandFundReport report, DateTime prepared, string currency, ITranslationProvider? translator = null)
    {
        var t = translator ?? DefaultTranslationProvider.Instance;
        string T(string text) => t.Translate(text);
        string F(string format, params object[] args) => string.Format(CultureInfo.InvariantCulture, t.Translate(format), args);
        string Money(decimal value) => CurrencyInfo.FormatAmount(value, currency);
        var year = YearOf(books, report);
        var template = books.Template;

        QuestPdfSetup.Apply();
        using var ms = new MemoryStream();
        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.Letter);
            page.Margin(48);
            page.DefaultTextStyle(s => s.FontSize(9.5f).FontFamily("Helvetica").FontColor(Ink));
            page.Content().Column(col =>
            {
                col.Spacing(4);
                col.Item().Text(T(Title)).FontSize(18).SemiBold().FontColor(Accent);
                col.Item().Text($"{template.SystemName} · {report.Year}").FontSize(12).SemiBold();
                col.Item().Text(template.HeadOffice.LegalName).FontColor(Muted);
                foreach (var line in template.HeadOffice.Address)
                    col.Item().Text(line).FontColor(Muted);

                void Line(string label, decimal amount, bool strong = false)
                {
                    col.Item().BorderBottom(0.5f).BorderColor(Rule).PaddingVertical(4).Row(row =>
                    {
                        var left = row.RelativeItem().Text(label);
                        var right = row.ConstantItem(140).AlignRight().Text(Money(amount));
                        if (strong)
                        {
                            left.SemiBold();
                            right.SemiBold();
                        }
                    });
                }
                col.Item().PaddingTop(14);
                Line(T(OpeningHead), year.Opening);
                Line(T(CollectedHead), year.Collected);
                Line(T(SpentHead), -year.Spent);
                Line(T(ClosingHead), year.Closing, strong: true);

                col.Item().PaddingTop(16).Text(T(SpendingHead)).FontSize(11).SemiBold();
                foreach (var spending in report.Spending)
                    Line(spending.Purpose, spending.Amount);

                col.Item().PaddingTop(16).Text(T(LocationsHead)).FontSize(11).SemiBold();
                col.Item().Background(Band).PaddingVertical(2);
                foreach (var location in books.Locations.OrderBy(l => l.Number))
                    Line(location.Title, year.ByLocation.GetValueOrDefault(location.Number));
            });
            page.Footer().Text(F(FooterFormat, prepared.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture), template.HeadOffice.LegalName))
                .FontSize(7.5f).FontColor(Muted);
        })).GeneratePdf(ms);
        return ms.ToArray();
    }
}
