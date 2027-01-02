using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.Local;
using ArgoBooks.Core.Services.Payroll.Us.States;

namespace ArgoBooks.Tests.Services.Payroll.Us.Engine;

/// <summary>The 2026-07 edition's federal figures and deduction rules, with made-up states the fakes below stand in for.</summary>
internal static class UsEngineTestData
{
    public static readonly DateTime PayDate = new(2026, 7, 15);

    /// <summary>A table of its own over the shared edition's federal part, so a test's states never leak into another test.</summary>
    public static UsPayrollRateTable Edition(params UsStateRates[] states)
    {
        UsPayrollRateTable source = UsTestEditions.Load("2026-07");
        var table = new UsPayrollRateTable
        {
            EditionId = source.EditionId,
            Revision = source.Revision,
            EffectiveFrom = source.EffectiveFrom,
            EffectiveTo = source.EffectiveTo,
            Federal = source.Federal,
            Deductions = source.Deductions,
        };
        foreach (UsStateRates state in states)
        {
            table.States[state.State] = [state];
        }

        return table;
    }

    /// <summary>A state with a made-up 10,000 unemployment wage base and 3% new employer rate.</summary>
    public static UsStateRates State(string code, bool hasIncomeTax = true) => new()
    {
        State = code,
        Name = UsStates.Name(code),
        HasIncomeTax = hasIncomeTax,
        Unemployment = new UsUnemploymentRates { WageBase = 10000m, NewEmployerRate = 0.03m },
    };

    public static Employee Employee(string work = "NJ", string? home = null, UsEmployee? us = null) => new()
    {
        Id = "EMP-001",
        Name = "Pat Doe",
        Province = work,
        Address = new Address { State = home ?? work },
        PayType = PayType.Salary,
        PayFrequency = PayFrequency.Biweekly,
        Us = us ?? new UsEmployee(),
    };

    public static UsPayInput Input(Employee employee, UsPayrollRateTable rates, decimal basePay, decimal bonus = 0m,
        UsYearToDate? yearToDate = null, UsPayrollSetup? setup = null, int employeeCount = 5) =>
        new(employee, new UsPayAmounts(basePay, 0m, 0m, 0m, 0m, bonus), PayDate, 26, setup, rates,
            yearToDate ?? new UsYearToDate(), employeeCount, 0m);

    public static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}

/// <summary>Withholds a flat rate on everything it is given, and keeps the last input so a test can see what the engine passed.</summary>
internal sealed class FakeStateWithholding(string state, decimal rate, bool implemented = true) : IUsStateWithholding
{
    public string State => state;

    public bool IsImplemented => implemented;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public UsStateWithholdingInput? Last { get; private set; }

    public int Calls { get; private set; }

    public decimal Withhold(UsStateWithholdingInput input)
    {
        Last = input;
        Calls++;
        return UsEngineTestData.Round((input.Wages + input.SupplementalWages) * rate);
    }
}

internal sealed class FakeStates(params IUsStateWithholding[] states) : IUsStateWithholdingSource
{
    public IUsStateWithholding? For(string state) => states.FirstOrDefault(s => s.State == state);
}

/// <summary>Charges each area a flat rate on everything it is given, plus one statewide line when given a statewide id, and keeps the last input.</summary>
internal sealed class FakeLocalTax(string state, decimal rate, bool implemented = true, string? statewide = null) : IUsLocalTax
{
    public string State => state;

    public bool IsImplemented => implemented;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public UsLocalTaxInput? Last { get; private set; }

    public int Calls { get; private set; }

    public IReadOnlyList<UsTaxLine> Calculate(UsLocalTaxInput input)
    {
        Last = input;
        Calls++;
        decimal wages = input.Wages + input.SupplementalWages;
        List<UsTaxLine> lines = input.HomeAreas.Concat(input.WorkAreas)
            .Select(a => Line(a.Id, a.Name, a.CollectorId, wages))
            .ToList();
        if (statewide != null)
        {
            lines.Add(Line(statewide, statewide, statewide, wages));
        }

        return lines;
    }

    private UsTaxLine Line(string id, string name, string collectorId, decimal wages) => new()
    {
        Code = UsTaxCodes.Local(id),
        Name = name,
        AgencyId = UsTaxCodes.LocalAgency(collectorId),
        Employee = UsEngineTestData.Round(wages * rate),
        TaxableWages = wages,
    };
}

internal sealed class FakeLocals(params IUsLocalTax[] locals) : IUsLocalTaxSource
{
    public IUsLocalTax? For(string state) => locals.FirstOrDefault(l => l.State == state);
}
