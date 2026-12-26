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

    /// <param name="strict">True for the rate tool, which also refuses a formula field the state's code doesn't read; the app reads such a field as one a later release added.</param>
    public static List<string> Validate(UsPayrollRateTable? table, bool strict = false)
    {
        var problems = new List<string>();
        if (table == null)
        {
            problems.Add("There is no rate edition.");
            return problems;
        }

        try
        {
            Check(table, problems, strict);
        }
        catch (NullReferenceException)
        {
            // A server file can null any section; whatever the checks did not name is still a refusal.
            problems.Add("The edition has an empty section where figures are required.");
        }
        catch (Exception ex)
        {
            problems.Add($"The edition could not be checked: {ex.Message}");
        }

        return problems;
    }

    private static void Check(UsPayrollRateTable table, List<string> problems, bool strict)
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
            || table.Zips == null || table.Census == null || table.ZipMajority == null || table.Deductions == null)
        {
            problems.Add("The states, local areas, collectors, ZIP, Census or deduction section is missing.");
            return;
        }

        // A newer layout may hold rules this app would read wrongly, so only layouts it was written for are accepted.
        if (table.FormatVersion < 1 || table.FormatVersion > UsPayrollRateTable.CurrentFormatVersion)
        {
            problems.Add($"The edition is in file format version {table.FormatVersion}, but this app reads versions 1 to {UsPayrollRateTable.CurrentFormatVersion}.");
        }

        if (!EditionPattern().IsMatch(table.EditionId ?? string.Empty))
        {
            problems.Add($"Edition id '{table.EditionId}' must look like US-2026-01 or US-2026-07.");
        }
        else
        {
            int editionYear = int.Parse(table.EditionId![3..7]);
            if (table.Federal != null && table.Federal.Year != editionYear)
            {
                problems.Add($"Federal figures are for {table.Federal.Year}, but the edition is for {editionYear}.");
            }

            if (table.Deductions.Year != editionYear)
            {
                problems.Add($"Deduction limits are for {table.Deductions.Year}, but the edition is for {editionYear}.");
            }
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

        foreach ((string zip, List<string> ids) in table.ZipMajority)
        {
            List<string> listed = table.Zips.GetValueOrDefault(zip) ?? [];
            foreach (string majority in ids.Where(m => !listed.Contains(m, StringComparer.OrdinalIgnoreCase)))
            {
                problems.Add($"ZIP {zip} says {majority} covers most of it, but its ZIP list doesn't have {majority}.");
            }
        }

        if (problems.Count == 0)
        {
            TryEveryCalculation(table, problems, strict);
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
        Positive("Step 1g amount for married filing jointly", w.Form2020.Step1gMarriedJointly);
        Positive("Step 1g amount for other filing statuses", w.Form2020.Step1gOther);
        Positive("pre-2020 allowance amount", w.Pre2020.AllowanceAmount);
        Positive("nonresident alien amount for a 2020 or later form", w.NonresidentAlienAdded.Form2020);
        Positive("nonresident alien amount for a pre-2020 form", w.NonresidentAlienAdded.Pre2020);

        foreach (UsFilingStatus status in Enum.GetValues<UsFilingStatus>())
        {
            CheckTable($"Federal standard {status} brackets", w.Form2020.Standard.GetValueOrDefault(status), problems);
            CheckTable($"Federal Step 2 {status} brackets", w.Form2020.Step2Checkbox.GetValueOrDefault(status), problems);
        }

        CheckTable("Federal pre-2020 single brackets", w.Pre2020.Single, problems);
        CheckTable("Federal pre-2020 married brackets", w.Pre2020.Married, problems);
    }

    private static void CheckTable(string name, List<UsWithholdingBracket>? rows, List<string> problems)
    {
        if (rows == null || rows.Count == 0)
        {
            problems.Add($"{name} are missing.");
            return;
        }

        if (rows[0].Over != 0)
        {
            problems.Add($"{name} must start at 0, but start at {rows[0].Over}.");
        }

        CheckAscending(name, rows, problems);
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
