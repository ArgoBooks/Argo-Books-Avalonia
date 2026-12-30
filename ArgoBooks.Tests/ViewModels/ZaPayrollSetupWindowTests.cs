using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using ArgoBooks.Tests.Services.Payroll.Za;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The South African payroll setup window, as design Z2 gives it.</summary>
[Collection("ModalViewModels")]
public class ZaPayrollSetupWindowTests : ModalViewModelTestBase
{
    private static readonly DateTime MidDecember = new(2026, 12, 15);

    public ZaPayrollSetupWindowTests()
    {
        var sample = ZaSampleStaff.Company();
        Company.Settings.Company.Name = sample.Settings.Company.Name;
        Company.Settings.Company.Country = "South Africa";
        Company.Settings.Localization.Currency = "ZAR";
        Company.Settings.Localization.DateFormat = "YYYY-MM-DD";
        Company.Settings.Company.ZaPayroll = sample.Settings.Company.ZaPayroll;
        Company.Employees.AddRange(sample.Employees);
    }

    private static ZaPayrollSetupModalViewModel Window()
    {
        ZaPayrollRateService.Shared.GetAll();
        return new ZaPayrollSetupModalViewModel(ZaPayrollRateService.Shared, MidDecember);
    }

    [Fact]
    public void AnEmptySetupListsWhatIsMissing()
    {
        Company.Settings.Company.ZaPayroll = null;
        var window = Window();

        window.Open();

        Assert.True(window.IsOpen);
        Assert.Equal(
            ["Add your PAYE reference.", "Add your UIF reference number from the Department of Labour.", "Add your industry code."],
            window.Missing);
    }

    [Fact]
    public void TheSampleSetupHasNothingMissingAndShowsItsFunds()
    {
        var window = Window();

        window.Open();

        Assert.Empty(window.Missing);
        Assert.Equal("10710 Manufacture of bakery products", window.SelectedIndustry?.Name);
        Assert.Equal(
            [
                ("Protea Umbrella Pension Fund", "Pension fund", "Paid by the 7th"),
                ("Protea Umbrella Provident Fund", "Provident fund", "Paid by the 7th"),
                ("Protea Medical Scheme", "Medical aid", "Paid by the 7th"),
            ],
            window.Funds.Select(f => (f.Name, f.KindName, f.DueText)).ToList());
    }

    [Fact]
    public void AnIndustryThatCannotClaimEtiTurnsEtiOff()
    {
        var window = Window();
        window.Open();
        Assert.True(window.ClaimEti);

        window.SelectedIndustry = window.Industries.First(i => ZaSicCodes.NoEti.Contains(i.Code));

        Assert.False(window.ClaimEti);
        Assert.False(window.CanClaimEti);
        Assert.Equal("Businesses in this industry can't claim the Employment Tax Incentive.", window.IndustryNote);
    }

    [Fact]
    public void APayeReferenceThatDoesNotCheckOutShowsTheError()
    {
        var window = Window();
        window.Open();

        window.PayeReference = "7230767892";

        Assert.Equal("This PAYE reference doesn't check out. It's 10 digits starting with 7.", window.PayeReferenceError);

        window.PayeReference = "7230767891";

        Assert.Equal(string.Empty, window.PayeReferenceError);
    }

    [Fact]
    public void SavingRecordsOneUndoStepThatRestoresTheOldSetup()
    {
        var window = Window();
        int saved = 0;
        window.Saved += (_, _) => saved++;
        window.Open();

        window.ContactName = "Pieter van der Merwe";
        window.MonthlyPayDayIndex = window.MonthlyPayDays.ToList().FindIndex(d => d.Value == 0);
        window.Funds[0].IsEditing = true;
        window.Funds[0].DueDay = "10";
        window.SaveCommand.Execute(null);

        ZaPayrollSetup setup = Company.Settings.Company.ZaPayroll!;
        Assert.False(window.IsOpen);
        Assert.Equal(1, saved);
        Assert.Equal("Pieter van der Merwe", setup.ContactName);
        Assert.Equal(0, setup.MonthlyPayDay);
        Assert.Equal(10, setup.Fund("pension")!.DueDay);

        Undo();

        setup = Company.Settings.Company.ZaPayroll!;
        Assert.Equal("Naledi Mokoena", setup.ContactName);
        Assert.Equal(25, setup.MonthlyPayDay);
        Assert.Equal(7, setup.Fund("pension")!.DueDay);
    }

    [Fact]
    public void AnAddedFundIsSavedWithItsKindAndDueDay()
    {
        var window = Window();
        window.Open();

        window.AddFundCommand.Execute(null);
        ZaSetupFundRow fund = window.Funds[^1];
        fund.Name = "Bakers' Union";
        fund.KindIndex = fund.Kinds.ToList().FindIndex(k => k.Value == ZaFundKind.UnionOrCouncil);
        window.SaveCommand.Execute(null);

        ZaFund saved = Company.Settings.Company.ZaPayroll!.Funds[^1];
        Assert.Equal("Bakers' Union", saved.Name);
        Assert.Equal(ZaFundKind.UnionOrCouncil, saved.Kind);
        Assert.Equal(7, saved.DueDay);
        Assert.False(string.IsNullOrEmpty(saved.Id));
    }
}
