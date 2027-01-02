using System.Globalization;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Franchise;
using QuestPDF.Fluent;
using QuestPDF.Helpers;

namespace ArgoBooks.Core.Services.Franchise;

/// <summary>The franchisee's company as its monthly statement prints it.</summary>
public sealed record StatementFranchisee(string LegalName, string? OperatingAs, IReadOnlyList<string> AddressLines);

/// <summary>Prints a location's monthly royalty statement: gross sales by account and what was left out, each fee and the tax on it, how it is paid, and the month's profit and loss.</summary>
public static class RoyaltyStatementPdf
{
    public const string Title = "Monthly royalty statement";
    public const string LocationFormat = "Location {0}";
    public const string FranchiseeHeading = "Franchisee";
    public const string StatementHeading = "Statement";
    public const string PeriodLabel = "Period";
    public const string PeriodFormat = "{0} to {1}";
    public const string SentLabel = "Sent to head office";
    public const string NotSent = "Not sent yet";
    public const string TemplateLabel = "Template";
    public const string TemplateFormat = "{0}, version {1}";
    public const string TaxNumberFormat = "GST/HST {0}";
    public const string GrossSalesTitle = "GROSS SALES";
    public const string RefundsLabel = "Refunds to customers";
    public const string GrossSalesLabel = "Gross sales";
    public const string LeftOutHeading = "Left out of gross sales, as the agreement says";
    public const string FeesTitle = "FEES";
    public const string RateOfFormat = "{0} of {1}";
    public const string EachMonth = "Each month";
    public const string FeesBeforeTaxLabel = "Fees before tax";
    public const string TaxOnFeesFormat = "{0} {1} on the fees";
    public const string TotalLabel = "Total for the month";
    public const string DebitFormat = "{0} collects {1} by pre-authorized debit on {2}, from the account ending {3}.";
    public const string TransferFormat = "Pay {0} to {1} by {2}.";
    public const string ProfitTitle = "PROFIT AND LOSS FOR THE MONTH";
    public const string ShareHead = "Share of sales";
    public const string FooterText = "Worked out by Argo Books from the location's books, at the rates in its franchise agreement.";
    public const string PageFormat = "Page {0} of {1}";

    private const string Ink = "#1F2937";
    private const string Muted = "#6B7280";
    private const string Rule = "#D1D5DB";
    private const string Accent = "#0F6E6E";
    private const string Band = "#F3F4F6";

    public static string FileName(MonthlyReport report) => $"Royalty-statement-{report.Location}-{report.Month:yyyy-MM}.pdf";

    public static byte[] Render(FranchiseTemplate template, MonthlyReport report, FranchiseAgreement agreement, StatementFranchisee franchisee,
        string currency, ITranslationProvider? translator = null)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(report);
        var t = translator ?? DefaultTranslationProvider.Instance;
        string T(string text) => t.Translate(text);
        string F(string format, params object[] args) => string.Format(CultureInfo.InvariantCulture, t.Translate(format), args);
        string Money(decimal value) => CurrencyInfo.FormatAmount(value, currency);
        string Day(DateTime date) => date.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);
        string Percent(decimal rate) => rate.ToString("0.##", CultureInfo.InvariantCulture) + "%";

        QuestPdfSetup.Apply();
        using var ms = new MemoryStream();
        var office = template.HeadOffice;
        var last = report.Month.AddMonths(1).AddDays(-1);

        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.Letter);
            page.Margin(44);
            page.DefaultTextStyle(s => s.FontSize(10).FontFamily("Helvetica").FontColor(Ink));

            page.Content().Column(col =>
            {
                col.Item().Row(row =>
                {
                    row.RelativeItem().Column(c =>
                    {
                        c.Item().Text(T(Title)).FontSize(18).SemiBold().FontColor(Accent);
                        c.Item().PaddingTop(2).Text(report.Month.ToString("MMMM yyyy", CultureInfo.InvariantCulture)).FontSize(12).SemiBold();
                        c.Item().Text(F(LocationFormat, $"{report.Location} {report.LocationName}")).FontColor(Muted);
                    });
                    row.ConstantItem(230).AlignRight().Column(c =>
                    {
                        c.Item().AlignRight().Text(office.LegalName).SemiBold();
                        foreach (var line in office.Address)
                            c.Item().AlignRight().Text(line).FontColor(Muted);
                        if (office.GstNumber != null)
                            c.Item().AlignRight().Text(F(TaxNumberFormat, office.GstNumber)).FontColor(Muted);
                    });
                });

                col.Item().PaddingVertical(12).LineHorizontal(1.5f).LineColor(Accent);

                col.Item().Row(row =>
                {
                    row.RelativeItem().Column(c =>
                    {
                        c.Item().Text(T(FranchiseeHeading)).FontSize(8).SemiBold().FontColor(Muted);
                        c.Item().PaddingTop(3).Text(franchisee.LegalName).SemiBold();
                        if (franchisee.OperatingAs != null)
                            c.Item().Text(franchisee.OperatingAs);
                        foreach (var line in franchisee.AddressLines)
                            c.Item().Text(line).FontColor(Muted);
                    });
                    row.ConstantItem(16);
                    row.RelativeItem().Column(c =>
                    {
                        c.Item().Text(T(StatementHeading)).FontSize(8).SemiBold().FontColor(Muted);
                        Field(c, T(PeriodLabel), F(PeriodFormat, report.Month.ToString("MMMM d", CultureInfo.InvariantCulture), Day(last)));
                        Field(c, T(SentLabel), report.SentAt is { } sent ? Day(sent) : T(NotSent));
                        Field(c, T(TemplateLabel), F(TemplateFormat, template.SystemName, report.TemplateVersion));
                    });
                });

                Section(col, T(GrossSalesTitle));
                foreach (var line in report.Sales.Where(s => s.Counts))
                    Amount(col, $"{line.Account}  {line.Name}", Money(line.Amount));
                if (template.RefundsComeOff && report.Refunds != 0)
                    Amount(col, T(RefundsLabel), Money(-report.Refunds));
                Amount(col, T(GrossSalesLabel), Money(report.GrossSales), strong: true);

                var leftOut = report.Sales.Where(s => !s.Counts).ToList();
                if (leftOut.Count > 0)
                {
                    col.Item().PaddingTop(8).Text(T(LeftOutHeading)).FontSize(9).SemiBold().FontColor(Muted);
                    foreach (var line in leftOut)
                    {
                        col.Item().PaddingTop(3).Row(r =>
                        {
                            r.RelativeItem().Column(c =>
                            {
                                c.Item().Text($"{line.Account}  {line.Name}").FontColor(Muted);
                                if (line.LeftOutBecause != null)
                                    c.Item().Text(line.LeftOutBecause).FontSize(8).FontColor(Muted);
                            });
                            r.ConstantItem(120).AlignRight().Text(Money(line.Amount)).FontColor(Muted);
                        });
                    }
                }

                Section(col, T(FeesTitle));
                foreach (var fee in report.Fees)
                {
                    col.Item().BorderBottom(0.5f).BorderColor(Rule).PaddingVertical(5).Row(r =>
                    {
                        r.RelativeItem().Text(fee.Name);
                        r.ConstantItem(170).Text(fee.Basis == FeeBasis.PercentOfGrossSales
                            ? F(RateOfFormat, Percent(fee.Rate), Money(report.GrossSales)) : T(EachMonth)).FontColor(Muted);
                        r.ConstantItem(110).AlignRight().Text(Money(fee.Amount));
                    });
                }
                Amount(col, T(FeesBeforeTaxLabel), Money(report.FeesBeforeTax));
                Amount(col, F(TaxOnFeesFormat, report.SalesTaxName, Percent(report.SalesTaxRate)), Money(report.SalesTax));
                col.Item().PaddingTop(2).Background(Band).Padding(8).Row(r =>
                {
                    r.RelativeItem().Text(T(TotalLabel)).FontSize(12).SemiBold();
                    r.ConstantItem(140).AlignRight().Text(Money(report.Total)).FontSize(12).SemiBold().FontColor(Accent);
                });

                var payDay = report.PaymentDate.ToString("dddd, MMMM d, yyyy", CultureInfo.InvariantCulture);
                col.Item().PaddingTop(10).Border(0.75f).BorderColor(Accent).Padding(10).Text(agreement.Collection == FeeCollection.PreAuthorizedDebit
                    ? F(DebitFormat, office.LegalName, Money(report.Total), payDay, agreement.AccountEnding ?? "-")
                    : F(TransferFormat, Money(report.Total), office.LegalName, payDay));

                if (report.ProfitAndLoss.Count > 0)
                {
                    col.Item().ShowEntire().Column(profit =>
                    {
                        Section(profit, T(ProfitTitle), T(ShareHead));
                        foreach (var figure in ReportLayoutFigures.For(template, report))
                        {
                            profit.Item().BorderBottom(0.5f).BorderColor(Rule).PaddingVertical(4).Row(r =>
                            {
                                var label = r.RelativeItem().Text(figure.Title);
                                var amount = r.ConstantItem(120).AlignRight().Text(Money(figure.Amount));
                                r.ConstantItem(90).AlignRight().Text(figure.Share is { } s ? (s * 100m).ToString("0.0", CultureInfo.InvariantCulture) + "%" : string.Empty)
                                    .FontColor(Muted);
                                if (figure.IsTotal)
                                {
                                    label.SemiBold();
                                    amount.SemiBold();
                                }
                            });
                        }
                    });
                }
            });

            page.Footer().Row(row =>
            {
                row.RelativeItem().Text(T(FooterText)).FontSize(8).FontColor(Muted);
                row.ConstantItem(90).AlignRight().Text(x =>
                {
                    x.DefaultTextStyle(s => s.FontSize(8).FontColor(Muted));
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

    private static void Field(ColumnDescriptor col, string label, string value) =>
        col.Item().PaddingTop(3).Row(r =>
        {
            r.ConstantItem(110).Text(label).FontColor(Muted);
            r.RelativeItem().Text(value);
        });

    private static void Section(ColumnDescriptor col, string title, string? right = null) =>
        col.Item().PaddingTop(18).BorderBottom(1).BorderColor(Ink).PaddingBottom(4).Row(r =>
        {
            r.RelativeItem().Text(title).FontSize(9).SemiBold().LetterSpacing(0.04f);
            if (right != null)
                r.ConstantItem(140).AlignRight().Text(right).FontSize(8).FontColor(Muted);
        });

    private static void Amount(ColumnDescriptor col, string label, string value, bool strong = false) =>
        col.Item().BorderBottom(0.5f).BorderColor(Rule).PaddingVertical(5).Row(r =>
        {
            var left = r.RelativeItem().Text(label);
            var right = r.ConstantItem(120).AlignRight().Text(value);
            if (strong)
            {
                left.SemiBold();
                right.SemiBold();
            }
        });
}
