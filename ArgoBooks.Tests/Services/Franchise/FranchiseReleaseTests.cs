using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Franchise;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Franchise;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Services;
using ArgoBooks.Tests.Services.SalesTax;
using ArgoBooks.Tests.ViewModels;
using ArgoBooks.ViewModels;
using Xunit;
using static ArgoBooks.Tests.Services.Franchise.FranchiseTestKit;

namespace ArgoBooks.Tests.Services.Franchise;

/// <summary>
/// The pack's release switch, and the parts that read it: with it off nothing of the pack shows anywhere, and with it on each side sees its own pages.
/// These share the company, the undo history and the switch, so they run one at a time with the other view model tests.
/// </summary>
[Collection("ModalViewModels")]
public class FranchiseReleaseTests : ModalViewModelTestBase
{
    private readonly bool _prior = FranchiseRelease.Ready;

    public FranchiseReleaseTests() => Company.Franchise = new FranchiseBooks { Template = Template(), Locations = [Kensington()] };

    private static void Switch(bool ready) => FranchiseRelease.Ready = ready;

    private static IReadOnlyList<string?> PalettePages() => new QuickActionsViewModel().NavigationItems.Select(i => i.PageName).ToList();

    private static List<string> PremiumBenefits()
    {
        var vm = new UpgradeModalViewModel();
        vm.ApplyPlansJson($$"""
            {"plans": {"premium": {"features": [
                {"label": "Unlimited invoices"},
                {"label": "{{UpgradeModalViewModel.FranchiseBenefit}}"}
            ]} } }
            """);
        return [.. vm.PremiumPlanFeatures];
    }

    private static bool SettingsOfferTheSwitch()
    {
        var vm = new SettingsModalViewModel();
        vm.OpenWithTab(SettingsTab.Features);
        return vm.IsFranchiseOffered;
    }

    [Fact]
    public void SwitchedOff_NothingOfThePackAppears()
    {
        try
        {
            Switch(false);

            Assert.Equal(FranchiseRole.None, FranchisePack.RoleOf(Company));
            Assert.Equal(FranchiseRole.None, FranchisePack.RoleOf(LocationBooks(Kensington())));
            var sidebar = new SidebarViewModel();
            sidebar.UpdateFeatureVisibility(true, true, true, true, FranchisePack.RoleOf(Company));
            Assert.False(sidebar.ShowFranchise);
            var pages = PalettePages();
            Assert.DoesNotContain(PageNames.RoyaltyRollUp, pages);
            Assert.DoesNotContain(PageNames.Franchisees, pages);
            Assert.DoesNotContain(PageNames.Royalties, pages);
            Assert.DoesNotContain(UpgradeModalViewModel.FranchiseBenefit, PremiumBenefits());
            Assert.Contains("Unlimited invoices", PremiumBenefits());
            Assert.False(SettingsOfferTheSwitch());
            Assert.False(new WelcomeScreenViewModel().ShowFranchiseTemplate);
        }
        finally
        {
            Switch(_prior);
        }
    }

    [Fact]
    public void SwitchedOn_HeadOfficeSeesItsPages_AndALocationItsOwn()
    {
        try
        {
            Switch(true);

            Assert.Equal(FranchiseRole.HeadOffice, FranchisePack.RoleOf(Company));
            var sidebar = new SidebarViewModel();
            sidebar.UpdateFeatureVisibility(true, true, true, true, FranchisePack.RoleOf(Company));
            Assert.True(sidebar.ShowFranchise);
            Assert.Equal([PageNames.RoyaltyRollUp, PageNames.Franchisees], sidebar.FranchiseItems.Where(i => i.IsVisible).Select(i => i.PageName));
            var pages = PalettePages();
            Assert.Contains(PageNames.RoyaltyRollUp, pages);
            Assert.DoesNotContain(PageNames.Royalties, pages);
            Assert.Contains(UpgradeModalViewModel.FranchiseBenefit, PremiumBenefits());
            Assert.True(SettingsOfferTheSwitch());

            Company.Franchise!.Off = true;
            Assert.Equal(FranchiseRole.None, FranchisePack.RoleOf(Company));

            var location = LocationBooks(Kensington());
            App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(location));
            Assert.Equal(FranchiseRole.Location, FranchisePack.RoleOf(location));
            sidebar.UpdateFeatureVisibility(true, true, true, true, FranchisePack.RoleOf(location));
            Assert.Equal([PageNames.Royalties], sidebar.FranchiseItems.Where(i => i.IsVisible).Select(i => i.PageName));
            pages = PalettePages();
            Assert.Contains(PageNames.Royalties, pages);
            Assert.DoesNotContain(PageNames.Franchisees, pages);
        }
        finally
        {
            Switch(_prior);
        }
    }

    [Theory]
    [InlineData(false, "CA:gst")]
    [InlineData(true, "CA:none")]
    public void GiftCardsSold_CarryNoTax_OnlyOnceThePackIsOut(bool ready, string code)
    {
        try
        {
            Switch(ready);
            var data = LocationBooks(Kensington());
            data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-1", Country = "CA", AgencyId = "ca-cra", IsHome = true });
            var giftCard = data.Products.Single(p => p.Name == "Gift card");
            var rules = SalesTaxTestRules.Service("CA");

            var choice = new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules).ForSale(new SaleContext(January, null, giftCard.Id, false));

            Assert.Equal(code, choice.CodeId);
        }
        finally
        {
            Switch(_prior);
        }
    }

    [Fact]
    public void AGiftCardInASubcategory_CarriesNoTax()
    {
        try
        {
            Switch(true);
            var data = LocationBooks(Kensington());
            data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-1", Country = "CA", AgencyId = "ca-cra", IsHome = true });
            var giftCards = data.Categories.Single(c => c.FranchiseAccount == "4090");
            data.Categories.Add(new Category { Id = "REV-CAT-900", Type = CategoryType.Revenue, Name = "Holiday gift cards", ParentId = giftCards.Id });
            data.Products.Add(new Product { Id = "PRD-900", Name = "Holiday gift card", CategoryId = "REV-CAT-900", Type = CategoryType.Revenue });
            data.InvalidateLookupCaches();
            var rules = SalesTaxTestRules.Service("CA");

            var choice = new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules).ForSale(new SaleContext(January, null, "PRD-900", false));

            Assert.Equal("CA:none", choice.CodeId);
        }
        finally
        {
            Switch(_prior);
        }
    }

    [Fact]
    public void TheRollUp_OpensWithNoLocations_OrNoRoyaltyFee()
    {
        Company.Franchise!.Locations.Clear();
        var rollUp = new RoyaltyRollUpPageViewModel();

        rollUp.Load();
        Assert.Empty(rollUp.Rows);
        Assert.Equal(FranchiseText.Money(0m), rollUp.OwedText);

        Company.Franchise.Locations.Add(Kensington());
        Company.Franchise.Template.Fees.RemoveAll(f => f.Key == FranchiseFeeKeys.Royalty);
        rollUp.Load();
        Assert.Equal(string.Empty, rollUp.RoyaltyDetail);
        Assert.Single(rollUp.Rows);
    }

    [Fact]
    public void UndoingAStep_LeavesRecordsAddedSinceAlone()
    {
        var report = Report(Kensington(), January, 48172.70m, 186.40m);
        FranchiseSteps.Run(Company, "Add Kensington's January report", d => HeadOfficeBooks.Receive(d, d.Franchise!, report, ReportDelivery.File, January.AddMonths(1)));
        var synced = new Revenue { Id = "REV-SYNC-1", Date = new DateTime(2027, 2, 4), OriginalCurrency = "CAD", Amount = 12m, Total = 12m };
        Company.Revenues.Add(synced);

        Undo();
        Assert.Empty(Company.Invoices);
        Assert.Same(synced, Assert.Single(Company.Revenues));

        Redo();
        Assert.Single(Company.Invoices);
        Assert.Equal(2, Company.Revenues.Count);
        Assert.Contains(synced, Company.Revenues);
    }

    [Fact]
    public void AStepThatChangesNothing_IsNotRecorded()
    {
        var report = Report(Kensington(), January, 48172.70m, 186.40m);
        FranchiseSteps.Run(Company, "Add the report", d => HeadOfficeBooks.Receive(d, d.Franchise!, report, ReportDelivery.File, January.AddMonths(1)));

        var again = FranchiseSteps.Run(Company, "Add the report again", d => HeadOfficeBooks.Receive(d, d.Franchise!, report, ReportDelivery.File, January.AddMonths(1)));

        Assert.Equal(ReceiveOutcome.AlreadyHeld, again);
        Undo();
        Assert.Empty(Company.Franchise!.Reports);
        Assert.False(App.UndoRedoManager.CanUndo);
    }

    [Fact]
    public void ReceivingAReport_IsOneStepToUndoAndRedo()
    {
        var report = Report(Kensington(), January, 48172.70m, 186.40m);

        FranchiseSteps.Run(Company, "Add Kensington's January report", d => HeadOfficeBooks.Receive(d, d.Franchise!, report, ReportDelivery.File, January.AddMonths(1)));
        Assert.Single(Company.Invoices);
        Assert.Single(Company.Franchise!.Reports);

        Undo();
        Assert.Empty(Company.Invoices);
        Assert.Empty(Company.Franchise!.Reports);
        Assert.Empty(Company.Customers);

        Redo();
        Assert.Equal(4188.36m, Assert.Single(Company.Invoices).Total);
        Assert.Single(Company.Franchise!.Reports);
    }

    [Fact]
    public void AStepThatFails_LeavesTheBooksAsTheyWere()
    {
        var stranger = Report(QueenWest(), January, 1000m, 0m);

        Assert.Throws<FranchiseFileException>(() =>
            FranchiseSteps.Run(Company, "Add a report", d => HeadOfficeBooks.Receive(d, d.Franchise!, stranger, ReportDelivery.File, January)));

        Assert.Empty(Company.Invoices);
        Assert.False(App.UndoRedoManager.CanUndo);
    }

    [Fact]
    public void TheMonthGuard_PutsBackAChangeToASentMonth_AndKeepsOthers()
    {
        try
        {
            Switch(true);
            var undo = new UndoRedoManager();
            var data = LocationBooks(Kensington());
            Sale(data, "4010", new DateTime(2027, 1, 14), 48172.70m, 2408.64m);
            var link = data.Settings.Company.Franchise!;
            FranchiseLocationBooks.RecordSent(data, link, FranchiseLocationBooks.ReportToSend(data, link, January), ReportDelivery.ThroughArgo, January.AddMonths(1));
            var notified = new List<DateTime>();
            using var guard = new FranchiseMonthGuard(undo, () => data, notified.Add);

            Record(undo, data, Sale(data, "4010", new DateTime(2027, 1, 30), 500m, 25m));

            Assert.Equal([January], notified);
            Assert.DoesNotContain(data.Revenues, r => r.Date == new DateTime(2027, 1, 30));
            Assert.False(undo.CanUndo);
            Assert.False(undo.CanRedo);

            var february = Sale(data, "4010", new DateTime(2027, 2, 3), 500m, 25m);
            Record(undo, data, february);

            Assert.Single(notified);
            Assert.Contains(february, data.Revenues);

            FranchiseLocationBooks.Reopen(link, January);
            guard.Rebaseline();
            Record(undo, data, Sale(data, "4010", new DateTime(2027, 1, 30), 500m, 25m));
            Assert.Contains(data.Revenues, r => r.Date == new DateTime(2027, 1, 30));
        }
        finally
        {
            Switch(_prior);
        }
    }

    [Fact]
    public void TheMonthGuard_KeepsANewerTemplate_AppliedAfterAMonthWasSent()
    {
        try
        {
            Switch(true);
            var data = LocationBooks(Kensington());
            Sale(data, "4010", new DateTime(2027, 1, 14), 48172.70m, 2408.64m);
            var link = data.Settings.Company.Franchise!;
            FranchiseLocationBooks.RecordSent(data, link, FranchiseLocationBooks.ReportToSend(data, link, January), ReportDelivery.ThroughArgo, January.AddMonths(1));
            var notified = new List<DateTime>();
            using var guard = new FranchiseMonthGuard(App.UndoRedoManager, () => data, notified.Add);
            var version2 = Template();
            version2.Version = 2;
            version2.Fees.Single(f => f.Key == FranchiseFeeKeys.Royalty).Rate = 7m;
            version2.Accounts.Add(new FranchiseAccount { Number = "4070", Name = "Online orders", Kind = FranchiseAccountKind.Sales, CountsTowardGrossSales = true });

            FranchiseSteps.Run(data, "Apply the franchise template", d => FranchiseCompanyBuilder.ApplyToExisting(d, HandOut(Kensington(), version2), new DateTime(2027, 3, 1)));

            Assert.Empty(notified);
            var now = data.Settings.Company.Franchise!;
            Assert.Equal(2, now.Template.Version);
            Assert.True(App.UndoRedoManager.CanUndo);
            Assert.False(FranchiseLocationBooks.NeedsCorrection(data, now, Assert.Single(now.Sent)));
        }
        finally
        {
            Switch(_prior);
        }
    }

    private static void Record(UndoRedoManager undo, CompanyData data, Revenue added) =>
        undo.RecordAction(new DelegateAction("Add revenue", () => { data.Revenues.Remove(added); data.InvalidateLookupCaches(); },
            () => { data.Revenues.Add(added); data.InvalidateLookupCaches(); }));
}
