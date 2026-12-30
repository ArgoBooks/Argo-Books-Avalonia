using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Sg.Rates;
using ArgoBooks.Tests.Services.Payroll.Sg;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>Singapore payroll setup (design P2): what is missing, the UEN and CPF Submission Number, the AIS line and saving.</summary>
public class SgPayrollSetupModalViewModelTests : ModalViewModelTestBase
{
    private static readonly DateTime YearEnd = new(2026, 12, 31);

    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-sg-setup-" + Guid.NewGuid().ToString("N"));

    public SgPayrollSetupModalViewModelTests()
    {
        CompanyData sample = SgSampleStaff.Company();
        Company.Settings.Company.Name = sample.Settings.Company.Name;
        Company.Settings.Company.Country = "Singapore";
        Company.Settings.Localization.Currency = "SGD";
        Company.Settings.Company.SgPayroll = new SgPayrollSetup();
        Company.Employees.AddRange(sample.Employees);
    }

    private SgPayrollSetup Saved => Company.Settings.Company.SgPayroll!;

    private SgPayrollSetupModalViewModel Open(DateTime? asOf = null)
    {
        var rates = new SgPayrollRateService(new UsCachePlatformService(_cache));
        rates.GetAll();
        var setup = new SgPayrollSetupModalViewModel(rates, asOf ?? YearEnd);
        setup.Open();
        return setup;
    }

    [Fact]
    public void AnEmptySetupListsTheUenAndTheCpfSubmissionNumber()
    {
        var setup = Open();

        Assert.True(setup.IsOpen);
        Assert.False(setup.IsLoadingRates);
        Assert.Equal(["Add your UEN.", "Add your CPF Submission Number."], setup.Missing);
        Assert.True(setup.HasMissing);
        Assert.False(setup.HasChanges);
    }

    [Fact]
    public void TypingTheUenFillsTheCpfSubmissionNumber()
    {
        var setup = Open();

        setup.Uen = "201912345K";

        Assert.Equal("201912345KPTE01", setup.CpfSubmissionNumber);
        Assert.Empty(setup.Missing);
        Assert.True(setup.HasChanges);
    }

    [Fact]
    public void ATypedCpfSubmissionNumberStaysWhenTheUenChanges()
    {
        var setup = Open();
        setup.Uen = "201912345K";
        setup.CpfSubmissionNumber = "201912345KPTE02";

        setup.Uen = "201912346K";

        Assert.Equal("201912345KPTE02", setup.CpfSubmissionNumber);
    }

    [Fact]
    public void AShortUenShowsItsErrorAndIsNotSaved()
    {
        var setup = Open();
        setup.Uen = "12345";

        setup.SaveCommand.Execute(null);

        Assert.Equal("A UEN is 9 or 10 letters and digits, like 201912345K.", setup.UenError);
        Assert.True(setup.IsOpen);
        Assert.Equal(string.Empty, Saved.Uen);
    }

    [Fact]
    public void ACpfSubmissionNumberWithoutItsPaymentTypeShowsItsError()
    {
        var setup = Open();
        setup.Uen = "201912345K";
        setup.CpfSubmissionNumber = "201912345K";

        setup.SaveCommand.Execute(null);

        Assert.Equal("A CPF Submission Number is your UEN, the payment type and 2 digits, like 201912345KPTE01.", setup.CsnError);
        Assert.Equal(string.Empty, setup.UenError);
        Assert.True(setup.IsOpen);
    }

    [Fact]
    public void SevenEmployeesWithoutAisAreToldAisIsRequired()
    {
        var setup = Open();

        Assert.False(setup.AisRegistered);
        Assert.StartsWith("You had 7 employees this year, so AIS is required. Register on myTax Portal by ", setup.AisNote);

        setup.AisRegistered = true;

        Assert.Equal("You had 7 employees this year, so AIS is required.", setup.AisNote);
    }

    [Fact]
    public void FourEmployeesMakeAisAChoice()
    {
        Company.Employees.RemoveRange(4, 3);

        var setup = Open();

        Assert.StartsWith("Below 5 employees, AIS is your choice. Without it, give each employee their IR8A by ", setup.AisNote);
    }

    [Fact]
    public void SomeoneWhoLeftLastYearIsNotCounted()
    {
        Company.Employees.Single(e => e.Id == SgSampleStaff.RizalId).EndDate = new DateTime(2025, 6, 30);

        var setup = Open();

        Assert.StartsWith("You had 6 employees this year, so AIS is required.", setup.AisNote);
    }

    [Fact]
    public void InJanuaryTheLineCountsTheYearWhoseIr8aIsDue()
    {
        Company.Employees.RemoveRange(5, 2);
        Company.Employees[0].EndDate = new DateTime(2026, 6, 30);

        var setup = Open(new DateTime(2027, 1, 10));

        Assert.Equal("You had 5 employees this year, so AIS is required. Register on myTax Portal by 1 March.", setup.AisNote);
    }

    [Fact]
    public void SaveWritesTheSetupToTheCompany()
    {
        var setup = Open();
        setup.Uen = "201912345k ";
        setup.WorkWeekIndex = 1;
        setup.RestDayIndex = 5;
        setup.PayDayIndex = 1;
        setup.CommunityChest = true;
        setup.AisRegistered = true;
        setup.DeclarantName = "Farah Rahman";
        setup.DeclarantDesignation = "Managing director";
        setup.DeclarantPhone = "6291 4455";
        setup.DeclarantEmail = "farah@kgbakehouse.sg";

        setup.SaveCommand.Execute(null);

        Assert.False(setup.IsOpen);
        Assert.Equal("201912345K", Saved.Uen);
        Assert.Equal("201912345KPTE01", Saved.CpfSubmissionNumber);
        Assert.Equal(SgWorkWeek.FiveAndHalfDays, Saved.WorkWeek);
        Assert.Equal(DayOfWeek.Saturday, Saved.RestDay);
        Assert.Equal(SgPayDay.LastDay, Saved.PayDay);
        Assert.True(Saved.CommunityChest);
        Assert.True(Saved.AisRegistered);
        Assert.Equal("Farah Rahman", Saved.DeclarantName);
        Assert.Equal("Managing director", Saved.DeclarantDesignation);
        Assert.Equal("6291 4455", Saved.DeclarantPhone);
        Assert.Equal("farah@kgbakehouse.sg", Saved.DeclarantEmail);
    }

    [Fact]
    public void AnEmailWithoutAnAtSignIsNotSaved()
    {
        var setup = Open();
        setup.DeclarantEmail = "farah.kgbakehouse.sg";

        setup.SaveCommand.Execute(null);

        Assert.Equal("Please enter a valid email address.", setup.EmailError);
        Assert.True(setup.IsOpen);
    }

    [Fact]
    public void UndoPutsTheSetupBackAndKeepsThePayItems()
    {
        var setup = Open();
        setup.Uen = "201912345K";
        setup.SaveCommand.Execute(null);
        var uniform = new SgPayItem { Id = "uniform", Name = "Uniform", Role = SgItemRole.Custom, Ir8aBox = SgIr8aBox.Allowances };
        Saved.PayItems = [uniform];

        Undo();

        Assert.Equal(string.Empty, Saved.Uen);
        Assert.Equal(string.Empty, Saved.CpfSubmissionNumber);
        Assert.Equal("uniform", Assert.Single(Saved.PayItems).Id);

        Redo();

        Assert.Equal("201912345K", Saved.Uen);
        Assert.Equal("uniform", Assert.Single(Saved.PayItems).Id);
    }

    [Fact]
    public void ASavedSetupOpensWithItsValues()
    {
        Company.Settings.Company.SgPayroll = SgSampleStaff.Setup();

        var setup = Open();

        Assert.Equal("201912345K", setup.Uen);
        Assert.Equal("201912345KPTE01", setup.CpfSubmissionNumber);
        Assert.Equal(0, setup.WorkWeekIndex);
        Assert.Equal("Sunday", setup.RestDayChoices[setup.RestDayIndex]);
        Assert.Equal(0, setup.PayDayIndex);
        Assert.True(setup.AisRegistered);
        Assert.Equal("Farah Rahman", setup.DeclarantName);
        Assert.Equal("farah@kgbakehouse.sg", setup.DeclarantEmail);
        Assert.Empty(setup.Missing);
        Assert.False(setup.HasChanges);
        Assert.Equal("Citizens and permanent residents earning over S$50 a month.", setup.CpfNote);
    }

    [Fact]
    public void ThePayItemsButtonAsksForThePayItemsWindow()
    {
        var setup = Open();
        int asked = 0;
        setup.PayItemsRequested += (_, _) => asked++;

        setup.OpenPayItemsCommand.Execute(null);

        Assert.Equal(1, asked);
    }
}
