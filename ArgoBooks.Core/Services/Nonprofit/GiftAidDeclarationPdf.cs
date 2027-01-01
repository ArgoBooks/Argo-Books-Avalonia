using ArgoBooks.Core.Models.Entities;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using static ArgoBooks.Core.Services.Nonprofit.NonprofitPdf;

namespace ArgoBooks.Core.Services.Nonprofit;

/// <summary>Prints HMRC's model Gift Aid declaration for several donations, with the donor's details filled in for them to check, tick and date.</summary>
public static class GiftAidDeclarationPdf
{
    public const string Title = "Charity Gift Aid declaration: multiple donation";
    public const string Boost = "Boost your donation by 25p of Gift Aid for every £1 you donate";
    public const string Explain = "Gift Aid is reclaimed by the charity from the tax you pay for the current tax year. Your address is needed to identify you as a current UK taxpayer.";
    public const string TickPrompt = "In order to Gift Aid your donation you must tick the box below:";
    public const string WantFormat = "I want to Gift Aid my donation of {0} and any donations I make in the future or have made in the past 4 years to {1}";
    public const string Taxpayer = "I am a UK taxpayer and understand that if I pay less Income Tax and/or Capital Gains Tax than the amount of Gift Aid claimed on all my donations in that tax year it is my responsibility to pay any difference.";
    public const string NotifyIntro = "Please notify the charity if you:";
    public const string Cancel = "want to cancel this declaration";
    public const string ChangeDetails = "change your name or home address";
    public const string NoLongerPay = "no longer pay sufficient tax on your income and/or capital gains";
    public const string HigherRate = "If you pay Income Tax at the higher or additional rate and want to receive the additional tax relief due to you, you must include all your Gift Aid donations on your Self-Assessment tax return or ask HM Revenue and Customs to adjust your tax code.";

    private static readonly string[] Titles = ["Mr", "Mrs", "Ms", "Miss", "Dr", "Mx", "Rev"];

    public static string FileName(string donorName) => $"Gift-Aid-declaration-{string.Concat(donorName.Where(char.IsLetterOrDigit))}.pdf";

    /// <summary>Splits a donor's name into the title, first names and surname the form asks for.</summary>
    public static (string Title, string First, string Surname) SplitName(string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        var title = parts.Count > 1 && Titles.Contains(parts[0].TrimEnd('.'), StringComparer.OrdinalIgnoreCase) ? parts[0].TrimEnd('.') : string.Empty;
        if (title.Length > 0)
            parts.RemoveAt(0);
        return parts.Count switch
        {
            0 => (title, string.Empty, string.Empty),
            1 => (title, string.Empty, parts[0]),
            _ => (title, string.Join(' ', parts[..^1]), parts[^1])
        };
    }

    public static byte[] Render(ReceiptIssuer issuer, Customer donor, decimal? donation)
    {
        ArgumentNullException.ThrowIfNull(issuer);
        ArgumentNullException.ThrowIfNull(donor);

        QuestPdfSetup.Apply();
        using var ms = new MemoryStream();
        var (title, first, surname) = SplitName(donor.Name);

        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(46);
            page.DefaultTextStyle(t => t.FontSize(10.5f).FontFamily("Helvetica").FontColor(Ink).LineHeight(1.25f));

            page.Content().Column(col =>
            {
                col.Item().Column(c => Letterhead(c, issuer,
                    issuer.RegistrationNumber == null ? null : $"Registered charity number {issuer.RegistrationNumber}"));
                col.Item().PaddingVertical(12).LineHorizontal(1.5f).LineColor(Accent);

                col.Item().Text(Title).FontSize(16).SemiBold();
                col.Item().PaddingTop(10).Background(Colors.Grey.Lighten4).Padding(10).Column(c =>
                {
                    c.Item().Text(Boost).FontSize(12).SemiBold().FontColor(Accent);
                    c.Item().PaddingTop(4).Text(Explain);
                });

                col.Item().PaddingTop(14).Text(TickPrompt).SemiBold();
                col.Item().PaddingTop(8).Row(row =>
                {
                    row.ConstantItem(22).AlignLeft().AlignTop().Width(14).Height(14).Border(1.2f).BorderColor(Ink);
                    row.RelativeItem().Text(string.Format(WantFormat,
                        donation is { } amount ? Money(issuer, amount) : "£______", issuer.Name));
                });
                col.Item().PaddingTop(8).PaddingLeft(22).Text(Taxpayer);

                col.Item().PaddingTop(18).Text("My details").FontSize(12).SemiBold();
                col.Item().PaddingTop(6).Row(row =>
                {
                    row.ConstantItem(90).Element(c => Box(c, "Title", title));
                    row.ConstantItem(10);
                    row.RelativeItem().Element(c => Box(c, "First name or initial(s)", first));
                    row.ConstantItem(10);
                    row.RelativeItem().Element(c => Box(c, "Surname", surname));
                });
                col.Item().PaddingTop(8).Element(c => Box(c, "Full home address",
                    string.Join(", ", new[] { donor.Address.Street, donor.Address.City }.Where(s => !string.IsNullOrWhiteSpace(s)))));
                col.Item().PaddingTop(8).Row(row =>
                {
                    row.RelativeItem().Element(c => Box(c, "Postcode", donor.Address.ZipCode));
                    row.ConstantItem(10);
                    row.RelativeItem().Element(c => Box(c, "Date", string.Empty));
                });

                col.Item().PaddingTop(18).Text(NotifyIntro).SemiBold();
                foreach (var line in new[] { Cancel, ChangeDetails, NoLongerPay })
                    col.Item().PaddingTop(3).Row(row =>
                    {
                        row.ConstantItem(14).Text("•");
                        row.RelativeItem().Text(line);
                    });

                col.Item().PaddingTop(12).Text(HigherRate).FontColor(Muted);

                col.Item().PaddingTop(18).LineHorizontal(0.75f).LineColor(Rule);
                col.Item().PaddingTop(8).Text(t =>
                {
                    t.Span("Please return this form to ").FontColor(Muted);
                    t.Span($"{issuer.Name}, {string.Join(", ", issuer.AddressLines)}").FontColor(Muted);
                    if (!string.IsNullOrWhiteSpace(issuer.Email))
                        t.Span($", or email it to {issuer.Email}").FontColor(Muted);
                    t.Span(".").FontColor(Muted);
                });
            });
        })).GeneratePdf(ms);

        return ms.ToArray();
    }

    private static void Box(IContainer container, string label, string value) =>
        container.Column(c =>
        {
            c.Item().Text(label).FontSize(8.5f).FontColor(Muted);
            c.Item().PaddingTop(2).Border(0.75f).BorderColor(Rule).MinHeight(24).PaddingHorizontal(6).AlignMiddle().Text(value);
        });
}
