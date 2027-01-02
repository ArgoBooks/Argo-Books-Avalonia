using System.Globalization;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>Checks a rules file is sound before the app uses it. An empty list means it is.</summary>
public static partial class SalesTaxRulesValidator
{
    // EU is the One Stop Shop bloc, which has its own rules though it is not a country.
    private static readonly HashSet<string> CodesOutsideTheCountryList = ["EU"];

    private static readonly HashSet<string> BlocCodes = ["EU"];

    private static readonly HashSet<string> DueRules = [DueRule.EndOfMonth, DueRule.DayOfMonth, DueRule.DaysAfterEnd];

    private static readonly HashSet<string> Places = [PlaceOfSupplyRule.Customer, PlaceOfSupplyRule.Business];

    private static readonly HashSet<string> Bases = [FilingMethodRule.TaxIncluded, FilingMethodRule.TaxExcluded, FilingMethodRule.Tax, FilingMethodRule.Turnover];

    private static readonly HashSet<string> RateDays = [HomeCurrencyTaxRule.TaxPoint, HomeCurrencyTaxRule.DayBefore, HomeCurrencyTaxRule.LastWorkingDayBefore];

    private static readonly HashSet<string> ThresholdBases = [ThresholdRule.CalendarYear, ThresholdRule.Previous12Months];
    private static readonly HashSet<string> WeekendMoves = [TaxAgencyRule.WeekendBefore, TaxAgencyRule.WeekendAfter];

    private static readonly TaxTreatment[] UntaxedTreatments = [TaxTreatment.ZeroRated, TaxTreatment.Exempt, TaxTreatment.OutOfScope];

    [GeneratedRegex("^[A-Z]{2}$")]
    private static partial Regex CountryPattern();

    [GeneratedRegex("^[A-Z]{3}$")]
    private static partial Regex CurrencyPattern();

    /// <param name="extraCountries">Codes accepted beyond the real ones; tests pass their made-up countries here.</param>
    public static List<string> Validate(SalesTaxRules? rules, IReadOnlyCollection<string>? extraCountries = null)
    {
        var problems = new List<string>();
        if (rules == null)
        {
            problems.Add("There is no rules file.");
            return problems;
        }

        try
        {
            Check(rules, problems, extraCountries ?? []);
        }
        catch (NullReferenceException)
        {
            // A server file can null any section; whatever the checks did not name is still a refusal.
            problems.Add($"{rules.Country} has an empty section where rules are required.");
        }
        catch (Exception ex)
        {
            problems.Add($"{rules.Country} could not be checked: {ex.Message}");
        }

        return problems;
    }

    /// <summary>Doubts that don't stop the file being used, for the person editing it to look into.</summary>
    public static List<string> Warnings(SalesTaxRules rules)
    {
        // Sales dated before a part's first rate get no tax, so a default rate should reach back past the usual two-year window.
        var limit = new DateTime(rules.CheckedOn.Year - 2, 1, 1);
        var warnings = new List<string>();
        foreach (TaxCodeRule code in rules.Codes.Where(c => c.IsDefault && c.ForSales))
        {
            foreach (CodePartRule codePart in code.Parts)
            {
                DateTime? first = rules.Part(codePart.PartId)?.Rates.Select(r => (DateTime?)r.From).Min();
                if (first > limit)
                {
                    warnings.Add($"Code '{code.Id}' part '{codePart.PartId}' has no rate before {first:yyyy-MM-dd}, so earlier sales get no tax. Date its first rate from when that rate started.");
                }
            }
        }

        return warnings;
    }

    private static void Check(SalesTaxRules rules, List<string> problems, IReadOnlyCollection<string> extraCountries)
    {
        // A newer layout may hold rules this app would read wrongly, so only layouts it was written for are accepted.
        if (rules.FormatVersion < 1 || rules.FormatVersion > SalesTaxRules.CurrentFormatVersion)
        {
            problems.Add($"The file is in format version {rules.FormatVersion}, but this app reads versions 1 to {SalesTaxRules.CurrentFormatVersion}.");
        }

        // An app built for format version 1 ignores these fields and would work out wrong amounts or dates, so a file using them must say version 2.
        if (rules.FormatVersion == 1 && VersionTwoFields(rules) is { Count: > 0 } newer)
        {
            problems.Add($"The file uses {string.Join(", ", newer)}, which need format version 2.");
        }

        // An app built for format version 2 ignores these fields and would print the wrong document title or miss a return, so a file using them must say version 3.
        if (rules.FormatVersion is >= 1 and < 3 && VersionThreeFields(rules) is { Count: > 0 } newest)
        {
            problems.Add($"The file uses {string.Join(", ", newest)}, which need format version 3.");
        }

        if (!CountryPattern().IsMatch(rules.Country ?? string.Empty)
            || !(CodesOutsideTheCountryList.Contains(rules.Country!) || extraCountries.Contains(rules.Country!) || Countries.All.Any(c => c.Code == rules.Country)))
        {
            problems.Add($"Country '{rules.Country}' is not a known two-letter country code.");
        }

        if (!CurrencyPattern().IsMatch(rules.Currency ?? string.Empty))
        {
            problems.Add($"Currency '{rules.Currency}' is not a three-letter currency code.");
        }

        if (rules.ReviewBy <= rules.CheckedOn)
        {
            problems.Add($"Review date {Day(rules.ReviewBy)} is not after the checked date {Day(rules.CheckedOn)}.");
        }

        if (rules.Sources.Count == 0)
        {
            problems.Add($"{rules.Country} lists no sources.");
        }

        if (rules.Bloc != null)
        {
            // A country's file read as a bloc would make the country look unchecked, so only a bloc's code may carry one.
            if (!BlocCodes.Contains(rules.Country!) && !extraCountries.Contains(rules.Country!))
            {
                problems.Add($"Country '{rules.Country}' has a bloc section, which only a bloc's file such as EU may have.");
            }

            CheckDue($"The {rules.Country} One Stop Shop", rules.Bloc.OssFrequencies, rules.Bloc.OssDue, rules, null, problems);
            foreach (string member in (rules.Bloc.Members ?? []).Where(m => !CountryPattern().IsMatch(m ?? string.Empty)))
            {
                problems.Add($"Bloc member '{member}' is not a two-letter capital country code.");
            }

            CheckForeignSellers(rules.ForeignSellers, problems);
            return;
        }

        if (BlocCodes.Contains(rules.Country!))
        {
            problems.Add($"{rules.Country}'s file has no bloc section.");
        }

        CheckAgencies(rules, problems);
        CheckParts(rules, problems);
        CheckCodes(rules, problems);
        CheckPlaceOfSupply(rules, problems);
        CheckFilingMethods(rules, problems);
        CheckForeignSellers(rules.ForeignSellers, problems);
        CheckEwayBill(rules, problems);

        // A downloaded file is checked on its own, so a member can't count on its bloc's file being there to supply the rule.
        if (rules.MemberOf != null && rules.ForeignSellers == null)
        {
            problems.Add($"{rules.Country} is a member of {rules.MemberOf} but has no foreignSellers rule for sellers abroad.");
        }

        foreach (ThresholdRule threshold in rules.Thresholds)
        {
            if (threshold.AgencyId != null && rules.Agency(threshold.AgencyId) == null)
            {
                problems.Add($"A threshold names agency '{threshold.AgencyId}', which the file does not have.");
            }

            CheckValue("A threshold's basis", threshold.Basis, ThresholdBases, problems);

            if (threshold.Amount < 0 || threshold.Steps?.Any(t => t.Amount < 0) == true)
            {
                problems.Add($"A threshold for '{threshold.AgencyId ?? threshold.Region ?? rules.Country}' has an amount below 0.");
            }

            if (threshold.Steps is { } steps && (steps.Count == 0 || steps.Zip(steps.Skip(1)).Any(p => p.Second.From <= p.First.From)))
            {
                problems.Add($"A threshold for '{threshold.AgencyId ?? threshold.Region ?? rules.Country}' lists its steps out of date order or lists none.");
            }
        }
    }

    /// <summary>The fields the file uses that came in with format version 2.</summary>
    internal static List<string> VersionTwoFields(SalesTaxRules rules)
    {
        var used = new List<string>();
        void Note(bool uses, string field)
        {
            if (uses) used.Add(field);
        }

        Note(rules.Codes.Any(c => c.KeepsLocalTax), "keepsLocalTax");
        Note(rules.Codes.Any(c => c.LocalExemptOption != null), "localExemptOption");
        Note(rules.Codes.Any(c => c.PriceUnder != null), "priceUnder");
        Note(rules.Codes.Any(c => c.ExemptPerItem != null), "exemptPerItem");
        Note(rules.Agencies.Any(a => a.Due.Any(d => d.Exceptions.Any(e => e.Regions != null))), "regions");
        Note(rules.Agencies.Any(a => a.Due.Any(d => d.MonthlyPayments != null)), "monthlyPayments");
        Note(rules.Agencies.Any(a => a.DueDateMoves != null), "dueDateMoves");
        Note(rules.Agencies.Any(a => a.Surcharges != null), "surcharges");
        Note(rules.FilingMethods.Any(m => m.Base == FilingMethodRule.Turnover), "the turnover base");
        return used;
    }

    /// <summary>The fields the file uses that came in with format version 3.</summary>
    internal static List<string> VersionThreeFields(SalesTaxRules rules)
    {
        var used = new List<string>();
        void Note(bool uses, string field)
        {
            if (uses) used.Add(field);
        }

        Note(rules.Agencies.Any(a => a.DocumentTitles != null), "documentTitles");
        Note(rules.Codes.Any(c => c.DocumentKind != null), "documentKind");
        Note(rules.Agencies.Any(a => a.Returns != null), "returns");
        Note(rules.Agencies.Any(a => a.FrequencyLimits != null), "frequencyLimits");
        Note(rules.Agencies.Any(a => a.ExportUndertaking != null), "exportUndertaking");
        Note(rules.FilingMethods.Any(m => m.TurnoverLimits != null), "turnoverLimits");
        Note(rules.EwayBill != null, "ewayBill");
        return used;
    }

    private static void CheckAgencies(SalesTaxRules rules, List<string> problems)
    {
        string prefix = (rules.Country ?? string.Empty).ToLowerInvariant() + "-";
        var seen = new HashSet<string>();
        foreach (TaxAgencyRule agency in rules.Agencies)
        {
            if (!seen.Add(agency.Id))
            {
                problems.Add($"Agency id '{agency.Id}' is used more than once.");
            }

            if (!agency.Id.StartsWith(prefix, StringComparison.Ordinal))
            {
                problems.Add($"Agency id '{agency.Id}' does not start with '{prefix}'.");
            }

            CheckDue($"Agency '{agency.Id}'", agency.Frequencies, agency.Due, rules, agency.FilingMethods, problems);
            foreach (string currency in agency.PaidInCurrencies ?? [])
            {
                if (!CurrencyPattern().IsMatch(currency))
                {
                    problems.Add($"Agency '{agency.Id}' takes currency '{currency}', which is not a three-letter currency code.");
                }
            }

            if (agency.Weekend != null)
            {
                CheckValue($"Agency '{agency.Id}' weekend", agency.Weekend, WeekendMoves, problems);
            }

            CheckMovesAndSurcharges(agency, rules, problems);

            if (agency.NumberPattern != null && !IsRegex(agency.NumberPattern))
            {
                problems.Add($"Agency '{agency.Id}' has a number pattern '{agency.NumberPattern}' that is not a valid regular expression.");
            }

            foreach (NumberFormatRule format in agency.NumberFormats ?? [])
            {
                if (format.Format?.Contains(NumberFormatRule.Placeholder, StringComparison.Ordinal) != true)
                {
                    problems.Add($"Agency '{agency.Id}' has a number format '{format.Format}' without {NumberFormatRule.Placeholder}.");
                }

                if (format.BusinessTypes?.Any(string.IsNullOrWhiteSpace) == true)
                {
                    problems.Add($"Agency '{agency.Id}' has a number format with an empty business type.");
                }
            }

            foreach (string method in agency.FilingMethods)
            {
                if (rules.FilingMethods.All(m => m.Id != method))
                {
                    problems.Add($"Agency '{agency.Id}' lists filing method '{method}', which the file does not have.");
                }
            }

            CheckAgencyExtras(agency, problems);
            CheckReturns(agency, rules, problems);
        }
    }

    private static readonly HashSet<string> ReturnKinds = [ReturnRule.KindReturn, ReturnRule.KindPayment, ReturnRule.KindStatement];

    private static void CheckReturns(TaxAgencyRule agency, SalesTaxRules rules, List<string> problems)
    {
        foreach ((string kind, string title) in agency.DocumentTitles ?? [])
        {
            if (string.IsNullOrWhiteSpace(kind) || string.IsNullOrWhiteSpace(title))
            {
                problems.Add($"Agency '{agency.Id}' has a document title with an empty kind or heading.");
            }
        }

        foreach (FrequencyLimitRule limit in agency.FrequencyLimits ?? [])
        {
            if (!agency.Frequencies.Contains(limit.Frequency) || limit.TurnoverUpTo <= 0)
            {
                problems.Add($"Agency '{agency.Id}' has a turnover limit for {limit.Frequency} returns, which it does not offer, or an amount not above 0.");
            }
        }

        if (agency.ExportUndertaking is { } undertaking
            && (string.IsNullOrWhiteSpace(undertaking.Name) || rules.Code(undertaking.CodeId) == null
                || !undertaking.NumberFormat.Contains(NumberFormatRule.Placeholder, StringComparison.Ordinal)))
        {
            problems.Add($"Agency '{agency.Id}' has an export undertaking without a name, with code '{undertaking.CodeId}' the file does not have, or a number format without {NumberFormatRule.Placeholder}.");
        }

        foreach (ReturnRule rule in agency.Returns ?? [])
        {
            string owner = $"Agency '{agency.Id}' return '{rule.Id}'";
            if (string.IsNullOrWhiteSpace(rule.Id) || string.IsNullOrWhiteSpace(rule.Name))
            {
                problems.Add($"Agency '{agency.Id}' has a return without an id or name.");
            }

            if (agency.Returns!.Any(r => r.Id == rule.Id && (r.Name != rule.Name || r.Kind != rule.Kind)))
            {
                problems.Add($"{owner} is listed more than once with different names or kinds.");
            }

            CheckValue($"{owner} kind", rule.Kind, ReturnKinds, problems);
            CheckDue(owner, [], [rule.Due], rules, agency.FilingMethods, problems);

            foreach (string method in rule.FilingMethods ?? [])
            {
                if (!agency.FilingMethods.Contains(method))
                {
                    problems.Add($"{owner} is for filing method '{method}', which the agency does not list.");
                }
            }

            if (rule.Frequencies?.Any(f => !agency.Frequencies.Contains(f)) == true)
            {
                problems.Add($"{owner} is for a frequency the agency does not offer.");
            }

            if (rule.MonthsOfPeriod?.Any(m => m < 1 || m > 12) == true || rule.MonthsOfPeriod?.Count == 0)
            {
                problems.Add($"{owner} covers months of the period outside 1 to 12, or none.");
            }

            if (rule.From != null && rule.To != null && rule.To < rule.From)
            {
                problems.Add($"{owner} applies to periods to {Day(rule.To.Value)}, before it starts on {Day(rule.From.Value)}.");
            }

            if (rule.TurnoverAbove < 0 || rule.ValueLimit <= 0)
            {
                problems.Add($"{owner} has a turnover floor below 0 or a value limit not above 0.");
            }

            if ((rule.FixedSumPercent ?? 0) is < 0 or > 100 || (rule.FixedSumPercentAfterMonthly ?? 0) is < 0 or > 100
                || ((rule.FixedSumPercent ?? rule.FixedSumPercentAfterMonthly) != null && rule.Kind != ReturnRule.KindPayment))
            {
                problems.Add($"{owner} has a fixed sum outside 0 to 100 percent, or one on something that is not a payment.");
            }

            if (rule.LateFee?.Any(b => b.PerDay <= 0 || b.Max <= 0 || b.MaxPercentOfTurnover is <= 0 or > 100 || b.TurnoverUpTo <= 0) == true
                || rule.LateFee?.Count == 0 || rule.LateFee?.Last() is { Nil: true } or { TurnoverUpTo: not null })
            {
                problems.Add($"{owner} has a late fee band with an amount not above 0 or a cap outside 0 to 100 percent, or no last band for every turnover.");
            }

            if (rule.InterestPercent is <= 0 or > 100)
            {
                problems.Add($"{owner} has interest outside 0 to 100 percent.");
            }
        }
    }

    private static void CheckEwayBill(SalesTaxRules rules, List<string> problems)
    {
        if (rules.EwayBill is not { } bill)
        {
            return;
        }

        if (bill.Limit <= 0 || bill.KmPerDay <= 0 || bill.OverDimensionalKmPerDay <= 0 || bill.VehicleOptionalKm <= 0)
        {
            problems.Add("The e-way bill rule has a limit or a distance not above 0.");
        }

        if (bill.WithinState.Any(s => string.IsNullOrWhiteSpace(s.Region) || s.Limit <= 0)
            || bill.WithinState.GroupBy(s => s.Region, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
        {
            problems.Add("The e-way bill rule has a state limit without a region, not above 0, or listed twice.");
        }
    }

    private static void CheckAgencyExtras(TaxAgencyRule agency, List<string> problems)
    {
        if (agency.HomeCurrencyTax is { } homeCurrency)
        {
            CheckValue($"Agency '{agency.Id}' home currency rate day", homeCurrency.RateDay, RateDays, problems);
        }

        if (agency.ConsumerInvoiceTitle != null && agency.InvoiceTitle == null)
        {
            problems.Add($"Agency '{agency.Id}' has a consumer invoice title but no invoice title.");
        }

        if (agency.DocumentTitles != null && agency.InvoiceTitle == null)
        {
            problems.Add($"Agency '{agency.Id}' has document titles but no invoice title.");
        }

        if (agency.DueExtension is { } extension
            && (string.IsNullOrWhiteSpace(extension.Name) || extension.Months is < 1 or > 12 || extension.Frequencies.Count == 0
                || extension.Frequencies.Any(f => !agency.Frequencies.Contains(f))))
        {
            problems.Add($"Agency '{agency.Id}' has a due extension without a name, with months outside 1 to 12, or with a frequency the agency does not offer.");
        }

        if (agency.Advance is { } advance
            && (string.IsNullOrWhiteSpace(advance.Name) || string.IsNullOrWhiteSpace(advance.Text) || advance.Frequencies.Count == 0
                || advance.Frequencies.Any(f => !agency.Frequencies.Contains(f)) || (advance.RequiresExtension && agency.DueExtension == null)))
        {
            problems.Add($"Agency '{agency.Id}' has an advance without a name or text, with a frequency the agency does not offer, or needing an extension it does not have.");
        }

        foreach (InterestRule interest in agency.Interest ?? [])
        {
            if (interest.Percent is <= 0 or > 100 || !agency.Frequencies.Contains(interest.Frequency))
            {
                problems.Add($"Agency '{agency.Id}' has interest outside 0 to 100 percent or for a frequency it does not offer.");
            }
        }

        if (agency.LossReversal is { } reversal
            && (reversal.From == default || reversal.Reasons.Count == 0 || reversal.Reasons.Distinct().Count() != reversal.Reasons.Count
                || reversal.Reasons.Any(r => !Enum.IsDefined(r))))
        {
            problems.Add($"Agency '{agency.Id}' has a loss reversal without a start date, with no reasons, or with a reason that is repeated or unknown.");
        }
    }

    private static bool IsRegex(string pattern)
    {
        try
        {
            _ = new Regex(pattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
            return pattern.Length > 0;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static void CheckMovesAndSurcharges(TaxAgencyRule agency, SalesTaxRules rules, List<string> problems)
    {
        foreach (DueDateMove move in agency.DueDateMoves ?? [])
        {
            if (move.To.Date < move.From.Date)
            {
                problems.Add($"Agency '{agency.Id}' moves due date {Day(move.From)} back to {Day(move.To)}.");
            }
        }

        var optionIds = new HashSet<string>();
        foreach (RegistrationOptionRule option in agency.RegistrationOptions ?? [])
        {
            if (string.IsNullOrWhiteSpace(option.Id) || !optionIds.Add(option.Id) || string.IsNullOrWhiteSpace(option.Name))
            {
                problems.Add($"Agency '{agency.Id}' has a registration option with an empty or repeated id '{option.Id}', or no name.");
            }
        }

        var seen = new HashSet<string>();
        foreach (SurchargeRule surcharge in agency.Surcharges ?? [])
        {
            if (string.IsNullOrWhiteSpace(surcharge.Id) || !seen.Add(surcharge.Id))
            {
                problems.Add($"Agency '{agency.Id}' has a surcharge with an empty or repeated id '{surcharge.Id}'.");
            }

            if (surcharge.Rates.Count == 0)
            {
                problems.Add($"Surcharge '{surcharge.Id}' has no rates.");
            }

            foreach (SurchargeRate rate in surcharge.Rates.Where(r => r.Percent is < 0 or > 100))
            {
                problems.Add($"Surcharge '{surcharge.Id}' has rate {Number(rate.Percent)}%, which is not 0 to 100.");
            }

            foreach (var option in surcharge.Rates.GroupBy(r => r.Option ?? string.Empty))
            {
                if (option.Select(r => r.From).Zip(option.Skip(1).Select(r => r.From)).Any(pair => pair.Second <= pair.First))
                {
                    problems.Add($"Surcharge '{surcharge.Id}' rates are not listed oldest first.");
                }
            }

            foreach (SurchargeRelief relief in surcharge.Reliefs)
            {
                if (relief.Share is < 0 or > 1)
                {
                    problems.Add($"Surcharge '{surcharge.Id}' has a relief share of {Number(relief.Share)}, which is not 0 to 1.");
                }

                if (relief.To.Date < relief.From.Date)
                {
                    problems.Add($"Surcharge '{surcharge.Id}' has a relief ending {Day(relief.To)} before it starts {Day(relief.From)}.");
                }

                foreach (string option in (relief.Options ?? []).Where(o => !optionIds.Contains(o)))
                {
                    problems.Add($"Surcharge '{surcharge.Id}' has a relief for registration option '{option}', which agency '{agency.Id}' does not offer.");
                }

                foreach (string method in relief.FilingMethods.Where(m => rules.FilingMethods.All(f => f.Id != m)))
                {
                    problems.Add($"Surcharge '{surcharge.Id}' has a relief for filing method '{method}', which the file does not have.");
                }
            }
        }
    }

    private static void CheckDue(string owner, List<SalesTaxFrequency> frequencies, List<DueRule> due, SalesTaxRules rules, List<string>? agencyMethods, List<string> problems)
    {
        foreach (SalesTaxFrequency frequency in frequencies)
        {
            if (due.All(d => d.Frequency != frequency))
            {
                problems.Add($"{owner} has no due rule for {frequency} returns.");
            }
        }

        foreach (DueRule rule in due)
        {
            if (rule.Weekend != null)
            {
                CheckValue($"{owner} {rule.Frequency} weekend", rule.Weekend, WeekendMoves, problems);
            }

            if (!DueRules.Contains(rule.Rule ?? string.Empty))
            {
                problems.Add($"{owner} has due rule '{rule.Rule}', which is not endOfMonth, dayOfMonth or daysAfterEnd.");
            }
            else if (rule.Rule == DueRule.DayOfMonth && rule.Day == null)
            {
                problems.Add($"{owner} has a dayOfMonth rule for {rule.Frequency} returns with no day.");
            }
            else if (rule.Rule == DueRule.DayOfMonth && rule.Day is not (>= 1 and <= 31))
            {
                problems.Add($"{owner} has a dayOfMonth rule for {rule.Frequency} returns on day {rule.Day}, which is not 1 to 31.");
            }

            if (rule.MonthlyPayments is { Day: not (>= 1 and <= 31) } payments)
            {
                problems.Add($"{owner} has monthly payments for {rule.Frequency} returns on day {payments.Day}, which is not 1 to 31.");
            }

            foreach (string method in rule.MonthlyPayments?.FilingMethods ?? [])
            {
                if (rules.FilingMethods.All(m => m.Id != method))
                {
                    problems.Add($"{owner} has monthly payments for filing method '{method}', which the file does not have.");
                }
            }

            foreach (DueException exception in rule.Exceptions)
            {
                foreach (string method in exception.FilingMethods ?? [])
                {
                    if (rules.FilingMethods.All(m => m.Id != method))
                    {
                        problems.Add($"{owner} has a due exception for filing method '{method}', which the file does not have.");
                    }
                    else if (agencyMethods != null && !agencyMethods.Contains(method))
                    {
                        problems.Add($"{owner} has a due exception for filing method '{method}', which the agency does not list.");
                    }
                }

                if (exception.PeriodEndMonth is not (>= 1 and <= 12))
                {
                    problems.Add($"{owner} has a due exception for period end month {exception.PeriodEndMonth}, which is not 1 to 12.");
                }

                if (exception.Day is { } day and not (>= 1 and <= 31))
                {
                    problems.Add($"{owner} has a due exception on day {day}, which is not 1 to 31.");
                }

                if (exception.Regions?.Any(string.IsNullOrWhiteSpace) == true || exception.Regions?.Count == 0)
                {
                    problems.Add($"{owner} has a due exception for period end month {exception.PeriodEndMonth} with an empty region list or region.");
                }

                if (exception.BusinessTypes?.Any(string.IsNullOrWhiteSpace) == true)
                {
                    problems.Add($"{owner} has a due exception for period end month {exception.PeriodEndMonth} with an empty business type.");
                }
            }
        }
    }

    private static void CheckParts(SalesTaxRules rules, List<string> problems)
    {
        foreach (TaxPartRule part in rules.Parts)
        {
            if (rules.Agency(part.AgencyId) == null)
            {
                problems.Add($"Part '{part.Id}' is owed to agency '{part.AgencyId}', which the file does not have.");
            }

            foreach ((string region, string agencyId) in part.AgencyForHomeRegion ?? [])
            {
                if (rules.Agency(agencyId) == null)
                {
                    problems.Add($"Part '{part.Id}' is owed to agency '{agencyId}' for region {region}, which the file does not have.");
                }
            }

            if (part.Rates.Count == 0)
            {
                problems.Add($"Part '{part.Id}' has no rates.");
            }

            for (int i = 0; i < part.Rates.Count; i++)
            {
                DatedRate rate = part.Rates[i];
                if (i > 0 && rate.From <= part.Rates[i - 1].From)
                {
                    problems.Add($"Part '{part.Id}' has a rate from {Day(rate.From)} listed after one from {Day(part.Rates[i - 1].From)}.");
                }

                if (rate.Percent is < 0 or > 100)
                {
                    problems.Add($"Part '{part.Id}' has rate {Number(rate.Percent)}%, which is not 0 to 100.");
                }
            }

            CheckShare($"Part '{part.Id}'", part.ClaimableShare, problems);
        }
    }

    private static void CheckCodes(SalesTaxRules rules, List<string> problems)
    {
        var seen = new HashSet<string>();
        foreach (TaxCodeRule code in rules.Codes)
        {
            if (!seen.Add(code.Id))
            {
                problems.Add($"Code id '{code.Id}' is used more than once.");
            }

            if (code.DocumentKind != null && rules.Agencies.All(a => a.DocumentTitle(code.DocumentKind) == null))
            {
                problems.Add($"Code '{code.Id}' is issued on a '{code.DocumentKind}', which no agency gives a title.");
            }

            foreach (CodePartRule codePart in code.Parts)
            {
                TaxPartRule? part = rules.Part(codePart.PartId);
                if (part == null)
                {
                    problems.Add($"Code '{code.Id}' has part '{codePart.PartId}', which the file does not have.");
                }
                else if (UntaxedTreatments.Contains(code.Treatment) && part.Rates.Any(r => r.Percent > 0))
                {
                    problems.Add($"Code '{code.Id}' is {code.Treatment} but its part '{part.Id}' has a rate above 0.");
                }

                if (codePart.ClaimableShare is { } share)
                {
                    CheckShare($"Code '{code.Id}' part '{codePart.PartId}'", share, problems);
                }
            }

            if (code.ProductKind != null && !SalesTaxKinds.ProductKinds.Contains(code.ProductKind))
            {
                problems.Add($"Code '{code.Id}' has product kind '{code.ProductKind}', which is not one of the product kinds.");
            }

            if (code.PurchaseKind != null && !SalesTaxKinds.PurchaseKinds.Contains(code.PurchaseKind))
            {
                problems.Add($"Code '{code.Id}' has purchase kind '{code.PurchaseKind}', which is not one of the purchase kinds.");
            }

            if (code.Supply is not (null or TaxCodeRule.Goods or TaxCodeRule.Services))
            {
                problems.Add($"Code '{code.Id}' has supply '{code.Supply}', which is not {TaxCodeRule.Goods} or {TaxCodeRule.Services}.");
            }

            if (code.Within is not (null or TaxCodeRule.HomeRegion or TaxCodeRule.OtherRegion))
            {
                problems.Add($"Code '{code.Id}' is within '{code.Within}', which is not {TaxCodeRule.HomeRegion} or {TaxCodeRule.OtherRegion}.");
            }

            if (code.KeepsLocalTax && (code.ProductKind == null || code.Parts.Count == 0 || code.Region == null))
            {
                problems.Add($"Code '{code.Id}' keeps local tax, so it needs a product kind, a region and at least one part.");
            }

            if (code.LocalExemptOption is { } localOption && (!code.KeepsLocalTax
                    || !rules.Agencies.Any(a => a.Region == code.Region && a.RegistrationOptions?.Any(o => o.Id == localOption) == true)))
            {
                problems.Add($"Code '{code.Id}' names local exemption option '{localOption}', so it must keep local tax and an agency of its region must offer the option.");
            }

            if ((code.PriceUnder is { } under && under <= 0) || (code.ExemptPerItem is { } exempt && exempt <= 0))
            {
                problems.Add($"Code '{code.Id}' has a price limit that is not above 0.");
            }

            if ((code.PriceUnder != null || code.ExemptPerItem != null) && code.ProductKind == null)
            {
                problems.Add($"Code '{code.Id}' has a price limit but no product kind.");
            }
        }

        TaxCodeRule? none = rules.Code("none");
        if (none == null)
        {
            problems.Add($"{rules.Country} has no code 'none'.");
        }
        else if (none.Treatment != TaxTreatment.OutOfScope || none.Parts.Count > 0)
        {
            problems.Add("Code 'none' must be OutOfScope with no parts.");
        }

        // A goods or services default takes that supply from the region's general default, so only defaults for the same supply overlap.
        foreach (var region in rules.Codes.Where(c => c.IsDefault && c.ForSales).GroupBy(c => (c.Region, c.Supply)))
        {
            // A home-region and an other-region default split the region's sales between them, so only defaults for the same places overlap.
            bool overlaps = region.Any(c => c.Within == null)
                ? region.Count() > 1
                : region.Count(c => c.Within == TaxCodeRule.HomeRegion) > 1 || region.Count(c => c.Within == TaxCodeRule.OtherRegion) > 1;
            if (overlaps)
            {
                problems.Add($"Region {region.Key.Region ?? "(whole country)"}{(region.Key.Supply == null ? "" : $" ({region.Key.Supply})")} has more than one default sales code: {string.Join(", ", region.Select(c => $"'{c.Id}'"))}.");
            }
        }
    }

    private static void CheckPlaceOfSupply(SalesTaxRules rules, List<string> problems)
    {
        PlaceOfSupplyRule place = rules.PlaceOfSupply;
        CheckValue("Place of supply for goods", place.Goods, Places, problems);
        CheckValue("Place of supply for services", place.Services, Places, problems);
        foreach (string? id in new[] { place.ExportCode, place.BusinessServicesAbroadCode, place.BusinessServicesOutsideBlocCode, place.ImportedServicesCode, place.BusinessGoodsInBlocCode })
        {
            if (id != null && rules.Code(id) == null)
            {
                problems.Add($"Place of supply names code '{id}', which the file does not have.");
            }
        }

        if (place.BusinessServicesOutsideBlocCode != null && rules.MemberOf == null)
        {
            problems.Add($"Place of supply names business services outside the bloc code '{place.BusinessServicesOutsideBlocCode}', but {rules.Country} is not a member of a bloc.");
        }

        if (place.BusinessGoodsInBlocCode != null && rules.MemberOf == null)
        {
            problems.Add($"Place of supply names the code for goods to businesses in the bloc '{place.BusinessGoodsInBlocCode}', but {rules.Country} is not a member of a bloc.");
        }

        foreach (CoveredArea area in place.CoveredAreas ?? [])
        {
            if (!CountryPattern().IsMatch(area.Country ?? string.Empty) || string.Equals(area.Country, rules.Country, StringComparison.OrdinalIgnoreCase))
            {
                problems.Add($"Covered area country '{area.Country}' is not another country's two-letter capital code.");
            }

            if (area.PostalCodes is { } codes && (codes.Count == 0 || codes.Any(string.IsNullOrWhiteSpace)))
            {
                problems.Add($"Covered area '{area.Country}' has an empty postal code list or an empty postal code.");
            }
        }

        var territoryOf = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < (place.Territories?.Count ?? 0); i++)
        {
            List<string> territory = place.Territories![i];
            if (territory.Count == 0)
            {
                problems.Add("Place of supply has a territory with no regions.");
            }

            foreach (string name in territory)
            {
                if (string.IsNullOrWhiteSpace(name))
                {
                    problems.Add("Place of supply has a territory with an empty region name.");
                }
                else if (territoryOf.TryGetValue(name.Trim(), out int other) && other != i)
                {
                    problems.Add($"Territory region '{name.Trim()}' is in more than one territory.");
                }
                else
                {
                    territoryOf[name.Trim()] = i;
                }
            }
        }
    }

    private static void CheckFilingMethods(SalesTaxRules rules, List<string> problems)
    {
        var defaults = rules.FilingMethods.Where(m => m.IsDefault).ToList();
        if (defaults.Count == 0)
        {
            problems.Add($"{rules.Country} has no default filing method.");
        }
        else if (defaults.Count > 1)
        {
            problems.Add($"More than one filing method is the default: {string.Join(", ", defaults.Select(m => $"'{m.Id}'"))}.");
        }

        foreach (FilingMethodRule method in rules.FilingMethods)
        {
            if (method.CashBasisNote != null && !method.CashBasisAllowed)
            {
                problems.Add($"Filing method '{method.Id}' has a cash basis note but does not allow cash basis.");
            }

            if (method.CashBasisOnly && !method.CashBasisAllowed)
            {
                problems.Add($"Filing method '{method.Id}' is cash basis only but does not allow cash basis.");
            }

            foreach (TurnoverLimitRule limit in method.TurnoverLimits ?? [])
            {
                if (limit.Amount <= 0 || limit.Options?.Any(o => method.Rates.All(r => r.Option != o)) == true
                    || limit.Regions?.Count == 0 || limit.Regions?.Any(string.IsNullOrWhiteSpace) == true)
                {
                    problems.Add($"Filing method '{method.Id}' has a turnover limit not above 0, for an option it has no rate for, or with an empty region list.");
                }
            }

            if (method.Kind != FilingMethodKind.Regular && method.Rates.Count == 0)
            {
                problems.Add($"Filing method '{method.Id}' is {method.Kind} but has no rates.");
            }

            if (method.Kind != FilingMethodKind.Regular || method.Base != string.Empty)
            {
                CheckValue($"Filing method '{method.Id}' base", method.Base, Bases, problems);
            }

            if (method.Base == FilingMethodRule.Turnover && (method.Kind != FilingMethodKind.PercentOfSales || method.CashBasisAllowed))
            {
                problems.Add($"Filing method '{method.Id}' is a levy on turnover, which must be PercentOfSales on the accrual basis.");
            }

            foreach (SchemeRateRule rate in method.Rates.Where(r => r.Percent is < 0 or > 100))
            {
                problems.Add($"Filing method '{method.Id}' option '{rate.Option}' has rate {Number(rate.Percent)}%, which is not 0 to 100.");
            }

            foreach (SchemeRateRule rate in method.Rates.Where(r => r.PartId != null && rules.Part(r.PartId) == null))
            {
                problems.Add($"Filing method '{method.Id}' option '{rate.Option}' names part '{rate.PartId}', which the file does not have.");
            }

            foreach (SchemeRateRule rate in method.Rates.Where(r => r.CreditLimit < 0))
            {
                problems.Add($"Filing method '{method.Id}' option '{rate.Option}' has credit limit {Number(rate.CreditLimit!.Value)}, which is below 0.");
            }

            foreach (SchemeRateRule rate in method.Rates.Where(r => r.UncappedCreditPercent is < 0 or > 100))
            {
                problems.Add($"Filing method '{method.Id}' option '{rate.Option}' has uncapped credit {Number(rate.UncappedCreditPercent!.Value)}%, which is not 0 to 100.");
            }

            if (method.DominantShare is { } share and (<= 50 or > 100))
            {
                problems.Add($"Filing method '{method.Id}' has dominant share {Number(share)}%, which is not above 50 and at most 100.");
            }

            if (method.DefaultSalesCode is { } salesCode && rules.Code(salesCode) is not { ForSales: true })
            {
                problems.Add($"Filing method '{method.Id}' starts sales on code '{salesCode}', which the file does not have as a sales code.");
            }

            if (method.CapitalPurchaseMinimum is { } minimum)
            {
                if (minimum < 0)
                {
                    problems.Add($"Filing method '{method.Id}' has capital purchase minimum {Number(minimum)}, which is below 0.");
                }

                if (!method.ClaimsCapitalPurchases)
                {
                    problems.Add($"Filing method '{method.Id}' has capital purchase minimum {Number(minimum)} but does not claim capital purchases.");
                }
            }
        }
    }

    private static void CheckForeignSellers(ForeignSellerRule? sellers, List<string> problems)
    {
        if (sellers == null)
        {
            return;
        }

        CheckValue("Foreign sellers' goods to consumers", sellers.GoodsToConsumers, [ForeignSellerRule.Owed, ForeignSellerRule.NotOwed], problems);
        CheckValue("Foreign sellers' services to consumers", sellers.ServicesToConsumers, [ForeignSellerRule.Owed, ForeignSellerRule.NotOwed, ForeignSellerRule.DigitalOnly], problems);
        CheckValue("Foreign sellers' services to businesses", sellers.ServicesToBusinesses, [ForeignSellerRule.Owed, ForeignSellerRule.NotOwed, ForeignSellerRule.ReverseCharge], problems);
    }

    private static void CheckValue(string owner, string? value, IReadOnlyCollection<string> allowed, List<string> problems)
    {
        if (!allowed.Contains(value ?? string.Empty))
        {
            problems.Add($"{owner} is '{value}', which is not {string.Join(", ", allowed)}.");
        }
    }

    private static void CheckShare(string owner, decimal share, List<string> problems)
    {
        if (share is < 0 or > 1)
        {
            problems.Add($"{owner} has claimable share {Number(share)}, which is not 0 to 1.");
        }
    }

    private static string Day(DateTime date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Number(decimal value) => value.ToString(CultureInfo.InvariantCulture);
}
