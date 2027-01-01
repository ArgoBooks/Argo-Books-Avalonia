using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Franchise;
using ArgoBooks.Modals;
using ArgoBooks.Services;
using ArgoBooks.ViewModels;
using ArgoBooks.Views;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace ArgoBooks.FranchiseScreens;

/// <summary>The franchise pack's screens and printed documents, drawn by the app's own pages, windows and renderers.</summary>
internal static class PackScreens
{
    private static readonly DateTime HeadOfficeDay = new(2027, 2, 12);
    private static readonly DateTime LocationDay = new(2027, 2, 3);
    private static readonly DateTime HandOutDay = SampleTemplate.HandedOut;
    private static readonly DateTime StartDay = SampleKensington.Started;

    public static void Register(ScreenList list)
    {
        list.Add("01-royalty-roll-up", "Head office: January's royalty roll-up, with every location's sales, fees and payment, and who has not reported",
            context => ShowRollUpAsync(context, RoyaltyRollUpPageViewModel.RoyaltiesTab));
        list.Add("01b-royalty-roll-up-last-rows", "Head office: the roll-up scrolled to its last locations and the totals",
            async context =>
            {
                await ShowRollUpAsync(context, RoyaltyRollUpPageViewModel.RoyaltiesTab);
                context.ScrollToEnd(context.All<RoyaltyRollUpPage>().Last());
            });
        list.Add("02-compare-locations", "Head office: January's locations compared by net sales and by each cost as a share of sales",
            context => ShowRollUpAsync(context, RoyaltyRollUpPageViewModel.CompareTab));
        list.Add("03-location-report", "Head office: Kensington's January report as it arrived, checked against the agreement", OpenReportAsync);
        list.Add("03b-location-report-profit-and-loss", "Head office: the bottom of Kensington's report, with its profit and loss by the template's lines",
            async context =>
            {
                await OpenReportAsync(context);
                context.ScrollToEnd(context.All<LocationReportModal>().Single());
            });
        list.Add("04-franchisees-page", "Head office: every location with its franchisee, agreement, how fees are collected and the template it has",
            context => ShowHeadOfficePageAsync(context, PageNames.Franchisees));
        list.Add("05-location-agreement", "Head office: Queen West's location window, with its older 5% royalty agreement", OpenAgreementAsync);
        list.Add("06-template-chart-of-accounts", "Company template: the chart of accounts every location's books use",
            context => OpenTemplateAsync(context, CompanyTemplateModalViewModel.AccountsTab));
        list.Add("06b-template-chart-of-accounts-end", "Company template: the end of the chart of accounts, with the franchise fee accounts",
            async context =>
            {
                await OpenTemplateAsync(context, CompanyTemplateModalViewModel.AccountsTab);
                context.ScrollTo("Wages");
            });
        list.Add("07-template-menu", "Company template: the menu with head office's suggested prices", context => OpenTemplateAsync(context, CompanyTemplateModalViewModel.MenuTab));
        list.Add("08-template-tax-codes", "Company template: the tax codes, with Alberta's and Ontario's rates",
            context => OpenTemplateAsync(context, CompanyTemplateModalViewModel.TaxCodesTab));
        list.Add("09-template-report-layout", "Company template: the lines of the monthly report every location sends",
            context => OpenTemplateAsync(context, CompanyTemplateModalViewModel.LayoutTab));
        list.Add("10-template-fees-and-gross-sales", "Company template: the fees, what counts as gross sales, and when reports and payments are due",
            context => OpenTemplateAsync(context, CompanyTemplateModalViewModel.FeesTab));
        list.Add("10b-template-reports-and-payment", "Company template: when reports are due and how the fees are paid",
            async context =>
            {
                await OpenTemplateAsync(context, CompanyTemplateModalViewModel.FeesTab);
                context.ScrollToEnd(context.All<CompanyTemplateModal>().Single());
            });
        list.Add("11-hand-out-template", "Head office: handing the template to the Kensington location on 7 December", OpenHandOutAsync);
        list.Add("12-welcome-start-from-template", "Kensington: the welcome screen, with the link to start a company from a franchise template",
            ShowWelcomeAsync);
        list.Add("12b-start-from-template", "Kensington: starting a new company from the template file, what it sets up", context => OpenStartAsync(context, 1));
        list.Add("12c-start-from-template-company", "Kensington: the new company's details, with the province locked by the agreement",
            context => OpenStartAsync(context, 2));
        list.Add("13-revenue-categories-from-template", "Kensington: revenue categories from the template, locked, with its own Clinic orders beneath Catering",
            ShowRevenueCategoriesAsync);
        list.Add("14-royalties-page", "Kensington: the Royalties page on 3 February, with January's statement ready to send",
            context => ShowLocationPageAsync(context, PageNames.Royalties));
        list.Add("15-january-statement", "Kensington: January's statement, with gross sales and the fees worked out from it", OpenStatementAsync);
        list.Add("15b-january-statement-end", "Kensington: the bottom of January's statement, with the payment and the profit and loss",
            async context =>
            {
                await OpenStatementAsync(context);
                context.ScrollToEnd(context.All<RoyaltyStatementModal>().Single());
            });
        list.Add("16-send-to-head-office", "Kensington: sending January's report to head office through Argo", OpenSendAsync);

        list.AddDocument("17-royalty-statement", "Kensington's January royalty statement, as it prints", SaveStatementAsync);
        list.AddDocument("18-royalty-roll-up", "Head office's January roll-up of all fourteen locations, as it prints", SaveRollUpAsync);
    }

    private static FranchiseHubViewModel Hub(ScreenContext context) => context.Shell.FranchiseHub;

    private static CompanyData Data => App.CompanyManager!.CompanyData!;

    private static void HeadOffice(ScreenContext context, DateTime? day = null)
    {
        context.SetToday(day ?? HeadOfficeDay);
        context.UseSample(Sample.HeadOffice);
    }

    private static void Location(ScreenContext context, DateTime? day = null)
    {
        context.SetToday(day ?? LocationDay);
        context.UseSample(Sample.Kensington);
    }

    private static async Task ShowHeadOfficePageAsync(ScreenContext context, string page, DateTime? day = null)
    {
        HeadOffice(context, day);
        context.ShowAppPage(page);
        await context.WaitAsync(500);
    }

    private static async Task ShowLocationPageAsync(ScreenContext context, string page, DateTime? day = null)
    {
        Location(context, day);
        context.ShowAppPage(page);
        await context.WaitAsync(500);
    }

    private static async Task ShowRollUpAsync(ScreenContext context, int tab)
    {
        await ShowHeadOfficePageAsync(context, PageNames.RoyaltyRollUp);
        var page = context.All<RoyaltyRollUpPage>().Last().DataContext.As<RoyaltyRollUpPageViewModel>();
        page.SelectedMonth = page.Months.First(m => m.Month == SampleHeadOffice.January);
        page.SelectedTab = tab;
        await context.WaitAsync(500);
    }

    private static async Task OpenReportAsync(ScreenContext context)
    {
        await ShowRollUpAsync(context, RoyaltyRollUpPageViewModel.RoyaltiesTab);
        Hub(context).Report.Open(Data.Franchise!.ReportFor(112, SampleHeadOffice.January)!);
        await ModalAtTopAsync<LocationReportModal>(context);
    }

    private static async Task OpenAgreementAsync(ScreenContext context)
    {
        await ShowHeadOfficePageAsync(context, PageNames.Franchisees);
        Hub(context).Location.Open(Data.Franchise!.Locations.First(l => l.Number == 101));
        await ModalAtTopAsync<FranchiseLocationModal>(context);
    }

    private static async Task OpenTemplateAsync(ScreenContext context, int tab)
    {
        await ShowHeadOfficePageAsync(context, PageNames.Franchisees);
        Hub(context).Template.Open(tab);
        await ModalAtTopAsync<CompanyTemplateModal>(context);
    }

    private static async Task OpenHandOutAsync(ScreenContext context)
    {
        await ShowHeadOfficePageAsync(context, PageNames.Franchisees, HandOutDay);
        Hub(context).HandOut.Open(Data.Franchise!.Locations.First(l => l.Number == 112));
        await context.WaitAsync(300);
    }

    private static async Task ShowWelcomeAsync(ScreenContext context)
    {
        Location(context, StartDay);
        context.Main.ShowWelcomeScreen = true;
        await context.WaitAsync(900);
        HideSandboxBanner(context);
    }

    private static async Task OpenStartAsync(ScreenContext context, int step)
    {
        await ShowWelcomeAsync(context);
        var handOut = SampleKensington.HandOut();
        var start = context.Main.StartFromTemplate;
        start.Open(handOut, FranchiseFiles.TemplateFileName(handOut.Template, handOut.Location), StartDay);
        start.PostalCode = SampleTemplate.Kensington.PostalCode;
        if (step == 2)
            start.NextCommand.Execute(null);
        await ModalAtTopAsync<StartFromTemplateModal>(context);
    }

    /// <summary>Hides the sandbox strip a debug build shows across the welcome screen, which a release build never shows.</summary>
    private static void HideSandboxBanner(ScreenContext context)
    {
        foreach (var banner in context.All<TextBlock>().Where(t => ScreenContext.TextOf(t).StartsWith("SANDBOX MODE", StringComparison.Ordinal)))
            if (banner.FindAncestorOfType<Border>() is { } strip)
                strip.IsVisible = false;
    }

    private static async Task ShowRevenueCategoriesAsync(ScreenContext context)
    {
        await ShowLocationPageAsync(context, PageNames.RevenueCategories);
        context.All<CategoriesPage>().Last().DataContext.As<CategoriesPageViewModel>().SelectedTabIndex = 1;
        await context.WaitAsync(400);
    }

    private static async Task OpenStatementAsync(ScreenContext context)
    {
        await ShowLocationPageAsync(context, PageNames.Royalties);
        Hub(context).Statement.Open(SampleKensington.January);
        await ModalAtTopAsync<RoyaltyStatementModal>(context);
    }

    private static async Task OpenSendAsync(ScreenContext context)
    {
        await ShowLocationPageAsync(context, PageNames.Royalties);
        var data = Data;
        Hub(context).Send.Open(MonthlyReportBuilder.Build(data, data.Settings.Company.Franchise!, SampleKensington.January));
        Hub(context).Send.Note = SampleKensington.JanuaryNote;
        await context.WaitAsync(300);
    }

    /// <summary>Waits for a window to open and puts it back at its top, since each window is reused from screen to screen and would otherwise open where the last one was scrolled.</summary>
    private static async Task ModalAtTopAsync<T>(ScreenContext context) where T : Control
    {
        await context.WaitAsync(500);
        context.ScrollToTop(context.All<T>().Single());
        await context.WaitAsync(200);
    }

    private static Task SaveStatementAsync(DocumentContext document)
    {
        var data = Sample.Kensington.Build();
        var link = data.Settings.Company.Franchise!;
        var report = MonthlyReportBuilder.Build(data, link, SampleKensington.January);
        var company = data.Settings.Company;
        var franchisee = new StatementFranchisee(company.Name, link.OperatingAs, [company.Address ?? string.Empty, $"{company.City} {company.ProvinceState} {company.PostalCode}"]);
        return document.SavePdfAsync(RoyaltyStatementPdf.Render(link.Template, report, link.Agreement, franchisee, "CAD", LanguageServiceTranslationProvider.Instance));
    }

    private static Task SaveRollUpAsync(DocumentContext document)
    {
        var data = Sample.HeadOffice.Build();
        return document.SavePdfAsync(RollUpPdf.Render(data.Franchise!, SampleHeadOffice.January, HeadOfficeDay, "CAD", LanguageServiceTranslationProvider.Instance));
    }

    private static T As<T>(this object? value) where T : class =>
        value as T ?? throw new InvalidOperationException($"Expected a {typeof(T).Name} here.");
}
