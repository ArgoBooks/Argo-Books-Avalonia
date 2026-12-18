using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using ArgoBooks.Localization;

namespace ArgoBooks.ViewModels;

/// <summary>What a US company still has to fill in on the Payroll setup window before a pay run can start.</summary>
public static class UsPayrollSetupCheck
{
    /// <summary>The items missing, given the EIN text and each state's name with whether it has an unemployment rate.</summary>
    public static IReadOnlyList<string> Missing(string? ein, IEnumerable<(string StateName, bool HasRate)> states)
    {
        var missing = new List<string>();
        if (Digits(ein).Length != 9)
        {
            missing.Add("Employer identification number (EIN)".Translate());
        }

        foreach ((string stateName, bool hasRate) in states)
        {
            if (!hasRate)
            {
                missing.Add($"{stateName} {"unemployment rate".Translate()}");
            }
        }

        return missing;
    }

    /// <summary>The items missing from the saved company data, matching what the setup window shows when it first opens.</summary>
    public static IReadOnlyList<string> Missing(CompanyData data, UsPayrollRateService rates)
    {
        var setup = data.Settings.Company.UsPayroll;
        (UsPayrollRateTable? edition, DateTime onDate) = CurrentEdition(rates);

        var states = ActiveStates(data).Select(state =>
            (UsStates.Name(state),
                UsStateAccountRow.StartRate(setup?.States.FirstOrDefault(s => s.State == state), edition?.StateFor(state, onDate)) != null));

        return Missing(data.Settings.Company.Ein, states);
    }

    /// <summary>Setup is for the pay runs to come, so today's edition applies, or the latest one when none covers today.</summary>
    internal static (UsPayrollRateTable? Edition, DateTime OnDate) CurrentEdition(UsPayrollRateService rates)
    {
        var edition = rates.GetForDate(DateTime.Today) ?? rates.GetAll().OrderByDescending(t => t.EffectiveFrom).FirstOrDefault();
        DateTime onDate = edition == null
            ? DateTime.Today
            : DateTime.Today < edition.EffectiveFrom ? edition.EffectiveFrom
            : DateTime.Today > edition.EffectiveTo ? edition.EffectiveTo
            : DateTime.Today;
        return (edition, onDate);
    }

    /// <summary>The states the active employees live in, in the order the setup window lists them.</summary>
    internal static IReadOnlyList<string> ActiveStates(CompanyData data) =>
        data.Employees.Where(e => !e.IsArchived)
            .Select(e => (e.Province ?? string.Empty).Trim().ToUpperInvariant())
            .Where(p => p.Length > 0)
            .Distinct()
            .OrderBy(UsStates.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    internal static string Digits(string? text) => new((text ?? string.Empty).Where(char.IsAsciiDigit).ToArray());
}
