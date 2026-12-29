using System.Globalization;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Models.Payroll.India.Rates;

namespace ArgoBooks.Core.Services.Payroll.India.Rates;

/// <summary>Checks an Indian edition before the app trusts it, so a damaged or mislabelled file never reaches a pay run.</summary>
public static partial class IndiaPayrollRateValidator
{
    /// <summary>Every problem found, worded for the person building the edition; empty when there are none.</summary>
    public static List<string> Validate(IndiaPayrollRateTable table)
    {
        var problems = new List<string>();

        if (table.FormatVersion < 1 || table.FormatVersion > IndiaPayrollRateTable.CurrentFormatVersion)
        {
            problems.Add($"formatVersion {table.FormatVersion} is not one this app reads (1 to {IndiaPayrollRateTable.CurrentFormatVersion}).");
        }

        if (table.Revision < 0)
        {
            problems.Add("revision must not be negative.");
        }

        CheckIncomeTax(table.IncomeTax, problems);

        Match id = EditionIdPattern().Match(table.EditionId);
        if (!id.Success)
        {
            problems.Add($"editionId '{table.EditionId}' must look like IN-2026-27.");
        }
        else
        {
            int start = int.Parse(id.Groups[1].Value, CultureInfo.InvariantCulture);
            if (int.Parse(id.Groups[2].Value, CultureInfo.InvariantCulture) != (start + 1) % 100)
            {
                problems.Add($"editionId '{table.EditionId}' must name one tax year, such as IN-{start}-{(start + 1) % 100:D2}.");
            }
            else if (table.EffectiveFrom.Date != new DateTime(start, 4, 1) || table.EffectiveTo.Date != new DateTime(start + 1, 3, 31))
            {
                problems.Add($"{table.EditionId} must run from 1 April {start} to 31 March {start + 1}.");
            }
        }

        CheckSocialSecurity(table, problems);

        foreach ((string state, List<IndiaStateRates> versions) in table.States)
        {
            CheckState(table, state, versions, problems);
        }

        return problems;
    }

    private static void CheckState(IndiaPayrollRateTable table, string state, List<IndiaStateRates> versions, List<string> problems)
    {
        if (!StateCodePattern().IsMatch(state))
        {
            problems.Add($"State '{state}' must be a two-letter code such as MH.");
        }

        if (versions.Count == 0)
        {
            problems.Add($"{state} has no figures.");
            return;
        }

        DateTime? previous = null;
        for (int i = 0; i < versions.Count; i++)
        {
            IndiaStateRates version = versions[i];
            if (!string.Equals(version.State, state, StringComparison.OrdinalIgnoreCase))
            {
                problems.Add($"{state} holds figures for '{version.State}'.");
            }

            // Only the first version may leave its date out, since a later one without a date would never be the one in force.
            if (version.EffectiveFrom is not { } from)
            {
                if (i > 0)
                {
                    problems.Add($"{state} version {i + 1} has no effectiveFrom.");
                }

                continue;
            }

            if (!table.Covers(from))
            {
                problems.Add($"{state} version {i + 1} starts on {from:yyyy-MM-dd}, outside {table.EditionId}.");
            }

            if (previous is { } earlier && from.Date <= earlier.Date)
            {
                problems.Add($"{state} versions must be in date order; version {i + 1} starts on {from:yyyy-MM-dd}.");
            }

            previous = from;
        }
    }

    [GeneratedRegex(@"^IN-(\d{4})-(\d{2})$")]
    private static partial Regex EditionIdPattern();

    [GeneratedRegex("^[A-Z]{2}$")]
    private static partial Regex StateCodePattern();
}
