using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Nonprofit;
using ArgoBooks.Core.Services.Nonprofit.CountryRules;
using ArgoBooks.Services;
using ArgoBooks.ViewModels;

namespace ArgoBooks.NonprofitScreens;

/// <summary>Australia: tax deductible receipts, a gala contribution, the AIS figures and the income and expenditure statement, for Saltbush Community Pantry in Newcastle.</summary>
internal static class AustraliaScreens
{
    private static Sample Saltbush => SampleNewcastle.Organization;

    public static void Register(ScreenList list)
    {
        list.Add("30-au-donation-receipts-page", "Australia: Donation receipts page for 2026, with 2025-26 receipts issued, 2026-27 gifts ready and the AIS due",
            context => PackScreens.ShowPageAsync(context, PageNames.DonationReceipts, Saltbush));
        list.Add("30b-au-issue-receipts", "Australia: Issue receipts window, one receipt per donor for each income year",
            context => PackScreens.OpenIssueAsync(context, Saltbush));
        list.Add("31-au-setup-organization", "Australia: nonprofit setup, with the ABN and the day DGR status started",
            context => PackScreens.OpenSetupAsync(context, NonprofitSetupModalViewModel.OrganizationTab, Saltbush));
        list.Add("31b-au-gala-ticket-contribution", "Australia: revenue window for two $250 gala tickets, with the dinner's market value and $410 deductible",
            context => OpenRevenueAsync(context, Saltbush, () => SampleNewcastle.GalaTickets.Id));
        list.Add("31c-au-early-ticket-refused", "Australia: revenue window for a $160 early ticket whose $45 dinner is over 20%, so nothing is deductible",
            context => OpenRevenueAsync(context, Saltbush,
                () => PackScreens.Data.Revenues.Single(r => r.CustomerId == SampleNewcastle.EarlyTicketDonor.Id).Id));
        list.Add("34-au-income-and-expenditure-statement", "Australia: the Income and Expenditure Statement for the year ended 30 June 2026, in the report preview",
            context => PackScreens.ShowStatementAsync(context, Saltbush, 3));

        list.AddDocument("32-au-receipt-yearly-replacement", "Australia: yearly receipt for twelve monthly gifts in 2025-26, replacing one that came back in the post",
            d => SaveIssuedAsync(d, Saltbush, "2026-0519"));
        list.AddDocument("32b-au-receipt-gala-contribution", "Australia: receipt for a fund-raising event contribution, two gala tickets less the dinners",
            d => SaveIssuedAsync(d, Saltbush, "2026-0355"));
        list.AddDocument("32c-au-receipt-freezer", "Australia: receipt for a freezer given from trading stock, with no value stated",
            d => SaveIssuedAsync(d, Saltbush, "2026-0298"));
        list.AddDocument("32d-au-receipt-no-address", "Australia: receipt for a $1,000 gift from a donor with no address on file",
            d => SaveIssuedAsync(d, Saltbush, "2026-0401"));
        list.AddDocument("33-au-ais-figures", "Australia: the 2026 Annual Information Statement's income, expenses and balance sheet figures in whole dollars",
            d => d.SavePdfAsync(AustralianAisPdf.Render(AustralianAis.For(Saltbush.Build(), 2026))));
        list.AddDocument("34b-au-income-and-expenditure-statement", "Australia: Income and Expenditure Statement for the year ended 30 June 2026, as the report prints",
            d => SaveYearStatementAsync(d, Saltbush, new DateTime(2025, 7, 1), new DateTime(2026, 6, 30)));
    }

    /// <summary>Opens a revenue in its window, scrolled to the gift card.</summary>
    public static async Task OpenRevenueAsync(ScreenContext context, Sample sample, Func<string> revenueId)
    {
        await PackScreens.ShowPageAsync(context, "Revenue", sample);
        context.Shell.RevenueModalsViewModel.OpenEditModal(new RevenueDisplayItem { Id = revenueId() });
        await context.WaitAsync(800);
        context.ScrollTo("FUND AND GRANT");
    }

    /// <summary>Prints a receipt the sample already issued, found by its number.</summary>
    public static Task SaveIssuedAsync(DocumentContext document, Sample sample, string number)
    {
        var data = sample.Build();
        var row = DonationReceipts.For(data, 2026, LanguageServiceTranslationProvider.Instance).First(r => r.Receipt?.Number == number);
        return document.SavePdfAsync(NonprofitDocuments.Receipt(data, row, 2026, sample.SignaturePng(), LanguageServiceTranslationProvider.Instance));
    }

    /// <summary>Prints the statement through the report renderer for a financial year that isn't the calendar year.</summary>
    public static async Task SaveYearStatementAsync(DocumentContext document, Sample sample, DateTime from, DateTime to)
    {
        var data = sample.Build();
        var config = ReportTemplateFactory.CreateFromTemplate(ReportTemplateFactory.TemplateNames.StatementOfActivities);
        config.Title = NonprofitCountries.For(data).Statement(LanguageServiceTranslationProvider.Instance).ShortTitle;
        config.Filters.DatePresetName = DatePresetNames.Custom;
        config.Filters.StartDate = from;
        config.Filters.EndDate = to;
        var path = Path.Combine(Path.GetTempPath(), $"statement-{Guid.NewGuid():N}.pdf");
        try
        {
            var renderer = new ReportRenderer(config, data, 1f, LanguageServiceTranslationProvider.Instance);
            if (!await renderer.ExportToPdfAsync(path))
                throw new InvalidOperationException("The report renderer did not write the statement.");
            await document.SavePdfAsync(await File.ReadAllBytesAsync(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
