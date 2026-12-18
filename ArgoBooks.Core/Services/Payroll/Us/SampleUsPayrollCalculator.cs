using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;

namespace ArgoBooks.Core.Services.Payroll.Us;

/// <summary>Holds sample figures for the preview screens; a later plan replaces it with the real tax engine.</summary>
public class SampleUsPayrollCalculator(IUsLocalAreaSource? areas = null) : IUsPayrollCalculator
{
    private const decimal FederalRate = 0.10m;
    private const decimal SocialSecurityRate = 0.062m;
    private const decimal MedicareRate = 0.0145m;
    private const decimal FutaRate = 0.006m;
    private const decimal StateRate = 0.04m;
    private const decimal DefaultUnemploymentRate = 0.027m;

    private readonly IUsLocalAreaSource _areas = areas ?? new SampleUsLocalAreas();

    public UsPayResult Calculate(UsPayInput input)
    {
        var employee = input.Employee;
        var amounts = input.Amounts;
        var setup = input.Setup;
        var us = employee.Us ?? new UsEmployee();
        var gross = Round(amounts.BasePay + amounts.OvertimePay + amounts.SickPay + amounts.Bonus);

        var deductions = new List<UsDeductionLine>();
        foreach (var d in us.Deductions)
        {
            var amount = Round(d.IsPercentOfGross ? gross * d.Amount / 100m : d.Amount);
            deductions.Add(new UsDeductionLine { Kind = d.Kind, Amount = amount });
        }

        var retirement = deductions
            .Where(d => d.Kind is UsDeductionKind.Traditional401k or UsDeductionKind.SimpleIra).Sum(d => d.Amount);
        var everyTax = deductions
            .Where(d => d.Kind is UsDeductionKind.Section125Health or UsDeductionKind.Hsa).Sum(d => d.Amount);
        var incomeWages = Math.Max(0m, gross - retirement - everyTax);
        var otherWages = Math.Max(0m, gross - everyTax);

        var workState = employee.Province;
        var homeState = employee.Address.State;
        var taxes = new List<UsTaxLine>();

        if (!us.W4.Exempt)
        {
            taxes.Add(Line("federal", "Federal income tax", "irs", "IRS", Round(incomeWages * FederalRate), 0m, incomeWages));
        }

        if (!us.ExemptFromSocialSecurityAndMedicare)
        {
            var ss = Round(otherWages * SocialSecurityRate);
            var medicare = Round(otherWages * MedicareRate);
            taxes.Add(Line("social-security", "Social Security", "irs", "IRS", ss, ss, otherWages));
            taxes.Add(Line("medicare", "Medicare", "irs", "IRS", medicare, medicare, otherWages));
        }

        if (!us.ExemptFromFuta)
        {
            taxes.Add(Line("futa", "Federal unemployment (FUTA)", "irs", "IRS", 0m, Round(otherWages * FutaRate), otherWages));
        }

        var stateName = UsStates.Name(workState);
        if (UsStateForms.For(workState).HasIncomeTax && !us.StateForm.Exempt)
        {
            taxes.Add(Line($"state:{workState}", $"{stateName} income tax", $"state:{workState}", $"{stateName} tax agency",
                Round(incomeWages * StateRate), 0m, incomeWages));
        }

        var suiRate = setup?.States.FirstOrDefault(s => s.State == workState)?.UnemploymentRate ?? DefaultUnemploymentRate;
        taxes.Add(Line($"sui:{workState}", $"{stateName} unemployment", $"sui:{workState}",
            $"{stateName} unemployment agency", 0m, Round(otherWages * suiRate), otherWages));

        taxes.AddRange(LocalLines(us, homeState, workState, otherWages, _areas));

        var employeeTaxes = taxes.Sum(t => t.Employee);
        var net = Round(gross - deductions.Sum(d => d.Amount) - employeeTaxes);

        return new UsPayResult(gross, taxes, deductions, Round(us.EmployerHsaPerPeriod), net,
            UsPayrollEngine.SickHoursEarned(employee, amounts, input.PayPeriodsPerYear));
    }

    private static List<UsTaxLine> LocalLines(UsEmployee us, string homeState, string workState, decimal wages,
        IUsLocalAreaSource areas)
    {
        var home = us.HomeLocalAreaIds.Select(areas.Find).OfType<UsLocalArea>().ToList();
        var work = us.WorkLocalAreaIds.Select(areas.Find).OfType<UsLocalArea>().ToList();
        var lines = new List<UsTaxLine>();

        // Pennsylvania withholds one local tax: the higher of the home resident rate and the work non-resident rate.
        var paHome = home.Where(a => a.State == "PA").ToList();
        var paWork = work.Where(a => a.State == "PA").ToList();
        var candidates = paHome.Select(a => (Area: a, Rate: a.ResidentRate))
            .Concat(paWork.Select(a => (Area: a, Rate: a.NonresidentRate))).ToList();
        if (candidates.Count > 0)
        {
            var best = candidates.MaxBy(c => c.Rate);
            lines.Add(LocalLine(best.Area, best.Rate, wages));
        }

        var homeIds = home.Select(a => a.Id).ToHashSet();
        foreach (var area in home.Concat(work).Where(a => a.State != "PA").DistinctBy(a => a.Id))
        {
            var rate = homeIds.Contains(area.Id) ? area.ResidentRate : area.NonresidentRate;
            lines.Add(LocalLine(area, rate, wages));
        }

        return lines;
    }

    private static UsTaxLine LocalLine(UsLocalArea area, decimal rate, decimal wages) =>
        Line($"local:{area.Id}", area.Name, $"local:{area.CollectorId}", area.CollectorName,
            Round(wages * rate), 0m, wages);

    private static UsTaxLine Line(string code, string name, string agencyId, string agencyName, decimal employee,
        decimal employer, decimal wages) => new()
    {
        Code = code,
        Name = name,
        AgencyId = agencyId,
        AgencyName = agencyName,
        Employee = employee,
        Employer = employer,
        TaxableWages = wages,
    };

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
