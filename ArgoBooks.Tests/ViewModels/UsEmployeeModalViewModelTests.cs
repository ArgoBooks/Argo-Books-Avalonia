using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Local;
using ArgoBooks.Tests.Services.Payroll.Us;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class UsEmployeeModalViewModelTests : ModalViewModelTestBase
{
    private static UsEmployeeModalViewModel Opened()
    {
        var vm = new UsEmployeeModalViewModel(UsTestPayroll.Areas());
        vm.OpenAdd();
        vm.Name = "Dana Smith";
        vm.PayRate = "52000";
        return vm;
    }

    private static void Work(UsEmployeeModalViewModel vm, string state, string zip)
    {
        vm.WorkState = state;
        vm.WorkZip = zip;
    }

    [Fact]
    public void ZipWithOneAreaSelectsIt()
    {
        var vm = Opened();
        Work(vm, "PA", "19103");

        var choice = Assert.Single(vm.WorkAreaChoices);
        Assert.True(choice.IsSelected);
        Assert.Equal("Philadelphia 3.44%", choice.Label);
        Assert.True(vm.ShowWorkAreas);
        Assert.False(vm.ShowWorkAreaList);
    }

    [Fact]
    public void ZipWithSeveralAreasListsThemUnselected()
    {
        var vm = Opened();
        Work(vm, "OH", "43017");

        Assert.Equal(3, vm.WorkAreaChoices.Count);
        Assert.All(vm.WorkAreaChoices, c => Assert.False(c.IsSelected));
        Assert.Equal("This ZIP code covers more than one tax area. Pick theirs, or find it from the address.", vm.WorkAreasNote);
        Assert.True(vm.ShowWorkAreaList);
    }

    [Fact]
    public void ZipWithNoLocalTaxShowsNone()
    {
        var vm = Opened();
        Work(vm, "TX", "75201");

        Assert.Empty(vm.WorkAreaChoices);
        Assert.False(vm.ShowWorkAreas);
    }

    [Fact]
    public void ChangingWorkStateClearsWorkAreas()
    {
        var vm = Opened();
        Work(vm, "OH", "43215");
        vm.WorkAreaChoices.Single(c => c.Area.Name == "Columbus").IsSelected = true;

        Work(vm, "PA", "19103");
        vm.SaveCommand.Execute(null);

        Assert.Equal(["PA-510101"], Company.Employees.Single().Us!.WorkLocalAreaIds);
    }

    [Fact]
    public void SaveWritesUsDetailsAndWorkState()
    {
        var vm = Opened();
        Work(vm, "OH", "43017");
        vm.WorkAreaChoices.Single(c => c.Area.Id == "OH-22694").IsSelected = true;
        vm.HomeState = "PA";
        vm.HomeZip = "19103";
        vm.Ssn = "123-45-6789";

        vm.SaveCommand.Execute(null);

        Employee saved = Assert.Single(Company.Employees);
        Assert.Equal("OH", saved.Province);
        Assert.Equal(["OH-22694"], saved.Us!.WorkLocalAreaIds);
        Assert.Equal(["PA-510101"], saved.Us.HomeLocalAreaIds);
        Assert.Equal("123456789", saved.Us.Ssn);
        Assert.False(vm.IsOpen);
    }

    [Fact]
    public void FindFromAddressSelectsTheFirstAreaAndSaysItIsComingLater()
    {
        var vm = Opened();
        Work(vm, "OH", "43017");

        vm.FindWorkAreaFromAddressCommand.Execute(null);

        Assert.True(vm.WorkAreaChoices[0].IsSelected);
        Assert.Equal("Address lookup arrives with the tax engine.", vm.WorkAreasNote);
    }

    [Fact]
    public void NewHireNoteNamesTheStateAndLinksToItsPage()
    {
        var vm = Opened();
        Work(vm, "PA", string.Empty);

        Assert.True(vm.ShowNewHireNote);
        Assert.Equal("Report new hires to Pennsylvania within 20 days.", vm.NewHireNote);
        const string directory = "https://www.acf.hhs.gov/css/contact-information/state-new-hire-reporting-websites";
        Assert.Equal(directory, vm.NewHireLink);

        vm.WorkState = "CA";
        Assert.Equal(directory, vm.NewHireLink);
        vm.WorkState = "TX";
        Assert.Equal(directory, vm.NewHireLink);
    }

    [Fact]
    public void CertificateTickShowsOnlyWhenHomeStateDiffers()
    {
        var vm = Opened();
        Work(vm, "PA", "19103");
        vm.HomeState = "PA";
        Assert.False(vm.ShowHomeCertificate);

        vm.HomeState = "NJ";
        Assert.True(vm.ShowHomeCertificate);
        Assert.Equal("They gave you New Jersey's exemption certificate", vm.HomeCertificateText);
    }

    [Fact]
    public void EditingKeepsTheTabsThisFormDoesNotOwn()
    {
        var vm = Opened();
        Work(vm, "PA", "19103");
        vm.SaveCommand.Execute(null);
        Employee saved = Company.Employees.Single();
        saved.Us!.EmployerHsaPerPeriod = 25m;

        vm.OpenEdit(saved);
        vm.Name = "Dana Jones";
        vm.SaveCommand.Execute(null);
        Assert.Equal(25m, saved.Us.EmployerHsaPerPeriod);
        Assert.Equal(["PA-510101"], saved.Us.WorkLocalAreaIds);

        Undo();
        Assert.Equal("Dana Smith", saved.Name);
        Assert.Equal(25m, saved.Us!.EmployerHsaPerPeriod);
    }

    [Fact]
    public void EditingWithNoTablesKeepsTheSavedAreas()
    {
        var vm = Opened();
        Work(vm, "PA", "19103");
        vm.HomeState = "PA";
        vm.HomeZip = "19104";
        vm.SaveCommand.Execute(null);
        Employee saved = Company.Employees.Single();

        var bare = new UsEmployeeModalViewModel(new EditionLocalAreas(UsTestPayroll.Rates(Array.Empty<UsPayrollRateTable>()), UsTestPayroll.AreasDate));
        bare.OpenEdit(saved);
        Assert.Empty(bare.WorkAreaChoices);
        bare.Name = "Dana Jones";
        bare.SaveCommand.Execute(null);

        Assert.Equal(["PA-510101"], saved.Us!.WorkLocalAreaIds);
        Assert.Equal(["PA-510101"], saved.Us.HomeLocalAreaIds);
    }

    [Fact]
    public void ARetiredAreaStaysSavedUntilTheOwnerPicksItsReplacement()
    {
        var vm = Opened();
        Work(vm, "PA", "19103");
        vm.SaveCommand.Execute(null);
        Employee saved = Company.Employees.Single();

        UsPayrollRateTable edition = UsTestPayroll.Edition("2026-07");
        edition.Area("PA-510101")!.Retired = true;
        edition.LocalAreas.Add(new UsLocalAreaRates
        {
            Id = "PA-510102", State = "PA", Name = "Philadelphia", ResidentRate = 0.0374m, NonresidentRate = 0.0343m, CollectorId = "PA-PHILA",
        });
        edition.Zips["19103"] = ["PA-510101", "PA-510102"];
        var changed = new UsEmployeeModalViewModel(new EditionLocalAreas(UsTestPayroll.Rates(edition), UsTestPayroll.AreasDate));

        changed.OpenEdit(saved);
        UsLocalAreaChoice replacement = Assert.Single(changed.WorkAreaChoices);
        Assert.Equal("PA-510102", replacement.Area.Id);
        Assert.False(replacement.IsSelected);
        Assert.True(changed.ShowWorkAreaList);
        changed.Name = "Dana Jones";
        changed.SaveCommand.Execute(null);
        Assert.Equal(["PA-510101"], saved.Us!.WorkLocalAreaIds);

        changed.OpenEdit(saved);
        changed.WorkAreaChoices.Single().IsSelected = true;
        changed.SaveCommand.Execute(null);
        Assert.Equal(["PA-510102"], saved.Us.WorkLocalAreaIds);
    }

    [Fact]
    public void W4RoundTrips()
    {
        var vm = Opened();
        Work(vm, "PA", "19103");
        vm.W4FilingStatusIndex = 1;
        vm.W4MultipleJobs = true;
        vm.W4Dependents = "4000";
        vm.W4OtherIncome = "1200.5";
        vm.W4Deductions = "800";
        vm.W4ExtraWithholding = "25";
        vm.W4Exempt = true;
        vm.SaveCommand.Execute(null);

        UsW4 w4 = Company.Employees.Single().Us!.W4;
        Assert.Equal(UsW4Version.Form2020OrLater, w4.Version);
        Assert.Equal(UsFilingStatus.MarriedJointly, w4.FilingStatus);
        Assert.True(w4.MultipleJobs);
        Assert.Equal(4000m, w4.DependentsAmount);
        Assert.Equal(1200.5m, w4.OtherIncome);
        Assert.Equal(800m, w4.Deductions);
        Assert.Equal(25m, w4.ExtraWithholding);
        Assert.True(w4.Exempt);

        vm.OpenEdit(Company.Employees.Single());
        Assert.Equal(1, vm.W4FilingStatusIndex);
        Assert.True(vm.W4MultipleJobs);
        Assert.Equal("4000", vm.W4Dependents);
        Assert.Equal("1200.5", vm.W4OtherIncome);
        Assert.Equal("800", vm.W4Deductions);
        Assert.Equal("25", vm.W4ExtraWithholding);
        Assert.True(vm.W4Exempt);
    }

    [Fact]
    public void NoIncomeTaxStateHidesStateFields()
    {
        var vm = Opened();
        Work(vm, "TX", "75201");
        Assert.False(vm.ShowStateFormFields);
        Assert.Equal("Texas has no state income tax.", vm.StateNote);

        Work(vm, "CA", "90001");
        Assert.True(vm.ShowStateFormFields);
        Assert.Equal(3, vm.StateFilingStatusOptions.Count);

        Work(vm, "UT", "84101");
        Assert.False(vm.ShowStateFormFields);
        Assert.Equal("Utah uses the federal W-4.", vm.StateNote);
    }

    [Fact]
    public void RetirementPlanTicksWithFourOhOneK()
    {
        var vm = Opened();
        Assert.False(vm.CoveredByRetirementPlan);

        vm.AddDeductionCommand.Execute(null);
        vm.DeductionRows[0].Kind = UsDeductionKind.Traditional401k;

        Assert.True(vm.CoveredByRetirementPlan);
    }

    [Fact]
    public void DeductionsSaveAndAPercentOverOneHundredIsRejected()
    {
        var vm = Opened();
        Work(vm, "PA", "19103");
        vm.AddDeductionCommand.Execute(null);
        vm.DeductionRows[0].Amount = "150";
        vm.SaveCommand.Execute(null);
        Assert.Empty(Company.Employees);
        Assert.Equal(2, vm.SelectedTabIndex);

        vm.DeductionRows[0].Amount = "5";
        vm.SaveCommand.Execute(null);
        UsDeduction saved = Assert.Single(Company.Employees.Single().Us!.Deductions);
        Assert.Equal(5m, saved.Amount);
        Assert.True(saved.IsPercentOfGross);
        Assert.True(Company.Employees.Single().Us!.RetirementPlan);
    }

    [Fact]
    public void SickLeaveOffSavesNull()
    {
        var vm = Opened();
        Work(vm, "PA", "19103");
        vm.SaveCommand.Execute(null);

        Assert.Null(Company.Employees.Single().Us!.SickLeave);
    }

    [Fact]
    public void SickLeaveOnSavesTheDefaults()
    {
        var vm = Opened();
        Work(vm, "PA", "19103");
        vm.SickLeaveOn = true;
        vm.SaveCommand.Execute(null);

        UsSickLeave sick = Company.Employees.Single().Us!.SickLeave!;
        Assert.Equal(UsSickAccrual.PerHoursWorked, sick.Mode);
        Assert.Equal(1m, sick.HoursEarned);
        Assert.Equal(30m, sick.PerHoursWorked);
        Assert.Null(sick.Cap);
        Assert.Equal(0m, sick.OpeningBalance);
    }

    [Fact]
    public void SickLeaveNeedsARate()
    {
        var vm = Opened();
        Work(vm, "PA", "19103");
        vm.SickLeaveOn = true;
        vm.SickPerHoursWorked = "0";
        vm.SaveCommand.Execute(null);
        Assert.Empty(Company.Employees);
        Assert.Equal(3, vm.SelectedTabIndex);
        Assert.NotEmpty(vm.SickLeaveError);

        vm.SickPerHoursWorked = "40";
        vm.SickModeIndex = 1;
        vm.SickHoursEachPeriod = string.Empty;
        vm.SaveCommand.Execute(null);
        Assert.Empty(Company.Employees);

        vm.SickHoursEachPeriod = "2";
        vm.SaveCommand.Execute(null);
        Assert.Equal(2m, Company.Employees.Single().Us!.SickLeave!.HoursEarned);
    }

    [Fact]
    public void HiddenW4PanelIsNotValidated()
    {
        var vm = Opened();
        Work(vm, "TX", "75201");
        vm.W4Allowances = "abc";
        vm.SaveCommand.Execute(null);

        Assert.Single(Company.Employees);
    }
}
