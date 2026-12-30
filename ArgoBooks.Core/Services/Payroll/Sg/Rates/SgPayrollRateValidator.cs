using System.Globalization;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;

namespace ArgoBooks.Core.Services.Payroll.Sg.Rates;

/// <summary>Checks a Singapore edition before the app trusts it, so a damaged or mislabelled file never reaches a pay run.</summary>
public static partial class SgPayrollRateValidator
{
    /// <summary>The number of headers in row 5 of IRAS's IR8A import template, columns A to AR.</summary>
    public const int Ir8aHeaderCount = 44;

    // Tables 2 and 3 put everyone above 65 in one band; the others split at 70.
    private static readonly int[] FiveBands = [0, 55, 60, 65, 70];
    private static readonly int[] FourBands = [0, 55, 60, 65];
    private static readonly string[] TableIds = ["1", "2", "3", "4", "5"];
    private static readonly SgFund[] TableFunds = [SgFund.Cdac, SgFund.Ecf, SgFund.Mbmf, SgFund.Sinda];

    /// <summary>Every problem found, worded for the person building the edition; empty when there are none.</summary>
    public static List<string> Problems(SgPayrollRateTable t)
    {
        var problems = new List<string>();
        CheckEdition(t, problems);
        CheckCpf(t.Cpf, problems);
        CheckFunds(t.Funds, problems);
        CheckSdl(t.Sdl, problems);
        CheckEmploymentAct(t.EmploymentAct, problems);
        CheckHolidays(t, problems);
        CheckIr8a(t.Ir8a, problems);
        CheckIr21(t.Ir21, problems);
        return problems;
    }

    /// <summary>The tables, bands and funds a revision leaves out that the edition it replaces had; empty when it keeps them all.</summary>
    public static List<string> Dropped(SgPayrollRateTable held, SgPayrollRateTable table)
    {
        var dropped = new List<string>();
        foreach (SgCpfTable heldTable in held.Cpf.Tables)
        {
            SgCpfTable? kept = table.Cpf.Tables.FirstOrDefault(t => t.Id == heldTable.Id);
            if (kept == null)
            {
                dropped.Add($"cpf table {heldTable.Id}");
                continue;
            }

            dropped.AddRange(heldTable.Bands.Where(b => kept.Bands.All(k => k.AgeAbove != b.AgeAbove))
                .Select(b => $"cpf table {heldTable.Id} band {b.Label}"));
        }

        dropped.AddRange(held.Funds.Tables.Where(f => table.Funds.Tables.All(k => k.Fund != f.Fund))
            .Select(f => $"fund {FundCode(f.Fund)}"));
        return dropped;
    }

    private static void CheckEdition(SgPayrollRateTable t, List<string> problems)
    {
        if (t.FormatVersion < 1 || t.FormatVersion > SgPayrollRateTable.CurrentFormatVersion)
        {
            problems.Add($"formatVersion {t.FormatVersion} is not one this app reads (1 to {SgPayrollRateTable.CurrentFormatVersion}).");
        }

        if (t.Revision < 0)
        {
            problems.Add("revision must not be negative.");
        }

        Match id = EditionIdPattern().Match(t.EditionId);
        if (!id.Success)
        {
            problems.Add($"editionId '{t.EditionId}' must look like SG-2026.");
        }
        else
        {
            int year = int.Parse(id.Groups[1].Value, CultureInfo.InvariantCulture);
            if (t.EffectiveFrom.Date != new DateTime(year, 1, 1) || t.EffectiveTo.Date != new DateTime(year, 12, 31))
            {
                problems.Add($"{t.EditionId} must run from 1 January {year} to 31 December {year}.");
            }
        }

        if (t.Sources.Count == 0)
        {
            problems.Add("The edition names no sources.");
        }

        foreach (string source in t.Sources.Where(s => !IsWebAddress(s, out _)))
        {
            problems.Add($"Source '{source}' is not a web address.");
        }
    }

    private static void CheckCpf(SgCpfRates cpf, List<string> problems)
    {
        if (cpf.OwCeiling <= 0 || cpf.AnnualCeiling < cpf.OwCeiling)
        {
            problems.Add(Text($"cpf owCeiling {cpf.OwCeiling} must be above 0, and annualCeiling {cpf.AnnualCeiling} no lower than it."));
        }

        // The phase-in only works when the three wage limits rise, since it runs from one to the next.
        bool limitsRise = cpf.NoCpfUpTo >= 0 && cpf.NoCpfUpTo < cpf.EmployeeShareFrom && cpf.EmployeeShareFrom < cpf.FullRateFrom;
        if (!limitsRise)
        {
            problems.Add(Text($"cpf noCpfUpTo {cpf.NoCpfUpTo}, employeeShareFrom {cpf.EmployeeShareFrom} and fullRateFrom {cpf.FullRateFrom} must rise in that order."));
        }

        if (!IsPercent(cpf.LateInterestMonthlyPercent) || cpf.LateInterestMonthlyPercent == 0 || cpf.LateInterestMinimum < 0)
        {
            problems.Add("cpf late interest must be a percent above 0 a month, with a minimum that isn't negative.");
        }

        if (cpf.DueDayOfNextMonth is < 1 or > 28)
        {
            problems.Add($"cpf dueDayOfNextMonth {cpf.DueDayOfNextMonth} must be 1 to 28.");
        }

        foreach (string id in TableIds)
        {
            int count = cpf.Tables.Count(t => t.Id == id);
            if (count == 0)
            {
                problems.Add($"cpf has no Table {id}.");
            }
            else if (count > 1)
            {
                problems.Add($"cpf has Table {id} more than once.");
            }
        }

        foreach (SgCpfTable table in cpf.Tables)
        {
            if (!TableIds.Contains(table.Id))
            {
                problems.Add($"cpf table '{table.Id}' is not one of CPF's Tables 1 to 5.");
                continue;
            }

            CheckCpfTable(cpf, table, limitsRise, problems);
        }
    }

    private static void CheckCpfTable(SgCpfRates cpf, SgCpfTable table, bool limitsRise, List<string> problems)
    {
        string where = $"cpf Table {table.Id}";
        if (string.IsNullOrWhiteSpace(table.Name))
        {
            problems.Add($"{where} has no name.");
        }

        int[] ages = table.Id is "2" or "3" ? FourBands : FiveBands;
        foreach (int age in ages.Where(a => table.Bands.All(b => b.AgeAbove != a)))
        {
            problems.Add(age == 0 ? $"{where} has no band for 55 and below." : $"{where} has no band above {age}.");
        }

        SgCpfBand? previous = null;
        foreach (SgCpfBand band in table.Bands)
        {
            string at = $"{where} band '{band.Label}'";
            if (string.IsNullOrWhiteSpace(band.Label))
            {
                problems.Add($"{where} has a band above {band.AgeAbove} with no label.");
            }

            if (!ages.Contains(band.AgeAbove))
            {
                problems.Add($"{at} starts above {band.AgeAbove}, which is not one of this table's age bands ({string.Join(", ", ages)}).");
            }

            if (previous != null && band.AgeAbove == previous.AgeAbove)
            {
                problems.Add($"{where} has two bands above {band.AgeAbove}, which overlap.");
            }
            else if (previous != null && band.AgeAbove < previous.AgeAbove)
            {
                problems.Add($"{where} bands must rise in age; {at} comes after the band above {previous.AgeAbove}.");
            }

            if (!IsPercent(band.Employer) || !IsPercent(band.Employee) || band.Employer + band.Employee > 100)
            {
                problems.Add(Text($"{at} rates {band.Employer} and {band.Employee} must be percents from 0 to 100, together no more than 100."));
            }
            else if (limitsRise)
            {
                // The employee's share phases in from employeeShareFrom so that it meets the full rate exactly at fullRateFrom.
                decimal expected = band.Employee * cpf.FullRateFrom / (cpf.FullRateFrom - cpf.EmployeeShareFrom);
                if (band.PhaseIn != expected)
                {
                    problems.Add(Text($"{at} phaseIn {band.PhaseIn} doesn't reach the employee's {band.Employee}% at {cpf.FullRateFrom}; it must be {expected}."));
                }
            }

            previous = band;
        }
    }

    private static void CheckFunds(SgFundRates funds, List<string> problems)
    {
        if (funds.MinimumWages < 0)
        {
            problems.Add("funds minimumWages must not be negative.");
        }

        foreach (SgFund fund in TableFunds)
        {
            int count = funds.Tables.Count(t => t.Fund == fund);
            if (count == 0)
            {
                problems.Add($"funds has no {FundCode(fund).ToUpperInvariant()} table.");
            }
            else if (count > 1)
            {
                problems.Add($"funds has the {FundCode(fund).ToUpperInvariant()} table more than once.");
            }
        }

        foreach (SgFundTable table in funds.Tables)
        {
            CheckFundTable(table, problems);
        }
    }

    private static void CheckFundTable(SgFundTable table, List<string> problems)
    {
        string where = $"funds {FundCode(table.Fund).ToUpperInvariant()}";
        if (!TableFunds.Contains(table.Fund))
        {
            problems.Add($"{where} has a table, but its amount is fixed by each employee rather than by wages.");
            return;
        }

        if (string.IsNullOrWhiteSpace(table.Name))
        {
            problems.Add($"{where} has no name.");
        }

        string? code = SgStatutoryCodes.PaymentCode(FundCode(table.Fund));
        if (table.PaymentCode != code)
        {
            problems.Add($"{where} paymentCode '{table.PaymentCode}' must be CPF's code {code}.");
        }

        if (table.Bands.Count == 0)
        {
            problems.Add($"{where} has no bands.");
            return;
        }

        decimal? previous = null;
        for (int i = 0; i < table.Bands.Count; i++)
        {
            SgFundBand band = table.Bands[i];
            string at = $"{where} band {i + 1}";
            bool last = i == table.Bands.Count - 1;
            if (last && band.UpTo != null)
            {
                problems.Add($"{where}'s last band must be open, with no upTo, so the highest wages still pay.");
            }
            else if (!last && band.UpTo == null)
            {
                problems.Add($"{at} has no upTo; only the last band is open.");
            }

            if (band.UpTo is { } upTo)
            {
                if (upTo <= 0 || (previous is { } before && upTo <= before))
                {
                    problems.Add(Text($"{where} bands must rise; {at} ends at {upTo}, after a band ending at {previous ?? 0}."));
                }

                previous = upTo;
            }

            if (band.Amount < 0)
            {
                problems.Add($"{at} amount must not be negative.");
            }

            CheckMbmfParts(table.Fund, at, band, problems);
        }
    }

    private static void CheckMbmfParts(SgFund fund, string at, SgFundBand band, List<string> problems)
    {
        bool hasParts = band.MosqueAndEducation != null || band.Mendaki != null;
        if (fund != SgFund.Mbmf)
        {
            if (hasParts)
            {
                problems.Add($"{at} has MBMF's parts, which only MBMF has.");
            }

            return;
        }

        // The IR8A puts the two parts in different boxes, so they must account for the whole amount.
        if (band.MosqueAndEducation is not { } mosque || band.Mendaki is not { } mendaki || mosque < 0 || mendaki < 0 || mosque + mendaki != band.Amount)
        {
            problems.Add(Text($"{at} needs mosqueAndEducation and mendaki that add up to its amount {band.Amount}."));
        }
    }

    private static void CheckSdl(SgSdlRates sdl, List<string> problems)
    {
        if (!IsPercent(sdl.RatePercent) || sdl.RatePercent == 0 || sdl.WageCap <= 0 || sdl.Minimum < 0 || sdl.Maximum < sdl.Minimum)
        {
            problems.Add("sdl needs a rate above 0%, a wage cap above 0, and a maximum no lower than the minimum.");
        }
        else if (sdl.Maximum != Math.Round(sdl.RatePercent / 100m * sdl.WageCap, 2, MidpointRounding.AwayFromZero))
        {
            problems.Add(Text($"sdl maximum {sdl.Maximum} must be {sdl.RatePercent}% of the wage cap {sdl.WageCap}."));
        }

        if (string.IsNullOrWhiteSpace(sdl.PayNowUen))
        {
            problems.Add("sdl has no PayNow UEN for months when nobody has CPF.");
        }
    }

    private static void CheckEmploymentAct(SgEmploymentActRates ea, List<string> problems)
    {
        if (ea.WorkmanBasicLimit <= 0 || ea.NonWorkmanBasicLimit <= 0 || ea.NonWorkmanHourlyCap <= 0)
        {
            problems.Add("employmentAct Part 4 limits and the non-workman hourly cap must be above 0.");
        }

        if (ea.OvertimeMultiplier < 1 || ea.HoursPerWeek is <= 0 or > 168 || ea.MonthlyOvertimeLimit <= 0)
        {
            problems.Add("employmentAct needs an overtime multiplier of at least 1, hours a week from 1 to 168 and a monthly overtime limit above 0.");
        }

        if (ea.PayWithinDays < 1 || ea.OvertimePayWithinDays < 1)
        {
            problems.Add("employmentAct payWithinDays and overtimePayWithinDays must be at least 1.");
        }

        decimal[] limits = [ea.DamageLimitPercent, ea.AccommodationLimitPercent, ea.AdvanceLimitPercent, ea.TotalDeductionLimitPercent];
        if (limits.Any(l => !IsPercent(l) || l == 0))
        {
            problems.Add("employmentAct deduction limits must be percents above 0.");
        }

        if (ea.AnnualLeaveDays.Count == 0 || ea.AnnualLeaveDays.Any(d => d < 0)
            || ea.AnnualLeaveDays.Zip(ea.AnnualLeaveDays.Skip(1)).Any(p => p.Second < p.First))
        {
            problems.Add("employmentAct annualLeaveDays must list each service year's days, never falling.");
        }
    }

    private static void CheckHolidays(SgPayrollRateTable t, List<string> problems)
    {
        if (t.Holidays.Count == 0)
        {
            problems.Add("The edition has no public holidays.");
        }

        DateTime? previous = null;
        foreach (SgPublicHoliday holiday in t.Holidays)
        {
            if (string.IsNullOrWhiteSpace(holiday.Name))
            {
                problems.Add($"The holiday on {holiday.Date:yyyy-MM-dd} has no name.");
            }

            if (!t.Covers(holiday.Date))
            {
                problems.Add($"{holiday.Name} on {holiday.Date:yyyy-MM-dd} is outside {t.EditionId}'s year.");
            }

            if (previous is { } before && holiday.Date.Date <= before.Date)
            {
                problems.Add($"Holidays must be in date order with no day twice; {holiday.Name} on {holiday.Date:yyyy-MM-dd} comes after {before:yyyy-MM-dd}.");
            }

            previous = holiday.Date;
        }
    }

    private static void CheckIr8a(SgIr8aRules ir8a, List<string> problems)
    {
        // The template is downloaded from this address, so it must be IRAS's own site.
        if (!IsWebAddress(ir8a.TemplateUrl, out Uri? url) || url.Scheme != Uri.UriSchemeHttps
            || !(url.Host.Equals("gov.sg", StringComparison.OrdinalIgnoreCase) || url.Host.EndsWith(".gov.sg", StringComparison.OrdinalIgnoreCase)))
        {
            problems.Add($"ir8a templateUrl '{ir8a.TemplateUrl}' must be an https address on gov.sg.");
        }

        if (string.IsNullOrWhiteSpace(ir8a.TemplateVersion))
        {
            problems.Add("ir8a has no templateVersion to match the template's cell A1.");
        }

        if (ir8a.Headers.Count != Ir8aHeaderCount)
        {
            problems.Add($"ir8a has {ir8a.Headers.Count} headers; row 5 of IRAS's template has {Ir8aHeaderCount}, columns A to AR.");
        }

        for (int i = 0; i < ir8a.Headers.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(ir8a.Headers[i]))
            {
                problems.Add($"ir8a header {i + 1} is blank.");
            }
        }

        if (ir8a.Banks.Count == 0)
        {
            problems.Add("ir8a has no banks.");
        }

        foreach (IGrouping<string, SgBank> twice in ir8a.Banks.GroupBy(b => b.Name, StringComparer.Ordinal).Where(g => g.Count() > 1))
        {
            problems.Add($"ir8a lists the bank '{twice.Key}' more than once.");
        }

        foreach (SgBank bank in ir8a.Banks.Where(b => string.IsNullOrWhiteSpace(b.Name) || !BankCodePattern().IsMatch(b.Code)))
        {
            problems.Add($"ir8a bank '{bank.Name}' needs a name and IRAS's 4-digit code, not '{bank.Code}'.");
        }

        if (ir8a.AisThreshold < 1 || ir8a.MaxRecordsPerFile < 1)
        {
            problems.Add("ir8a aisThreshold and maxRecordsPerFile must be at least 1.");
        }

        if (ir8a.DueMonth is < 1 or > 12 || ir8a.DueDay < 1 || ir8a.DueDay > DateTime.DaysInMonth(2001, ir8a.DueMonth))
        {
            problems.Add($"ir8a due day {ir8a.DueDay} of month {ir8a.DueMonth} is not a date.");
        }
    }

    private static void CheckIr21(SgIr21Rules ir21, List<string> problems)
    {
        if (ir21.ShortStayDays is < 1 or > 366 || ir21.LowIncome <= 0 || ir21.NoticeMonths < 0 || ir21.DirectivePayDays < 1)
        {
            problems.Add("ir21 needs short-stay days from 1 to 366, a low income above 0, notice months that aren't negative and at least 1 day to pay a directive.");
        }
    }

    private static string FundCode(SgFund fund) => fund switch
    {
        SgFund.Cdac => SgStatutoryCodes.Cdac,
        SgFund.Ecf => SgStatutoryCodes.Ecf,
        SgFund.Mbmf => SgStatutoryCodes.Mbmf,
        SgFund.Sinda => SgStatutoryCodes.Sinda,
        _ => SgStatutoryCodes.CommunityChest,
    };

    private static bool IsPercent(decimal value) => value is >= 0 and <= 100;

    private static bool IsWebAddress(string? text, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Uri? url) =>
        Uri.TryCreate(text, UriKind.Absolute, out url) && (url.Scheme == Uri.UriSchemeHttps || url.Scheme == Uri.UriSchemeHttp);

    private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^SG-(\d{4})$")]
    private static partial Regex EditionIdPattern();

    [GeneratedRegex(@"^\d{4}$")]
    private static partial Regex BankCodePattern();
}
