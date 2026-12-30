using System.Globalization;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Models.Payroll.India;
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
        CheckLeaving(table.Leaving, problems);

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

        foreach ((string state, List<IndiaProfessionalTaxRates> versions) in table.ProfessionalTax)
        {
            CheckVersions(table, state, "Professional Tax", versions, problems, CheckProfessionalTax);
        }

        // Each of a state's funds keeps its own dated versions.
        foreach ((string state, List<IndiaLabourWelfareFundRates> versions) in table.LabourWelfareFund)
        {
            if (versions.Count == 0)
            {
                CheckVersions(table, state, "Labour Welfare Fund", versions, problems, CheckLabourWelfareFund);
            }

            foreach (IGrouping<string, IndiaLabourWelfareFundRates> fund in versions.GroupBy(v => v.Fund.ToLowerInvariant()))
            {
                string levy = fund.Key.Length == 0 ? "Labour Welfare Fund" : $"Labour Welfare Fund {fund.Key}";
                CheckVersions(table, state, levy, fund.ToList(), problems, CheckLabourWelfareFund);
            }

            if (versions.Any(v => v.Fund.Length == 0) && versions.Any(v => v.Fund.Length > 0))
            {
                problems.Add($"{state} Labour Welfare Fund mixes a fund without an id with named funds; give every fund an id.");
            }
        }

        return problems;
    }

    private static void CheckVersions<T>(IndiaPayrollRateTable table, string state, string levy, List<T> versions, List<string> problems,
        Action<string, T, List<string>> checkFigures) where T : IndiaStateRates
    {
        if (!StateCodePattern().IsMatch(state))
        {
            problems.Add($"{levy} state '{state}' must be a two-letter code such as MH.");
        }

        if (versions.Count == 0)
        {
            problems.Add($"{state} {levy} has no figures.");
            return;
        }

        DateTime? previous = null;
        for (int i = 0; i < versions.Count; i++)
        {
            T version = versions[i];
            string where = $"{state} {levy} version {i + 1}";
            if (!string.Equals(version.State, state, StringComparison.OrdinalIgnoreCase))
            {
                problems.Add($"{state} {levy} holds figures for '{version.State}'.");
            }

            CheckCommon(where, version, problems);
            if (version.Levied)
            {
                checkFigures(where, version, problems);
            }

            // A pending version waits for a date, so it comes after every dated one and only one can wait.
            if (version.Pending)
            {
                if (version.EffectiveFrom != null || i != versions.Count - 1 || i == 0)
                {
                    problems.Add($"{where} is pending, so it has no effectiveFrom and comes last, after a version in force.");
                }

                continue;
            }

            // Only the first version may leave its date out, since a later one without a date would never be the one in force.
            if (version.EffectiveFrom is not { } from)
            {
                if (i > 0)
                {
                    problems.Add($"{where} has no effectiveFrom.");
                }

                continue;
            }

            // Earlier versions may stay as history, but none may start after the edition ends.
            if (from.Date > table.EffectiveTo.Date)
            {
                problems.Add($"{where} starts on {from:yyyy-MM-dd}, after {table.EditionId} ends.");
            }

            if (previous is { } earlier && from.Date <= earlier.Date)
            {
                problems.Add($"{state} {levy} versions must be in date order; version {i + 1} starts on {from:yyyy-MM-dd}.");
            }

            previous = from;
        }
    }

    private static void CheckCommon(string where, IndiaStateRates version, List<string> problems)
    {
        if (string.IsNullOrWhiteSpace(version.Name))
        {
            problems.Add($"{where} has no name.");
        }

        CheckSources(where, version.Sources, problems);
        if (version.Levied && version.Dues.Count == 0)
        {
            problems.Add($"{where} has no dues, so nobody would be told when to pay.");
        }

        for (int i = 0; i < version.Dues.Count; i++)
        {
            CheckDue($"{where} due {i + 1}", version.Dues[i], problems);
        }

        CheckIdFormat($"{where} employerRegistration", version.EmployerRegistration, problems);
        CheckIdFormat($"{where} employeeId", version.EmployeeId, problems);
    }

    private static void CheckIdFormat(string where, IndiaIdFormat? format, List<string> problems)
    {
        if (format == null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(format.Name) || !PatternMatches(format.Pattern, format.Example))
        {
            problems.Add($"{where} needs a name, and an example its pattern matches.");
        }

        CheckSources(where, format.Sources, problems);
    }

    private static void CheckSources(string where, List<IndiaStateSource> sources, List<string> problems)
    {
        if (sources.Count == 0)
        {
            problems.Add($"{where} names no source.");
        }

        foreach (IndiaStateSource source in sources)
        {
            if (string.IsNullOrWhiteSpace(source.Title)
                || !Uri.TryCreate(source.Url, UriKind.Absolute, out Uri? url) || (url.Scheme != Uri.UriSchemeHttps && url.Scheme != Uri.UriSchemeHttp))
            {
                problems.Add($"{where} has a source without a title or a web address: '{source.Url}'.");
            }
        }
    }

    private static void CheckDue(string where, IndiaLevyDue due, List<string> problems)
    {
        if (due.Task != IndiaDueTask.Pay && string.IsNullOrWhiteSpace(due.Form))
        {
            problems.Add($"{where} files a return but names no form.");
        }

        CheckMonths(where, "periodEndMonths", due.PeriodEndMonths, problems);
        if (due.DaysAfterPayDate is { } days)
        {
            if (days is < 1 or > 90 || due.Day != 0 || due.MonthsAfter != 0 || due.Before)
            {
                problems.Add($"{where} daysAfterPayDate must be 1 to 90, with no day, monthsAfter or before.");
            }
        }
        else if (due.Day is < 1 or > 31)
        {
            problems.Add($"{where} day must be 1 to 31.");
        }

        if (due.MonthsAfter is < 0 or > 12)
        {
            problems.Add($"{where} monthsAfter must be 0 to 12.");
        }

        if (due.LastYearTaxUnder < 0 || due.LastYearTaxAtLeast < 0)
        {
            problems.Add($"{where} has a negative tax limit.");
        }

        if (due.StaffUpTo < 0 || due.StaffOver < 0 || (due is { StaffUpTo: { } most, StaffOver: { } fewest } && fewest >= most))
        {
            problems.Add($"{where} staffUpTo and staffOver must not be negative, and together must leave room for some headcount.");
        }

        if (!Enum.IsDefined(due.Covers))
        {
            problems.Add($"{where} covers an unknown period.");
        }

        CheckSources(where, due.Sources, problems);
    }

    private static void CheckMonths(string where, string field, List<int> months, List<string> problems)
    {
        if (months.Any(m => m is < 1 or > 12) || months.Distinct().Count() != months.Count)
        {
            problems.Add($"{where} {field} must be different months from 1 to 12.");
        }
    }

    private static void CheckProfessionalTax(string where, IndiaProfessionalTaxRates pt, List<string> problems)
    {
        CheckPtFigures(where, pt, pt.LocalBodies.Count > 0, problems);
        CheckLocalBodies(where, pt, problems);

        // A local body that changes the bands or the way of charging is checked as the figures its employees are charged on.
        foreach (IndiaPtLocalBody body in pt.LocalBodies.Where(b => b.Shape != null || b.Bands != null || b.DeductionMonths != null || b.Spread != null))
        {
            CheckPtFigures($"{where} {body.Id}", pt.ForLocalBody(body.Id), false, problems);
        }

        if (pt.MinimumDaysEmployed < 1 || pt.ExemptFromAge is < 14 or > 100 || pt.ExemptFromAgeUpToYearlyPay < 0)
        {
            problems.Add($"{where} has a minimumDaysEmployed under 1, an exemptFromAge outside 14 to 100 or a negative pay limit.");
        }

        if (pt.ShortEngagementDays < 1)
        {
            problems.Add($"{where} shortEngagementDays must be at least 1.");
        }

        if (pt.CatchUpMonth is { } catchUp && (pt.Shape != IndiaPtShape.MonthlyFlatWithExemption || catchUp is < 1 or > 12))
        {
            problems.Add($"{where} catchUpMonth must be a month from 1 to 12, and applies only to the flat shape.");
        }

        if (pt.ReasonsNeedNoIncomeTax.Count > 0 && pt.NoIncomeTaxTest == null)
        {
            problems.Add($"{where} reasonsNeedNoIncomeTax needs a noIncomeTaxTest saying where income tax starts.");
        }

        CheckIncomeTest($"{where} incomeTaxPayersOnly", pt.IncomeTaxPayersOnly, problems);
        CheckIncomeTest($"{where} noIncomeTaxTest", pt.NoIncomeTaxTest, problems);
        if (pt.LumpSum is { } lump)
        {
            bool perBand = AllBands(pt).Any(b => b.LumpSum != null);
            if (lump.Month is < 1 or > 12 || (lump.Amount is not { } amount ? !perBand : amount <= 0 || amount > IndiaProfessionalTaxRates.ConstitutionalYearlyLimit)
                || AllBands(pt).Any(b => b.LumpSum is < 0 or > IndiaProfessionalTaxRates.ConstitutionalYearlyLimit))
            {
                problems.Add($"{where} lumpSum needs a month from 1 to 12 and an amount, its own or each band's, above zero and up to {IndiaProfessionalTaxRates.ConstitutionalYearlyLimit}.");
            }

            for (int i = 0; i < lump.Dues.Count; i++)
            {
                CheckDue($"{where} lumpSum due {i + 1}", lump.Dues[i], problems);
            }

            CheckSources($"{where} lumpSum", lump.Sources, problems);
        }
        else if (AllBands(pt).Any(b => b.LumpSum != null))
        {
            problems.Add($"{where} gives bands a lumpSum but has no lumpSum block saying when it is taken.");
        }

        if (pt.BusinessOwnTax is { } business)
        {
            CheckBusinessOwnTax($"{where} businessOwnTax", business, problems);
        }

        CheckReasons(where, pt.ExemptionReasons, pt.UncheckedReasons, problems);
        foreach (IndiaPtLocalBody body in pt.LocalBodies.Where(b => b.ExemptionReasons != null || b.UncheckedReasons != null))
        {
            CheckReasons($"{where} {body.Id}", body.ExemptionReasons ?? pt.ExemptionReasons, body.UncheckedReasons ?? pt.UncheckedReasons, problems);
        }

        if (pt.DeductionMonthsChecked == false && pt.DeductionMonths.Count == 0 && pt.LocalBodies.All(b => b.DeductionMonths is not { Count: > 0 }))
        {
            problems.Add($"{where} deductionMonthsChecked is false but it has no deduction months.");
        }
    }

    // A reason left unread must be one the version offers, where it limits the reasons at all.
    private static void CheckReasons(string where, List<IndiaPtExemptReason> offered, List<IndiaPtExemptReason> notRead, List<string> problems)
    {
        if (offered.Distinct().Count() != offered.Count || notRead.Distinct().Count() != notRead.Count
            || (offered.Count > 0 && notRead.Any(r => !offered.Contains(r))))
        {
            problems.Add($"{where} lists an exemption reason twice, or an unchecked reason it doesn't offer.");
        }
    }

    private static void CheckBusinessOwnTax(string where, IndiaPtBusinessTax business, List<string> problems)
    {
        decimal limit = IndiaProfessionalTaxRates.ConstitutionalYearlyLimit;
        if (string.IsNullOrWhiteSpace(business.Name))
        {
            problems.Add($"{where} needs a name.");
        }

        if (business.Entries.Count == 0)
        {
            List<decimal> amounts = business.ByStaff.Count > 0 ? business.ByStaff.Select(b => b.Amount).ToList() : [business.YearlyAmount];
            if (amounts.Any(a => a <= 0 || a > limit) || !StaffBandsRise(business.ByStaff))
            {
                problems.Add($"{where} needs amounts above zero and up to {limit}, its staff bands rising with only the top one open.");
            }
        }
        else if (business.YearlyAmount != 0 || business.ByStaff.Count > 0)
        {
            problems.Add($"{where} has entries, so its yearlyAmount and byStaff must be left out.");
        }

        for (int i = 0; i < business.Entries.Count; i++)
        {
            IndiaPtBusinessEntry entry = business.Entries[i];
            string at = $"{where} entry {i + 1}";
            List<decimal> amounts = entry.ByTurnover.Count > 0 ? entry.ByTurnover.Select(b => b.Amount).ToList()
                : entry.ByStaff.Count > 0 ? entry.ByStaff.Select(b => b.Amount).ToList() : [entry.Amount];
            if (entry.Kinds.Distinct().Count() != entry.Kinds.Count || (entry.ByTurnover.Count > 0 && entry.ByStaff.Count > 0)
                || (entry.Amount != 0 && (entry.ByTurnover.Count > 0 || entry.ByStaff.Count > 0)))
            {
                problems.Add($"{at} must list each kind once and give a flat amount, turnover bands or staff bands, only one of them.");
            }

            if (amounts.Any(a => a < 0 || a > limit) || amounts.All(a => a <= 0) || !StaffBandsRise(entry.ByStaff)
                || entry.ByTurnover.Any(b => b.February != null || b.LumpSum != null))
            {
                problems.Add($"{at} needs amounts from 0 to {limit}, at least one above zero, its staff bands rising with only the top one open.");
            }

            if (entry.ByTurnover.Count > 0)
            {
                CheckBands(at, "byTurnover", entry.ByTurnover, problems);
            }

            CheckSources(at, entry.Sources, problems);
        }

        if (business.LateEnrolment is { } late)
        {
            if (late.EnrolledFromMonth is < 1 or > 12 || late.EnrolledFromDay < 1
                || late.EnrolledFromDay > DateTime.DaysInMonth(2001, Math.Clamp(late.EnrolledFromMonth, 1, 12))
                || (late.WithinMonths == null) == (late.WithinDays == null) || late.WithinMonths is < 1 or > 12 || late.WithinDays is < 1 or > 90)
            {
                problems.Add($"{where} lateEnrolment needs a real day of the year, and withinMonths from 1 to 12 or withinDays from 1 to 90, not both.");
            }

            CheckSources($"{where} lateEnrolment", late.Sources, problems);
        }

        CheckSources(where, business.Sources, problems);
        CheckDue($"{where} due", business.Due, problems);
    }

    private static bool StaffBandsRise(List<IndiaStaffBand> bands) =>
        bands.Zip(bands.Skip(1)).All(p => p.First.UpToStaff is { } low && (p.Second.UpToStaff is not { } high || high > low))
        && (bands.Count == 0 || bands[^1].UpToStaff == null) && bands.All(b => b.UpToStaff is null or >= 0);

    private static void CheckIncomeTest(string where, IndiaPtIncomeTest? test, List<string> problems)
    {
        if (test == null)
        {
            return;
        }

        if (test.NewRegimeNilSlab <= 0 || test.NewRegimeStandardDeduction < 0 || test.OldRegimeStandardDeduction < 0
            || test.OldRegimeNilSlabs.Count == 0 || test.OldRegimeNilSlabs[0].FromAge != 0 || test.OldRegimeNilSlabs.Any(s => s.NilSlab <= 0)
            || test.OldRegimeNilSlabs.Zip(test.OldRegimeNilSlabs.Skip(1)).Any(p => p.Second.FromAge <= p.First.FromAge))
        {
            problems.Add($"{where} needs nil slabs above zero, standard deductions not negative, and old-regime slabs by rising age from 0.");
        }

        CheckSources(where, test.Sources, problems);
    }

    // Bands may be left out at the state's level where its local bodies set them.
    private static void CheckPtFigures(string where, IndiaProfessionalTaxRates pt, bool bandsOptional, List<string> problems)
    {
        CheckMonths(where, "deductionMonths", pt.DeductionMonths, problems);
        bool checkBands = !bandsOptional || pt.Bands.Count > 0;
        decimal mostInAYear;
        switch (pt.Shape)
        {
            case IndiaPtShape.MonthlyBands:
                if (checkBands)
                {
                    CheckBands(where, "bands", pt.Bands, problems);
                }

                CheckBands(where, "bandsForWomen", pt.BandsForWomen, problems);
                mostInAYear = StateBands(pt).Select(b => b.Amount * 11 + (b.February ?? b.Amount)).DefaultIfEmpty().Max();
                break;

            case IndiaPtShape.HalfYearlyByLocalBody:
                if (pt.DeductionMonths.Count == 0 || pt.DeductionMonths.Count > 2
                    || pt.DeductionMonths.Select(m => m is >= 4 and <= 9).Distinct().Count() != pt.DeductionMonths.Count)
                {
                    problems.Add($"{where} must take the tax in one month of each half-year, April to September and October to March.");
                }

                if (checkBands)
                {
                    CheckBands(where, "bands", pt.Bands, problems);
                }

                CheckBands(where, "bandsForWomen", pt.BandsForWomen, problems);
                mostInAYear = StateBands(pt).Select(b => b.Amount).DefaultIfEmpty().Max() * Math.Max(1, pt.DeductionMonths.Count);
                break;

            case IndiaPtShape.YearlyBandsTakenMonthly:
                if (checkBands)
                {
                    CheckBands(where, "bands", pt.Bands, problems);
                }

                CheckBands(where, "bandsForWomen", pt.BandsForWomen, problems);
                mostInAYear = StateBands(pt).Select(b => b.Amount).DefaultIfEmpty().Max();
                break;

            case IndiaPtShape.MonthlyFlatWithExemption:
                if (pt.MonthlyAmount <= 0)
                {
                    problems.Add($"{where} needs a monthlyAmount above zero.");
                }

                if (pt.ExemptUpToYearlyPay < 0)
                {
                    problems.Add($"{where} exemptUpToYearlyPay must not be negative.");
                }

                mostInAYear = pt.MonthlyAmount * 12;
                break;

            default:
                problems.Add($"{where} has an unknown shape.");
                return;
        }

        if (pt.Spread != IndiaPtSpread.EvenOverYear && pt.Shape != IndiaPtShape.YearlyBandsTakenMonthly)
        {
            problems.Add($"{where} spread applies only to yearly bands.");
        }

        CheckPtOptions(where, pt, problems);

        if (mostInAYear > IndiaProfessionalTaxRates.ConstitutionalYearlyLimit)
        {
            problems.Add($"{where} can charge {mostInAYear} in a year, over the Constitution's limit of {IndiaProfessionalTaxRates.ConstitutionalYearlyLimit}.");
        }
    }

    // Each option belongs to one way of charging, so a file can't ask for one the engine would ignore.
    private static void CheckPtOptions(string where, IndiaProfessionalTaxRates pt, List<string> problems)
    {
        if ((pt.BonusSpreadOverYear || pt.LeaverLastMonthByDays) && pt.Shape != IndiaPtShape.MonthlyBands)
        {
            problems.Add($"{where} bonusSpreadOverYear and leaverLastMonthByDays apply only to monthly bands.");
        }

        if (pt.BonusSpreadOverYear && pt.WageExcludes.Contains(IndiaPayKind.Bonus))
        {
            problems.Add($"{where} cannot leave bonus out of the wage and also spread it over the year.");
        }

        if ((pt.JoinerPaysFromNextPay || pt.LeaverPaysFromFinalPay || pt.NilPayTakenFromNextPay) && pt.Shape != IndiaPtShape.HalfYearlyByLocalBody)
        {
            problems.Add($"{where} joinerPaysFromNextPay, leaverPaysFromFinalPay and nilPayTakenFromNextPay apply only to half-yearly bands.");
        }

        if (pt.YearlyPay == IndiaPtYearlyPay.MonthlyRate
            && (pt.Shape != IndiaPtShape.YearlyBandsTakenMonthly || pt.DeductionMonths.Count > 0 || pt.Spread == IndiaPtSpread.AllOwedEachDeductionMonth))
        {
            problems.Add($"{where} yearlyPay MonthlyRate applies only to yearly bands taken every month, spread evenly, by quarter or in fixed monthly amounts.");
        }

        if (pt.Spread == IndiaPtSpread.FixedMonthly)
        {
            if (pt.YearlyPay != IndiaPtYearlyPay.MonthlyRate)
            {
                problems.Add($"{where} the FixedMonthly spread needs yearlyPay MonthlyRate.");
            }

            if (StateBands(pt).Any(b => b.Amount > 0 ? b.Monthly is not > 0 || b.Monthly * 11 + (b.February ?? b.Monthly) != b.Amount : b.Monthly is not (null or 0)))
            {
                problems.Add($"{where} the FixedMonthly spread needs each band's monthly amount, eleven of them and February's adding up to the band's yearly amount.");
            }
        }
        else if (StateBands(pt).Any(b => b.Monthly != null))
        {
            problems.Add($"{where} a band's monthly amount applies only to the FixedMonthly spread.");
        }
    }

    private static IEnumerable<IndiaPtBand> StateBands(IndiaProfessionalTaxRates pt) => pt.Bands.Concat(pt.BandsForWomen ?? []);

    private static IEnumerable<IndiaPtBand> AllBands(IndiaProfessionalTaxRates pt) =>
        StateBands(pt).Concat(pt.LocalBodies.SelectMany(b => (b.Bands ?? []).Concat(b.BandsForWomen ?? [])));

    private static void CheckLocalBodies(string where, IndiaProfessionalTaxRates pt, List<string> problems)
    {
        if (pt.LocalBodies.Count == 0)
        {
            return;
        }

        foreach (IndiaPtLocalBody body in pt.LocalBodies)
        {
            if (string.IsNullOrWhiteSpace(body.Id) || string.IsNullOrWhiteSpace(body.Name)
                || string.Equals(body.Id, IndiaProfessionalTaxRates.CustomLocalBodyId, StringComparison.OrdinalIgnoreCase))
            {
                problems.Add($"{where} has a local body without an id or a name, or with the id kept for an employer's own table.");
            }

            if (body.Bands == null && body.BandsForWomen != null)
            {
                problems.Add($"{where} {body.Id} has women's bands but none for everyone else.");
            }

            if (body.Bands == null && (body.Shape ?? pt.Shape) != IndiaPtShape.MonthlyFlatWithExemption && pt.Bands.Count == 0)
            {
                problems.Add($"{where} {body.Id} has no bands and the state has none to fall back on.");
            }

            if (body.Sources != null)
            {
                CheckSources($"{where} {body.Id}", body.Sources, problems);
            }

            for (int i = 0; i < (body.Dues?.Count ?? 0); i++)
            {
                CheckDue($"{where} {body.Id} due {i + 1}", body.Dues![i], problems);
            }
        }

        if (pt.LocalBodies.Select(b => b.Id.ToUpperInvariant()).Distinct().Count() != pt.LocalBodies.Count)
        {
            problems.Add($"{where} lists a local body twice.");
        }

        if (!pt.LocalBodies.Any(b => string.Equals(b.Id, pt.DefaultLocalBody, StringComparison.OrdinalIgnoreCase)))
        {
            problems.Add($"{where} defaultLocalBody must be one of its local bodies.");
        }
    }

    private static void CheckBands(string where, string field, List<IndiaPtBand>? bands, List<string> problems)
    {
        if (bands == null)
        {
            return;
        }

        if (bands.Count == 0)
        {
            problems.Add($"{where} {field} is empty.");
            return;
        }

        for (int i = 0; i < bands.Count; i++)
        {
            IndiaPtBand band = bands[i];
            bool top = i == bands.Count - 1;
            if (top != (band.Edge == null) || (band.UpTo != null && band.Below != null))
            {
                problems.Add($"{where} {field}: every band but the top one has an upTo or a below, never both.");
            }

            if (i > 0 && bands[i - 1].Edge is { } lower && band.Edge is { } upper && upper <= lower)
            {
                problems.Add($"{where} {field} must rise; band {i + 1} tops out at {upper}.");
            }

            if (band.Amount < 0 || band.February < 0 || band.LumpSum < 0)
            {
                problems.Add($"{where} {field} band {i + 1} has a negative amount.");
            }
        }
    }

    private static void CheckLabourWelfareFund(string where, IndiaLabourWelfareFundRates lwf, List<string> problems)
    {
        CheckMonths(where, "deductionMonths", lwf.DeductionMonths, problems);
        int monthsNeeded;
        switch (lwf.Shape)
        {
            case IndiaLwfShape.HalfYearlyFlat:
                monthsNeeded = 2;
                break;
            case IndiaLwfShape.YearlyFlat:
                monthsNeeded = 1;
                break;
            case IndiaLwfShape.MonthlyFlat:
            case IndiaLwfShape.MonthlyPercentageWithCap:
                monthsNeeded = 0;
                break;
            default:
                problems.Add($"{where} has an unknown shape.");
                return;
        }

        if (lwf.DeductionMonths.Count != monthsNeeded)
        {
            problems.Add(monthsNeeded == 0
                ? $"{where} is taken every month, so deductionMonths must be empty."
                : $"{where} must list {monthsNeeded} deduction month(s).");
        }

        if (lwf.Shape == IndiaLwfShape.MonthlyPercentageWithCap)
        {
            // The employer's share is its own rate and cap, or a multiple of the employee's, as Haryana's twice.
            bool employerShare = lwf.EmployerMultiple is { } multiple
                ? multiple > 0 && lwf.EmployerRate == null && lwf.EmployerCap == null
                : lwf.EmployerRate is > 0 and < 1 && lwf.EmployerCap is > 0;
            if (lwf.EmployeeRate is not (> 0 and < 1) || lwf.EmployeeCap is not > 0 || !employerShare)
            {
                problems.Add($"{where} needs employeeRate between 0 and 1 and employeeCap above zero, and either employerRate and employerCap or an employerMultiple above zero.");
            }
        }
        else if (lwf.Employee < 0 || lwf.Employer < 0 || lwf.Employee + lwf.Employer <= 0 || lwf.EmployerMultiple != null || lwf.CatchUpWhenRaised)
        {
            problems.Add($"{where} needs employee and employer amounts, not negative and not both zero; employerMultiple and catchUpWhenRaised apply only to a percentage.");
        }

        if (lwf.MissedTakenFromNextPay && lwf.Shape == IndiaLwfShape.MonthlyPercentageWithCap)
        {
            problems.Add($"{where} missedTakenFromNextPay applies only to flat amounts.");
        }

        if (lwf.MinimumEmployees < 1 || lwf.MinimumDaysEmployed < 1 || lwf.SupervisorWageLimit < 0 || lwf.EmployerMinimum < 0)
        {
            problems.Add($"{where} has a minimumEmployees or minimumDaysEmployed under 1, or a negative limit.");
        }

        if (lwf.SupervisorWageLimit != null && !lwf.ExcludesSupervisors)
        {
            problems.Add($"{where} has a supervisorWageLimit but doesn't exclude supervisors.");
        }

        if (lwf.FactoriesAlwaysCovered && (lwf.MinimumEmployees == null || lwf.MinimumEmployeesByKind.Count > 0))
        {
            problems.Add($"{where} factoriesAlwaysCovered needs a minimumEmployees for other businesses, and can't be used beside minimumEmployeesByKind.");
        }

        if (lwf.MinimumEmployeesByKind.Values.Any(m => m < 0) || lwf.MinimumEmployeesByKind.Keys.Any(k => !Enum.IsDefined(k)))
        {
            problems.Add($"{where} minimumEmployeesByKind needs known kinds and headcounts not below 0.");
        }

        if (lwf.FromAge is < 14 or > 100 || lwf.BelowAge is < 14 or > 100 || (lwf is { FromAge: { } from, BelowAge: { } below } && from >= below))
        {
            problems.Add($"{where} fromAge and belowAge must be 14 to 100, fromAge the lower.");
        }

        if (lwf.DeductionMonthsChecked == false && lwf.DeductionMonths.Count == 0)
        {
            problems.Add($"{where} deductionMonthsChecked is false but it has no deduction months.");
        }

        if (!Enum.IsDefined(lwf.RegisterDay))
        {
            problems.Add($"{where} has an unknown registerDay.");
        }

        if (lwf.Fund.Length > 0 && !FundIdPattern().IsMatch(lwf.Fund))
        {
            problems.Add($"{where} fund '{lwf.Fund}' must be lower-case letters, digits and hyphens.");
        }
    }

    private static bool PatternMatches(string pattern, string example)
    {
        try
        {
            return !string.IsNullOrWhiteSpace(example) && Regex.IsMatch(example, pattern, RegexOptions.None, TimeSpan.FromSeconds(1));
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    [GeneratedRegex(@"^IN-(\d{4})-(\d{2})$")]
    private static partial Regex EditionIdPattern();

    [GeneratedRegex("^[a-z0-9-]+$")]
    private static partial Regex FundIdPattern();

    [GeneratedRegex("^[A-Z]{2}$")]
    private static partial Regex StateCodePattern();
}
