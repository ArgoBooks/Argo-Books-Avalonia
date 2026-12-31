using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie.Rates;
using ArgoBooks.Tests.Services.Payroll;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using ArgoBooks.ViewModels;
using Xunit;
using Corrib = ArgoBooks.Tests.Services.Payroll.Ie.IeSampleCompany;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The Irish employee window (design IE3 to IE5) on Corrib Bakehouse as of Friday 29 January 2027.</summary>
public class IeEmployeeModalViewModelTests : ModalViewModelTestBase, IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-ie-employee-window-" + Guid.NewGuid().ToString("N"));

    private readonly IePayrollRateService _rates;

    public IeEmployeeModalViewModelTests()
    {
        CompanyData sample = Corrib.Company();
        Company.Settings.Company.Name = "Corrib Bakehouse Limited";
        Company.Settings.Company.Country = "Ireland";
        Company.Settings.Localization.Currency = "EUR";
        Company.Settings.Company.IePayroll = sample.Settings.Company.IePayroll;
        Company.IePayrollFilings = sample.IePayrollFilings;
        Company.Employees.AddRange(sample.Employees);

        _rates = new IePayrollRateService(new UsCachePlatformService(_cache));
        _rates.GetAll();
    }

    public new void Dispose()
    {
        base.Dispose();
        if (Directory.Exists(_cache))
            Directory.Delete(_cache, recursive: true);
    }

    private static PayrollReleaseScope IrelandOn() => new(ireland: true);

    private Employee Staff(string id) => Company.Employees.Single(e => e.Id == id);

    private IeEmployeeModalViewModel Edit(string id)
    {
        var window = new IeEmployeeModalViewModel(Corrib.January29, _rates);
        window.OpenEdit(Staff(id));
        return window;
    }

    private IeEmployeeModalViewModel Add()
    {
        var window = new IeEmployeeModalViewModel(Corrib.January29, _rates);
        window.OpenAdd();
        return window;
    }

    private static void FillNewBaker(IeEmployeeModalViewModel window)
    {
        window.FirstName = "Seán";
        window.FamilyName = "Ó Sé";
        window.Started = new DateTimeOffset(new DateTime(2027, 2, 1));
        window.Rate = "31,200.00";
        window.RateFrom = new DateTimeOffset(new DateTime(2027, 2, 1));
        window.ContractedHours = "39";
    }

    [Fact]
    public void SiobhansDetailsShowDesignIe3()
    {
        using PayrollReleaseScope release = IrelandOn();
        IeEmployeeModalViewModel window = Edit(Corrib.SiobhanId);

        Assert.True(window.IsOpen);
        Assert.False(window.IsAdding);
        Assert.Equal("Edit employee: Siobhán Walsh", window.Title);
        Assert.Equal(("Siobhán", "Walsh"), (window.FirstName, window.FamilyName));
        Assert.Equal("0000003F", window.Ppsn);
        Assert.True(window.IsPpsnChecked);
        Assert.Equal("On their Public Services Card or a letter from Revenue.", window.PpsnHelp);
        Assert.Equal("4", window.EmploymentId);
        Assert.Equal(new DateTime(1995, 6, 14), window.DateOfBirth?.Date);
        Assert.Equal("Baker", window.JobTitle);
        Assert.Equal("Not a director", window.Directors[window.DirectorIndex]);
        Assert.Equal("Bank transfer", window.PaidBy[window.PaymentMethodIndex]);
        Assert.False(window.HasChanges);
    }

    [Fact]
    public void ABlankPpsnSaysTheyPayEmergencyTax()
    {
        using PayrollReleaseScope release = IrelandOn();
        IeEmployeeModalViewModel window = Edit(Corrib.SiobhanId);

        window.Ppsn = string.Empty;

        Assert.False(window.IsPpsnChecked);
        Assert.Equal("No PPSN: Siobhán pays emergency tax, and every submission carries their address and date of birth.", window.PpsnHelp);
    }

    [Fact]
    public void SiobhansTaxAndPrsiShowDesignIe4()
    {
        using PayrollReleaseScope release = IrelandOn();
        Corrib.RunWeeks(new IePayrollService(rates: _rates), Company);
        IeEmployeeModalViewModel window = Edit(Corrib.SiobhanId);

        Assert.True(window.HasRpn);
        Assert.Equal("RPN 2 · issued 15/12/2026 · imported 29/01/2027 08:40", window.RpnTitle);
        Assert.Equal(
        [
            ("Basis", "Cumulative"),
            ("Tax credits for the year", "€4,250.00"),
            ("Standard rate cut-off", "€46,500.00 at 20%, then 40%"),
            ("USC", "Ordinary: 0.5% to €12,012 · 2% to €30,300 · 3% to €70,044 · 8% above"),
            ("Earlier jobs this year", "Pay €0.00 · tax €0.00 · USC €0.00"),
            ("Local Property Tax", "€0.00"),
            ("Exclusion order", "No"),
        ], window.RpnFields.Select(f => (f.Label, f.Value)));
        Assert.Equal("This week (week 5): credits €81.74 and cut-off €894.24 a week, so €408.70 and €4,471.20 so far this year.", window.ThisWeekLine);
        Assert.Equal("A", window.PrsiClasses[window.PrsiClassIndex]);
        Assert.Equal("Last pay: A1, 1 week: €28.28 from Siobhán, €74.10 from you.", window.LastPayLine);
        Assert.False(window.PrsiExempt);
        Assert.Equal("State Pension (Contributory): No, from the RPN", window.StatePensionLine);
    }

    [Fact]
    public void NiamhWithoutAnRpnIsOnEmergencyTax()
    {
        using PayrollReleaseScope release = IrelandOn();
        IeEmployeeModalViewModel window = Edit(Corrib.NiamhId);

        Assert.False(window.HasRpn);
        Assert.Equal("No RPN yet. Until Revenue issues one, Niamh pays emergency tax.", window.NoRpnText);
        Assert.Empty(window.RpnFields);
    }

    [Fact]
    public void AoifesCompanyCarShowsDesignIe5sSum()
    {
        using PayrollReleaseScope release = IrelandOn();
        IeEmployeeModalViewModel window = Edit(Corrib.AoifeId);

        Assert.Equal("S", window.PrsiClasses[window.PrsiClassIndex]);
        Assert.False(window.HasPensions);
        Assert.True(window.HasCar);
        Assert.True(window.IsElectric);
        Assert.Equal("Emissions category A1 (0 g/km)", window.CarCategoryLine);
        Assert.Equal("Aoife pays you towards it", window.CarPaysLabel);
        Assert.Equal(
            "€42,000 less €5,000 (2027 reduction) less €10,000 (electric car) = €27,000 × 15% = €4,050.00 a year, €337.50 added to each monthly pay.",
            window.CarSum);
        Assert.Equal("0 of 5 used · €0.00 of €1,500.00 tax free", window.SmallBenefitsLine);
    }

    [Fact]
    public void ChangingTheCarsPaymentsWorksTheSumOutAgain()
    {
        using PayrollReleaseScope release = IrelandOn();
        IeEmployeeModalViewModel window = Edit(Corrib.AoifeId);

        window.CarEmployeePays = "1,200.00";

        Assert.Equal(
            "€42,000 less €5,000 (2027 reduction) less €10,000 (electric car) = €27,000 × 15% less €1,200.00 paid by Aoife = €2,850.00 a year, €237.50 added to each monthly pay.",
            window.CarSum);
        Assert.True(window.HasChanges);
    }

    [Fact]
    public void ANewEmployeeGetsTheNextFreeEmploymentId()
    {
        using PayrollReleaseScope release = IrelandOn();
        IeEmployeeModalViewModel window = Add();

        Assert.True(window.IsAdding);
        Assert.Equal("Add employee", window.Title);
        Assert.Equal("9", window.EmploymentId);
        Assert.Equal("A", window.PrsiClasses[window.PrsiClassIndex]);

        window.DirectorIndex = (int)IeDirector.Proprietary;
        Assert.Equal("S", window.PrsiClasses[window.PrsiClassIndex]);
    }

    [Fact]
    public void ValidationJumpsToTheTabWithTheProblem()
    {
        using PayrollReleaseScope release = IrelandOn();
        IeEmployeeModalViewModel window = Add();
        int before = Company.Employees.Count;

        window.SelectedTab = 3;
        window.SaveCommand.Execute(null);

        Assert.True(window.IsOpen);
        Assert.Equal(0, window.SelectedTab);
        Assert.Equal("Enter the first name.", window.FirstNameError);
        Assert.Equal("Enter the family name.", window.FamilyNameError);
        Assert.Equal("Enter the date they started.", window.StartedError);

        FillNewBaker(window);
        window.Ppsn = "1234567A";
        window.SaveCommand.Execute(null);
        Assert.Equal("The check letter doesn't match the digits. Check it against their Public Services Card.", window.PpsnError);

        window.Ppsn = "12345T";
        window.SaveCommand.Execute(null);
        Assert.Equal("A PPSN is 7 digits and 1 or 2 letters, like 1234567T or 1234567TA.", window.PpsnError);

        window.Ppsn = "1234567T";
        window.Rate = string.Empty;
        window.SaveCommand.Execute(null);
        Assert.Equal(string.Empty, window.PpsnError);
        Assert.Equal(1, window.SelectedTab);
        Assert.Equal("Enter the yearly salary.", window.PayError);

        window.Rate = "31,200.00";
        window.EarlierTax = "lots";
        window.SaveCommand.Execute(null);
        Assert.Equal(4, window.SelectedTab);
        Assert.Equal("Enter amounts as numbers, like 1,250.00.", window.EarlierError);
        Assert.Equal(before, Company.Employees.Count);
    }

    [Fact]
    public void APpsnAndEmploymentIdPairAlreadyUsedIsRefused()
    {
        using PayrollReleaseScope release = IrelandOn();
        IeEmployeeModalViewModel window = Add();
        FillNewBaker(window);
        window.Ppsn = "0000003F";
        window.EmploymentId = "4";

        window.SaveCommand.Execute(null);

        Assert.True(window.IsOpen);
        Assert.Equal(0, window.SelectedTab);
        Assert.Equal("Siobhán Walsh already has this PPSN and Employment ID. Give this job its own Employment ID.", window.EmploymentIdError);

        window.EmploymentId = "9";
        window.SaveCommand.Execute(null);

        Assert.False(window.IsOpen);
        Assert.Equal(2, Company.Employees.Count(e => e.Ie?.Ppsn == "0000003F"));
    }

    [Fact]
    public void AddingWritesTheIrishDetailsWithAnUndoStep()
    {
        using PayrollReleaseScope release = IrelandOn();
        IeEmployeeModalViewModel window = Add();
        FillNewBaker(window);
        window.Street = "4 Quay Street";
        window.Town = "Galway";
        window.County = "Galway";
        window.Eircode = "h91 x2y3";
        window.Iban = "IE29 AIBK 9311 5212 3456 78";
        var saved = 0;
        window.EmployeeSaved += (_, _) => saved++;

        window.SaveCommand.Execute(null);

        Assert.False(window.IsOpen);
        Assert.Equal(1, saved);
        Employee sean = Company.Employees.Single(e => e.Name == "Seán Ó Sé");
        IeEmployee ie = sean.Ie!;
        Assert.Equal(("Seán", "Ó Sé", "9"), (ie.FirstName, ie.FamilyName, ie.EmploymentId));
        Assert.Equal("ARGO-1", ie.EmployerReference);
        Assert.Equal(PayFrequency.Weekly, sean.PayFrequency);
        Assert.Equal(PayType.Salary, sean.PayType);
        Assert.Equal(new DateTime(2027, 2, 1), sean.StartDate);
        Assert.Equal(31_200m, Assert.Single(ie.Salaries).Amount);
        Assert.Equal(39m, ie.ContractedHoursPerWeek);
        Assert.Equal(["4 Quay Street", "Galway"], ie.AddressLines);
        Assert.Equal(("Galway", "H91 X2Y3"), (ie.County, ie.Eircode));
        Assert.Equal("IE29AIBK93115212345678", ie.Iban);
        Assert.Equal(IePrsiClass.A, ie.PrsiClass);
        Assert.Equal(string.Empty, sean.Notes);

        Undo();
        Assert.DoesNotContain(Company.Employees, e => e.Name == "Seán Ó Sé");

        Redo();
        Assert.Contains(Company.Employees, e => e.Name == "Seán Ó Sé");
    }

    [Fact]
    public void ASavedIbanShowsInGroupsOfFour()
    {
        using PayrollReleaseScope release = IrelandOn();
        Staff(Corrib.SiobhanId).Ie!.Iban = "IE29AIBK93115212345678";

        IeEmployeeModalViewModel window = Edit(Corrib.SiobhanId);

        Assert.Equal("IE29 AIBK 9311 5212 3456 78", window.Iban);
        Assert.True(window.IsIbanChecked);
    }

    [Fact]
    public void EditingSiobhanSavesInPlaceAndUndoes()
    {
        using PayrollReleaseScope release = IrelandOn();
        Employee siobhan = Staff(Corrib.SiobhanId);
        IeEmployeeModalViewModel window = Edit(Corrib.SiobhanId);

        window.JobTitle = "Head baker";
        window.PrsiExempt = true;
        window.ExemptReasonIndex = (int)IePrsiExemptReason.PostedWorkerOtherNotification;
        window.AddSmallBenefitCommand.Execute(null);
        window.SmallBenefits[0].Description = "Christmas voucher";
        window.SmallBenefits[0].Amount = "300.00";
        Assert.Equal("1 of 5 used · €300.00 of €1,500.00 tax free", window.SmallBenefitsLine);
        window.SaveCommand.Execute(null);

        Assert.False(window.IsOpen);
        Assert.Same(siobhan, Staff(Corrib.SiobhanId));
        Assert.Equal("Head baker", siobhan.Ie!.JobTitle);
        Assert.True(siobhan.Ie.PrsiExempt);
        Assert.Equal(IePrsiExemptReason.PostedWorkerOtherNotification, siobhan.Ie.PrsiExemptReason);
        Assert.Equal(300m, Assert.Single(siobhan.Ie.SmallBenefits).Amount);
        Assert.Equal("2", siobhan.Ie.Rpn!.RpnNumber);

        Undo();
        Assert.Equal("Baker", siobhan.Ie!.JobTitle);
        Assert.False(siobhan.Ie.PrsiExempt);
        Assert.Empty(siobhan.Ie.SmallBenefits);

        Redo();
        Assert.Equal("Head baker", siobhan.Ie!.JobTitle);
    }

    [Fact]
    public void AddingAPensionChecksItsTracingNumber()
    {
        using PayrollReleaseScope release = IrelandOn();
        IeEmployeeModalViewModel window = Edit(Corrib.SiobhanId);

        window.AddPensionCommand.Execute(null);
        Assert.True(window.HasPensions);
        IePensionRow pension = window.Pensions.Single();
        pension.TypeIndex = (int)IePensionType.Prsa;
        pension.Provider = "Irish Life";
        pension.TracingNumber = "XY12";
        pension.EmployeeAmount = "5";
        window.SaveCommand.Execute(null);

        Assert.Equal(3, window.SelectedTab);
        Assert.Equal("A pension tracing number is PB and up to 6 digits, like PB123456.", window.PensionError);

        pension.TracingNumber = "pb123456";
        window.SaveCommand.Execute(null);

        Assert.False(window.IsOpen);
        IePension saved = Assert.Single(Staff(Corrib.SiobhanId).Ie!.Pensions);
        Assert.Equal((IePensionType.Prsa, "PB123456", 5m, IeAmountKind.Percent), (saved.Type, saved.TracingNumber, saved.EmployeeAmount, saved.EmployeeKind));
    }

    [Fact]
    public void ABelowMinimumWageRateIsFlagged()
    {
        using PayrollReleaseScope release = IrelandOn();
        IeEmployeeModalViewModel window = Edit(Corrib.DarraghId);

        Assert.True(window.IsHourly);
        Assert.False(window.IsBelowMinimumWage);

        window.Rate = "12.00";

        Assert.True(window.IsBelowMinimumWage);
        Assert.StartsWith("€12.00 an hour is below the minimum wage of ", window.MinimumWageLine);
    }
}
