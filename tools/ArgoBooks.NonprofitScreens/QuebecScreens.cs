using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Nonprofit;
using ArgoBooks.ViewModels;

namespace ArgoBooks.NonprofitScreens;

/// <summary>Quebec: receipts in French, in both languages, and the setup's receipt language, for Les Ateliers de musique Villeray in Montréal.</summary>
internal static class QuebecScreens
{
    private static Sample Villeray => SampleMontreal.Organization;

    public static void Register(ScreenList list)
    {
        list.Add("25-quebec-setup-receipt-language", "Quebec: nonprofit setup, with receipts printed in French and the email in French to match", ShowLanguageAsync);
        list.Add("26-quebec-donation-receipts-page", "Quebec: Donation receipts page for 2026, with a piano and gala tickets receipted and two annual receipts ready",
            context => PackScreens.ShowPageAsync(context, PageNames.DonationReceipts, Villeray));
        list.Add("26b-quebec-issue-receipts", "Quebec: Issue 2026 receipts window, printing in French with the French email",
            context => PackScreens.OpenIssueAsync(context, Villeray));

        list.AddDocument("27-quebec-receipt-annual", "Quebec: annual official receipt in French for a year of monthly gifts and a holiday gift",
            d => SaveAsync(d, () => SampleMontreal.AnnualDonor));
        list.AddDocument("27b-quebec-receipt-gala-ticket", "Quebec: official receipt in French for two benefit dinner tickets, with the dinner as the advantage",
            d => SaveAsync(d, () => SampleMontreal.GalaDonor));
        list.AddDocument("27c-quebec-receipt-piano", "Quebec: official receipt in French for a donated piano, with its appraiser",
            d => SaveAsync(d, () => SampleMontreal.PianoDonor));
        list.AddDocument("27d-quebec-receipt-bilingual", "Quebec: annual official receipt in both languages, French first",
            d => SaveAsync(d, () => SampleMontreal.WestmountDonor, ReceiptLanguage.FrenchAndEnglish));
    }

    private static async Task ShowLanguageAsync(ScreenContext context)
    {
        await PackScreens.OpenSetupAsync(context, NonprofitSetupModalViewModel.ReceiptsTab, Villeray);
        await context.WaitAsync(500);
        context.ScrollToEnd(context.All<ArgoBooks.Modals.NonprofitSetupModal>().Single());
    }

    /// <summary>Prints a donor's receipt after the ready ones are issued, as they would be on 15 January.</summary>
    private static Task SaveAsync(DocumentContext document, Func<Customer> donor, string? language = null) =>
        PackScreens.SaveReceiptAsync(document, Villeray, r => r.Donor.Id == donor().Id, data =>
        {
            data.Settings.Company.Nonprofit!.ReceiptLanguage = language;
            PackScreens.IssueAll(data);
        });
}
