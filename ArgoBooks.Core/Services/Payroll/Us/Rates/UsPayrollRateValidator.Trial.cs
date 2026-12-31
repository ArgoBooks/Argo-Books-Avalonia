using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.Local;
using ArgoBooks.Core.Services.Payroll.Us.States;

namespace ArgoBooks.Core.Services.Payroll.Us.Rates;

public static partial class UsPayrollRateValidator
{
    // Past this many, the rest of the edition is broken the same way and more lines only bury the first ones.
    private const int MostTrialProblems = 25;

    // A state with no income tax and no local tax, standing in for where a nonresident lives.
    private const string ElsewhereState = "TX";

    private static readonly PayFrequency[] Frequencies = [PayFrequency.Weekly, PayFrequency.Biweekly, PayFrequency.SemiMonthly, PayFrequency.Monthly];

    /// <summary>Works one sample pay out with every state's withholding and every local area, at each pay frequency, as a pay run would read the edition.</summary>
    private static void TryEveryCalculation(UsPayrollRateTable table, List<string> problems, bool strict)
    {
        var found = new List<string>();
        int TryAll()
        {
            TryStates(table, found);
            TryLocalAreas(table, found);
            return 0;
        }

        if (strict)
        {
            UsStateRates.ReadingFormulasStrictly(TryAll);
        }
        else
        {
            TryAll();
        }

        problems.AddRange(found.Take(MostTrialProblems));
        if (found.Count > MostTrialProblems)
        {
            problems.Add($"{found.Count - MostTrialProblems} more trial calculations failed.");
        }
    }

    private static void TryStates(UsPayrollRateTable table, List<string> found)
    {
        foreach ((string key, List<UsStateRates> versions) in table.States)
        {
            IUsStateWithholding? withholding = UsStateWithholdingRegistry.All.FirstOrDefault(s => string.Equals(s.State, key, StringComparison.OrdinalIgnoreCase));
            if (withholding is not { IsImplemented: true })
            {
                continue;
            }

            foreach (UsStateRates rates in versions.Where(v => v.HasIncomeTax))
            {
                DateTime payDate = rates.EffectiveFrom is { } from && from > table.EffectiveFrom ? from : table.EffectiveFrom;
                string where = rates.EffectiveFrom == null ? $"{key} withholding" : $"{key} withholding from {rates.EffectiveFrom:yyyy-MM-dd}";
                string? problem = FirstFailure(where, (frequency, resident) =>
                {
                    decimal tax = withholding.Withhold(new UsStateWithholdingInput(
                        Rates: rates,
                        Wages: 2000m,
                        SupplementalWages: 500m,
                        PayPeriodsPerYear: frequency.PeriodsPerYear(),
                        PayDate: payDate,
                        Form: new UsStateForm(),
                        FederalW4: new UsW4(),
                        FederalWithholding: 300m,
                        FederalRegularWithholding: 250m,
                        YearToDateWages: 20000m,
                        YearToDateSupplemental: 0m,
                        IsResident: resident,
                        HomeState: resident ? key.ToUpperInvariant() : ElsewhereState,
                        SocialSecurityAndMedicare: 153m,
                        YearToDateSocialSecurityAndMedicare: 1530m));
                    return tax < 0m ? $"{where} is negative ({tax}) on a {Describe(frequency)} pay." : null;
                });
                if (problem != null)
                {
                    found.Add(problem);
                }
            }
        }
    }

    private static void TryLocalAreas(UsPayrollRateTable table, List<string> found)
    {
        foreach (UsLocalAreaRates area in table.LocalAreas.Where(a => !a.Retired))
        {
            IUsLocalTax? local = UsLocalTaxRegistry.All.FirstOrDefault(l => string.Equals(l.State, area.State, StringComparison.OrdinalIgnoreCase));
            if (local is not { IsImplemented: true })
            {
                continue;
            }

            DateTime payDate = area.EffectiveFrom is { } from && from > table.EffectiveFrom ? from : table.EffectiveFrom;
            string state = area.State.ToUpperInvariant();
            UsLocalAreaRates[] chosen = [area];
            string? problem = FirstFailure(area.Id, (frequency, resident) =>
            {
                // A resident is tried living in the area, working in it, and both; a nonresident only works there.
                var combinations = resident
                    ? new[] { (Home: chosen, Work: Array.Empty<UsLocalAreaRates>()), (Home: Array.Empty<UsLocalAreaRates>(), Work: chosen), (Home: chosen, Work: chosen) }
                    : new[] { (Home: Array.Empty<UsLocalAreaRates>(), Work: chosen) };
                foreach ((UsLocalAreaRates[] home, UsLocalAreaRates[] work) in combinations)
                {
                    var employee = new Employee
                    {
                        Province = state,
                        Address = new Address { State = resident ? state : ElsewhereState },
                        Us = new UsEmployee(),
                    };
                    IReadOnlyList<UsTaxLine> lines = local.Calculate(new UsLocalTaxInput(
                        Rates: table,
                        Employee: employee,
                        HomeAreas: home,
                        WorkAreas: work,
                        Wages: 2000m,
                        SupplementalWages: 500m,
                        PayPeriodsPerYear: frequency.PeriodsPerYear(),
                        PayDate: payDate,
                        StateWithholding: 100m,
                        StateWages: 2500m,
                        YearToDate: new UsYearToDate(),
                        Form: null,
                        Setup: null));
                    if (lines.FirstOrDefault(l => l.Employee < 0m || l.Employer < 0m || l.TaxableWages < 0m) is { } negative)
                    {
                        return $"{area.Id} is negative ({negative.Employee}) on a {Describe(frequency)} pay.";
                    }
                }

                return null;
            });
            if (problem != null)
            {
                found.Add(problem);
            }
        }
    }

    // Each calculation is tried for a resident and a nonresident at every frequency, stopping at the first refusal.
    private static string? FirstFailure(string where, Func<PayFrequency, bool, string?> attempt)
    {
        foreach (PayFrequency frequency in Frequencies)
        {
            foreach (bool resident in new[] { true, false })
            {
                try
                {
                    if (attempt(frequency, resident) is { } problem)
                    {
                        return problem;
                    }
                }
                catch (Exception ex)
                {
                    return $"{where} fails on a {Describe(frequency)} pay: {ex.Message}";
                }
            }
        }

        return null;
    }

    private static string Describe(PayFrequency frequency) => frequency.ToString().ToLowerInvariant();
}
