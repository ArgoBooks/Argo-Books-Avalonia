using System.Globalization;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Nonprofit;
using ArgoBooks.Localization;
using ArgoBooks.ViewModels;
using ArgoBooks.Views;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.NonprofitScreens;

/// <summary>What the pack does with the books: moving money between funds, editing a grant, issuing and replacing receipts, the upgrade prompt and the US functional expenses.</summary>
internal static class PackActionScreens
{
    private const string GoodFoodBox = "FND-003";

    public static void Register(ScreenList list)
    {
        list.Add("75-funds-move-money", "Move money window: what is left in the Good Food Box fund going to the general fund once the pilot ended", MoveMoneyAsync);
        list.Add("75b-fund-after-transfer", "Fund window: the Good Food Box fund with the money moved out of it on its own line", FundAfterTransferAsync);
        list.Add("76-grant-budget-editing", "Grant window: editing the snack program grant's budget lines", context => EditGrantAsync(context, GrantModalViewModel.BudgetTab,
            vm => vm.EditBudgetCommand.Execute(null)));
        list.Add("76b-grant-payments-editing", "Grant window: editing the grant's payments, each linked to the revenue it came in as", context => EditGrantAsync(context,
            GrantModalViewModel.PaymentsTab, vm => vm.EditPaymentsCommand.Execute(null)));
        list.Add("76c-grant-reports-editing", "Grant window: editing the reports the funder asks for", ReportsEditingAsync);
        list.Add("77-issue-receipts-emailing", "Issue receipts window while the receipts are being emailed", EmailingAsync);
        list.Add("77b-issue-receipts-done", "Issue receipts window once every receipt is numbered, kept and sent, with the file to print for those going by post", IssuedAsync);
        list.Add("78-cancel-and-replace", "Donation receipts page asking before a receipt is cancelled and a replacement issued", CancelAndReplaceAsync);
        list.Add("79-funds-without-premium", "Funds page on the free plan, with the prompt to upgrade", WithoutPremiumAsync);
        list.Add("80-us-functional-expenses", "US: the Statement of Functional Expenses for 2026, in the report preview",
            context => PackScreens.ShowReportAsync(context, Sample.League, ReportTemplateFactory.TemplateNames.FunctionalExpenses, 3));

        list.AddDocument("81-us-functional-expenses", "US: Statement of Functional Expenses for 2026, as the report prints",
            d => PackScreens.SaveReportAsync(d, Sample.League, ReportTemplateFactory.TemplateNames.FunctionalExpenses));
    }

    private static async Task MoveMoneyAsync(ScreenContext context)
    {
        await PackScreens.ShowFundsAsync(context);
        var window = PackScreens.Hub(context).Transfer;
        window.Open(2026, GoodFoodBox);
        var ledger = new NonprofitLedger(PackScreens.Data);
        var left = ledger.BalanceOn(ledger.Fund(GoodFoodBox)!, new DateTime(2026, 12, 31));
        window.AmountText = left.ToString("N2", CultureInfo.CurrentCulture);
        window.Reason = "The Good Food Box pilot ended in November; the board moved what was left to the general fund.";
        await context.WaitAsync(300);
    }

    private static async Task FundAfterTransferAsync(ScreenContext context)
    {
        context.UseSample(Sample.FoodBank);
        var ledger = new NonprofitLedger(PackScreens.Data);
        var fund = ledger.Fund(GoodFoodBox)!;
        ledger.Books.Transfers.Add(new FundTransfer
        {
            Date = new DateTime(2026, 12, 31), FromFundId = GoodFoodBox, ToFundId = ledger.GeneralFund!.Id,
            Amount = ledger.BalanceOn(fund, new DateTime(2026, 12, 31)), Reason = "Pilot ended"
        });
        context.OnDone(context.ForgetSample);
        await PackScreens.OpenFundAsync(context, GoodFoodBox);
    }

    private static async Task EditGrantAsync(ScreenContext context, int tab, Action<GrantModalViewModel> edit)
    {
        await PackScreens.OpenGrantAsync(context, tab);
        edit(PackScreens.Hub(context).Grant);
        await context.WaitAsync(400);
    }

    private static async Task ReportsEditingAsync(ScreenContext context)
    {
        await EditGrantAsync(context, GrantModalViewModel.PaymentsTab, vm => vm.EditReportsCommand.Execute(null));
        context.ScrollToEnd(context.All<ArgoBooks.Modals.GrantModal>().Single());
    }

    private static async Task EmailingAsync(ScreenContext context)
    {
        await PackScreens.OpenIssueAsync(context);
        // The real batch is too quick to catch part way, so the window is shown in the state it holds while emailing.
        var window = PackScreens.Hub(context).IssueReceipts;
        var byEmail = DonationReceipts.For(PackScreens.Data, 2026).Count(r => r.State == ReceiptState.Ready && !string.IsNullOrWhiteSpace(r.Donor.Email));
        var sent = byEmail * 3 / 8;
        window.ProgressMaximum = byEmail;
        window.ProgressValue = sent;
        window.ProgressText = "Emailing {0} of {1}".TranslateFormat(sent + 1, byEmail);
        window.IsEmailing = true;
        window.IsIssuing = true;
        await context.WaitAsync(300);
    }

    private static async Task IssuedAsync(ScreenContext context)
    {
        await PackScreens.OpenIssueAsync(context);
        context.OnDone(() =>
        {
            context.ForgetSample();
            context.Shell.HeaderViewModel.DismissNotificationToastCommand.Execute(null);
        });
        await ((IAsyncRelayCommand)PackScreens.Hub(context).IssueReceipts.IssueCommand).ExecuteAsync(null);
        await context.WaitAsync(500);
    }

    private static async Task CancelAndReplaceAsync(ScreenContext context)
    {
        await PackScreens.ShowPageAsync(context, PageNames.DonationReceipts);
        var page = context.All<DonationReceiptsPage>().Last().DataContext.As<DonationReceiptsPageViewModel>();
        page.StatusIndex = 2;
        await context.WaitAsync(300);
        var gala = page.Receipts.FirstOrDefault(r => r.CanCancel && r.Row.Gifts.Any(g => g.Id == SampleFoodBank.GalaTickets.Id))
                   ?? page.Receipts.First(r => r.CanCancel);
        context.OnDone(() =>
        {
            App.ConfirmationDialog?.Close();
            page.StatusIndex = 0;
        });
        page.CancelAndReplaceCommand.Execute(gala);
        await context.WaitAsync(500);
    }

    private static async Task WithoutPremiumAsync(ScreenContext context)
    {
        context.Shell.SetPlanStatus(PlanTier.Free);
        context.OnDone(() => context.Shell.SetPlanStatus(PlanTier.Premium));
        await PackScreens.ShowFundsAsync(context);
    }
}
