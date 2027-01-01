using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Nonprofit;
using ArgoBooks.Services;
using ArgoBooks.ViewModels;
using ArgoBooks.Views;

namespace ArgoBooks.NonprofitScreens;

/// <summary>The nonprofit pack's screens and printed documents, drawn by the app's own pages, windows and renderers on Friday 15 January 2027. Its public steps are shared with each country's screens.</summary>
internal static class PackScreens
{
    private static readonly DateTime Today = new(2027, 1, 15);
    private static readonly DateTime YearStart = new(2026, 1, 1);
    private static readonly DateTime YearEnd = new(2026, 12, 31);

    public static void Register(ScreenList list)
    {
        list.Add("01-funds-page", "Funds page for 2026, with each fund's opening balance, money in and out, and balance at the end of the year",
            context => ShowFundsAsync(context));
        list.Add("02-fund-warehouse-freezer", "Fund window: the Warehouse freezer fund, with its $40,000 goal", context => OpenFundAsync(context, "FND-004"));
        list.Add("02b-fund-harvest-endowment", "Fund window: the Harvest endowment, whose income goes to the general fund", context => OpenFundAsync(context, "FND-005"));
        list.Add("03-grants-page", "Grants page, with each grant's amount, spending, what's left and its next report", context => ShowPageAsync(context, PageNames.Grants));
        list.Add("04-grant-details", "Grant window: the Children's Snack Program grant's details", context => OpenGrantAsync(context, GrantModalViewModel.DetailsTab));
        list.Add("05-grant-budget-against-actual", "Grant window: budget against actual for October to December, with supplies over budget",
            context => OpenGrantAsync(context, GrantModalViewModel.BudgetTab));
        list.Add("05b-grant-notes-for-funder", "Grant window: the note to the funder on why supplies are over budget, printed on the report", OpenGrantNotesAsync);
        list.Add("06-grant-payments-and-reports", "Grant window: the grant's three payments and its reports to the funder",
            context => OpenGrantAsync(context, GrantModalViewModel.PaymentsTab));
        list.Add("07-expense-with-fund-and-grant", "Expense window: a snack food purchase tagged to the snack program fund and its grant", OpenSnackPurchaseAsync);
        list.Add("08-gala-tickets-with-receipt-details", "Revenue window: two gala tickets, with the dinner as the advantage and $180 eligible", OpenGalaTicketsAsync);
        list.Add("09-reports-statement-chosen", "Reports page with the Statement of Operations chosen, for last year", context => ShowStatementAsync(context, Sample.FoodBank, 1));
        list.Add("09b-statement-preview", "The statement for 2026 by fund, in the report preview", context => ShowStatementAsync(context, Sample.FoodBank, 3));
        list.Add("10-donation-receipts-page", "Donation receipts page for 2026: issued, ready and waiting", context => ShowPageAsync(context, PageNames.DonationReceipts));
        list.Add("11-issue-receipts", "Issue 2026 receipts window, with the donors left out and why", context => OpenIssueAsync(context));
        list.Add("12-nonprofit-setup-organization", "Nonprofit setup: the charity as the CRA has it on file", context => OpenSetupAsync(context, NonprofitSetupModalViewModel.OrganizationTab));
        list.Add("12b-nonprofit-setup-receipts", "Nonprofit setup: receipt numbers, the signature and the email", context => OpenSetupAsync(context, NonprofitSetupModalViewModel.ReceiptsTab));
        list.Add("13-nonprofit-setup-expense-functions", "Nonprofit setup: how each expense category splits between programs, management and fundraising",
            context => OpenSetupAsync(context, NonprofitSetupModalViewModel.FunctionsTab));
        list.Add("14-us-donor-acknowledgments-page", "US: Donor acknowledgments page for 2026, with who needs a letter",
            context => ShowPageAsync(context, PageNames.DonationReceipts, Sample.League));
        list.Add("14b-us-send-acknowledgments", "US: Send 2026 acknowledgments window", context => OpenIssueAsync(context, Sample.League));
        list.Add("15-us-statement-of-activities", "US: the Statement of Activities for 2026, in the report preview", context => ShowStatementAsync(context, Sample.League, 3));

        list.AddDocument("16-receipt-annual", "Annual official donation receipt listing a donor's 2026 gifts", SaveAnnualReceiptAsync);
        list.AddDocument("17-receipt-gala-tickets", "Official donation receipt for two gala tickets, with the dinner as the advantage", SaveGalaReceiptAsync);
        list.AddDocument("18-receipt-refrigerator", "Official donation receipt for a donated refrigerator, a gift of property", SaveRefrigeratorReceiptAsync);
        list.AddDocument("19-statement-of-operations", "Statement of Operations and Changes in Fund Balances for 2026, as the report prints", d => SaveStatementAsync(d, Sample.FoodBank));
        list.AddDocument("20-grant-interim-report", "Interim financial report to the Prairie Lights Foundation for October to December", SaveGrantReportAsync);
        list.AddDocument("21-us-acknowledgment-annual", "US: year-end acknowledgment letter listing a donor's 2026 gifts", d => SaveUsLetterAsync(d, () => SampleLeague.AnnualDonor));
        list.AddDocument("22-us-acknowledgment-banquet-table", "US: acknowledgment with the disclosure for a banquet table that included dinners",
            d => SaveUsLetterAsync(d, () => SampleLeague.TableSponsor));
        list.AddDocument("23-us-statement-of-activities", "US: Statement of Activities for 2026, as the report prints", d => SaveStatementAsync(d, Sample.League));
        list.AddDocument("24-uk-gift-aid-declaration", "UK: Gift Aid declaration for a donor to sign, filled in with their details", SaveGiftAidAsync);
    }

    private static NonprofitHubViewModel Hub(ScreenContext context) => context.Shell.NonprofitHub;

    private static CompanyData Data => App.CompanyManager!.CompanyData!;

    public static async Task ShowPageAsync(ScreenContext context, string page, Sample? sample = null)
    {
        context.UseSample(sample ?? Sample.FoodBank);
        context.ShowAppPage(page);
        await context.WaitAsync(500);
    }

    private static async Task ShowFundsAsync(ScreenContext context)
    {
        await ShowPageAsync(context, PageNames.Funds);
        context.All<FundsPage>().Last().DataContext.As<FundsPageViewModel>().SelectedYear = 2026;
        await context.WaitAsync(300);
    }

    private static async Task OpenFundAsync(ScreenContext context, string fundId)
    {
        await ShowFundsAsync(context);
        Hub(context).Fund.OpenEdit(NonprofitHubViewModel.BooksOf(Data).Funds.Single(f => f.Id == fundId), 2026);
    }

    private static async Task OpenGrantAsync(ScreenContext context, int tab)
    {
        await ShowPageAsync(context, PageNames.Grants);
        Hub(context).Grant.OpenEdit(NonprofitHubViewModel.BooksOf(Data).Grants.Single(g => g.Id == "GRT-002"), tab);
        await context.WaitAsync(300);
        // The grant window is reused from screen to screen, so it would otherwise open where the last one was scrolled.
        context.ScrollToTop(context.All<ArgoBooks.Modals.GrantModal>().Single());
    }

    private static async Task OpenGrantNotesAsync(ScreenContext context)
    {
        await OpenGrantAsync(context, GrantModalViewModel.BudgetTab);
        await context.WaitAsync(500);
        context.ScrollToEnd(context.All<ArgoBooks.Modals.GrantModal>().Single());
    }

    private static async Task OpenSnackPurchaseAsync(ScreenContext context)
    {
        await ShowPageAsync(context, "Expenses");
        var window = context.Shell.ExpenseModalsViewModel;
        await OpenTwiceAsync(context, () => window.OpenEditModal(new ExpenseDisplayItem { Id = SampleFoodBank.SnackPurchase.Id }),
            () => window.IsAddEditModalOpen = false);
    }

    private static async Task OpenGalaTicketsAsync(ScreenContext context)
    {
        await ShowPageAsync(context, "Revenue");
        var window = context.Shell.RevenueModalsViewModel;
        await OpenTwiceAsync(context, () => window.OpenEditModal(new RevenueDisplayItem { Id = SampleFoodBank.GalaTickets.Id }),
            () => window.IsAddEditModalOpen = false);
        context.ScrollTo("FUND AND GRANT");
    }

    /// <summary>Opens a transaction window, closes it and opens it again, since the supplier or customer box draws empty the first time the window opens in a headless run.</summary>
    private static async Task OpenTwiceAsync(ScreenContext context, Action open, Action close)
    {
        open();
        await context.WaitAsync(800);
        close();
        await context.WaitAsync(300);
        open();
        await context.WaitAsync(800);
    }

    /// <summary>Opens the statement from the Reports page as the Funds page's button does, on a fresh Reports page so no earlier report is still open.</summary>
    public static async Task ShowStatementAsync(ScreenContext context, Sample sample, int step)
    {
        context.UseSample(sample);
        context.ForgetReportsPage();
        context.ShowAppPage("Reports", new ReportTemplateRequest(ReportTemplateFactory.TemplateNames.StatementOfActivities));
        await context.WaitAsync(600);
        var reports = context.All<ReportsPage>().Last().DataContext.As<ReportsPageViewModel>();
        for (var at = 1; at < step; at++)
        {
            reports.GoToNextStepCommand.Execute(null);
            await context.WaitAsync(900);
        }
    }

    public static async Task OpenIssueAsync(ScreenContext context, Sample? sample = null)
    {
        await ShowPageAsync(context, PageNames.DonationReceipts, sample);
        Hub(context).IssueReceipts.Open(2026);
    }

    public static async Task OpenSetupAsync(ScreenContext context, int tab, Sample? sample = null)
    {
        await ShowPageAsync(context, PageNames.DonationReceipts, sample);
        Hub(context).Setup.Open(tab);
    }

    /// <summary>Prints the 2026 receipt or letter for the first row that <paramref name="pick"/> chooses, after <paramref name="change"/> adjusts the sample, such as its receipt language.</summary>
    public static Task SaveReceiptAsync(DocumentContext document, Sample sample, Func<ReceiptRow, bool> pick, Action<CompanyData>? change = null)
    {
        var data = sample.Build();
        change?.Invoke(data);
        var row = DonationReceipts.For(data, 2026, LanguageServiceTranslationProvider.Instance).First(pick);
        return document.SavePdfAsync(NonprofitDocuments.Receipt(data, row, 2026, sample.SignaturePng(), LanguageServiceTranslationProvider.Instance));
    }

    /// <summary>Issues every 2026 receipt that is ready, numbered on from the setup's next number on 15 January, as the Issue receipts window would.</summary>
    public static List<(DonationReceipt Receipt, ReceiptRow Row)> IssueAll(CompanyData data)
    {
        var setup = data.Settings.Company.Nonprofit!;
        var issued = new List<(DonationReceipt, ReceiptRow)>();
        foreach (var row in DonationReceipts.For(data, 2026).Where(r => r.State == ReceiptState.Ready))
        {
            var receipt = NonprofitDocuments.Draft(row, NonprofitDocuments.NumberFor(setup, setup.NextReceiptNumber++), Today);
            receipt.SentOn = Today;
            data.Nonprofit!.Receipts.Add(receipt);
            issued.Add((receipt, row));
        }
        return issued;
    }

    private static Task SaveCraReceiptAsync(DocumentContext document, CompanyData data, DonationReceipt receipt, ReceiptRow row) =>
        document.SavePdfAsync(NonprofitDocuments.Receipt(data, row with { Receipt = receipt }, 2026, Sample.FoodBank.SignaturePng(),
            LanguageServiceTranslationProvider.Instance));

    private static Task SaveAnnualReceiptAsync(DocumentContext document)
    {
        var data = Sample.FoodBank.Build();
        var (receipt, row) = IssueAll(data).First(r => r.Row.Donor.Id == SampleFoodBank.AnnualDonor.Id && r.Receipt.Kind == DonationReceiptKind.Annual);
        return SaveCraReceiptAsync(document, data, receipt, row);
    }

    private static Task SaveRefrigeratorReceiptAsync(DocumentContext document)
    {
        var data = Sample.FoodBank.Build();
        var (receipt, row) = IssueAll(data).First(r => r.Receipt.Kind == DonationReceiptKind.NonCash);
        return SaveCraReceiptAsync(document, data, receipt, row);
    }

    private static Task SaveGalaReceiptAsync(DocumentContext document)
    {
        var data = Sample.FoodBank.Build();
        var row = DonationReceipts.For(data, 2026).First(r => r.Receipt?.RevenueIds.Contains(SampleFoodBank.GalaTickets.Id) == true);
        return SaveCraReceiptAsync(document, data, row.Receipt!, row);
    }

    private static Task SaveGrantReportAsync(DocumentContext document)
    {
        var data = Sample.FoodBank.Build();
        var grant = data.Nonprofit!.Grants.Single(g => g.Id == "GRT-002");
        var report = grant.Reports.First(r => r.SentOn == null);
        var issuer = ReceiptIssuer.From(data.Settings, Sample.FoodBank.SignaturePng());
        return document.SavePdfAsync(GrantReportPdf.Render(issuer, new NonprofitLedger(data), grant, report, Today));
    }

    private static Task SaveUsLetterAsync(DocumentContext document, Func<Customer> donor) =>
        SaveReceiptAsync(document, Sample.League, r => r.Donor.Id == donor().Id);

    /// <summary>Prints the statement through the report renderer, the way Export to PDF on the Reports page does.</summary>
    public static async Task SaveStatementAsync(DocumentContext document, Sample sample)
    {
        var data = sample.Build();
        var config = ReportTemplateFactory.CreateFromTemplate(ReportTemplateFactory.TemplateNames.StatementOfActivities);
        config.Title = NonprofitCountries.For(data).Statement(LanguageServiceTranslationProvider.Instance).ShortTitle;
        config.Filters.DatePresetName = DatePresetNames.Custom;
        config.Filters.StartDate = YearStart;
        config.Filters.EndDate = YearEnd;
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

    private static Task SaveGiftAidAsync(DocumentContext document)
    {
        var issuer = new ReceiptIssuer("Hollins Lane Community Garden", ["Hollins Lane", "Sheffield S6 5GH"], "1184307", null, "Sheffield", null, null, null,
            "GBP", "hello@hollinslanegarden.org.uk", "0114 496 0321");
        var donor = new Customer
        {
            Id = "CUS-001", Name = "Mrs Margaret A. Thornley", Email = "m.thornley@sheffieldmail.co.uk",
            Address = new Core.Models.Common.Address { Street = "27 Vicarage Road", City = "Sheffield", ZipCode = "S9 3RG", Country = "United Kingdom" }
        };
        return document.SavePdfAsync(GiftAidDeclarationPdf.Render(issuer, donor, null));
    }

    private static T As<T>(this object? value) where T : class =>
        value as T ?? throw new InvalidOperationException($"Expected a {typeof(T).Name} here.");
}
