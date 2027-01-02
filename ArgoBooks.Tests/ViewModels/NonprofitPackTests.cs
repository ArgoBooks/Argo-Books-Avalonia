using System.Reflection;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Nonprofit;
using ArgoBooks.Tests.Services.Nonprofit;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The nonprofit pack stays out of sight until it is released, and its windows save each change as one undo step.</summary>
public class NonprofitPackTests : ModalViewModelTestBase
{
    private static readonly FieldInfo AppShellField =
        typeof(App).GetField("_appShellViewModel", BindingFlags.NonPublic | BindingFlags.Static)!;

    private static int NonprofitReports()
    {
        var templates = Path.Combine(Path.GetTempPath(), "ArgoBooks_NonprofitReports_" + Guid.NewGuid().ToString("N")[..8]);
        var reports = new ReportsPageViewModel(new ReportTemplateStorage(templates));
        try
        {
            return reports.ReportSections.Single(s => s.Title == ReportSectionTitles.Nonprofit).VisibleItems.Count;
        }
        finally
        {
            reports.Cleanup();
            if (Directory.Exists(templates))
                Directory.Delete(templates, recursive: true);
        }
    }

    private static bool CardShows()
    {
        var card = new NonprofitFormViewModel(true, () => 0m, () => null);
        card.Load(null);
        return card.IsShown;
    }

    [Fact]
    public void SwitchedOff_NoPageCardOrReportShows_EvenForAPremiumCharity()
    {
        _ = new NonprofitTestBooks("United Kingdom", "GBP", Company);
        var before = NonprofitRelease.Ready;
        var shell = new AppShellViewModel();
        shell.SidebarViewModel.HasTrialFeatures = true;
        AppShellField.SetValue(null, shell);
        try
        {
            NonprofitRelease.Ready = false;
            shell.ApplyFeatureVisibility(Company.Settings);

            Assert.False(NonprofitPack.IsOn(Company.Settings));
            Assert.False(shell.SidebarViewModel.ShowNonprofit);
            Assert.False(shell.SidebarViewModel.NonprofitItems.Single(i => i.PageName == PageNames.GiftAid).IsVisible);
            Assert.False(CardShows());
            Assert.Equal(0, NonprofitReports());

            NonprofitRelease.Ready = true;
            shell.ApplyFeatureVisibility(Company.Settings);

            Assert.True(shell.SidebarViewModel.ShowNonprofit);
            Assert.True(shell.SidebarViewModel.NonprofitItems.Single(i => i.PageName == PageNames.GiftAid).IsVisible);
            Assert.True(CardShows());
            Assert.Equal(1, NonprofitReports());
        }
        finally
        {
            NonprofitRelease.Ready = before;
            AppShellField.SetValue(null, null);
        }
    }

    [Fact]
    public void MovingMoneyBetweenFunds_ChecksTheBalance_AndIsOneUndoStep()
    {
        var books = new NonprofitTestBooks("Canada", "CAD", Company);
        var grants = books.Category(CategoryType.Revenue, "Grants");
        books.Income(new DateTime(2026, 3, 1), 5_000m, grants, books.Restricted);
        var window = new FundTransferModalViewModel(new NonprofitChanges(() => { }));

        window.Open(2026, books.Restricted.Id);
        window.Date = new DateTimeOffset(new DateTime(2026, 11, 30));
        window.AmountText = "6000";
        window.SaveCommand.Execute(null);

        Assert.NotEmpty(window.AmountError);
        Assert.Empty(books.Books.Transfers);

        window.AmountText = "2000";
        window.SaveCommand.Execute(null);

        var transfer = Assert.Single(books.Books.Transfers);
        Assert.Equal((books.Restricted.Id, books.General.Id, 2_000m), (transfer.FromFundId, transfer.ToFundId, transfer.Amount));
        Assert.Equal(3_000m, new NonprofitLedger(Company).BalanceOn(books.Restricted, new DateTime(2026, 12, 31)));
        Undo();
        Assert.Empty(Company.Nonprofit!.Transfers);
        Redo();
        Assert.Single(Company.Nonprofit!.Transfers);
    }

    [Fact]
    public void Setup_RefusesANumberAlreadyIssued_AndUndoPutsItBack()
    {
        var books = new NonprofitTestBooks("Canada", "CAD", Company);
        books.Setup.RegistrationNumber = "123456789 RR 0001";
        books.Setup.ReceiptPrefix = "2026-";
        books.Setup.NextReceiptNumber = 143;
        books.Books.Receipts.Add(new DonationReceipt { Number = "2026-0142", DonorId = "CUS-001", GiftYear = 2026 });
        var window = new NonprofitSetupModalViewModel(new NonprofitChanges(() => { }));

        window.Open();
        window.NextNumberText = "142";
        window.SaveCommand.Execute(null);

        Assert.True(window.IsOpen);
        Assert.Equal(NonprofitSetupModalViewModel.ReceiptsTab, window.SelectedTab);
        Assert.Contains("2026-0142", window.NextNumberError);

        window.NextNumberText = "150";
        window.SaveCommand.Execute(null);

        Assert.False(window.IsOpen);
        Assert.Equal(150, Company.Settings.Company.Nonprofit!.NextReceiptNumber);
        Undo();
        Assert.Equal(143, Company.Settings.Company.Nonprofit!.NextReceiptNumber);
    }

    /// <summary>Runs with the pack released for a Premium company, as the card shows only then.</summary>
    private static T Released<T>(Func<T> work)
    {
        var before = NonprofitRelease.Ready;
        var shell = new AppShellViewModel();
        shell.SidebarViewModel.HasTrialFeatures = true;
        AppShellField.SetValue(null, shell);
        NonprofitRelease.Ready = true;
        try
        {
            return work();
        }
        finally
        {
            NonprofitRelease.Ready = before;
            AppShellField.SetValue(null, null);
        }
    }

    [Fact]
    public void Card_KeepsTheClosedFundAndGrantARecordIsIn()
    {
        var books = new NonprofitTestBooks("Canada", "CAD", Company);
        var grants = books.Category(CategoryType.Revenue, "Grants");
        books.Books.Grants.Add(new Grant { Id = "GRT-001", Name = "Youth grant", FundId = books.Restricted.Id, Stage = GrantStage.Closed });
        var payment = books.Income(new DateTime(2026, 3, 1), 5_000m, grants, books.Restricted, grantId: "GRT-001");
        books.Restricted.IsClosed = true;

        var (edited, fresh) = Released(() =>
        {
            var card = new NonprofitFormViewModel(true, () => 5_000m, () => grants.Id);
            card.Load(payment);
            var empty = new NonprofitFormViewModel(true, () => 0m, () => null);
            empty.Load(null);
            card.ApplyTo(payment);
            return (card, empty);
        });

        Assert.Equal((books.Restricted.Id, "GRT-001"), (edited.Fund?.Id, edited.Grant?.Id));
        Assert.Equal((books.Restricted.Id, "GRT-001"), (payment.FundId, payment.GrantId));
        Assert.DoesNotContain(fresh.Funds, f => f.Id == books.Restricted.Id);
    }

    [Fact]
    public void Card_AsksWhatWasGiven_AndRefusesMoreBackThanTheGift()
    {
        _ = new NonprofitTestBooks("Canada", "CAD", Company);

        var card = Released(() =>
        {
            var gift = new NonprofitFormViewModel(true, () => 100m, () => null);
            gift.Load(null);
            return gift;
        });
        card.IsGift = true;
        card.AdvantageText = "150";

        Assert.NotNull(card.Problem());
        Assert.NotEmpty(card.AdvantageError);
        Assert.NotEmpty(card.AdvantageDescriptionError);

        card.AdvantageText = "40";
        card.AdvantageDescription = "Dinner";
        Assert.Null(card.Problem());

        card.IsNonCash = true;
        Assert.NotNull(card.Problem());
        Assert.NotEmpty(card.PropertyError);
    }

    [Fact]
    public void Setup_KeepsTheSplitOfACategoryWithNoCostsYet_AndRefusesANegativeShare()
    {
        var books = new NonprofitTestBooks("United States", "USD", Company);
        var salaries = books.Category(CategoryType.Expense, "Salaries");
        var supplies = books.Category(CategoryType.Expense, "Supplies");
        books.Split(salaries, management: 20, fundraising: 10);
        books.Cost(new DateTime(2026, 2, 1), 1_000m, supplies);
        var window = new NonprofitSetupModalViewModel(new NonprofitChanges(() => { }));

        window.Open();
        var row = window.Functions.Single(f => f.Name == "Supplies");
        row.Program = "110";
        row.Management = "-10";
        window.SaveCommand.Execute(null);

        Assert.True(window.IsOpen);
        Assert.Equal(NonprofitSetupModalViewModel.FunctionsTab, window.SelectedTab);
        Assert.Contains("Supplies", window.FunctionsError);

        row.Program = "90";
        row.Management = "10";
        window.SaveCommand.Execute(null);

        Assert.False(window.IsOpen);
        var splits = Company.Settings.Company.Nonprofit!.Functions;
        Assert.Equal(20m, splits.Single(f => f.CategoryId == salaries.Id).ManagementPercent);
        Assert.Equal(10m, splits.Single(f => f.CategoryId == supplies.Id).ManagementPercent);
    }
}
