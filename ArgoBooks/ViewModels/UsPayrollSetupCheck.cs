using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using ArgoBooks.Localization;

namespace ArgoBooks.ViewModels;

/// <summary>What a US company still has to fill in on the Payroll setup window before a pay run can start.</summary>
public static class UsPayrollSetupCheck
{
    // Only its certificate test is used, which reads each state's own form and no rates.
    private static readonly UsPayrollEngine Engine = new();

    /// <summary>The items missing, given the EIN text and the setup window's state rows as they stand.</summary>
    public static IReadOnlyList<string> Missing(string? ein, IEnumerable<UsStateAccountRow> rows)
    {
        var missing = new List<string>();
        if (Digits(ein).Length != 9)
        {
            missing.Add("Employer identification number (EIN)".Translate());
        }

        foreach (UsStateAccountRow row in rows)
        {
            if (row.ShowUnemployment && string.IsNullOrWhiteSpace(row.UnemploymentRate))
            {
                missing.Add("{0} unemployment rate".TranslateFormat(row.StateName));
            }

            foreach (UsProgramSetupRow program in row.Programs.Where(p => p.RateRequired && string.IsNullOrWhiteSpace(p.Rate)))
            {
                missing.Add("{0} rate".TranslateFormat(program.Name));
            }
        }

        return missing;
    }

    /// <summary>The items missing from the saved company data, matching what the setup window shows when it first opens.</summary>
    public static IReadOnlyList<string> Missing(CompanyData data, UsPayrollRateService rates) =>
        Missing(data.Settings.Company.Ein, StateRows(data, rates, () => { }));

    /// <summary>The setup window's state rows from the saved setup: every state an active employee works in, and every home state that withholds for one.</summary>
    internal static List<UsStateAccountRow> StateRows(CompanyData data, UsPayrollRateService rates, Action changed)
    {
        UsPayrollSetup? setup = data.Settings.Company.UsPayroll;
        (UsPayrollRateTable? edition, DateTime onDate) = CurrentEdition(rates);
        int employees = UsPayrollService.ActiveEmployees(data);

        return SetupStates(data, edition, onDate)
            .Select(s => new UsStateAccountRow(s.State, setup?.States.FirstOrDefault(a => a.State == s.State), changed,
                edition?.StateFor(s.State, onDate), s.Works, employees))
            .ToList();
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

    /// <summary>The states the active employees work in, and the home states the engine withholds for, in the order the setup window lists them.</summary>
    private static IReadOnlyList<(string State, bool Works)> SetupStates(CompanyData data, UsPayrollRateTable? edition, DateTime onDate)
    {
        var active = data.Employees.Where(e => !e.IsArchived).ToList();
        var worked = active.Select(e => Code(e.Province)).Where(s => s.Length > 0).ToHashSet();
        HashSet<string> homes = edition == null
            ? []
            : active.Where(e => UsPayrollEngine.HomeWithholding(edition, e.Address.State ?? string.Empty, e.Province ?? string.Empty, onDate,
                        Engine.ClaimsReciprocity(e.Us ?? new UsEmployee(), e.Province ?? string.Empty)) != UsHomeWithholding.None)
                .Select(e => Code(e.Address.State))
                .Where(s => !worked.Contains(s))
                .ToHashSet();

        return worked.Select(s => (s, true))
            .Concat(homes.Select(s => (s, false)))
            .OrderBy(s => UsStates.Name(s.Item1), StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string Code(string? state) => (state ?? string.Empty).Trim().ToUpperInvariant();

    internal static string Digits(string? text) => new((text ?? string.Empty).Where(char.IsAsciiDigit).ToArray());
}
