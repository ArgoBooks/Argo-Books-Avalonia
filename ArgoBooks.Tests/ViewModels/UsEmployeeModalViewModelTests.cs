using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class UsEmployeeModalViewModelTests : ModalViewModelTestBase
{
    private static UsEmployeeModalViewModel Opened()
    {
        var vm = new UsEmployeeModalViewModel();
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
}
