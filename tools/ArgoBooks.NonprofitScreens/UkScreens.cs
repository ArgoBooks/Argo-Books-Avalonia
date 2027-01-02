using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Nonprofit;

namespace ArgoBooks.NonprofitScreens;

/// <summary>The UK: the Gift Aid page, recording a declaration, a claim and its schedule, the confirmation letter and the Statement of Financial Activities, for Hollins Lane Community Garden in Sheffield.</summary>
internal static class UkScreens
{
    private static Sample Garden => SampleSheffield.Organization;

    public static void Register(ScreenList list)
    {
        list.Add("82-uk-gift-aid-page", "UK: Gift Aid page, with each donor's declaration, what is ready to claim and what is waiting",
            context => PackScreens.ShowPageAsync(context, PageNames.GiftAid, Garden));
        list.Add("82b-uk-gift-aid-oral-declaration", "UK: recording a declaration a donor gave on the phone", OralDeclarationAsync);
        list.Add("82c-uk-gift-aid-claim", "UK: a Gift Aid claim for the gifts since October, with the donors left out and why", ClaimAsync);
        list.Add("83-uk-statement-of-financial-activities", "UK: the Statement of Financial Activities for 2026, in the report preview",
            context => PackScreens.ShowStatementAsync(context, Garden, 3));

        list.AddDocument("84-uk-gift-aid-confirmation", "UK: the written confirmation of an oral Gift Aid declaration", SaveConfirmationAsync);
        list.AddDocument("85-uk-statement-of-financial-activities", "UK: Statement of Financial Activities for 2026, as the report prints",
            d => PackScreens.SaveStatementAsync(d, Garden));
    }

    private static async Task OralDeclarationAsync(ScreenContext context)
    {
        await PackScreens.ShowPageAsync(context, PageNames.GiftAid, Garden);
        var donor = GiftAid.Donors(PackScreens.Data, PackScreens.Today).First(r => r.Declaration == null).Donor;
        var window = PackScreens.Hub(context).Declaration;
        window.Open(donor.Id);
        window.WayIndex = 1;
        await context.WaitAsync(300);
    }

    private static async Task ClaimAsync(ScreenContext context)
    {
        await PackScreens.ShowPageAsync(context, PageNames.GiftAid, Garden);
        PackScreens.Hub(context).Claim.Open();
        await context.WaitAsync(300);
    }

    private static Task SaveConfirmationAsync(DocumentContext document)
    {
        var data = Garden.Build();
        var donor = SampleSheffield.OralDonor;
        var declaration = data.Nonprofit!.GiftAidDeclarations.Single(d => d.DonorId == donor.Id);
        var issuer = ReceiptIssuer.From(data.Settings, Garden.SignaturePng());
        return document.SavePdfAsync(GiftAidConfirmationPdf.Render(issuer, donor, declaration, null, PackScreens.Today));
    }
}
