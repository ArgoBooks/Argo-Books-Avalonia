using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using ArgoBooks.Tests.Services.Payroll.Us;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class EarlierThisYearTests : ModalViewModelTestBase
{
    private static PayrollModalsViewModel CanadianOpened()
    {
        var vm = new PayrollModalsViewModel();
        vm.OpenAddEmployeeModal();
        vm.Name = "Dana Smith";
        vm.PayRate = "52000";
        return vm;
    }

    private static UsEmployeeModalViewModel UsOpened()
    {
        UsPayrollRateService.Shared.GetAll();
        var vm = new UsEmployeeModalViewModel(UsTestPayroll.Areas());
        vm.OpenAdd();
        vm.Name = "Dana Smith";
        vm.PayRate = "52000";
        return vm;
    }

    [Fact]
    public void CanadianEarlierThisYearSaves()
    {
        var vm = CanadianOpened();
        vm.EarlierPaidUpTo = new DateTimeOffset(new DateTime(2027, 3, 31));
        vm.EarlierCpp = "1,200.50";

        vm.SaveEmployeeCommand.Execute(null);

        EarlierThisYear saved = Assert.IsType<EarlierThisYear>(Assert.Single(Company.Employees).EarlierThisYear);
        Assert.Equal(2027, saved.Year);
        Assert.Equal(new DateTime(2027, 3, 31), saved.PaidThrough);
        Assert.Equal(1200.50m, saved.Cpp);
    }

    [Fact]
    public void CanadianSaveCanBeUndone()
    {
        var vm = CanadianOpened();
        vm.SaveEmployeeCommand.Execute(null);
        var employee = Company.Employees.Single();

        vm.OpenEditEmployeeModal(employee);
        vm.EarlierPaidUpTo = new DateTimeOffset(new DateTime(2027, 3, 31));
        vm.EarlierEi = "300";
        vm.SaveEmployeeCommand.Execute(null);
        Assert.Equal(300m, employee.EarlierThisYear!.Ei);

        Undo();
        Assert.Null(employee.EarlierThisYear);
    }

    [Fact]
    public void CanadianFieldsLoadBackOnEdit()
    {
        var vm = CanadianOpened();
        vm.EarlierPaidUpTo = new DateTimeOffset(new DateTime(2027, 3, 31));
        vm.EarlierFederalTax = "500";
        vm.SaveEmployeeCommand.Execute(null);

        var again = new PayrollModalsViewModel();
        again.OpenEditEmployeeModal(Company.Employees.Single());

        Assert.Equal(new DateTime(2027, 3, 31), again.EarlierPaidUpTo!.Value.DateTime);
        Assert.Equal(500m, decimal.Parse(again.EarlierFederalTax));
    }

    [Fact]
    public void CanadianBadAmountBlocksSave()
    {
        var vm = CanadianOpened();
        vm.EarlierPaidUpTo = new DateTimeOffset(new DateTime(2027, 3, 31));
        vm.EarlierCpp = "abc";

        vm.SaveEmployeeCommand.Execute(null);

        Assert.Empty(Company.Employees);
        Assert.NotEmpty(vm.EarlierError);
    }

    [Fact]
    public void QpipRowShowsOnlyForQuebec()
    {
        var vm = CanadianOpened();
        vm.Province = "ON";
        Assert.False(vm.ShowEarlierQpip);
        vm.Province = "QC";
        Assert.True(vm.ShowEarlierQpip);
    }

    [Fact]
    public void EmptySectionSavesNull()
    {
        var vm = CanadianOpened();
        vm.SaveEmployeeCommand.Execute(null);
        Assert.Null(Assert.Single(Company.Employees).EarlierThisYear);
    }

    [Fact]
    public void UsRowsFollowEmployeeTaxes()
    {
        var vm = UsOpened();
        vm.WorkState = "PA";
        vm.WorkZip = "19103";

        var codes = vm.EarlierTaxRows.Select(r => r.Code).ToList();
        Assert.Contains("federal", codes);
        Assert.Contains("social-security", codes);
        Assert.Contains("medicare", codes);
        Assert.Contains("futa", codes);
        Assert.Contains("state:PA", codes);
        Assert.Contains("sui:PA", codes);
        Assert.Contains("local:PA-510101", codes);
    }

    [Fact]
    public void UsDeductionRowsFollowDeductions()
    {
        var vm = UsOpened();
        vm.AddDeductionCommand.Execute(null);
        Assert.Equal([UsDeductionKind.Traditional401k], vm.EarlierDeductionRows.Select(r => r.Kind).ToList());
    }

    [Fact]
    public void UsEarlierThisYearSavesAndLoadsBack()
    {
        var vm = UsOpened();
        vm.WorkState = "PA";
        vm.WorkZip = "19103";
        vm.AddDeductionCommand.Execute(null);
        vm.EarlierPaidUpTo = new DateTimeOffset(new DateTime(2027, 2, 28));
        vm.EarlierGrossPay = "10000";
        var federal = vm.EarlierTaxRows.Single(r => r.Code == "federal");
        federal.TaxableWages = "9000";
        federal.Withheld = "800.25";
        vm.EarlierDeductionRows.Single().Amount = "600";

        vm.SaveCommand.Execute(null);

        EarlierThisYear saved = Assert.IsType<EarlierThisYear>(Assert.Single(Company.Employees).EarlierThisYear);
        Assert.Equal(2027, saved.Year);
        Assert.Equal(10000m, saved.GrossPay);
        var tax = Assert.Single(saved.UsTaxes, t => t.Code == "federal");
        Assert.Equal(9000m, tax.TaxableWages);
        Assert.Equal(800.25m, tax.Withheld);
        Assert.Equal(600m, Assert.Single(saved.UsDeductions).Amount);

        var again = new UsEmployeeModalViewModel(UsTestPayroll.Areas());
        again.OpenEdit(Company.Employees.Single());
        Assert.Equal("800.25", again.EarlierTaxRows.Single(r => r.Code == "federal").Withheld);
        Assert.Equal("10000", again.EarlierGrossPay);
    }

    [Fact]
    public void UsBadAmountBlocksSaveAndJumpsToTab()
    {
        var vm = UsOpened();
        vm.WorkState = "PA";
        vm.EarlierPaidUpTo = new DateTimeOffset(new DateTime(2027, 2, 28));
        vm.EarlierTaxRows.First().Withheld = "abc";

        vm.SaveCommand.Execute(null);

        Assert.Empty(Company.Employees);
        Assert.Equal(4, vm.SelectedTabIndex);
        Assert.NotEmpty(vm.EarlierError);
    }

    [Fact]
    public void EarlierTipBoxesSaveAndReload()
    {
        var vm = UsOpened();
        vm.WorkState = "PA";
        vm.WorkZip = "19103";
        vm.EarlierPaidUpTo = new DateTimeOffset(new DateTime(2027, 5, 15));
        vm.EarlierGrossPay = "10000";
        vm.EarlierTipsReported = "900";
        vm.EarlierSocialSecurityTips = "800";
        vm.EarlierUncollectedSocialSecurity = "12";
        vm.EarlierUncollectedMedicare = "3";
        vm.EarlierQuarterGrossPay = "2000";
        vm.EarlierQuarterTipsReported = "400";
        vm.EarlierQuarterSocialSecurityTips = "350";
        vm.EarlierQuarterUncollectedSocialSecurity = "5.25";
        vm.EarlierQuarterUncollectedMedicare = "1.25";

        vm.SaveCommand.Execute(null);

        EarlierThisYear saved = Assert.IsType<EarlierThisYear>(Assert.Single(Company.Employees).EarlierThisYear);
        Assert.Equal((900m, 800m, 12m, 3m),
            (saved.UsTipsReported, saved.UsSocialSecurityTips, saved.UsUncollectedSocialSecurity, saved.UsUncollectedMedicare));
        UsEarlierQuarter quarter = Assert.IsType<UsEarlierQuarter>(saved.UsQuarter);
        Assert.Equal((400m, 350m, 5.25m, 1.25m),
            (quarter.UsTipsReported, quarter.UsSocialSecurityTips, quarter.UsUncollectedSocialSecurity, quarter.UsUncollectedMedicare));

        var again = new UsEmployeeModalViewModel(UsTestPayroll.Areas());
        again.OpenEdit(Company.Employees.Single());
        Assert.Equal(("900", "800", "12", "3"),
            (again.EarlierTipsReported, again.EarlierSocialSecurityTips, again.EarlierUncollectedSocialSecurity, again.EarlierUncollectedMedicare));
        Assert.Equal(("400", "350", "5.25", "1.25"),
            (again.EarlierQuarterTipsReported, again.EarlierQuarterSocialSecurityTips, again.EarlierQuarterUncollectedSocialSecurity,
                again.EarlierQuarterUncollectedMedicare));
        Assert.False(again.HasChanges);

        again.EarlierUncollectedMedicare = "4";
        Assert.True(again.HasChanges);
        again.EarlierUncollectedMedicare = "3";
        again.EarlierQuarterSocialSecurityTips = "300";
        Assert.True(again.HasChanges);
    }

    [Fact]
    public void EarlierTipsAloneStillAskForTheDate()
    {
        var vm = UsOpened();
        vm.WorkState = "PA";
        vm.EarlierTipsReported = "100";

        vm.SaveCommand.Execute(null);

        Assert.Empty(Company.Employees);
        Assert.NotEmpty(vm.EarlierPaidUpToError);
    }

    [Fact]
    public void EarlierTipsCannotExceedGross()
    {
        var vm = UsOpened();
        vm.WorkState = "PA";
        vm.EarlierPaidUpTo = new DateTimeOffset(new DateTime(2027, 3, 31));
        vm.EarlierGrossPay = "1000";
        vm.EarlierSocialSecurityTips = "1200";

        vm.SaveCommand.Execute(null);

        Assert.Empty(Company.Employees);
        Assert.Equal(4, vm.SelectedTabIndex);
        Assert.Equal("Tips can't be more than the gross pay, which includes them.", vm.EarlierError);
    }

    [Fact]
    public void EarlierQuarterTipsCannotExceedTheYears()
    {
        var vm = UsOpened();
        vm.WorkState = "PA";
        vm.EarlierPaidUpTo = new DateTimeOffset(new DateTime(2027, 5, 15));
        vm.EarlierGrossPay = "10000";
        vm.EarlierSocialSecurityTips = "300";
        vm.EarlierQuarterGrossPay = "2000";
        vm.EarlierQuarterSocialSecurityTips = "400";

        vm.SaveCommand.Execute(null);

        Assert.Empty(Company.Employees);
        Assert.Equal("The amounts paid this quarter can't be more than the year's.", vm.EarlierError);
    }

    [Fact]
    public void EarlierQuarterTipBoxesAreTypedNotWorkedOut()
    {
        var vm = UsOpened();
        vm.WorkState = "PA";
        vm.EarlierPaidUpTo = new DateTimeOffset(new DateTime(2027, 5, 15));
        vm.EarlierGrossPay = "10000";
        vm.EarlierUncollectedSocialSecurity = "20";
        vm.EarlierQuarterGrossPay = "2000";

        vm.SaveCommand.Execute(null);

        Assert.Empty(Company.Employees);
        Assert.Equal("Enter the tips and uncollected tax from this quarter, or 0 if there were none.", vm.EarlierError);

        vm.EarlierQuarterUncollectedSocialSecurity = "0";
        vm.SaveCommand.Execute(null);

        UsEarlierQuarter quarter = Assert.IsType<UsEarlierQuarter>(Assert.Single(Company.Employees).EarlierThisYear!.UsQuarter);
        Assert.Equal((0m, 0m, 0m, 0m),
            (quarter.UsTipsReported, quarter.UsSocialSecurityTips, quarter.UsUncollectedSocialSecurity, quarter.UsUncollectedMedicare));
    }

    [Fact]
    public void UsEmptySectionSavesNull()
    {
        var vm = UsOpened();
        vm.WorkState = "PA";
        vm.SaveCommand.Execute(null);
        Assert.Null(Assert.Single(Company.Employees).EarlierThisYear);
    }
}
