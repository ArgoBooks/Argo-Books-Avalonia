using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Nonprofit.CountryRules;
using ArgoBooks.ViewModels;

namespace ArgoBooks.NonprofitScreens;

/// <summary>New Zealand: donation receipts, the $5 and ticket rules, the annual return figures and the Statement of Financial Performance, for Maitai Valley Food Rescue Trust in Nelson.</summary>
internal static class NewZealandScreens
{
    private static Sample Maitai => SampleNelson.Organization;

    public static void Register(ScreenList list)
    {
        list.Add("35-nz-donation-receipts-page", "New Zealand: Donation receipts page for 2026, with yearly receipts issued in April and a payment waiting for its donor's name",
            context => PackScreens.ShowPageAsync(context, PageNames.DonationReceipts, Maitai));
        list.Add("35b-nz-issue-receipts", "New Zealand: Issue receipts window, one receipt per donor for each tax year",
            context => PackScreens.OpenIssueAsync(context, Maitai));
        list.Add("36-nz-setup-organization", "New Zealand: nonprofit setup, with the Charities Services number, the IRD number and donee status",
            context => PackScreens.OpenSetupAsync(context, NonprofitSetupModalViewModel.OrganizationTab, Maitai));
        list.Add("36b-nz-dinner-ticket-and-donation", "New Zealand: revenue window for a $120 dinner ticket and an $80 donation paid together",
            context => AustraliaScreens.OpenRevenueAsync(context, Maitai, () => SampleNelson.DinnerPayment.Id));
        list.Add("39-nz-statement-of-financial-performance", "New Zealand: the Statement of Financial Performance for the year ended 31 March 2026, in the report preview",
            context => PackScreens.ShowStatementAsync(context, Maitai, 3));

        list.AddDocument("37-nz-receipt-yearly", "New Zealand: donation receipt for twelve monthly donations in the year ended 31 March 2026",
            d => AustraliaScreens.SaveIssuedAsync(d, Maitai, "2026-0187"));
        list.AddDocument("37b-nz-receipt-instalments", "New Zealand: donation receipt for 52 weekly $2 donations under an instalment arrangement",
            d => AustraliaScreens.SaveIssuedAsync(d, Maitai, "2026-0188"));
        list.AddDocument("37c-nz-receipt-dinner-donation", "New Zealand: donation receipt for $80, with the $120 dinner ticket shown apart as not a donation",
            d => AustraliaScreens.SaveIssuedAsync(d, Maitai, "2026-0064"));
        list.AddDocument("37d-nz-acknowledgment-apples", "New Zealand: acknowledgment of a gift of 400 kg of apples, with no amount",
            d => AustraliaScreens.SaveIssuedAsync(d, Maitai, "2026-0171"));
        list.AddDocument("38-nz-annual-return-figures", "New Zealand: the Tier 4 Statement of Cash Received and Cash Paid, and the Form 4B figures in whole dollars",
            d => d.SavePdfAsync(NewZealandAnnualReturnPdf.Render(NewZealandAnnualReturn.For(Maitai.Build(), 2026))));
        list.AddDocument("39b-nz-statement-of-financial-performance", "New Zealand: Statement of Financial Performance for the year ended 31 March 2026, as the report prints",
            d => AustraliaScreens.SaveYearStatementAsync(d, Maitai, new DateTime(2025, 4, 1), new DateTime(2026, 3, 31)));
    }
}
