using System.Reflection;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Tests.Services.Payroll.Za;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The South African Run payroll window on Fynbos Bakery, paying design 3.1's December monthly run once the 24 December weekly run is approved.</summary>
public class ZaPayRunWindowTests : ModalViewModelTestBase
{
    private static readonly DateTime ChristmasEve = new(2026, 12, 24);

    private static readonly FieldInfo AppShellField =
        typeof(App).GetField("_appShellViewModel", BindingFlags.NonPublic | BindingFlags.Static)!;

    private readonly CompanyData _bakery = ZaSampleYear.Build(new DateTime(2026, 12, 23));

    public ZaPayRunWindowTests()
    {
        DateTime friday = new(2026, 12, 25);
        PayRun weekly = ZaPayrollService.Shared.CreateDraft(_bakery, PayFrequency.Weekly, friday.AddDays(-6), friday, ChristmasEve);
        ZaPayrollService.Shared.ApproveAndRecord(_bakery, weekly);
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(_bakery));
        App.UndoRedoManager.Clear();
    }

    private static ZaPayRunModalViewModel Opened()
    {
        var window = new ZaPayRunModalViewModel(null, () => true);
        window.Open();
        return window;
    }

    private static ZaPayRunRow Row(ZaPayRunModalViewModel window, string name) => window.Rows.Single(r => r.Name == name);

    /// <summary>Goes to step 2 and types design Z5's December: Ayesha's R22,000 bonus and two leave days, and Thabo's 6 overtime hours.</summary>
    private static ZaPayRunModalViewModel Entered()
    {
        ZaPayRunModalViewModel window = Opened();
        window.NextCommand.Execute(null);
        window.AddPayFor = Row(window, "Ayesha Patel");
        window.AddPayChoices.Single(c => c.Kind == ZaOneOffKind.Bonus).AddCommand.Execute(null);
        Row(window, "Ayesha Patel").OneOffs.Single().Amount = "22000";
        Row(window, "Ayesha Patel").LeaveDays = "2";
        Row(window, "Thabo Nkosi").OvertimeHours = "6";
        return window;
    }

    private static ZaPayRunModalViewModel Reviewed()
    {
        ZaPayRunModalViewModel window = Entered();
        window.NextCommand.Execute(null);
        return window;
    }

    [Fact]
    public void StepOneOffersEachFrequencyAndMovesChristmasPayDay()
    {
        ZaPayRunModalViewModel window = Opened();

        Assert.True(window.IsOpen);
        Assert.Equal(1, window.Step);
        Assert.Equal(["Monthly staff (5)", "Weekly staff (1)"], window.Frequencies.Select(f => f.Label));
        Assert.Equal(PayFrequency.Monthly, window.SelectedFrequency!.Frequency);
        Assert.Equal(new DateTime(2026, 12, 1), window.PeriodStart!.Value.Date);
        Assert.Equal(new DateTime(2026, 12, 31), window.PeriodEnd!.Value.Date);
        Assert.Equal(ChristmasEve, window.PayDate!.Value.Date);
        Assert.Equal("The 25th is Christmas Day, so pay day is Thursday 24 December.", window.PayDayNote);
        Assert.Equal("Tax tables: SARS 2026/27, in force from 1 March 2026.", window.RateEditionNote);
        Assert.True(window.CanGoNext);
    }

    [Fact]
    public void StepTwoWorksOutDesignZ5sGross()
    {
        ZaPayRunModalViewModel window = Entered();

        Assert.Equal(2, window.Step);
        Assert.Equal(string.Empty, window.EntriesError);
        Assert.False(Row(window, "Ayesha Patel").OneOffs.Single().ShowsCovers);
        Assert.Equal(("71,000.00", "71,000.00"), (Row(window, "Naledi Mokoena").Pay, Row(window, "Naledi Mokoena").Gross));
        Assert.Equal(("22,500.00", "44,500.00"), (Row(window, "Ayesha Patel").Pay, Row(window, "Ayesha Patel").Gross));
        Assert.Equal("7,532.31", Row(window, "Thabo Nkosi").Gross);
        Assert.Equal("156,432.31", window.TotalGross);
        Assert.Equal(
            "Overtime is 1.5 times the normal rate, Sundays double (1.5 times for staff who normally work Sundays), public holidays double. "
            + "Thabo Nkosi: R7,200.00 ÷ 195 hours = R36.92 an hour.",
            window.OvertimeNote);
    }

    [Fact]
    public void StepThreeMatchesDesignZ6()
    {
        ZaPayRunModalViewModel window = Reviewed();

        Assert.Equal(3, window.Step);
        Assert.Equal(
        [
            "Ayesha Patel: her R22,000.00 bonus is taxed as a once-a-year payment, R5,720.00 of tax.",
            "Thabo Nkosi: 6 overtime hours at 1.5 times his normal rate, R332.31. His pay is R7,500 or more this month, so no Employment Tax Incentive for him and the month doesn't count.",
            "Pieter van der Merwe: his interest-free loan of R18,000.00 is a taxable benefit of R123.75 at the 8.25% official rate.",
            "UIF stops at R177.12 each for 3 people paid over R17,712.",
            "Employment Tax Incentive: R3,000.00 off what you pay SARS (Sipho Dlamini R1,500.00, Lerato Khumalo R1,500.00 so far this month).",
            "Everyone is paid at least the R30.23 national minimum wage.",
        ], window.WorthKnowing);

        ZaPayRunReviewEmployee naledi = window.ReviewEmployees.Single(e => e.Name == "Naledi Mokoena");
        Assert.Equal(("71,000.00", "net 45,501.55"), (naledi.Gross, naledi.Net));
        Assert.Equal(
        [
            new("Salary", "65,000.00"), new("Travel allowance", "6,000.00"),
            new("Gross", "71,000.00", IsTotal: true),
            new("PAYE", "-16,996.33"), new("UIF", "-177.12"), new("Pension fund", "-4,875.00"), new("Medical aid", "-3,450.00"),
            new("Net pay", "45,501.55", IsNet: true),
        ], naledi.Lines);
        Assert.Equal("Your cost on top: UIF 177.12 · SDL 683.75 · Pension fund 4,875.00 · Medical aid 3,450.00", naledi.EmployerCost);
        Assert.Equal("Taxable benefits: pension 4,875.00 · medical aid 3,450.00. Tax worked on R68,375.00.", naledi.TaxNote);

        Assert.Equal(
            ["net 45,501.55", "net 20,340.50", "net 35,871.88", "net 5,346.00", "net 7,456.99"],
            window.ReviewEmployees.Select(e => e.Net));
        Assert.Equal(("R114,516.92", "Paid to your employees on 24 December 2026"), (window.TotalNet, window.NetNote));
        Assert.Equal(("R27,276.38", "With the EMP201 by Thursday 7 January"), (window.OwedToSars, window.SarsNote));
        Assert.Equal(("R22,550.00", "Pension R9,750.00 · Provident R2,800.00 · Medical aid R10,000.00, by 7 January"), (window.OwedToFunds, window.FundsNote));
        Assert.Equal(("R1,000.00", "Staff loan repayment"), (window.KeptFromPay, window.KeptNote));
        Assert.Equal("R165,343.30", window.TotalCost);
        Assert.True(window.CanGoNext);
    }

    [Fact]
    public void ApprovingWritesFiveWageExpensesAndUndoTakesTheRunAndThemBack()
    {
        ZaPayRunModalViewModel window = Reviewed();
        var approved = 0;
        window.Approved += (_, _) => approved++;
        int expensesBefore = _bakery.Expenses.Count;

        window.ApproveCommand.Execute(null);

        PayRun december = _bakery.PayRuns.Single(r => r.PayDate == ChristmasEve && r.Lines.Count == 5);
        Assert.Equal(PayRunStatus.Approved, december.Status);
        Assert.Equal(expensesBefore + 5, _bakery.Expenses.Count);
        Assert.Equal(5, december.Lines.Count(l => !string.IsNullOrEmpty(l.ExpenseId)));
        Assert.Equal(-3_000.00m, december.Lines.SelectMany(l => l.Za!.Statutory).Where(s => s.Code == ZaStatutoryCodes.Eti).Sum(s => s.Employer));
        Assert.False(window.IsOpen);
        Assert.Null(window.Draft);
        Assert.Equal(1, approved);

        Undo();
        Assert.DoesNotContain(december, _bakery.PayRuns);
        Assert.Equal(expensesBefore, _bakery.Expenses.Count);
        Assert.Equal(2, approved);

        Redo();
        Assert.Contains(december, _bakery.PayRuns);
        Assert.Equal(expensesBefore + 5, _bakery.Expenses.Count);
        Assert.Equal(3, approved);
    }

    [Fact]
    public void WithoutThePayrollPlan_OpenOffersTheUpgradeInstead()
    {
        var shell = new AppShellViewModel();
        AppShellField.SetValue(null, shell);
        try
        {
            var window = new ZaPayRunModalViewModel();

            window.Open();

            Assert.False(window.IsOpen);
            Assert.Empty(window.Frequencies);
            Assert.True(shell.UpgradeModalViewModel.IsOpen);
            Assert.Equal("Payroll is part of Premium with payroll.", shell.UpgradeModalViewModel.Notice);
        }
        finally
        {
            AppShellField.SetValue(null, null);
        }
    }

    [Fact]
    public void ClosingForACompanyChange_DropsTheDraft()
    {
        ZaPayRunModalViewModel window = Reviewed();
        Assert.NotNull(window.Draft);

        window.CloseForCompanyChange();
        window.NextCommand.Execute(null);

        Assert.False(window.IsOpen);
        Assert.Null(window.Draft);
        Assert.Empty(window.Rows);
        Assert.Empty(window.ReviewEmployees);
        Assert.DoesNotContain(_bakery.PayRuns, r => r.PayDate == ChristmasEve && r.Lines.Count == 5);
    }
}
