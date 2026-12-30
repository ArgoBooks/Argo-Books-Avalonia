using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Services.Payroll.India;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.India;

/// <summary>The figures the employee window and the salary components window show between pay runs, on the design's sample staff.</summary>
public class IndiaEmployeeFiguresTests
{
    private static readonly DateTime January = new(2027, 1, 15);

    private static readonly IndiaPayrollRateTable Rates = IndiaTaxTestData.Edition();

    private static (CompanyData Data, IndiaPayrollSetup Setup) Company()
    {
        CompanyData data = IndiaSampleStaff.Company();
        return (data, data.Settings.Company.IndiaPayroll!);
    }

    private static Employee Staff(CompanyData data, string name) => data.Employees.Single(e => e.Name == name);

    private static List<IndiaComponentAmount> SalaryOf(Employee employee) => employee.India!.SalaryOn(January)!.Components;

    [Fact]
    public void PriyasCodeWagesAreBasicAndSpecialWithLeftOutItemsAtAFifth()
    {
        (CompanyData data, IndiaPayrollSetup setup) = Company();

        IndiaCodeWages wages = IndiaEmployeeFigures.CodeWages(SalaryOf(Staff(data, "Priya Kulkarni")), setup, Rates);

        Assert.Equal(1_00_000m, wages.Wages);
        Assert.Equal(25_000m, wages.LeftOut);
        Assert.Equal(1_25_000m, wages.Total);
        Assert.Equal(0.2m, wages.LeftOutShare);
        Assert.Equal(0m, wages.AddedBack);
    }

    [Fact]
    public void RahulsLeftOutItemsAreAQuarterOfHisPay()
    {
        (CompanyData data, IndiaPayrollSetup setup) = Company();

        IndiaCodeWages wages = IndiaEmployeeFigures.CodeWages(SalaryOf(Staff(data, "Rahul Patil")), setup, Rates);

        Assert.Equal(13_000m, wages.LeftOut);
        Assert.Equal(52_000m, wages.Total);
        Assert.Equal(0.25m, wages.LeftOutShare);
        Assert.Equal(39_000m, wages.Wages);
    }

    [Fact]
    public void LeftOutItemsAboveHalfOfPayCountAsWagesAnyway()
    {
        var setup = new IndiaPayrollSetup();
        List<IndiaComponentAmount> salary =
        [
            new() { ComponentId = "basic", Amount = 10_000m },
            new() { ComponentId = "hra", Amount = 15_000m },
        ];

        IndiaCodeWages wages = IndiaEmployeeFigures.CodeWages(salary, setup, Rates);

        Assert.Equal(2_500m, wages.AddedBack);
        Assert.Equal(12_500m, wages.Wages);
    }

    [Fact]
    public void OneOffAndOvertimeComponentsAreLeftOutOfTheMonthlySalary()
    {
        var setup = new IndiaPayrollSetup();
        List<IndiaComponentAmount> salary =
        [
            new() { ComponentId = "basic", Amount = 20_000m },
            new() { ComponentId = "bonus", Amount = 50_000m },
        ];

        IndiaCodeWages wages = IndiaEmployeeFigures.CodeWages(salary, setup, Rates);

        Assert.Equal(20_000m, wages.Total);
        Assert.Equal(20_000m, wages.Wages);
    }

    [Fact]
    public void AMedicalAllowanceCountsAsWagesAndATravellingAllowanceDoesNot()
    {
        var setup = new IndiaPayrollSetup();
        setup.Components.Add(new IndiaSalaryComponent { Id = "medical", Name = "Medical allowance", CodeWages = IndiaCodeWagesTreatment.MedicalAllowance });
        setup.Components.Add(new IndiaSalaryComponent { Id = "travel", Name = "Travelling allowance", CodeWages = IndiaCodeWagesTreatment.TravellingAllowance });
        List<IndiaComponentAmount> salary =
        [
            new() { ComponentId = "basic", Amount = 20_000m },
            new() { ComponentId = "medical", Amount = 1_250m },
            new() { ComponentId = "travel", Amount = 1_600m },
        ];

        IndiaCodeWages wages = IndiaEmployeeFigures.CodeWages(salary, setup, Rates);

        Assert.Equal(21_250m, wages.Wages);
        Assert.Equal(1_600m, wages.LeftOut);
    }

    [Fact]
    public void MedicalAndTravellingAllowancesAreKindsAStateCanLeaveOutOfItsProfessionalTaxWage()
    {
        Assert.Equal(IndiaPayKind.Medical, IndiaStateLevies.PayKindOf(IndiaCodeWagesTreatment.MedicalAllowance));
        Assert.Equal(IndiaPayKind.Travelling, IndiaStateLevies.PayKindOf(IndiaCodeWagesTreatment.TravellingAllowance));
    }

    [Fact]
    public void PriyaCostsTheEmployer3250OnTopForPfEdliAndAdmin()
    {
        (CompanyData data, IndiaPayrollSetup setup) = Company();
        Employee priya = Staff(data, "Priya Kulkarni");

        IndiaMonthlyEmployerCost cost = IndiaEmployeeFigures.EmployerCost(priya.India!, SalaryOf(priya), setup, Rates, January, esiCovered: false);

        Assert.Equal(3_250m, cost.ProvidentFund);
        Assert.Equal(0m, cost.Esi);
        Assert.Equal(3_250m, cost.Total);
    }

    [Fact]
    public void SnehaCostsPfWithPensionAndEsiOnTop()
    {
        (CompanyData data, IndiaPayrollSetup setup) = Company();
        Employee sneha = Staff(data, "Sneha Joshi");

        IndiaMonthlyEmployerCost cost = IndiaEmployeeFigures.EmployerCost(sneha.India!, SalaryOf(sneha), setup, Rates, January, esiCovered: true);

        // 1,860 of PF and pension, 78 of EDLI and 78 of admin; ESI is 3.25% of 15,500 rounded up.
        Assert.Equal(2_016m, cost.ProvidentFund);
        Assert.Equal(504m, cost.Esi);
    }

    [Fact]
    public void NoPfIsCostedWhenTheBusinessHasNoPfOrTheEmployeeIsNotAMember()
    {
        (CompanyData data, IndiaPayrollSetup setup) = Company();
        Employee priya = Staff(data, "Priya Kulkarni");

        priya.India!.PfMember = false;
        Assert.Equal(0m, IndiaEmployeeFigures.EmployerCost(priya.India, SalaryOf(priya), setup, Rates, January, false).Total);

        priya.India.PfMember = true;
        setup.ProvidentFund = false;
        Assert.Equal(0m, IndiaEmployeeFigures.EmployerCost(priya.India, SalaryOf(priya), setup, Rates, January, false).Total);
    }

    [Fact]
    public void SnehasEsiCoverLastsToTheEndOfMarch()
    {
        (CompanyData data, _) = Company();
        Employee sneha = Staff(data, "Sneha Joshi");

        (bool covered, DateTime until) = IndiaEmployeeFigures.Esi(data, sneha, 15_500m, Rates, January);

        Assert.True(covered);
        Assert.Equal(new DateTime(2027, 3, 31), until);
    }

    [Fact]
    public void ARaiseAfterThePeriodStartsKeepsSnehaCoveredToTheEndOfMarch()
    {
        (CompanyData data, _) = Company();
        Employee sneha = Staff(data, "Sneha Joshi");
        sneha.India!.Salaries.Add(IndiaSampleStaff.Salary(new DateTime(2026, 10, 15), ("basic", 14_000m), ("hra", 5_000m), ("special", 9_000m)));

        (bool covered, DateTime until) = IndiaEmployeeFigures.Esi(data, sneha, 23_000m, Rates, new DateTime(2026, 10, 20));

        Assert.True(covered);
        Assert.Equal(new DateTime(2027, 3, 31), until);
    }

    [Fact]
    public void AVoidedRunAndItsReversalGiveNoCoverInTheWindow()
    {
        (CompanyData data, _) = Company();
        Employee sneha = Staff(data, "Sneha Joshi");
        PayRunLine covered = new() { EmployeeId = sneha.Id, India = new IndiaPayLine { WageMonth = new DateTime(2026, 10, 1), EsiCovered = true } };
        PayRunLine reversed = new() { EmployeeId = sneha.Id, India = new IndiaPayLine { WageMonth = new DateTime(2026, 10, 1), EsiCovered = true } };
        data.PayRuns.Add(new PayRun { Id = "PR-1", Status = PayRunStatus.Void, PeriodEnd = new DateTime(2026, 10, 31), Lines = [covered] });
        data.PayRuns.Add(new PayRun { Id = "PR-2", Status = PayRunStatus.Approved, VoidsPayRunId = "PR-1", PeriodEnd = new DateTime(2026, 10, 31), Lines = [reversed] });
        sneha.India!.Salaries = [IndiaSampleStaff.Salary(new DateTime(2026, 10, 1), ("basic", 14_000m), ("hra", 5_000m), ("special", 9_000m))];

        Assert.False(IndiaEmployeeFigures.Esi(data, sneha, 23_000m, Rates, new DateTime(2026, 11, 20)).Covered);
    }

    [Fact]
    public void PriyaIsNotCoveredByEsi()
    {
        (CompanyData data, _) = Company();

        Assert.False(IndiaEmployeeFigures.Esi(data, Staff(data, "Priya Kulkarni"), 1_00_000m, Rates, January).Covered);
    }

    [Fact]
    public void AMaharashtraManPays200AMonthAnd300InFebruary()
    {
        (CompanyData data, IndiaPayrollSetup setup) = Company();

        IReadOnlyList<IndiaLevyMonth> year = IndiaEmployeeFigures.LevyYear(Staff(data, "Rahul Patil"), setup, Rates, January);
        IndiaLevyPattern pattern = IndiaLevyPattern.Of(year.Select(m => (m.Month.Month, m.ProfessionalTax)))!;

        Assert.Equal(12, year.Count);
        Assert.Equal(new DateTime(2026, 4, 1), year[0].Month);
        Assert.Equal(200m, pattern.Usual);
        Assert.True(pattern.EveryMonth);
        Assert.Equal([(2, 300m)], pattern.Others);
    }

    [Fact]
    public void AWomanOnUnder25000PaysNoProfessionalTaxInMaharashtra()
    {
        (CompanyData data, IndiaPayrollSetup setup) = Company();

        IReadOnlyList<IndiaLevyMonth> year = IndiaEmployeeFigures.LevyYear(Staff(data, "Sneha Joshi"), setup, Rates, January);

        Assert.All(year, m => Assert.Equal(0m, m.ProfessionalTax));
        Assert.Null(IndiaLevyPattern.Of(year.Select(m => (m.Month.Month, m.ProfessionalTax))));
    }

    [Fact]
    public void TheWelfareFundIsTakenFromJuneAndDecemberPay()
    {
        (CompanyData data, IndiaPayrollSetup setup) = Company();

        IReadOnlyList<IndiaLevyMonth> year = IndiaEmployeeFigures.LevyYear(Staff(data, "Sneha Joshi"), setup, Rates, January);
        IndiaLevyPattern pattern = IndiaLevyPattern.Of(year.Select(m => (m.Month.Month, m.WelfareFund)))!;

        Assert.Equal(25m, pattern.Usual);
        Assert.False(pattern.EveryMonth);
        Assert.Equal([6, 12], pattern.Months);
        Assert.Empty(pattern.Others);
        Assert.Equal(75m, year.Single(m => m.Month.Month == 12).WelfareFundEmployer);
    }

    [Fact]
    public void AManagerIsOutOfTheWelfareFund()
    {
        (CompanyData data, IndiaPayrollSetup setup) = Company();

        IReadOnlyList<IndiaLevyMonth> year = IndiaEmployeeFigures.LevyYear(Staff(data, "Rahul Patil"), setup, Rates, January);

        Assert.All(year, m => Assert.Equal(0m, m.WelfareFund));
    }

    [Fact]
    public void SomeoneWhoJoinedThisMonthIsDescribedForAWholeYear()
    {
        (CompanyData data, IndiaPayrollSetup setup) = Company();
        Employee rahul = Staff(data, "Rahul Patil");
        rahul.StartDate = new DateTime(2027, 1, 10);

        IReadOnlyList<IndiaLevyMonth> year = IndiaEmployeeFigures.LevyYear(rahul, setup, Rates, January);

        Assert.Equal(200m, year[0].ProfessionalTax);
        Assert.Equal(new DateTime(2027, 1, 10), rahul.StartDate);
    }

    [Fact]
    public void ProfessionalTaxAndTheWelfareFundSwitchedOffInSetupTakeNothing()
    {
        (CompanyData data, IndiaPayrollSetup setup) = Company();
        setup.StateLevies.ProfessionalTaxOff.Add("MH");
        setup.StateLevies.WelfareFundOff.Add("mh");

        IReadOnlyList<IndiaLevyMonth> year = IndiaEmployeeFigures.LevyYear(Staff(data, "Vikas More"), setup, Rates, January);

        Assert.All(year, m => Assert.Equal(0m, m.ProfessionalTax + m.WelfareFund + m.WelfareFundEmployer));
    }

    [Fact]
    public void APatternWithSeveralOddMonthsListsEach()
    {
        IndiaLevyPattern pattern = IndiaLevyPattern.Of(
            Enumerable.Range(1, 12).Select(m => (m, m == 3 ? 212m : m == 9 ? 100m : 208m)))!;

        Assert.Equal(208m, pattern.Usual);
        Assert.True(pattern.EveryMonth);
        Assert.Equal([(9, 100m), (3, 212m)], pattern.Others);
    }

    [Fact]
    public void ANilBandIsFoundForAWomanUnderMaharashtrasLimit()
    {
        (CompanyData data, IndiaPayrollSetup setup) = Company();
        Employee sneha = Staff(data, "Sneha Joshi");

        IndiaPtBand? band = IndiaEmployeeFigures.NilBand(sneha, 19_500m, setup, Rates, January);

        Assert.NotNull(band);
        Assert.Equal(25_000m, band.UpTo);
    }
}
