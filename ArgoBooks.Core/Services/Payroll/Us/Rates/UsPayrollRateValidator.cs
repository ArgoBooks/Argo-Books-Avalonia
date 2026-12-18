using System.Text.RegularExpressions;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.Rates;

/// <summary>Checks a downloaded edition is sound before it replaces anything. An empty list means it is.</summary>
public static partial class UsPayrollRateValidator
{
    [GeneratedRegex(@"^US-\d{4}-(01|07)$")]
    private static partial Regex EditionPattern();

    [GeneratedRegex(@"^\d{5}$")]
    private static partial Regex ZipPattern();

    [GeneratedRegex(@"^[A-Za-z]{2}$")]
    private static partial Regex StatePattern();

    public static List<string> Validate(UsPayrollRateTable? table)
    {
        var problems = new List<string>();
        if (table == null)
        {
            problems.Add("There is no rate edition.");
            return problems;
        }

        try
        {
            Check(table, problems);
        }
        catch (NullReferenceException)
        {
            // A server file can null any section; whatever the checks did not name is still a refusal.
            problems.Add("The edition has an empty section where figures are required.");
        }

        return problems;
    }

    private static void Check(UsPayrollRateTable table, List<string> problems)
    {
        if (table.Federal == null)
        {
            problems.Add("Federal figures are missing.");
        }
        else
        {
            ValidateFederal(table.Federal, problems);
        }

        if (table.States == null || table.LocalAreas == null || table.Collectors == null
            || table.Zips == null || table.Census == null)
        {
            problems.Add("The states, local areas, collectors, ZIP or Census section is missing.");
            return;
        }

        if (!EditionPattern().IsMatch(table.EditionId ?? string.Empty))
        {
            problems.Add($"Edition id '{table.EditionId}' must look like US-2026-01 or US-2026-07.");
        }

        if (table.EffectiveFrom >= table.EffectiveTo)
        {
            problems.Add($"Effective from {table.EffectiveFrom:yyyy-MM-dd} must be before effective to {table.EffectiveTo:yyyy-MM-dd}.");
        }

        // A pay date is matched to its edition by these dates, so they must be the half-year the id names.
        Match id = EditionPattern().Match(table.EditionId ?? string.Empty);
        if (id.Success)
        {
            int year = int.Parse(table.EditionId![3..7]);
            bool first = id.Groups[1].Value == "01";
            var from = new DateTime(year, first ? 1 : 7, 1);
            var to = first ? new DateTime(year, 6, 30) : new DateTime(year, 12, 31);
            if (table.EffectiveFrom.Date != from || table.EffectiveTo.Date != to)
            {
                problems.Add($"Edition '{table.EditionId}' must run {from:yyyy-MM-dd} to {to:yyyy-MM-dd}, but runs {table.EffectiveFrom:yyyy-MM-dd} to {table.EffectiveTo:yyyy-MM-dd}.");
            }
        }

        foreach ((string key, List<UsStateRates> versions) in table.States)
        {
            if (!StatePattern().IsMatch(key))
            {
                problems.Add($"State key '{key}' must be two letters.");
            }

            if (versions == null)
            {
                problems.Add($"State '{key}' has no entries.");
                continue;
            }

            foreach (UsStateRates state in versions)
            {
                if (state == null)
                {
                    problems.Add($"State '{key}' has an empty entry.");
                    continue;
                }

                if (!string.Equals(state.State, key, StringComparison.OrdinalIgnoreCase))
                {
                    problems.Add($"State entry under '{key}' says it is '{state.State}'.");
                }

                foreach (UsDepositOption option in state.Deposits)
                {
                    CheckDue(option.Due, $"State {key} deposit", problems);
                }

                CheckDue(state.Unemployment.Due, $"State {key} unemployment", problems);
            }
        }

        var collectorIds = new HashSet<string>(table.Collectors.Select(c => c.Id), StringComparer.OrdinalIgnoreCase);
        foreach (UsCollector collector in table.Collectors)
        {
            foreach (UsDepositOption option in collector.Deposits)
            {
                CheckDue(option.Due, $"Collector {collector.Id} deposit", problems);
            }
        }

        var areaIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (UsLocalAreaRates area in table.LocalAreas)
        {
            if (!areaIds.Add(area.Id))
            {
                problems.Add($"Local area id '{area.Id}' appears more than once.");
            }

            if (!collectorIds.Contains(area.CollectorId))
            {
                problems.Add($"Local area '{area.Id}' names collector '{area.CollectorId}', which the edition does not have.");
            }
        }

        foreach ((string zip, List<string> ids) in table.Zips)
        {
            if (!ZipPattern().IsMatch(zip))
            {
                problems.Add($"ZIP key '{zip}' must be five digits.");
            }

            CheckMapped($"ZIP {zip}", ids, areaIds, problems);
        }

        foreach ((string key, List<string> ids) in table.Census)
        {
            CheckMapped($"Census key {key}", ids, areaIds, problems);
        }

    }

    private static void ValidateFederal(UsFederalRates federal, List<string> problems)
    {
        void Positive(string name, decimal value)
        {
            if (value <= 0)
            {
                problems.Add($"Federal {name} must be above zero, but is {value}.");
            }
        }

        Positive("year", federal.Year);
        Positive("Social Security rate", federal.SocialSecurity.Rate);
        Positive("Social Security wage base", federal.SocialSecurity.WageBase);
        Positive("Medicare rate", federal.Medicare.Rate);
        Positive("Additional Medicare rate", federal.Medicare.AdditionalRate);
        Positive("Additional Medicare threshold", federal.Medicare.AdditionalThreshold);
        Positive("FUTA gross rate", federal.Futa.GrossRate);
        Positive("FUTA maximum credit", federal.Futa.MaxCredit);
        Positive("FUTA wage base", federal.Futa.WageBase);
        Positive("FUTA deposit threshold", federal.Futa.DepositThreshold);
        Positive("supplemental rate", federal.Supplemental.Rate);
        Positive("supplemental high rate", federal.Supplemental.HighRate);
        Positive("supplemental high threshold", federal.Supplemental.HighThreshold);
        Positive("next-day deposit threshold", federal.Deposits.NextDayThreshold);
        Positive("quarterly de minimis", federal.Deposits.QuarterlyDeMinimis);

        UsFederalWithholdingRates w = federal.Withholding;
        foreach ((UsFilingStatus status, List<UsWithholdingBracket> rows) in w.Form2020.Standard)
        {
            CheckAscending($"Federal standard {status} brackets", rows, problems);
        }

        foreach ((UsFilingStatus status, List<UsWithholdingBracket> rows) in w.Form2020.Step2Checkbox)
        {
            CheckAscending($"Federal Step 2 {status} brackets", rows, problems);
        }

        CheckAscending("Federal pre-2020 single brackets", w.Pre2020.Single, problems);
        CheckAscending("Federal pre-2020 married brackets", w.Pre2020.Married, problems);
    }

    // The rows are "wages over", so the last row is open ended by construction; each row must start above the one before.
    private static void CheckAscending(string name, List<UsWithholdingBracket> rows, List<string> problems)
    {
        for (int i = 1; i < rows.Count; i++)
        {
            if (rows[i].Over <= rows[i - 1].Over)
            {
                problems.Add($"{name} must ascend, but {rows[i].Over} follows {rows[i - 1].Over}.");
            }
        }
    }

    private static void CheckDue(UsDueRule due, string where, List<string> problems)
    {
        if (!UsDueRule.Known.Contains(due.Rule))
        {
            problems.Add($"{where} has unknown due rule '{due.Rule}'.");
        }
    }

    private static void CheckMapped(string where, List<string> ids, HashSet<string> areaIds, List<string> problems)
    {
        foreach (string id in ids)
        {
            if (!areaIds.Contains(id))
            {
                problems.Add($"{where} maps to '{id}', which is not a local area.");
            }
        }
    }
}
