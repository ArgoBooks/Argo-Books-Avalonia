using System.Globalization;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Federal;
using ArgoBooks.Core.Services.Payroll.Us.Local;
using ArgoBooks.Core.Services.Payroll.Us.States;

namespace ArgoBooks.Core.Services.Payroll.Us.Engine;

/// <summary>Turns one employee's pay for one period into every deduction and tax line, from the edition covering the pay date.</summary>
public class UsPayrollEngine(IUsStateWithholdingSource? states = null, IUsLocalTaxSource? locals = null) : IUsPayrollCalculator
{
    private const decimal SalariedHoursPerWeek = 40m;

    private readonly IUsStateWithholdingSource _states = states ?? new UsStateWithholdingRegistry();
    private readonly IUsLocalTaxSource _locals = locals ?? new UsLocalTaxRegistry();

    /// <exception cref="UsPayrollNotSupportedException">The edition lacks a state or local area the pay needs, or the app can't work its tax out yet.</exception>
    public UsPayResult Calculate(UsPayInput input)
    {
        Employee employee = input.Employee;
        UsEmployee us = employee.Us ?? new UsEmployee();
        UsPayrollRateTable rates = input.Rates;
        UsYearToDate yearToDate = input.YearToDate;
        DateTime payDate = input.PayDate;
        int periods = input.PayPeriodsPerYear;
        string work = UsTaxCodes.Normalize(employee.Province);
        string home = UsTaxCodes.Normalize(employee.Address.State);

        UsStateRates workRates = rates.StateFor(work, payDate) ?? throw NotInEdition(work, payDate);

        decimal regular = Round(input.Amounts.BasePay + input.Amounts.OvertimePay + input.Amounts.SickPay);
        decimal supplemental = Round(input.Amounts.Bonus);
        decimal gross = regular + supplemental;
        decimal employerHsa = Round(us.EmployerHsaPerPeriod);

        List<UsDeductionLine> deductions = UsDeductionCalculator.Calculate(
            us, gross, rates, yearToDate, employerHsa, input.PriorYearSocialSecurityWages);
        UsWages Wages(UsTaxKind tax, UsStateRates? state = null) =>
            UsDeductionCalculator.TaxableWages(rates, deductions, regular, supplemental, tax, state);

        var taxes = new List<UsTaxLine>();

        UsWages federalWages = Wages(UsTaxKind.Federal);
        decimal federalTax = UsFederalWithholding.IncomeTax(rates.Federal, us.W4, federalWages.Regular, periods, us.NonresidentAlien)
                             + UsFederalWithholding.Supplemental(rates.Federal, federalWages.Supplemental, yearToDate.Supplemental, us.W4.Exempt);
        taxes.Add(Federal(UsTaxCodes.Federal, "Federal income tax", federalTax, 0m, federalWages.Total));

        if (!us.ExemptFromSocialSecurityAndMedicare)
        {
            UsTaxAmounts socialSecurity = UsFicaFuta.SocialSecurity(rates.Federal, Wages(UsTaxKind.SocialSecurity).Total,
                yearToDate.WagesFor(UsTaxCodes.SocialSecurity));
            taxes.Add(Federal(UsTaxCodes.SocialSecurity, "Social Security", socialSecurity));

            UsTaxAmounts medicare = UsFicaFuta.Medicare(rates.Federal, Wages(UsTaxKind.Medicare).Total,
                yearToDate.WagesFor(UsTaxCodes.Medicare));
            taxes.Add(Federal(UsTaxCodes.Medicare, "Medicare", medicare));
        }

        if (!us.ExemptFromFuta)
        {
            UsTaxAmounts futa = UsFicaFuta.Futa(rates.Federal, Wages(UsTaxKind.Futa).Total, yearToDate.WagesFor(UsTaxCodes.Futa), work);
            taxes.Add(Federal(UsTaxCodes.Futa, "Federal unemployment (FUTA)", futa));
        }

        UsStateAccount? workAccount = Account(input.Setup, work);
        taxes.Add(UsUnemployment.Calculate(workRates, Wages(UsTaxKind.Unemployment, workRates).Total, yearToDate, workAccount));
        taxes.AddRange(UsStatePrograms.Calculate(workRates, Wages(UsTaxKind.Programs, workRates).Total, periods, yearToDate, us,
            workAccount, input.CompanyEmployeeCount));

        // Each state's tax before the employee's additional withholding, which a local tax such as Yonkers' is worked out from.
        var stateTax = new Dictionary<string, decimal>();
        (UsStateRates? homeRates, bool reciprocity, bool residentCredit) = HomeState(us, rates, home, work, payDate, input.Setup);

        decimal workTax = 0m;
        if (workRates.HasIncomeTax && !reciprocity)
        {
            IUsStateWithholding withholding = Implemented(work);
            UsWages wages = Wages(UsTaxKind.State, workRates);
            bool resident = home.Length == 0 || home == work;
            workTax = Withhold(withholding, workRates, wages, us.StateForm, resident, us, federalTax, yearToDate, periods, payDate);
            stateTax[work] = workTax;
            taxes.Add(StateLine(workRates, us.StateForm, workTax, wages.Total));
        }

        if (homeRates is { HasIncomeTax: true } && (reciprocity || residentCredit))
        {
            IUsStateWithholding withholding = Implemented(home);
            UsWages wages = Wages(UsTaxKind.State, homeRates);
            UsStateForm form = us.HomeStateForm ?? new UsStateForm();
            decimal homeTax = Withhold(withholding, homeRates, wages, form, true, us, federalTax, yearToDate, periods, payDate);
            if (residentCredit)
            {
                homeTax = Math.Max(0m, homeTax - workTax);
            }

            stateTax[home] = homeTax;
            taxes.Add(StateLine(homeRates, form, homeTax, wages.Total));
        }

        taxes.AddRange(LocalTaxes(input, us, deductions, regular, supplemental, stateTax));

        decimal net = Round(gross - deductions.Sum(d => d.Amount) - taxes.Sum(t => t.Employee));
        return new UsPayResult(gross, taxes, deductions, employerHsa, net, SickHoursEarned(employee, input.Amounts, periods));
    }

    /// <summary>Sick hours earned this pay under the employee's accrual, capped at the accrual's cap.</summary>
    public static decimal SickHoursEarned(Employee employee, UsPayAmounts amounts, int periodsPerYear)
    {
        UsSickLeave? sick = employee.Us?.SickLeave;
        if (sick == null)
        {
            return 0m;
        }

        decimal earned;
        if (sick.Mode == UsSickAccrual.PerPayPeriod)
        {
            earned = sick.HoursEarned;
        }
        else
        {
            // A salaried employee's hours aren't entered, so their sick time accrues on 40 hours a week for the period.
            decimal worked = employee.PayType == PayType.Hourly && employee.PayRate > 0
                ? amounts.BasePay / employee.PayRate + amounts.OvertimeHours
                : SalariedHoursPerWeek * 52m / Math.Max(1, periodsPerYear);
            earned = sick.PerHoursWorked > 0 ? worked / sick.PerHoursWorked * sick.HoursEarned : 0m;
        }

        if (sick.Cap.HasValue)
        {
            earned = Math.Min(earned, sick.Cap.Value);
        }

        return Round(earned);
    }

    /// <summary>Which rule, if any, makes the home state withhold: reciprocity (instead of the work state) or a resident credit (the excess over it).</summary>
    private static (UsStateRates? Rates, bool Reciprocity, bool ResidentCredit) HomeState(UsEmployee us, UsPayrollRateTable rates,
        string home, string work, DateTime payDate, UsPayrollSetup? setup)
    {
        if (home.Length == 0 || home == work)
        {
            return (null, false, false);
        }

        // Without a certificate or a registration there, neither rule can apply, so the home state's figures aren't needed.
        UsStateAccount? homeAccount = Account(setup, home);
        if (!us.HomeStateCertificateFiled && homeAccount == null)
        {
            return (null, false, false);
        }

        UsStateRates homeRates = rates.StateFor(home, payDate) ?? throw NotInEdition(home, payDate);
        bool reciprocity = us.HomeStateCertificateFiled && homeRates.Reciprocity.Any(s => UsTaxCodes.Normalize(s) == work);
        bool residentCredit = !reciprocity && homeRates.ResidentCredit && homeAccount != null;

        return (homeRates, reciprocity, residentCredit);
    }

    private static decimal Withhold(IUsStateWithholding withholding, UsStateRates rates, UsWages wages, UsStateForm form, bool resident,
        UsEmployee us, decimal federalTax, UsYearToDate yearToDate, int periods, DateTime payDate)
    {
        if (form.Exempt)
        {
            return 0m;
        }

        return withholding.Withhold(new UsStateWithholdingInput(
            rates, wages.Regular, wages.Supplemental, periods, payDate, form, us.W4, federalTax,
            yearToDate.WagesFor(UsTaxCodes.State(rates.State)), yearToDate.Supplemental, resident));
    }

    private static UsTaxLine StateLine(UsStateRates rates, UsStateForm form, decimal tax, decimal wages)
    {
        string name = UsUnemployment.StateName(rates);
        string code = UsTaxCodes.State(rates.State);
        decimal additional = form.Exempt ? 0m : Math.Max(0m, form.AdditionalWithholding);

        return new UsTaxLine
        {
            Code = code,
            Name = $"{name} income tax",
            AgencyId = code,
            AgencyName = string.IsNullOrWhiteSpace(rates.WithholdingAgency.Name) ? $"{name} tax agency" : rates.WithholdingAgency.Name,
            Employee = Round(tax + additional),
            TaxableWages = wages,
        };
    }

    private IEnumerable<UsTaxLine> LocalTaxes(UsPayInput input, UsEmployee us, List<UsDeductionLine> deductions, decimal regular,
        decimal supplemental, Dictionary<string, decimal> stateTax)
    {
        List<UsLocalAreaRates> homeAreas = Areas(input.Rates, us.HomeLocalAreaIds);
        List<UsLocalAreaRates> workAreas = Areas(input.Rates, us.WorkLocalAreaIds);
        var lines = new List<UsTaxLine>();

        foreach (string state in homeAreas.Concat(workAreas).Select(a => UsTaxCodes.Normalize(a.State)).Distinct())
        {
            IUsLocalTax local = _locals.For(state) is { IsImplemented: true } found
                ? found
                : throw new UsPayrollNotSupportedException($"{UsStates.Name(state)} local taxes can't be worked out yet.");

            UsStateRates? stateRates = input.Rates.StateFor(state, input.PayDate);
            UsWages localWages = UsDeductionCalculator.TaxableWages(input.Rates, deductions, regular, supplemental, UsTaxKind.Local, stateRates);
            UsWages stateWages = UsDeductionCalculator.TaxableWages(input.Rates, deductions, regular, supplemental, UsTaxKind.State, stateRates);

            lines.AddRange(local.Calculate(new UsLocalTaxInput(
                input.Rates,
                input.Employee,
                homeAreas.Where(a => UsTaxCodes.Normalize(a.State) == state).ToList(),
                workAreas.Where(a => UsTaxCodes.Normalize(a.State) == state).ToList(),
                localWages.Regular,
                localWages.Supplemental,
                input.PayPeriodsPerYear,
                input.PayDate,
                stateTax.GetValueOrDefault(state),
                stateWages.Total,
                input.YearToDate)));
        }

        return lines;
    }

    private static List<UsLocalAreaRates> Areas(UsPayrollRateTable rates, IEnumerable<string> ids)
    {
        var areas = new List<UsLocalAreaRates>();
        foreach (string id in ids.Where(i => !string.IsNullOrWhiteSpace(i)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            UsLocalAreaRates area = rates.Area(id) is { Retired: false } found
                ? found
                : throw new UsPayrollNotSupportedException($"The local tax area {id} isn't in the US payroll tables for this pay date. Pick it again.");
            areas.Add(area);
        }

        return areas;
    }

    private IUsStateWithholding Implemented(string state) =>
        _states.For(state) is { IsImplemented: true } found
            ? found
            : throw new UsPayrollNotSupportedException($"{UsStates.Name(state)} income tax can't be worked out yet.");

    private static UsPayrollNotSupportedException NotInEdition(string state, DateTime payDate) =>
        new(string.IsNullOrEmpty(state)
            ? "The employee has no work state."
            : $"{UsStates.Name(state)} isn't in the US payroll tables for {payDate.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)}.");

    private static UsStateAccount? Account(UsPayrollSetup? setup, string state) =>
        setup?.States.FirstOrDefault(s => UsTaxCodes.Normalize(s.State) == state);

    private static UsTaxLine Federal(string code, string name, UsTaxAmounts amounts) =>
        Federal(code, name, amounts.Employee, amounts.Employer, amounts.TaxableWages);

    private static UsTaxLine Federal(string code, string name, decimal employee, decimal employer, decimal wages) => new()
    {
        Code = code,
        Name = name,
        AgencyId = UsTaxCodes.IrsAgency,
        AgencyName = UsTaxCodes.IrsAgencyName,
        Employee = employee,
        Employer = employer,
        TaxableWages = wages,
    };

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
