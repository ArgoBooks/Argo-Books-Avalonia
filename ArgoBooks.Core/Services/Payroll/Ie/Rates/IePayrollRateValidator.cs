using System.Globalization;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;

namespace ArgoBooks.Core.Services.Payroll.Ie.Rates;

/// <summary>Checks an Irish edition before the app trusts it, so a damaged or mislabelled file never reaches a pay run.</summary>
public static partial class IePayrollRateValidator
{
    /// <summary>Revenue's car categories in rising order of CO2.</summary>
    public static readonly IReadOnlyList<string> CarCategories = ["A1", "A", "B", "C", "D", "E"];

    private static readonly IeRateFrequency[] Frequencies = Enum.GetValues<IeRateFrequency>();

    /// <summary>Every problem found, worded for the person building the edition; empty when there are none.</summary>
    public static List<string> Problems(IePayrollRateTable t)
    {
        var problems = new List<string>();
        CheckEdition(t, problems);
        CheckIncomeTax(t.IncomeTax, problems);
        CheckUsc(t.Usc, problems);
        CheckPrsi(t, problems);
        CheckMyFutureFund(t.MyFutureFund, problems);
        CheckBenefits(t.Benefits, problems);
        CheckPensions(t.Pensions, problems);
        CheckWages(t.Wages, problems);
        CheckHolidays(t, problems);
        CheckDeadlines(t.Deadlines, problems);
        return problems;
    }

    /// <summary>The PRSI rate periods, frequencies and subclasses a revision leaves out that the edition it replaces had; empty when it keeps them all.</summary>
    public static List<string> Dropped(IePayrollRateTable held, IePayrollRateTable table)
    {
        var dropped = new List<string>();
        dropped.AddRange(held.Prsi.RatePeriods.Where(p => table.Prsi.RatePeriods.All(k => k.Id != p.Id)).Select(p => $"prsi rate period {p.Id}"));

        foreach (IePrsiFrequencyRates heldRates in held.Prsi.Frequencies)
        {
            IePrsiFrequencyRates? kept = table.Prsi.For(heldRates.Frequency);
            if (kept == null)
            {
                dropped.Add($"prsi {heldRates.Frequency}");
                continue;
            }

            IEnumerable<IePrsiBand> heldBands = heldRates.ClassA.Concat(heldRates.ClassJ).Concat(heldRates.ClassS);
            IEnumerable<IePrsiBand> keptBands = kept.ClassA.Concat(kept.ClassJ).Concat(kept.ClassS);
            dropped.AddRange(heldBands.Where(b => keptBands.All(k => k.Subclass != b.Subclass)).Select(b => $"prsi {heldRates.Frequency} {b.Subclass}"));
        }

        return dropped;
    }

    private static void CheckEdition(IePayrollRateTable t, List<string> problems)
    {
        if (t.FormatVersion < 1 || t.FormatVersion > IePayrollRateTable.CurrentFormatVersion)
        {
            problems.Add($"formatVersion {t.FormatVersion} is not one this app reads (1 to {IePayrollRateTable.CurrentFormatVersion}).");
        }

        if (t.Revision < 0)
        {
            problems.Add("revision must not be negative.");
        }

        Match id = EditionIdPattern().Match(t.EditionId);
        if (!id.Success)
        {
            problems.Add($"editionId '{t.EditionId}' must look like IE-2027.");
        }
        else
        {
            int year = int.Parse(id.Groups[1].Value, CultureInfo.InvariantCulture);
            if (t.EffectiveFrom.Date != new DateTime(year, 1, 1) || t.EffectiveTo.Date != new DateTime(year, 12, 31))
            {
                problems.Add($"{t.EditionId} must run from 1 January {year} to 31 December {year}.");
            }
        }

        CheckSources("edition.json", t.Sources, problems);
    }

    // A section read from a missing or empty file has no sources, so this is also how a missing file shows.
    private static void CheckSources(string file, List<IeSource> sources, List<string> problems)
    {
        if (sources.Count == 0)
        {
            problems.Add($"{file} names no sources, or is missing.");
        }

        foreach (IeSource source in sources)
        {
            if (!IsWebAddress(source.Url))
            {
                problems.Add($"{file} source '{source.Url}' is not a web address.");
            }

            if (string.IsNullOrWhiteSpace(source.Covers) || source.Checked == default)
            {
                problems.Add($"{file} source '{source.Url}' needs the figures it covers and the day it was checked.");
            }
        }
    }

    private static void CheckIncomeTax(IeIncomeTaxRates tax, List<string> problems)
    {
        CheckSources("income-tax.json", tax.Sources, problems);
        if (!IsPercent(tax.StandardRatePercent) || !IsPercent(tax.HigherRatePercent) || tax.StandardRatePercent == 0 || tax.HigherRatePercent <= tax.StandardRatePercent)
        {
            problems.Add(Text($"income-tax standardRatePercent {tax.StandardRatePercent} and higherRatePercent {tax.HigherRatePercent} must be percents above 0, the higher rate above the standard rate."));
        }

        if (tax.SinglePersonCutOff <= 0)
        {
            problems.Add("income-tax singlePersonCutOff must be above 0.");
        }

        if (!Enum.IsDefined(tax.PeriodRounding))
        {
            problems.Add($"income-tax periodRounding {tax.PeriodRounding} is not Up or Nearest.");
        }

        foreach (IeRateFrequency frequency in Frequencies)
        {
            int count = tax.Emergency.Count(e => e.Frequency == frequency);
            if (count != 1)
            {
                problems.Add($"income-tax emergency must list {frequency} once, not {count} times.");
            }
        }

        foreach (IeEmergencyPeriods periods in tax.Emergency.Where(e => e.PeriodsWithCutOff < 0))
        {
            problems.Add($"income-tax emergency periodsWithCutOff for {periods.Frequency} must not be negative.");
        }
    }

    private static void CheckUsc(IeUscRates usc, List<string> problems)
    {
        CheckSources("usc.json", usc.Sources, problems);
        CheckYearlyBands("usc bands", usc.Bands, problems);
        CheckYearlyBands("usc reducedBands", usc.ReducedBands, problems);
        if (usc.ExemptionLimit <= 0 || usc.ReducedRateLimit <= usc.ExemptionLimit)
        {
            problems.Add(Text($"usc exemptionLimit {usc.ExemptionLimit} must be above 0 and reducedRateLimit {usc.ReducedRateLimit} above it."));
        }

        if (!IsPercent(usc.EmergencyPercent) || usc.EmergencyPercent == 0)
        {
            problems.Add("usc emergencyPercent must be a percent above 0.");
        }
    }

    private static void CheckYearlyBands(string where, List<IeUscBand> bands, List<string> problems)
    {
        if (bands.Count == 0)
        {
            problems.Add($"{where} has no bands.");
            return;
        }

        decimal previous = 0m;
        for (int i = 0; i < bands.Count; i++)
        {
            IeUscBand band = bands[i];
            bool last = i == bands.Count - 1;
            if (last != (band.UpTo == null))
            {
                problems.Add($"{where}: only the last band is open, with no upTo; band {i + 1} breaks that.");
            }
            else if (band.UpTo is { } upTo && upTo <= previous)
            {
                problems.Add(Text($"{where} must rise; band {i + 1} ends at {upTo}, after a band ending at {previous}."));
            }

            if (!IsPercent(band.RatePercent))
            {
                problems.Add(Text($"{where} band {i + 1} rate {band.RatePercent} must be a percent from 0 to 100."));
            }

            previous = band.UpTo ?? previous;
        }
    }

    private static void CheckPrsi(IePayrollRateTable t, List<string> problems)
    {
        IePrsiRates prsi = t.Prsi;
        CheckSources("prsi.json", prsi.Sources, problems);
        CheckRatePeriods(t, problems);

        if (prsi.YearStart.Date != t.EffectiveFrom.Date)
        {
            problems.Add($"prsi yearStart {prsi.YearStart:yyyy-MM-dd} must be the edition's first day, {t.EffectiveFrom:yyyy-MM-dd}.");
        }

        if (prsi.CreditTaperDivisor <= 0 || prsi.ClassMUnderAge is < 1 or > 30)
        {
            problems.Add("prsi creditTaperDivisor must be above 0 and classMUnderAge from 1 to 30.");
        }

        foreach (IeRateFrequency frequency in Frequencies)
        {
            int count = prsi.Frequencies.Count(f => f.Frequency == frequency);
            if (count != 1)
            {
                problems.Add($"prsi must list {frequency} once, not {count} times.");
            }
        }

        foreach (IePrsiFrequencyRates rates in prsi.Frequencies)
        {
            CheckFrequency(rates, prsi.CreditTaperDivisor, problems);
        }
    }

    private static void CheckRatePeriods(IePayrollRateTable t, List<string> problems)
    {
        List<IePrsiRatePeriod> periods = t.Prsi.RatePeriods;
        if (periods.Count == 0)
        {
            problems.Add("prsi has no rate periods.");
            return;
        }

        if (periods[0].From.Date != t.EffectiveFrom.Date || periods[^1].To.Date != t.EffectiveTo.Date)
        {
            problems.Add($"prsi rate periods must run from {t.EffectiveFrom:yyyy-MM-dd} to {t.EffectiveTo:yyyy-MM-dd}.");
        }

        for (int i = 0; i < periods.Count; i++)
        {
            IePrsiRatePeriod period = periods[i];
            string where = $"prsi rate period '{period.Id}'";
            if (string.IsNullOrWhiteSpace(period.Id) || periods.Take(i).Any(p => p.Id == period.Id))
            {
                problems.Add($"prsi rate period {i + 1} needs an id no other period has.");
            }

            if (period.To.Date < period.From.Date)
            {
                problems.Add($"{where} ends before it starts.");
            }

            if (i > 0 && period.From.Date != periods[i - 1].To.Date.AddDays(1))
            {
                problems.Add($"{where} starts {period.From:yyyy-MM-dd}, which leaves a gap or an overlap after {periods[i - 1].To:yyyy-MM-dd}.");
            }

            decimal[] rates = [period.ClassAEmployeePercent, period.ClassAEmployerLowPercent, period.ClassAEmployerHighPercent, period.ClassSEmployeePercent, period.ClassJEmployerPercent];
            if (rates.Any(r => !IsPercent(r)) || period.ClassAEmployerHighPercent < period.ClassAEmployerLowPercent)
            {
                problems.Add($"{where} rates must be percents from 0 to 100, the employer's high rate no lower than the low rate.");
            }
        }
    }

    private static void CheckFrequency(IePrsiFrequencyRates rates, decimal taperDivisor, List<string> problems)
    {
        string where = $"prsi {rates.Frequency}";
        int? weeks = rates.Frequency switch
        {
            IeRateFrequency.Weekly => 1,
            IeRateFrequency.Fortnightly => 2,
            IeRateFrequency.FourWeekly => 4,
            _ => null,
        };
        if (rates.InsurableWeeks != weeks)
        {
            problems.Add($"{where} insurableWeeks must be {(weeks?.ToString(CultureInfo.InvariantCulture) ?? "left out, since a month counts the weeks that begin in it")}.");
        }

        CheckPrsiBands($"{where} Class A", rates.ClassA, problems);
        CheckPrsiBands($"{where} Class J", rates.ClassJ, problems);
        CheckPrsiBands($"{where} Class S", rates.ClassS, problems);

        if (rates.ClassJ.Any(b => b.EmployeePays || b.CreditApplies) || rates.ClassS.Any(b => !b.EmployeePays || b.CreditApplies))
        {
            problems.Add($"{where}: in Class J the employee pays nothing and in Class S always, with no credit in either.");
        }

        if (rates.EmployerStep <= 0)
        {
            problems.Add($"{where} employerStep must be above 0.");
        }

        List<IePrsiBand> credited = rates.ClassA.Where(b => b.CreditApplies).ToList();
        if (credited.Count != 1 || !credited[0].EmployeePays || credited[0].UpTo is not { } top)
        {
            problems.Add($"{where} Class A needs exactly one closed band with the PRSI credit, in which the employee pays.");
            return;
        }

        // The credit tapers from its full amount at the band's start to nothing at its top, so a mistyped figure shows as a mismatch.
        decimal taper = taperDivisor > 0 ? Math.Round((top - rates.Credit.TaperFrom) / taperDivisor, 2, MidpointRounding.AwayFromZero) : 0m;
        if (rates.Credit.Maximum <= 0 || rates.Credit.TaperFrom != credited[0].From || taper != rates.Credit.Maximum)
        {
            problems.Add(Text($"{where} credit of {rates.Credit.Maximum} from {rates.Credit.TaperFrom} must start at {credited[0].Subclass}'s {credited[0].From} and run out at its top, {top}."));
        }
    }

    private static void CheckPrsiBands(string where, List<IePrsiBand> bands, List<string> problems)
    {
        if (bands.Count == 0)
        {
            problems.Add($"{where} has no bands.");
            return;
        }

        for (int i = 0; i < bands.Count; i++)
        {
            IePrsiBand band = bands[i];
            bool last = i == bands.Count - 1;
            if (string.IsNullOrWhiteSpace(band.Subclass) || bands.Take(i).Any(b => b.Subclass == band.Subclass))
            {
                problems.Add($"{where} band {i + 1} needs a subclass no other band has.");
            }

            if (last != (band.UpTo == null))
            {
                problems.Add($"{where}: only the last band is open, with no upTo; {band.Subclass} breaks that.");
            }
            else if (band.UpTo is { } upTo && upTo < band.From)
            {
                problems.Add(Text($"{where} {band.Subclass} ends at {upTo}, below its start {band.From}."));
            }

            if (band.From < 0)
            {
                problems.Add($"{where} {band.Subclass} must not start below 0.");
            }

            // Each band starts a cent above the one before ends, so no pay falls between two bands.
            if (i > 0 && bands[i - 1].UpTo is { } before && band.From != before + 0.01m)
            {
                problems.Add(Text($"{where} must rise without a gap; {band.Subclass} starts at {band.From}, not {before + 0.01m}."));
            }
        }
    }

    private static void CheckMyFutureFund(IeMyFutureFundRates mff, List<string> problems)
    {
        CheckSources("myfuturefund.json", mff.Sources, problems);
        if (!IsPercent(mff.EmployeePercent) || !IsPercent(mff.EmployerPercent) || !IsPercent(mff.StatePercent))
        {
            problems.Add("myfuturefund rates must be percents from 0 to 100.");
        }

        if (mff.EarningsCap <= 0 || mff.EligibleEarnings < 0 || mff.MinimumAge < 0 || mff.MaximumAge <= mff.MinimumAge)
        {
            problems.Add("myfuturefund needs an earnings cap above 0, eligible earnings that aren't negative and a maximum age above the minimum.");
        }

        if (mff.PayDateDeadline <= TimeSpan.Zero || mff.PayDateDeadline >= TimeSpan.FromDays(1))
        {
            problems.Add($"myfuturefund payDateDeadline {mff.PayDateDeadline} must be a time of day.");
        }
    }

    private static void CheckBenefits(IeBenefitRates benefits, List<string> problems)
    {
        CheckSources("benefits.json", benefits.Sources, problems);
        IeCarRates car = benefits.Car;
        CheckKmBands(car.KmBands, problems);

        foreach (string name in CarCategories)
        {
            int count = car.Categories.Count(c => c.Category == name);
            if (count != 1)
            {
                problems.Add($"benefits car must list category {name} once, not {count} times.");
            }
        }

        int? previous = null;
        for (int i = 0; i < car.Categories.Count; i++)
        {
            IeCarCategory category = car.Categories[i];
            string where = $"benefits car category {category.Category}";
            bool last = i == car.Categories.Count - 1;
            if (last != (category.Co2UpTo == null))
            {
                problems.Add($"benefits car: only the last category is open, with no co2UpTo; {category.Category} breaks that.");
            }
            else if (category.Co2UpTo is { } co2)
            {
                if (co2 < 0 || (previous is { } before && co2 <= before))
                {
                    problems.Add($"benefits car categories must rise in CO2; {category.Category} ends at {co2}.");
                }

                previous = co2;
            }

            if (category.Percents.Count != car.KmBands.Count || category.Percents.Any(p => !IsPercent(p)))
            {
                problems.Add($"{where} needs one percent from 0 to 100 for each of the {car.KmBands.Count} business kilometre bands.");
            }
        }

        IeLowKmRelief low = car.LowKmRelief;
        if (car.CategoryReduction < 0 || car.ElectricReduction < 0 || !IsPercent(low.ReductionPercent) || !IsPercent(low.MinTimeAwayPercent)
            || low.MinBusinessKm < 0 || low.MaxBusinessKm < low.MinBusinessKm || low.MinHoursPerWeek < 0)
        {
            problems.Add("benefits car reductions must not be negative, and the low kilometres relief needs percents and a maximum no lower than its minimum.");
        }

        if (benefits.TaxableFromPay < 0 || benefits.SmallBenefitsMaxCount < 0 || benefits.SmallBenefitsMaxTotal < 0 || benefits.RemoteWorkingDailyTaxFree < 0
            || !IsPercent(benefits.QualifyingHomeLoanPercent) || !IsPercent(benefits.OtherLoanPercent))
        {
            problems.Add("benefits amounts must not be negative and the loan rates must be percents.");
        }
    }

    private static void CheckKmBands(List<IeKmBand> bands, List<string> problems)
    {
        if (bands.Count == 0)
        {
            problems.Add("benefits car has no business kilometre bands.");
            return;
        }

        if (bands[0].From != 0)
        {
            problems.Add("benefits car's first kilometre band must start at 0.");
        }

        for (int i = 0; i < bands.Count; i++)
        {
            IeKmBand band = bands[i];
            bool last = i == bands.Count - 1;
            if (last != (band.UpTo == null))
            {
                problems.Add($"benefits car: only the last kilometre band is open, with no upTo; band {i + 1} breaks that.");
            }
            else if (band.UpTo is { } upTo && upTo < band.From)
            {
                problems.Add($"benefits car kilometre band {i + 1} ends below its start.");
            }

            if (i > 0 && bands[i - 1].UpTo is { } before && band.From != before + 1)
            {
                problems.Add($"benefits car kilometre bands must rise without a gap; band {i + 1} starts at {band.From}, not {before + 1}.");
            }
        }
    }

    private static void CheckPensions(IePensionRates pensions, List<string> problems)
    {
        CheckSources("pensions.json", pensions.Sources, problems);
        List<IePensionAgeLimit> limits = pensions.AgeLimits;
        if (limits.Count == 0 || limits[0].FromAge != 0)
        {
            problems.Add("pensions ageLimits must start at age 0.");
        }

        if (limits.Zip(limits.Skip(1)).Any(p => p.Second.FromAge <= p.First.FromAge) || limits.Any(l => !IsPercent(l.Percent)))
        {
            problems.Add("pensions ageLimits must rise in age, each a percent from 0 to 100.");
        }

        if (pensions.EarningsCap <= 0 || !IsPercent(pensions.IncomeContinuancePercent) || !IsPercent(pensions.EmployerPrsaLimitPercent))
        {
            problems.Add("pensions needs an earnings cap above 0 and percents for income continuance and the employer PRSA limit.");
        }
    }

    private static void CheckWages(IeWageRates wages, List<string> problems)
    {
        CheckSources("wages.json", wages.Sources, problems);
        List<IeMinimumWageBand> bands = wages.MinimumWage;
        if (bands.Count == 0 || bands[0].Percent != 100 || bands[0].Hourly <= 0 || bands[^1].FromAge != 0)
        {
            problems.Add("wages minimumWage must start with the adult rate at 100% and end with a band from age 0.");
        }
        else
        {
            decimal adult = bands[0].Hourly;
            foreach (IeMinimumWageBand band in bands)
            {
                decimal expected = Math.Round(adult * band.Percent / 100m, 2, MidpointRounding.AwayFromZero);
                if (!IsPercent(band.Percent) || band.Hourly != expected)
                {
                    problems.Add(Text($"wages minimumWage from age {band.FromAge}: {band.Percent}% of {adult} is {expected}, not {band.Hourly}."));
                }
            }
        }

        if (bands.Zip(bands.Skip(1)).Any(p => p.Second.FromAge >= p.First.FromAge))
        {
            problems.Add("wages minimumWage bands must fall in age, the adult rate first.");
        }

        IeSickPayRates sick = wages.SickPay;
        if (wages.BoardPerHour < 0 || wages.LodgingPerWeek < 0 || wages.LodgingPerDay < 0 || wages.AnnualLeaveWeeks <= 0
            || sick.DaysPerYear <= 0 || !IsPercent(sick.Percent) || sick.DailyCap <= 0 || sick.ServiceWeeks < 0 || sick.AveragingWeeks <= 0)
        {
            problems.Add("wages board, lodging, annual leave and sick pay figures must be set and not negative.");
        }
    }

    private static void CheckHolidays(IePayrollRateTable t, List<string> problems)
    {
        CheckSources("holidays.json", t.HolidaySources, problems);
        if (t.Holidays.Count == 0)
        {
            problems.Add("The edition has no public holidays.");
        }

        DateTime? previous = null;
        foreach (IePublicHoliday holiday in t.Holidays)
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

    private static void CheckDeadlines(IeDeadlines d, List<string> problems)
    {
        CheckSources("deadlines.json", d.Sources, problems);
        int[] days = [d.StatementDay, d.ReturnDay, d.PaymentDay, d.RosPaymentDay, d.LateInterestFromDay, d.EnhancedReportingDay, d.PensionDay];
        if (days.Any(day => day is < 1 or > 28))
        {
            problems.Add("deadlines days of the month must be 1 to 28, so every month has them.");
        }

        if (d.DirectDebitWorkingDayFromEnd is < 1 or > 10 || d.QuarterlyLimit <= 0 || !IsPercent(d.LateInterestDailyPercent) || d.LateInterestDailyPercent == 0)
        {
            problems.Add("deadlines need a Direct Debit working day from 1 to 10 before the month end, a quarterly limit above 0 and a daily interest percent above 0.");
        }
    }

    private static bool IsPercent(decimal value) => value is >= 0 and <= 100;

    private static bool IsWebAddress(string? text) =>
        Uri.TryCreate(text, UriKind.Absolute, out Uri? url) && (url.Scheme == Uri.UriSchemeHttps || url.Scheme == Uri.UriSchemeHttp);

    private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^IE-(\d{4})$")]
    private static partial Regex EditionIdPattern();
}
