using System.Globalization;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Franchise;
using QuestPDF.Fluent;
using QuestPDF.Helpers;

namespace ArgoBooks.Core.Services.Franchise;

/// <summary>Prints head office's roll-up for a month: every location's gross sales and fees, whether its report came and whether it paid, with the system's totals.</summary>
public static class RollUpPdf
{
    public const string Title = "Royalty roll-up";
    public const string ReportedFormat = "{0} of {1} locations reported";
    public const string ReportedShortFormat = "{0} of {1} reported";
    public const string GrossSalesHead = "Gross sales";
    public const string TaxHead = "GST/HST";
    public const string TotalHead = "Total";
    public const string LocationHead = "Location";
    public const string FranchiseeHead = "Franchisee";
    public const string ReportHead = "Report";
    public const string PaymentHead = "Payment";
    public const string StillToCollect = "Still to collect";
    public const string TotalRow = "Total";
    public const string Received = "Received {0}";
    public const string FromFile = "File, {0}";
    public const string LateFormat = "{0}, {1} days late";
    public const string LateOneFormat = "{0}, 1 day late";
    public const string NotSent = "Not sent";
    public const string Paid = "Paid {0}";
    public const string Returned = "Debit returned {0}";
    public const string Due = "Due {0}";
    public const string FooterFormat = "Prepared {0} by {1} in Argo Books. Fees are worked out again from each report at the rates in the location's agreement.";
    public const string PageFormat = "Page {0} of {1}";

    private const string Ink = "#1F2937";
    private const string Muted = "#6B7280";
    private const string Rule = "#D1D5DB";
    private const string Accent = "#0F6E6E";
    private const string Band = "#F3F4F6";
    private const string Bad = "#B42318";

    public static string FileName(DateTime month) => $"Royalty-roll-up-{month:yyyy-MM}.pdf";

    public static byte[] Render(FranchiseBooks books, DateTime month, DateTime prepared, string currency, ITranslationProvider? translator = null)
    {
        ArgumentNullException.ThrowIfNull(books);
        var t = translator ?? DefaultTranslationProvider.Instance;
        string T(string text) => t.Translate(text);
        string F(string format, params object[] args) => string.Format(CultureInfo.InvariantCulture, t.Translate(format), args);
        string Money(decimal value) => CurrencyInfo.FormatAmount(value, currency);
        string Day(DateTime date) => date.ToString("MMM d", CultureInfo.InvariantCulture);

        var template = books.Template;
        string FeeName(string key) => template.Fees.FirstOrDefault(f => f.Key == key)?.Name ?? key;
        var due = RoyaltyCalculator.ReportDue(template, month);
        var locations = books.Locations.OrderBy(l => l.Number).ToList();
        var received = locations.Select(l => books.ReportFor(l.Number, month)).Where(r => r != null).Select(r => r!).ToList();
        var reports = received.Select(r => r.Report).ToList();
        var owed = received.Where(r => r.Payment != ReportPayment.Paid).Sum(r => r.Report.Total);

        QuestPdfSetup.Apply();
        using var ms = new MemoryStream();
        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.Letter.Landscape());
            page.Margin(36);
            page.DefaultTextStyle(s => s.FontSize(8.5f).FontFamily("Helvetica").FontColor(Ink));

            page.Content().Column(col =>
            {
                col.Item().Row(row =>
                {
                    row.RelativeItem().Column(c =>
                    {
                        c.Item().Text(T(Title)).FontSize(18).SemiBold().FontColor(Accent);
                        c.Item().PaddingTop(2).Text($"{template.SystemName} · {month.ToString("MMMM yyyy", CultureInfo.InvariantCulture)}").FontSize(12).SemiBold();
                        c.Item().Text(F(ReportedFormat, received.Count, locations.Count)).FontColor(Muted);
                    });
                    row.ConstantItem(260).AlignRight().Column(c =>
                    {
                        c.Item().AlignRight().Text(template.HeadOffice.LegalName).SemiBold();
                        foreach (var line in template.HeadOffice.Address)
                            c.Item().AlignRight().Text(line).FontColor(Muted);
                    });
                });

                col.Item().PaddingVertical(10).LineHorizontal(1.5f).LineColor(Accent);

                col.Item().Row(row =>
                {
                    void Figure(string label, string value, bool bad = false) => row.RelativeItem().Background(Band).Padding(8).Column(c =>
                    {
                        c.Item().Text(label).FontColor(Muted);
                        var text = c.Item().Text(value).FontSize(13).SemiBold();
                        if (bad)
                            text.FontColor(Bad);
                    });
                    Figure(T(GrossSalesHead), Money(reports.Sum(r => r.GrossSales)));
                    row.ConstantItem(8);
                    Figure(FeeName(FranchiseFeeKeys.Royalty), Money(reports.Sum(r => r.Fee(FranchiseFeeKeys.Royalty))));
                    row.ConstantItem(8);
                    Figure(FeeName(FranchiseFeeKeys.AdFund), Money(reports.Sum(r => r.Fee(FranchiseFeeKeys.AdFund))));
                    row.ConstantItem(8);
                    Figure(T(StillToCollect), Money(owed), bad: owed > 0);
                });

                col.Item().PaddingTop(14).Table(table =>
                {
                    table.ColumnsDefinition(c =>
                    {
                        c.ConstantColumn(92);
                        c.RelativeColumn(1.5f);
                        c.ConstantColumn(92);
                        c.ConstantColumn(64);
                        c.ConstantColumn(56);
                        c.ConstantColumn(52);
                        c.ConstantColumn(42);
                        c.ConstantColumn(48);
                        c.ConstantColumn(58);
                        c.ConstantColumn(80);
                    });

                    void Head(string text, bool right = false)
                    {
                        var cell = table.Cell().BorderBottom(1).BorderColor(Ink).PaddingVertical(4).PaddingHorizontal(3);
                        (right ? cell.AlignRight() : cell).Text(text).SemiBold().FontSize(8);
                    }
                    table.Header(_ =>
                    {
                        Head(T(LocationHead));
                        Head(T(FranchiseeHead));
                        Head(T(ReportHead));
                        Head(T(GrossSalesHead), true);
                        Head(FeeName(FranchiseFeeKeys.Royalty), true);
                        Head(FeeName(FranchiseFeeKeys.AdFund), true);
                        Head(FeeName(FranchiseFeeKeys.Technology).Split(' ')[0], true);
                        Head(T(TaxHead), true);
                        Head(T(TotalHead), true);
                        Head(T(PaymentHead));
                    });

                    void Cell(string text, bool right = false, string? color = null, bool strong = false)
                    {
                        var cell = table.Cell().BorderBottom(0.5f).BorderColor(Rule).PaddingVertical(4).PaddingHorizontal(3);
                        var span = (right ? cell.AlignRight() : cell).Text(text);
                        if (color != null)
                            span.FontColor(color);
                        if (strong)
                            span.SemiBold();
                    }

                    foreach (var location in locations)
                    {
                        var r = books.ReportFor(location.Number, month);
                        Cell($"{location.Title}, {location.Province}");
                        Cell(location.LegalName);
                        if (r == null)
                        {
                            Cell(T(NotSent), color: Bad);
                            for (var i = 0; i < 6; i++)
                                Cell("-", true, Muted);
                            Cell(string.Empty);
                            continue;
                        }
                        var late = (r.ReceivedAt.Date - due.Date).Days;
                        var how = F(r.Delivery == ReportDelivery.File ? FromFile : Received, Day(r.ReceivedAt));
                        Cell(late > 0 ? F(late == 1 ? LateOneFormat : LateFormat, how, late) : how);
                        Cell(Money(r.Report.GrossSales), true);
                        Cell(Money(r.Report.Fee(FranchiseFeeKeys.Royalty)), true);
                        Cell(Money(r.Report.Fee(FranchiseFeeKeys.AdFund)), true);
                        Cell(Money(r.Report.Fee(FranchiseFeeKeys.Technology)), true);
                        Cell(Money(r.Report.SalesTax), true);
                        Cell(Money(r.Report.Total), true, strong: true);
                        var when = Day(r.PaymentDate ?? r.Report.PaymentDate);
                        Cell(r.Payment switch
                        {
                            ReportPayment.Paid => F(Paid, when),
                            ReportPayment.Returned => F(Returned, when),
                            _ => F(Due, Day(r.Report.PaymentDate))
                        }, color: r.Payment == ReportPayment.Returned ? Bad : null);
                    }

                    void TotalCell(string text, bool right = false)
                    {
                        var cell = table.Cell().Background(Band).PaddingVertical(5).PaddingHorizontal(3);
                        (right ? cell.AlignRight() : cell).Text(text).SemiBold();
                    }
                    TotalCell(T(TotalRow));
                    TotalCell(string.Empty);
                    TotalCell(F(ReportedShortFormat, received.Count, locations.Count));
                    TotalCell(Money(reports.Sum(r => r.GrossSales)), true);
                    TotalCell(Money(reports.Sum(r => r.Fee(FranchiseFeeKeys.Royalty))), true);
                    TotalCell(Money(reports.Sum(r => r.Fee(FranchiseFeeKeys.AdFund))), true);
                    TotalCell(Money(reports.Sum(r => r.Fee(FranchiseFeeKeys.Technology))), true);
                    TotalCell(Money(reports.Sum(r => r.SalesTax)), true);
                    TotalCell(Money(reports.Sum(r => r.Total)), true);
                    TotalCell(string.Empty);
                });
            });

            page.Footer().Row(row =>
            {
                row.RelativeItem().Text(F(FooterFormat, prepared.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture), template.HeadOffice.LegalName))
                    .FontSize(7.5f).FontColor(Muted);
                row.ConstantItem(80).AlignRight().Text(x =>
                {
                    x.DefaultTextStyle(s => s.FontSize(7.5f).FontColor(Muted));
                    var parts = T(PageFormat).Split("{0}");
                    x.Span(parts[0]);
                    x.CurrentPageNumber();
                    var rest = parts.Length > 1 ? parts[1].Split("{1}") : [string.Empty];
                    x.Span(rest[0]);
                    x.TotalPages();
                    if (rest.Length > 1)
                        x.Span(rest[1]);
                });
            });
        })).GeneratePdf(ms);
        return ms.ToArray();
    }
}
