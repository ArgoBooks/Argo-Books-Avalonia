using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India.Rates;
using ArgoBooks.Tests.Services.Payroll.India;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>Payroll setup's questions about the business: its kind, turnover, what it runs and whether it is a micro enterprise.</summary>
public class IndiaPayrollSetupBusinessTests : ModalViewModelTestBase
{
    private static readonly DateTime January = new(2027, 1, 15);

    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-india-setup-business-" + Guid.NewGuid().ToString("N"));

    public IndiaPayrollSetupBusinessTests()
    {
        var staff = IndiaSampleStaff.Company();
        Company.Settings.Company.Country = "India";
        Company.Settings.Company.ProvinceState = "MH";
        Company.Settings.Localization.Currency = "INR";
        Company.Settings.Company.IndiaPayroll = new IndiaPayrollSetup();
        Company.Employees.AddRange(staff.Employees);
    }

    private IndiaStateLevySetup Levies => Company.Settings.Company.IndiaPayroll!.StateLevies;

    private IndiaPayrollSetupModalViewModel Setup()
    {
        var rates = new IndiaPayrollRateService(new UsCachePlatformService(_cache));
        rates.GetAll();
        var setup = new IndiaPayrollSetupModalViewModel(rates, January);
        setup.Open();
        return setup;
    }

    /// <summary>Sneha works in Karnataka and Rahul in Madhya Pradesh; the rest stay in Maharashtra.</summary>
    private void SpreadOverThreeStates()
    {
        Company.Employees.Single(e => e.Name == "Sneha Joshi").Province = "KA";
        Company.Employees.Single(e => e.Name == "Rahul Patil").Province = "MP";
    }

    private static IndiaSetupProgram Program(IndiaPayrollSetupModalViewModel setup, IndiaProgramKind kind, string state) =>
        setup.Programs.Single(p => p.Kind == kind && p.State == state);

    [Fact]
    public void AShopInMaharashtraIsAskedNothingAboutItsBusiness()
    {
        var setup = Setup();

        Assert.False(setup.HasBusinessQuestions);
        Assert.False(setup.ShowsBusinessKind);
        Assert.False(setup.ShowsTurnover);
        Assert.False(setup.ShowsEstablishmentKind);
        Assert.False(setup.ShowsMicroEnterprise);
    }

    [Fact]
    public void StaffInKarnatakaAndMadhyaPradeshBringEachQuestionWithItsReason()
    {
        SpreadOverThreeStates();
        var setup = Setup();

        Assert.True(setup.HasBusinessQuestions);
        Assert.True(setup.ShowsBusinessKind);
        Assert.Equal(-1, setup.BusinessKindIndex);
        Assert.Equal("Sets your business's own Professional Tax in Karnataka.", setup.BusinessKindNote);
        Assert.True(setup.ShowsTurnover);
        Assert.Equal("Bands your business's own Professional Tax in Madhya Pradesh.", setup.TurnoverNote);
        Assert.True(setup.ShowsEstablishmentKind);
        Assert.Equal("Sets how many staff bring you into the Labour Welfare Fund in Karnataka and Madhya Pradesh.", setup.EstablishmentKindNote);
        Assert.True(setup.ShowsMicroEnterprise);
        Assert.Equal("The Labour Welfare Fund leaves out micro enterprises in Madhya Pradesh.", setup.MicroEnterpriseNote);
    }

    [Fact]
    public void WhatTheBusinessRunsAndMicroEnterpriseChangeTheWelfareFundNotes()
    {
        SpreadOverThreeStates();
        var setup = Setup();
        IndiaSetupProgram karnataka = Program(setup, IndiaProgramKind.WelfareFund, "KA");
        IndiaSetupProgram madhyaPradesh = Program(setup, IndiaProgramKind.WelfareFund, "MP");

        Assert.Equal("Not required until you have 10 employees in Karnataka.", karnataka.Note);
        setup.EstablishmentKindIndex = (int)IndiaEstablishmentKind.Factory;
        Assert.Equal("Required.", karnataka.Note);

        Assert.Equal("Required.", madhyaPradesh.Note);
        setup.MicroEnterprise = true;
        Assert.Equal("Not required: micro enterprises are left out.", madhyaPradesh.Note);
    }

    [Fact]
    public void TurnoverIsAskedOnlyForTheKindsItBands()
    {
        foreach (Employee employee in Company.Employees)
            employee.Province = "AS";
        var setup = Setup();

        Assert.True(setup.ShowsBusinessKind);
        Assert.True(setup.ShowsTurnover);
        Assert.False(setup.ShowsEstablishmentKind);

        setup.BusinessKindIndex = (int)IndiaBusinessKind.Company;
        Assert.False(setup.ShowsTurnover);

        setup.BusinessKindIndex = (int)IndiaBusinessKind.Dealer;
        Assert.True(setup.ShowsTurnover);
        Assert.Equal("Yearly turnover", setup.TurnoverLabel);

        setup.BusinessKindIndex = (int)IndiaBusinessKind.Other;
        Assert.Equal("Yearly gross income", setup.TurnoverLabel);
    }

    [Fact]
    public void TurningAStatesProfessionalTaxOffDropsItsQuestion()
    {
        SpreadOverThreeStates();
        var setup = Setup();

        Program(setup, IndiaProgramKind.ProfessionalTax, "KA").IsOn = false;

        Assert.False(setup.ShowsBusinessKind);
        Assert.True(setup.ShowsTurnover);
    }

    [Fact]
    public void TheAnswersSaveWithUndo()
    {
        SpreadOverThreeStates();
        var setup = Setup();

        setup.BusinessKindIndex = (int)IndiaBusinessKind.Company;
        setup.Turnover = "25,00,000";
        setup.EstablishmentKindIndex = (int)IndiaEstablishmentKind.Factory;
        setup.MicroEnterprise = true;
        Assert.True(setup.HasChanges);
        setup.SaveCommand.Execute(null);

        Assert.False(setup.IsOpen);
        Assert.Equal(IndiaBusinessKind.Company, Levies.BusinessKind);
        Assert.Equal(25_00_000m, Levies.Turnover);
        Assert.Equal(IndiaEstablishmentKind.Factory, Levies.EstablishmentKind);
        Assert.True(Levies.MicroEnterprise);

        Undo();
        Assert.Null(Levies.BusinessKind);
        Assert.Null(Levies.Turnover);
        Assert.Equal(IndiaEstablishmentKind.Shop, Levies.EstablishmentKind);
        Assert.False(Levies.MicroEnterprise);

        Redo();
        Assert.Equal(IndiaBusinessKind.Company, Levies.BusinessKind);

        var reopened = Setup();
        Assert.Equal((int)IndiaBusinessKind.Company, reopened.BusinessKindIndex);
        Assert.Equal("25,00,000", reopened.Turnover);
        Assert.Equal((int)IndiaEstablishmentKind.Factory, reopened.EstablishmentKindIndex);
        Assert.True(reopened.MicroEnterprise);
        Assert.False(reopened.HasChanges);
    }

    [Fact]
    public void ATurnoverThatIsNotAnAmountStopsTheSave()
    {
        SpreadOverThreeStates();
        var setup = Setup();

        setup.Turnover = "about twenty lakh";
        setup.SaveCommand.Execute(null);

        Assert.True(setup.IsOpen);
        Assert.Equal("Enter the yearly amount in rupees, like 25,00,000.", setup.TurnoverError);
        Assert.Null(Levies.Turnover);
    }

    [Fact]
    public void TurnoverStartsFromLastYearsInEditCompany()
    {
        SpreadOverThreeStates();
        Company.Settings.Company.India = new CompanyIndia { TurnoverLastYear = 32_00_000m };
        var setup = Setup();

        Assert.Equal("32,00,000", setup.Turnover);
        Assert.False(setup.HasChanges);
        setup.SaveCommand.Execute(null);
        Assert.Equal(32_00_000m, Levies.Turnover);
    }

    [Fact]
    public void TheKindStartsFromEditCompanysBusinessType()
    {
        SpreadOverThreeStates();
        Company.Settings.Company.BusinessType = CompanyInfo.LimitedCompany;
        var setup = Setup();

        Assert.Equal((int)IndiaBusinessKind.Company, setup.BusinessKindIndex);
        setup.SaveCommand.Execute(null);
        Assert.Equal(IndiaBusinessKind.Company, Levies.BusinessKind);
    }

    [Fact]
    public void AnAnswerAQuestionNoLongerAsksIsKept()
    {
        Levies.Turnover = 40_00_000m;
        var setup = Setup();

        Assert.False(setup.ShowsTurnover);
        setup.SaveCommand.Execute(null);
        Assert.Equal(40_00_000m, Levies.Turnover);
    }
}
