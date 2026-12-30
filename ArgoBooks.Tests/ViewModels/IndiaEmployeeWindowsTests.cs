using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India.Rates;
using ArgoBooks.Tests.Services.Payroll.India;
using ArgoBooks.Tests.Services.Payroll.India.Rates;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using ArgoBooks.ViewModels;
using Xunit;
using CoreComponent = ArgoBooks.Core.Models.Payroll.India.IndiaSalaryComponent;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The India employee window, payroll setup and salary components on the sample shop's staff, as section 3 of the design gives them.</summary>
public class IndiaEmployeeWindowsTests : ModalViewModelTestBase
{
    private static readonly DateTime January = new(2027, 1, 15);

    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-india-windows-" + Guid.NewGuid().ToString("N"));

    public IndiaEmployeeWindowsTests()
    {
        var staff = IndiaSampleStaff.Company();
        Company.Settings.Company.Country = "India";
        Company.Settings.Company.ProvinceState = "MH";
        Company.Settings.Company.City = "Pune";
        Company.Settings.Localization.Currency = "INR";
        Company.Settings.Localization.DateFormat = "DD/MM/YYYY";
        Company.Settings.Company.IndiaPayroll = new IndiaPayrollSetup();
        Company.Employees.AddRange(staff.Employees);
        foreach (Employee e in Company.Employees)
            e.Address.City = "Pune";
    }

    private IndiaPayrollRateService Rates(IndiaPayrollRateTable? table = null)
    {
        IndiaPayrollRateService rates = table == null
            ? new IndiaPayrollRateService(new UsCachePlatformService(_cache))
            : new IndiaPayrollRateService(new UsCachePlatformService(_cache), IndiaRateTestData.Embedded(table), _ => []);
        rates.GetAll();
        return rates;
    }

    private Employee Staff(string name) => Company.Employees.Single(e => e.Name == name);

    private IndiaEmployeeModalViewModel Window(IndiaPayrollRateTable? table = null) => new(Rates(table), January);

    /// <summary>Priya's April to December pay, as recorded runs: ₹1,25,000 with PF 3,000, Professional Tax 200 and TDS 8,125 each month.</summary>
    private void PayPriyaAprilToDecember()
    {
        Employee priya = Staff("Priya Kulkarni");
        foreach (DateTime payDate in IndiaTaxTestData.MonthsBefore(new DateTime(2027, 1, 31)))
        {
            PayRunLine line = IndiaTaxTestData.Paid(priya, 1_25_000m, 8_125m, pf: 3_000m, pt: 200m);
            line.India!.WageMonth = new DateTime(payDate.Year, payDate.Month, 1);
            Company.PayRuns.Add(new PayRun
            {
                Id = $"PR-{payDate:yyyyMM}", PayDate = payDate, PeriodStart = new DateTime(payDate.Year, payDate.Month, 1), PeriodEnd = payDate,
                Status = PayRunStatus.Approved, Lines = [line],
            });
        }
    }

    [Fact]
    public void PriyasSalaryTabShowsTheDesignsFigures()
    {
        var window = Window();
        window.OpenEdit(Staff("Priya Kulkarni"));

        Assert.True(window.IsOpen);
        Assert.Equal("Edit employee: Priya Kulkarni", window.Title);
        Assert.Equal(["Basic", "House rent allowance", "Special allowance"], window.SalaryRows.Select(r => r.Name));
        Assert.Equal(["62,500.00", "25,000.00", "37,500.00"], window.SalaryRows.Select(r => r.Monthly));
        Assert.Equal(new IndiaFigureRow("Gross pay", "1,25,000.00", "15,00,000.00"), window.Gross);
        Assert.Equal(new IndiaFigureRow("Employer PF, EDLI and admin", "3,250.00", "39,000.00"), window.EmployerPf);
        Assert.Equal(new IndiaFigureRow("Cost to company (CTC)", "1,28,250.00", "15,39,000.00"), window.CostToCompany);
        Assert.False(window.HasEmployerEsi);
        Assert.Equal("Code wages ₹1,00,000 a month. Left-out items are 20% of pay, under half.", window.CodeWagesNote);
        Assert.Equal("Earlier salaries: 15/07/2024 ₹1,10,000 a month", window.EarlierSalaries);
        Assert.Equal("Used for the HRA rule: Pune is one of the eight cities where 50% of salary counts.", window.CityHelp);
        Assert.Equal("Maharashtra's Professional Tax is different for women.", window.GenderHelp);
    }

    [Fact]
    public void KarnatakasCentralArmedPoliceReasonHasItsOwnLabel()
    {
        var window = Window();
        window.OpenEdit(Staff("Rahul Patil"));
        window.WorkStateIndex = window.WorkStates.ToList().FindIndex(s => s.Value == "KA");

        Assert.Equal(window.PtReasons.Count, window.PtReasons.Select(r => r.Label).Distinct().Count());
        Assert.Equal("Member of a central armed police force",
            window.PtReasons.Single(r => r.Value == IndiaPtExemptReason.CentralArmedPolice).Label);
    }

    [Fact]
    public void ATamilNaduVillagePanchayatListsItsOwnExemptionReasons()
    {
        var window = Window();
        window.OpenEdit(Staff("Rahul Patil"));
        window.WorkStateIndex = window.WorkStates.ToList().FindIndex(s => s.Value == "TN");
        Assert.Contains(window.PtReasons, r => r.Value == IndiaPtExemptReason.CentralArmedPolice);

        window.LocalBodyIndex = window.LocalBodies.ToList().FindIndex(b => b.Value == "village-panchayat");

        Assert.DoesNotContain(window.PtReasons, r => r.Value == IndiaPtExemptReason.CentralArmedPolice);
        Assert.Contains(window.PtReasons, r => r.Value == IndiaPtExemptReason.Other);
    }

    [Fact]
    public void TheBusinessesLocalBodySetsTheReasonsForSomeoneWithNoneOfTheirOwn()
    {
        Company.Settings.Company.IndiaPayroll!.StateLevies.ProfessionalTaxLocalBodies["TN"] = "village-panchayat";
        var window = Window();
        window.OpenEdit(Staff("Rahul Patil"));
        window.WorkStateIndex = window.WorkStates.ToList().FindIndex(s => s.Value == "TN");

        Assert.Equal(0, window.LocalBodyIndex);
        Assert.DoesNotContain(window.PtReasons, r => r.Value == IndiaPtExemptReason.CentralArmedPolice);
    }

    [Fact]
    public void PriyasTaxCardMatchesTheDesign()
    {
        PayPriyaAprilToDecember();
        Employee priya = Staff("Priya Kulkarni");
        priya.India!.Pan = "BQKPK7723L";
        priya.India.TaxYears.Add(new IndiaTaxYearDetails
        {
            TaxYear = "2026-27",
            Declarations = new IndiaTaxDeclarations
            {
                Savings = new Core.Models.Payroll.India.IndiaTaxDeclaration { Amount = 50_000m, ProofReceived = true },
                HealthInsurance = new Core.Models.Payroll.India.IndiaTaxDeclaration { Amount = 25_000m, ProofReceived = true },
            },
        });

        var window = Window();
        window.OpenEdit(priya);

        Assert.Equal("Tax for 2026-27, new regime", window.TaxCardTitle);
        Assert.Contains(new IndiaEmployeeTaxLine("Salary for the year", "15,00,000.00"), window.TaxCardLines);
        Assert.Contains(new IndiaEmployeeTaxLine("Standard deduction", "-75,000.00"), window.TaxCardLines);
        Assert.Contains(new IndiaEmployeeTaxLine("Taxable income", "14,25,000.00", true), window.TaxCardLines);
        Assert.Contains(new IndiaEmployeeTaxLine("Tax", "93,750.00"), window.TaxCardLines);
        Assert.Contains(new IndiaEmployeeTaxLine("Health and education cess (4%)", "3,750.00"), window.TaxCardLines);
        Assert.Contains(new IndiaEmployeeTaxLine("Tax for the year", "97,500.00", true), window.TaxCardLines);
        Assert.Contains(new IndiaEmployeeTaxLine("Taken April to December", "73,125.00"), window.TaxCardLines);
        Assert.Equal(new IndiaEmployeeTaxLine("Each month for the rest of the year", "8,125.00", true), window.TaxCardLines[^1]);
        Assert.Equal("The old regime would be ₹2,21,990 with what she's declared.", window.TaxCardNote);
        Assert.Equal(["50,000.00", "25,000.00"], window.Declarations.Where(d => d.Amount > 0m).Select(d => d.Declared));
    }

    [Fact]
    public void WithoutAPanTheCardSaysTwentyPercent()
    {
        PayPriyaAprilToDecember();
        var window = Window();
        window.OpenEdit(Staff("Priya Kulkarni"));

        Assert.Equal("No PAN: tax is taken at 20% or the slab rate, whichever is higher.", window.TaxCardNote);
    }

    [Fact]
    public void SnehaIsCoveredByEverything()
    {
        var window = Window();
        window.OpenEdit(Staff("Sneha Joshi"));

        Assert.True(window.IsPfMember);
        Assert.True(window.InPensionScheme);
        Assert.True(window.IsEsiCovered);
        Assert.Equal("Covered until 31 March 2027. Argo Books checks her wages again in April.", window.EsiNote);
        Assert.Equal(new IndiaFigureRow("Employer PF, EDLI and admin", "2,016.00", "24,192.00"), window.EmployerPf);
        Assert.True(window.HasEmployerEsi);
        Assert.Equal(new IndiaFigureRow("Employer ESI", "504.00", "6,048.00"), window.EmployerEsi);
        Assert.Equal("Professional Tax · Maharashtra", window.ProfessionalTaxTitle);
        Assert.Equal("Nil: women earning up to ₹25,000 a month pay none.", window.ProfessionalTaxNote);
        Assert.Equal("Labour Welfare Fund · Maharashtra", window.WelfareFundTitle);
        Assert.Equal("₹25 from June and December pay.", window.WelfareFundNote);
        Assert.Equal("Due if she leaves after 5 years of service: from 1 February 2030.", window.GratuityNote);
        Assert.Equal("New members earning over ₹25,000 when they join aren't in the pension scheme.", window.PensionNote);
        Assert.Equal(string.Empty, window.PfExcludedNote);
        Assert.Equal(string.Empty, window.ProfessionalTaxWarning);
    }

    [Fact]
    public void AStateWhoseFiguresNobodyHasCheckedAsksYouToConfirmThem()
    {
        Employee sneha = Staff("Sneha Joshi");
        sneha.Province = "ML";
        var window = Window();
        window.OpenEdit(sneha);

        Assert.Equal("Argo Books hasn't checked Meghalaya's Professional Tax figures on an official page yet. Confirm them before you pay.",
            window.ProfessionalTaxWarning);
    }

    [Fact]
    public void RahulPaysProfessionalTaxButIsOutsideTheWelfareFund()
    {
        var window = Window();
        window.OpenEdit(Staff("Rahul Patil"));

        Assert.Equal("₹200 a month, and ₹300 in February.", window.ProfessionalTaxNote);
        Assert.True(window.IsManagerOrSupervisor);
        Assert.Equal(0, window.RoleIndex);
        Assert.Equal("Not covered, so none is taken.", window.WelfareFundNote);
        Assert.False(window.IsEsiCovered);
        Assert.Equal("Not covered: Code wages are over ₹21,000 a month.", window.EsiNote);
    }

    [Fact]
    public void ANewHireOverTheCeilingIsAnExcludedEmployeeOutsideThePensionScheme()
    {
        var window = Window();
        window.OpenAdd();
        window.FirstName = "Anil";
        window.DateJoined = new DateTimeOffset(new DateTime(2027, 1, 4));
        window.SalaryRows[0].Monthly = "40,000";

        Assert.True(window.IsPfMember);
        Assert.False(window.InPensionScheme);
        Assert.Contains("\"excluded employee\" under paragraph 2(f)(i) of the EPF Scheme", window.PfExcludedNote);
        Assert.StartsWith("Earning over ₹25,000 when joining makes Anil", window.PfExcludedNote);

        window.SalaryRows[0].Monthly = "20,000";

        Assert.True(window.InPensionScheme);
        Assert.Equal(string.Empty, window.PfExcludedNote);
    }

    [Fact]
    public void AnEmployeeAlreadyInPfIsNotCalledAnExcludedEmployee()
    {
        var window = Window();
        window.OpenEdit(Staff("Priya Kulkarni"));

        Assert.Equal(string.Empty, window.PfExcludedNote);
        Assert.False(window.InPensionScheme);
    }

    [Fact]
    public void SavingANewEmployeeAddsThemWithUndo()
    {
        var window = Window();
        int saved = 0;
        window.EmployeeSaved += (_, _) => saved++;
        window.OpenAdd();
        Assert.Equal("Maharashtra", window.WorkStates[window.WorkStateIndex].Label);

        window.FirstName = "Anita";
        window.LastName = "Deshpande";
        window.GenderIndex = 1;
        window.FatherOrSpouse = "Mohan Deshpande";
        window.DateJoined = new DateTimeOffset(new DateTime(2027, 1, 4));
        window.JobTitle = "Accounts assistant";
        window.EmploymentIndex = 1;
        window.ContractEnds = new DateTimeOffset(new DateTime(2027, 12, 31));
        window.Pan = "ABCPD1234E";
        window.Ifsc = "HDFC0000123";
        window.UnusedLeave = "2";
        window.SalaryRows[0].Monthly = "12,000";
        window.SalaryRows[1].Monthly = "4,000";
        window.SalaryRows[2].Monthly = "4,000";
        window.Uan = "101876543299";
        window.PtExempt = true;
        window.PtReasonIndex = window.PtReasons.ToList().FindIndex(r => r.Value == IndiaPtExemptReason.ArmedForces);
        window.IsNewRegime = false;
        window.Declarations.Single(d => d.Key == "savings").Declared = "30,000";
        window.SaveCommand.Execute(null);

        Assert.False(window.IsOpen);
        Assert.Equal(1, saved);
        Employee anita = Company.Employees.Single(e => e.Name == "Anita Deshpande");
        Assert.Equal("MH", anita.Province);
        Assert.Equal(PayFrequency.Monthly, anita.PayFrequency);
        Assert.Equal(2_40_000m, anita.PayRate);
        Assert.Equal(new DateTime(2027, 1, 4), anita.StartDate);
        Assert.Equal("Pune", anita.Address.City);
        IndiaEmployee india = anita.India!;
        Assert.Equal(IndiaGender.Female, india.Gender);
        Assert.Equal("Mohan Deshpande", india.FatherOrSpouseName);
        Assert.Equal(IndiaEmploymentKind.FixedTerm, india.Employment);
        Assert.Equal(new DateTime(2027, 12, 31), india.ContractEnds);
        Assert.Equal("ABCPD1234E", india.Pan);
        Assert.Equal(2m, india.UnusedLeaveDays);
        IndiaSalary salary = Assert.Single(india.Salaries);
        Assert.Equal(new DateTime(2027, 1, 4), salary.From);
        Assert.Equal(20_000m, salary.MonthlyGross);
        Assert.True(india.PfMember);
        Assert.True(india.InPensionScheme);
        Assert.True(india.StateLevies.ProfessionalTaxExempt);
        Assert.Equal(IndiaPtExemptReason.ArmedForces, india.StateLevies.ProfessionalTaxExemptReason);
        Assert.Equal(IndiaTaxRegime.Old, india.TaxRegime);
        Assert.Equal(30_000m, india.TaxYear("2026-27")!.Declarations.Savings.Amount);

        Undo();
        Assert.DoesNotContain(Company.Employees, e => e.Name == "Anita Deshpande");
        Redo();
        Assert.Contains(Company.Employees, e => e.Name == "Anita Deshpande");
    }

    [Fact]
    public void EditingKeepsTheEarlierSalaryAndUndoesInPlace()
    {
        Employee priya = Staff("Priya Kulkarni");
        var window = Window();
        window.OpenEdit(priya);
        window.JobTitle = "Senior designer";
        window.SaveCommand.Execute(null);

        Assert.Same(priya, Staff("Priya Kulkarni"));
        Assert.Equal("Senior designer", priya.India!.JobTitle);
        Assert.Equal([1_10_000m, 1_25_000m], priya.India.Salaries.Select(s => s.MonthlyGross));

        Undo();
        Assert.Equal(string.Empty, priya.India!.JobTitle);
    }

    [Fact]
    public void ARaiseKeepsTheSalaryBeforeIt()
    {
        Employee sneha = Staff("Sneha Joshi");
        var window = Window();
        window.OpenEdit(sneha);
        window.AddRaiseCommand.Execute(null);
        window.SalaryRows[0].Monthly = "11,000";
        window.SaveCommand.Execute(null);

        Assert.Equal([new DateTime(2025, 2, 1), new DateTime(2027, 2, 1)], sneha.India!.Salaries.Select(s => s.From));
        Assert.Equal([19_500m, 20_500m], sneha.India.Salaries.Select(s => s.MonthlyGross));
    }

    [Fact]
    public void BadIdsStopTheSaveOnTheTabThatHoldsThem()
    {
        var window = Window();
        window.OpenEdit(Staff("Sneha Joshi"));
        window.Ifsc = "HDFC123";
        window.SaveCommand.Execute(null);

        Assert.True(window.IsOpen);
        Assert.Equal(0, window.SelectedTab);
        Assert.Equal("An IFSC is 4 letters, a zero and 6 letters or digits, like HDFC0000123.", window.IfscError);

        window.Ifsc = "HDFC0000123";
        window.Uan = "12345";
        window.SaveCommand.Execute(null);

        Assert.True(window.IsOpen);
        Assert.Equal(2, window.SelectedTab);
        Assert.Equal("A UAN is 12 digits, like 101876543210.", window.UanError);
    }

    [Fact]
    public void AStatesEmployeeIdIsAskedForAndCheckedAgainstItsPattern()
    {
        IndiaPayrollRateTable table = IndiaTaxTestData.Edition();
        table.LabourWelfareFund["MP"] =
        [
            new IndiaLabourWelfareFundRates
            {
                State = "MP", Name = "Labour Welfare Fund", Levied = true, Checked = true, Shape = IndiaLwfShape.HalfYearlyFlat, Employee = 10m, Employer = 30m,
                DeductionMonths = [6, 12], EmployeeId = new IndiaIdFormat { Name = "Samagra ID", Pattern = "^[0-9]{9}$", Example = "123456789" },
            },
        ];
        Employee vikas = Staff("Vikas More");
        vikas.Province = "MP";
        var window = Window(table);
        window.OpenEdit(vikas);

        IndiaStateIdRow samagra = Assert.Single(window.StateIds);
        Assert.Equal("lwf:MP", samagra.Key);
        Assert.Equal("Samagra ID", samagra.Label);

        samagra.Text = "12345";
        window.SaveCommand.Execute(null);
        Assert.True(window.IsOpen);
        Assert.Equal("Samagra ID should look like 123456789.", samagra.Error);

        samagra.Text = "123456789";
        window.SaveCommand.Execute(null);
        Assert.False(window.IsOpen);
        Assert.Equal("123456789", vikas.India!.StateLevies.StateIds["lwf:MP"]);
    }

    [Fact]
    public void SetupListsWhatIsMissingAndSavesTheCodesWithUndo()
    {
        Company.Settings.Company.India = new Core.Models.India.CompanyIndia { Tan = "PNED12345F" };
        var setup = new IndiaPayrollSetupModalViewModel(Rates(), January);
        setup.Open();

        Assert.Equal("PNED12345F", setup.Tan);
        Assert.Equal(
            ["Add your PF establishment code.", "Add your ESI employer code.", "Add your Professional Tax employer number for Maharashtra."],
            setup.Missing);
        IndiaRegistrationRow ptrc = Assert.Single(setup.Registrations);
        Assert.Equal("Maharashtra (PTRC)", ptrc.Note);
        Assert.Equal(
            ["Provident Fund (EPFO)", "ESI", "Professional Tax, Maharashtra", "Labour Welfare Fund, Maharashtra", "Gratuity", "Bonus"],
            setup.Programs.Select(p => p.Name));
        Assert.Equal("By choice: required at 20 employees", setup.Programs[0].Note);
        Assert.Equal("By choice: required at 10 employees", setup.Programs[1].Note);
        Assert.Equal("Required. Return yearly by 15 March (last year's tax was under ₹1,00,000).", setup.Programs[2].Note);
        Assert.Equal("Required at 5 employees.", setup.Programs[3].Note);
        Assert.Equal("8.33", setup.Programs[5].Rate);

        setup.PfCode = "MHPUN0123456000";
        setup.EsiCode = "33000123450001001";
        ptrc.Text = "27581234567P";
        Assert.Empty(setup.Missing);

        setup.Programs[3].IsOn = false;
        setup.Programs[0].Choices[0].Index = 1;
        setup.MinimumWage = "13,450";
        setup.SaveCommand.Execute(null);

        IndiaPayrollSetup saved = Company.Settings.Company.IndiaPayroll!;
        Assert.False(setup.IsOpen);
        Assert.Equal("MHPUN0123456000", saved.PfEstablishmentCode);
        Assert.Equal("33000123450001001", saved.EsiEmployerCode);
        Assert.Equal("27581234567P", saved.StateLevies.Registrations["pt:MH"]);
        Assert.Equal(["MH"], saved.StateLevies.WelfareFundOff);
        Assert.True(saved.PfAboveCeiling);
        Assert.Equal(13_450m, saved.MinimumWage);

        Undo();
        Assert.Equal(string.Empty, Company.Settings.Company.IndiaPayroll!.PfEstablishmentCode);
        Assert.Empty(Company.Settings.Company.IndiaPayroll.StateLevies.WelfareFundOff);
    }

    [Fact]
    public void SetupRefusesCodesOfTheWrongShape()
    {
        var setup = new IndiaPayrollSetupModalViewModel(Rates(), January);
        setup.Open();
        setup.PfCode = "MH123";
        setup.EsiCode = "3300012345";
        setup.Programs[5].Rate = "25";
        setup.SaveCommand.Execute(null);

        Assert.True(setup.IsOpen);
        Assert.Equal("A PF establishment code is 5 letters and 10 digits, like MHPUN0123456000.", setup.PfCodeError);
        Assert.Equal("An ESI employer code is 17 digits, like 33000123450001001.", setup.EsiCodeError);
        Assert.Equal("Bonus is between 8.33% and 20% of wages.", setup.Programs[5].Error);
    }

    [Fact]
    public void TurningProfessionalTaxOffInSetupStopsItOnTheEmployeeWindow()
    {
        Company.Settings.Company.IndiaPayroll!.StateLevies.ProfessionalTaxOff.Add("MH");
        var window = Window();
        window.OpenEdit(Staff("Rahul Patil"));

        Assert.Equal("Professional Tax is off for Maharashtra in payroll setup.", window.ProfessionalTaxNote);
        Assert.False(window.HasProfessionalTax);
    }

    [Fact]
    public void SalaryComponentsShowTheNearestToHalfAndSaveNewOnes()
    {
        var components = new IndiaSalaryComponentsModalViewModel(Rates(), January);
        components.Open();

        Assert.Equal(8, components.Components.Count);
        Assert.True(components.Components[0].IsAlwaysCodeWages);
        Assert.Equal("Amit Shinde: left-out items ₹5,600 of ₹18,000 (31%). Under half, so nothing is added.", components.Check);

        components.AddComponentCommand.Execute(null);
        IndiaComponentRow medical = components.Components[^1];
        Assert.True(medical.IsNew);
        components.SaveCommand.Execute(null);
        Assert.Equal("Enter a name for each component.", components.Error);

        medical.Name = "Medical allowance";
        medical.CodeWagesIndex = IndiaComponentRow.CodeWagesOptions.ToList().FindIndex(o => o.Value == IndiaCodeWagesTreatment.MedicalAllowance);
        components.SaveCommand.Execute(null);

        CoreComponent saved = Company.Settings.Company.IndiaPayroll!.Components[^1];
        Assert.Equal("medical-allowance", saved.Id);
        Assert.Equal(IndiaCodeWagesTreatment.MedicalAllowance, saved.CodeWages);
        Assert.Equal(9, Company.Settings.Company.IndiaPayroll.Components.Count);

        Undo();
        Assert.Equal(8, Company.Settings.Company.IndiaPayroll!.Components.Count);
    }

    [Fact]
    public void TheEmployeesPageShowsIndianColumnsAndTheMonthlyPayroll()
    {
        Staff("Amit Shinde").EndDate = new DateTime(2099, 1, 15);
        Staff("Priya Kulkarni").India!.JobTitle = "Interior designer";
        var page = new EmployeesPageViewModel();

        Assert.True(page.IsIndia);
        Assert.Equal(6, page.ActiveCount);
        Assert.Equal("₹2,50,500", page.MonthlyPayroll);
        EmployeeDisplayItem priya = page.Employees.Single(e => e.Name == "Priya Kulkarni");
        Assert.Equal("Interior designer", priya.Job);
        Assert.Equal("Maharashtra", priya.Province);
        Assert.Equal("₹1,25,000.00", priya.MonthlyPay);
        Assert.Equal("New", priya.TaxRegime);
        Assert.Equal("Active", priya.Status);
        Assert.Equal("Leaving 15/01/2099", page.Employees.Single(e => e.Name == "Amit Shinde").Status);
        page.Cleanup();
    }
}
