using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Models.Transactions;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using static ArgoBooks.Core.Services.Nonprofit.NonprofitPdf;

namespace ArgoBooks.Core.Services.Nonprofit;

/// <summary>The written record HMRC requires after an oral Gift Aid declaration: what the donor declared, the tax it depends on, and their right to cancel within 30 days.</summary>
public static class GiftAidConfirmationPdf
{
    public const string Title = "Confirmation of your Gift Aid declaration";
    public const string TaxStatement = "You must pay an amount of Income Tax and/or Capital Gains Tax at least equal to the tax that all the charities and Community Amateur Sports Clubs you donate to will reclaim on your gifts for that tax year. If you pay less Income Tax and/or Capital Gains Tax than the amount of Gift Aid claimed on all your donations in that tax year, it is your responsibility to pay any difference.";
    public const string CancelWithin = "You can cancel this declaration within 30 days of the date this record was sent to you. If you do, it will be as if you had never made it, and we will not claim Gift Aid on any donation it covers.";
    public const string CancelLater = "You can also cancel it at any time after that. A later cancellation applies to the donations you make from the day you tell us.";

    public static string FileName(string donorName) => $"Gift-Aid-confirmation-{string.Concat(donorName.Where(char.IsLetterOrDigit))}.pdf";

    /// <summary>The letter confirming an oral declaration; <paramref name="gift"/> is the day and amount of the one gift a declaration for one gift covers.</summary>
    public static byte[] Render(ReceiptIssuer issuer, Customer donor, GiftAidDeclaration declaration, (DateTime Date, decimal Amount)? gift, DateTime sentOn)
    {
        ArgumentNullException.ThrowIfNull(issuer);
        ArgumentNullException.ThrowIfNull(donor);
        ArgumentNullException.ThrowIfNull(declaration);

        QuestPdfSetup.Apply();
        using var ms = new MemoryStream();
        var (title, _, surname) = GiftAidDeclarationPdf.SplitName(donor.Name);
        var greeting = title.Length > 0 && surname.Length > 0 ? $"Dear {title} {surname}," : $"Dear {donor.Name},";
        var covered = declaration.CoversAll || gift is not { } one
            ? $"Every donation you make to {issuer.Name} from {DayMonthYear(declaration.MadeOn)}, and any you made in the 4 years before that date"
            : $"Your donation of {Money(issuer, one.Amount)} on {DayMonthYear(one.Date)}";
        var address = string.Join(", ", DonorAddress(donor.Address));

        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(40);
            page.DefaultTextStyle(t => t.FontSize(10f).FontFamily("Helvetica").FontColor(Ink).LineHeight(1.22f));

            page.Content().Column(col =>
            {
                col.Item().Column(c => Letterhead(c, issuer,
                    issuer.RegistrationNumber == null ? null : $"Registered charity number {issuer.RegistrationNumber}"));
                col.Item().PaddingVertical(12).LineHorizontal(1.5f).LineColor(Accent);

                col.Item().Row(row =>
                {
                    row.RelativeItem().Column(c =>
                    {
                        c.Item().Text(donor.Name).SemiBold();
                        foreach (var line in DonorAddress(donor.Address))
                            c.Item().Text(line);
                    });
                    row.ConstantItem(160).AlignRight().Text(DayMonthYear(sentOn));
                });

                col.Item().PaddingTop(16).Text(Title).FontSize(15).SemiBold();
                col.Item().PaddingTop(10).Text(greeting);
                col.Item().PaddingTop(6).Text(
                    $"Thank you for telling us on {DayMonthYear(declaration.MadeOn)} that you want {issuer.Name} to claim Gift Aid on your donations. " +
                    "This letter is the written record of the declaration you gave us. Please check the details below and tell us if anything is wrong.");

                col.Item().PaddingTop(12).Background(Colors.Grey.Lighten4).Padding(12).Column(c =>
                {
                    Field(c, "Your name", donor.Name, 150);
                    Field(c, "Your home address", address, 150);
                    Field(c, "Donations covered", covered, 150);
                    Field(c, "Declaration made on", DayMonthYear(declaration.MadeOn), 150);
                    Field(c, "This record sent on", DayMonthYear(sentOn), 150);
                });

                col.Item().PaddingTop(12).Text("You told us you want Gift Aid to apply to these donations, and that you are a UK taxpayer.");
                col.Item().PaddingTop(8).Text(TaxStatement);

                col.Item().PaddingTop(14).Text("Your right to cancel").FontSize(12).SemiBold();
                col.Item().PaddingTop(4).Text(CancelWithin);
                col.Item().PaddingTop(4).Text(CancelLater);

                col.Item().PaddingTop(14).Text(GiftAidDeclarationPdf.NotifyIntro).SemiBold();
                foreach (var line in new[] { GiftAidDeclarationPdf.Cancel, GiftAidDeclarationPdf.ChangeDetails, GiftAidDeclarationPdf.NoLongerPay })
                    col.Item().PaddingTop(3).Row(row =>
                    {
                        row.ConstantItem(14).Text("•");
                        row.RelativeItem().Text(line);
                    });
                col.Item().PaddingTop(10).Text(GiftAidDeclarationPdf.HigherRate).FontColor(Muted);

                col.Item().PaddingTop(12).Text(t =>
                {
                    t.Span($"To cancel or change anything, write to {issuer.Name}, {string.Join(", ", issuer.AddressLines)}");
                    if (!string.IsNullOrWhiteSpace(issuer.Email))
                        t.Span($", or email {issuer.Email}");
                    if (!string.IsNullOrWhiteSpace(issuer.Phone))
                        t.Span($", or call {issuer.Phone}");
                    t.Span(".");
                });

                if (!string.IsNullOrWhiteSpace(issuer.SignatoryName))
                    col.Item().PaddingTop(16).ShowEntire().Column(c => Signature(c, issuer, issuer.Name));
            });
        })).GeneratePdf(ms);

        return ms.ToArray();
    }
}
