using System.Reflection;
using System.Text.Json;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Services;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// The grouped report list on step 1 of the Reports page: its sections, search, favorites and rows.
/// </summary>
public class ReportsPageReportListTests : ModalViewModelTestBase
{
    private void WithPage(Action<ReportsPageViewModel> test, params string[] savedTemplates)
    {
        var templatesDir = Path.Combine(Path.GetTempPath(), "ArgoBooks_ReportList_" + Guid.NewGuid().ToString("N")[..8]);
        var storage = new ReportTemplateStorage(templatesDir);
        foreach (var name in savedTemplates)
            Assert.True(storage.SaveTemplateAsync(new ReportConfiguration { Title = name }, name).GetAwaiter().GetResult());

        var vm = new ReportsPageViewModel(storage);
        try
        {
            test(vm);
        }
        finally
        {
            vm.Cleanup();
            if (Directory.Exists(templatesDir))
                Directory.Delete(templatesDir, recursive: true);
        }
    }

    private static List<ReportListItem> Rows(ReportsPageViewModel vm) =>
        vm.ReportSections.Where(s => !s.IsFavorites).SelectMany(s => s.Items).ToList();

    private static ReportListItem Row(ReportsPageViewModel vm, string name) => Rows(vm).Single(r => r.Name == name);

    private static ReportListSection Section(ReportsPageViewModel vm, string title) => vm.ReportSections.Single(s => s.Title == title);

    private static ReportListSection Favorites(ReportsPageViewModel vm) => vm.ReportSections.Single(s => s.IsFavorites);

    private static List<string> VisibleNames(ReportsPageViewModel vm) =>
        vm.ReportSections.Where(s => !s.IsFavorites).SelectMany(s => s.VisibleItems).Select(r => r.Name).ToList();

    #region Sections

    [Fact]
    public void Sections_HoldEveryBuiltInReportOnce()
    {
        WithPage(vm =>
        {
            var templateNames = typeof(ReportTemplateFactory.TemplateNames)
                .GetFields(BindingFlags.Public | BindingFlags.Static)
                .Select(f => (string)f.GetRawConstantValue()!);
            var offered = Rows(vm).Where(r => r.Kind == ReportListItemKind.Template).Select(r => r.TemplateName).ToList();

            foreach (var name in templateNames)
                Assert.Single(offered, n => n == name);
            Assert.Single(Rows(vm), r => r.Kind == ReportListItemKind.TaxReturnSummary);
            Assert.Single(Rows(vm), r => r.Kind == ReportListItemKind.SendToAccountant);
            Assert.Single(Rows(vm), r => r.Kind == ReportListItemKind.ChartPicker);
        });
    }

    [Fact]
    public void Sections_StartWithFavorites_AndEndWithCustomReports()
    {
        WithPage(vm =>
        {
            Assert.True(vm.ReportSections[0].IsFavorites);
            Assert.Equal(ReportSectionTitles.YourCustomReports, vm.ReportSections[^1].Title);
            Assert.Equal(
                [ReportTemplateFactory.TemplateNames.IncomeStatement, ReportTemplateFactory.TemplateNames.BalanceSheet,
                 ReportTemplateFactory.TemplateNames.CashFlowStatement, ReportTemplateFactory.TemplateNames.FinancialOverview,
                 ReportTemplateFactory.TemplateNames.PerformanceAnalysis],
                Section(vm, ReportSectionTitles.BusinessOverview).Items.Select(r => r.TemplateName));
        });
    }

    [Fact]
    public void SavedTemplates_ListUnderCustomReports_BeforeTheNewReportRows()
    {
        WithPage(vm =>
        {
            var custom = Section(vm, ReportSectionTitles.YourCustomReports).Items;

            Assert.Equal(["Monthly pack", "New blank report", "New report from charts"], custom.Select(r => r.Name));
            Assert.True(custom[0].IsSavedTemplate);
            Assert.Equal("Monthly pack", custom[0].DisplayName);
        }, "Monthly pack");
    }

    #endregion

    #region Search

    [Fact]
    public void Search_ShowsOnlyMatchingRows_AndHidesSectionsWithNone()
    {
        WithPage(vm =>
        {
            vm.ReportSearchText = "aging";

            Assert.Equal(["AR Aging", "AP Aging"], VisibleNames(vm));
            Assert.True(Section(vm, ReportSectionTitles.WhoOwesYou).HasVisibleItems);
            Assert.True(Section(vm, ReportSectionTitles.WhatYouOwe).HasVisibleItems);
            Assert.False(Section(vm, ReportSectionTitles.BusinessOverview).HasVisibleItems);
            Assert.False(Section(vm, ReportSectionTitles.YourCustomReports).HasVisibleItems);
            Assert.False(vm.HasNoReportMatches);
        });
    }

    [Fact]
    public void Search_MatchesDescriptions()
    {
        WithPage(vm =>
        {
            vm.ReportSearchText = "  SUPPLIER ";

            Assert.Equal(["Expenses by Supplier"], VisibleNames(vm));
        });
    }

    [Fact]
    public void Search_WithNoMatch_SaysSo_AndClearingBringsEveryRowBack()
    {
        WithPage(vm =>
        {
            var everyRow = VisibleNames(vm).Count;

            vm.ReportSearchText = "zzzz";
            Assert.True(vm.HasNoReportMatches);
            Assert.Empty(VisibleNames(vm));
            Assert.All(vm.ReportSections, s => Assert.False(s.HasVisibleItems));

            vm.ClearReportSearchCommand.Execute(null);
            Assert.False(vm.HasNoReportMatches);
            Assert.Equal(everyRow, VisibleNames(vm).Count);
        });
    }

    [Fact]
    public void Search_AlsoFiltersFavorites()
    {
        WithPage(vm =>
        {
            vm.ToggleFavoriteCommand.Execute(Row(vm, "Balance Sheet"));

            vm.ReportSearchText = "aging";
            Assert.False(Favorites(vm).HasVisibleItems);

            vm.ReportSearchText = "balance";
            Assert.Equal(["Balance Sheet"], Favorites(vm).VisibleItems.Select(r => r.Name));
        });
    }

    #endregion

    #region Favorites

    [Fact]
    public void Favorites_IsHiddenWhileEmpty()
    {
        WithPage(vm =>
        {
            Assert.False(Favorites(vm).HasVisibleItems);
            Assert.Empty(Favorites(vm).VisibleItems);
        });
    }

    [Fact]
    public void Starring_ShowsTheRowInFavorites_InTheOrderStarred_AndSavesItToTheCompany()
    {
        WithPage(vm =>
        {
            vm.ToggleFavoriteCommand.Execute(Row(vm, "Trial Balance"));
            vm.ToggleFavoriteCommand.Execute(Row(vm, "Income Statement"));

            Assert.Equal(["Trial Balance", "Income Statement"], Favorites(vm).VisibleItems.Select(r => r.Name));
            Assert.True(Row(vm, "Trial Balance").IsFavorite);
            Assert.Equal(
                [ReportTemplateFactory.TemplateNames.TrialBalance, ReportTemplateFactory.TemplateNames.IncomeStatement],
                Company.Settings.FavoriteReports);
            Assert.True(Company.ChangesMade);
            Assert.Contains("Trial Balance", VisibleNames(vm));
        });
    }

    [Fact]
    public void Unstarring_TakesTheRowOutOfFavorites_AndHidesTheSectionWhenEmpty()
    {
        WithPage(vm =>
        {
            var row = Row(vm, "Send to Accountant");
            vm.ToggleFavoriteCommand.Execute(row);
            vm.ToggleFavoriteCommand.Execute(row);

            Assert.False(row.IsFavorite);
            Assert.False(Favorites(vm).HasVisibleItems);
            Assert.Empty(Company.Settings.FavoriteReports);
        });
    }

    [Fact]
    public void NewReportRows_CannotBeStarred()
    {
        WithPage(vm =>
        {
            var blank = Row(vm, "New blank report");
            vm.ToggleFavoriteCommand.Execute(blank);

            Assert.False(blank.CanFavorite);
            Assert.False(Row(vm, "New report from charts").CanFavorite);
            Assert.Empty(Company.Settings.FavoriteReports);
        });
    }

    [Fact]
    public void Favorites_SurviveSavingAndReopeningTheCompany()
    {
        WithPage(vm =>
        {
            vm.ToggleFavoriteCommand.Execute(Row(vm, "Unpaid Bills"));
            vm.ToggleFavoriteCommand.Execute(Row(vm, "Send to Accountant"));
        });

        var reopened = JsonSerializer.Deserialize<CompanySettings>(JsonSerializer.Serialize(Company.Settings))!;
        Company.Settings.FavoriteReports = reopened.FavoriteReports;

        WithPage(vm =>
        {
            Assert.Equal(["Unpaid Bills", "Send to Accountant"], Favorites(vm).VisibleItems.Select(r => r.Name));
            Assert.True(Row(vm, "Unpaid Bills").IsFavorite);
        });
    }

    [Fact]
    public void Favorites_IgnoreAReportThatNoLongerExists()
    {
        Company.Settings.FavoriteReports = ["saved:Gone", ReportTemplateFactory.TemplateNames.BalanceSheet];

        WithPage(vm => Assert.Equal(["Balance Sheet"], Favorites(vm).VisibleItems.Select(r => r.Name)));
    }

    [Fact]
    public void RenamingAStarredTemplate_KeepsItStarred()
    {
        WithPage(vm =>
        {
            vm.ToggleFavoriteCommand.Execute(Row(vm, "Mine"));

            vm.OpenRenameTemplateCommand.Execute("Mine");
            vm.RenameTemplateNewName = "Ours";
            vm.ConfirmRenameTemplateCommand.ExecuteAsync(null).GetAwaiter().GetResult();

            Assert.Equal(["Ours"], Favorites(vm).VisibleItems.Select(r => r.Name));
            Assert.Equal(["saved:Ours"], Company.Settings.FavoriteReports);
        }, "Mine");
    }

    [Fact]
    public void DeletingAStarredTemplate_TakesItOutOfFavorites()
    {
        WithPage(vm =>
        {
            vm.ToggleFavoriteCommand.Execute(Row(vm, "Mine"));

            vm.OpenDeleteTemplateCommand.Execute("Mine");
            vm.ConfirmDeleteTemplateCommand.Execute(null);

            Assert.False(Favorites(vm).HasVisibleItems);
            Assert.Empty(Company.Settings.FavoriteReports);
        }, "Mine");
    }

    #endregion

    #region Tax Return Summary

    [Fact]
    public void TaxReturnSummaryRow_ShowsOnlyWhenThereIsASummary()
    {
        Company.Settings.Company.Country = "France";

        WithPage(vm =>
        {
            Assert.False(vm.ShowTaxSummary);
            Assert.DoesNotContain("Tax Return Summary", VisibleNames(vm));

            Company.Settings.Company.Country = "Canada";
            vm.RefreshCanvas();

            Assert.True(vm.ShowTaxSummary);
            Assert.Contains("Tax Return Summary", VisibleNames(vm));
        });
    }

    #endregion

    #region Clicking a row

    [Fact]
    public void ClickingARow_SelectsItsTemplate()
    {
        WithPage(vm =>
        {
            vm.OpenReportCommand.Execute(Row(vm, "Balance Sheet"));

            Assert.Equal(ReportTemplateFactory.TemplateNames.BalanceSheet, vm.SelectedTemplateName);
            Assert.Equal(["Balance Sheet"], Rows(vm).Where(r => r.IsSelected).Select(r => r.Name));

            vm.OpenReportCommand.Execute(Row(vm, "AR Aging"));

            Assert.Equal(ReportTemplateFactory.TemplateNames.ARaging, vm.SelectedTemplateName);
            Assert.Equal(["AR Aging"], Rows(vm).Where(r => r.IsSelected).Select(r => r.Name));
        });
    }

    [Fact]
    public void ClickingASavedTemplate_SelectsIt()
    {
        WithPage(vm =>
        {
            vm.OpenReportCommand.Execute(Row(vm, "Mine"));

            Assert.Equal("Mine", vm.SelectedTemplateName);
            Assert.True(Row(vm, "Mine").IsSelected);
        }, "Mine");
    }

    [Fact]
    public void ClickingTheChartsRow_OpensTheChartPicker_AndAReportRowClosesIt()
    {
        WithPage(vm =>
        {
            vm.OpenReportCommand.Execute(Row(vm, "New report from charts"));
            Assert.True(vm.IsChartPickerOpen);
            Assert.Equal(ReportTemplateFactory.TemplateNames.Custom, vm.ReportName);

            vm.CloseChartPickerCommand.Execute(null);
            Assert.False(vm.IsChartPickerOpen);

            vm.OpenReportCommand.Execute(Row(vm, "New report from charts"));
            vm.OpenReportCommand.Execute(Row(vm, "Income Statement"));
            Assert.False(vm.IsChartPickerOpen);
        });
    }

    [Fact]
    public void ClickingARowThenNext_StartsTheStepFlowOnThatReport()
    {
        WithPage(vm =>
        {
            vm.OpenReportCommand.Execute(Row(vm, "Trial Balance"));
            vm.GoToNextStepCommand.Execute(null);

            Assert.Equal(2, vm.CurrentStep);
            Assert.Single(vm.Configuration.Elements.OfType<AccountingTableReportElement>());
        });
    }

    #endregion
}
