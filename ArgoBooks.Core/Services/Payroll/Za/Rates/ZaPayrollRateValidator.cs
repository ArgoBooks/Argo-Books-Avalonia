using System.Globalization;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Models.Payroll.Za.Rates;

namespace ArgoBooks.Core.Services.Payroll.Za.Rates;

/// <summary>Checks a South African edition before the app trusts it, so a damaged or mislabelled file never reaches a pay run.</summary>
public static partial class ZaPayrollRateValidator
{
    /// <summary>The newest file layout this app reads; the rates tool writes it into every edition.</summary>
    public const int CurrentFormatVersion = 1;

    /// <summary>Every problem found, worded for the person building the edition; empty when there are none.</summary>
    public static List<string> Problems(ZaPayrollRateTable table)
    {
        var problems = new List<string>();

        if (table.Revision < 0)
        {
            problems.Add("revision must not be negative.");
        }

        Match id = EditionIdPattern().Match(table.EditionId);
        if (!id.Success)
        {
            problems.Add($"editionId '{table.EditionId}' must look like ZA-2027.");
        }
        else
        {
            int year = int.Parse(id.Groups[1].Value, CultureInfo.InvariantCulture);
            var start = new DateTime(year - 1, 3, 1);
            var end = new DateTime(year, 3, 1).AddDays(-1);
            if (table.EffectiveFrom.Date != start || table.EffectiveTo.Date != end)
            {
                problems.Add($"{table.EditionId} must run from {start:yyyy-MM-dd} to {end:yyyy-MM-dd}.");
            }
        }

        CheckIncomeTax(table.IncomeTax, problems);
        CheckAllowances(table, problems);
        CheckUifSdl(table, problems);
        CheckEti(table, problems);
        CheckWages(table, problems);
        CheckHolidays(table, problems);
        CheckDue(table, problems);
        return problems;
    }

    /// <summary>The brackets, ETI bands and holidays the held edition has and this one lacks, since a revision that loses one would quietly change pay.</summary>
    public static List<string> Dropped(ZaPayrollRateTable held, ZaPayrollRateTable table)
    {
        var dropped = new List<string>();

        // Brackets and bands are counted rather than matched by amount, because each Budget moves every bracket's starting amount.
        if (table.IncomeTax.Brackets.Count < held.IncomeTax.Brackets.Count)
            dropped.Add($"income tax brackets: {held.IncomeTax.Brackets.Count} held, {table.IncomeTax.Brackets.Count} now");

        foreach (ZaEtiTable heldTable in held.Eti.Tables)
        {
            ZaEtiTable? same = table.Eti.Tables.FirstOrDefault(t => t.From.Date == heldTable.From.Date);
            int now = same?.Bands.Count ?? 0;
            if (now < heldTable.Bands.Count)
                dropped.Add($"ETI bands in the table from {heldTable.From:yyyy-MM-dd}: {heldTable.Bands.Count} held, {now} now");
        }

        dropped.AddRange(held.Holidays
            .Where(h => table.Holidays.All(t => t.Date.Date != h.Date.Date))
            .Select(h => $"holiday {h.Date:yyyy-MM-dd} ({h.Name})"));

        return dropped;
    }

    [GeneratedRegex(@"^ZA-(\d{4})$")]
    private static partial Regex EditionIdPattern();

    private static void CheckIncomeTax(ZaIncomeTaxRates tax, List<string> problems)
    {
        if (tax.Brackets.Count == 0)
        {
            problems.Add("incomeTax has no brackets.");
            return;
        }

        if (tax.Brackets[0].From != 0 || tax.Brackets[0].Base != 0)
        {
            problems.Add("The first income tax bracket must start at 0 with a base of 0.");
        }

        // Each base is worked from the first bracket, so one wrong base is reported once rather than again on every bracket above it.
        decimal expected = 0;
        for (int i = 0; i < tax.Brackets.Count; i++)
        {
            ZaBracket bracket = tax.Brackets[i];
            CheckRate($"income tax bracket from {Amount(bracket.From)}", bracket.Rate, problems);
            if (i == 0)
            {
                continue;
            }

            ZaBracket below = tax.Brackets[i - 1];
            if (bracket.From <= below.From)
            {
                problems.Add($"Income tax brackets must ascend; the bracket from {Amount(bracket.From)} comes after the one from {Amount(below.From)}.");
                continue;
            }

            if (bracket.Rate <= below.Rate)
            {
                problems.Add($"The income tax bracket from {Amount(bracket.From)} must have a higher rate than the one below it.");
            }

            expected += below.Rate * (bracket.From - below.From);
            if (Rand(expected) != bracket.Base)
            {
                problems.Add($"The income tax bracket from {Amount(bracket.From)} has a base of {Amount(bracket.Base)}; the brackets below it give {Amount(Rand(expected))}.");
            }
        }

        CheckPositive("incomeTax.rebates.primary", tax.Rebates.Primary, problems);
        CheckPositive("incomeTax.rebates.secondary", tax.Rebates.Secondary, problems);
        CheckPositive("incomeTax.rebates.tertiary", tax.Rebates.Tertiary, problems);
        CheckThreshold("under 65", tax.Thresholds.Under65, tax.Rebates.Primary, tax, problems);
        CheckThreshold("65 to 74", tax.Thresholds.From65, tax.Rebates.Primary + tax.Rebates.Secondary, tax, problems);
        CheckThreshold("75 and older", tax.Thresholds.From75, tax.Rebates.Primary + tax.Rebates.Secondary + tax.Rebates.Tertiary, tax, problems);

        CheckPositive("incomeTax.medicalCredit.main", tax.MedicalCredit.Main, problems);
        CheckPositive("incomeTax.medicalCredit.firstDependant", tax.MedicalCredit.FirstDependant, problems);
        CheckPositive("incomeTax.medicalCredit.additional", tax.MedicalCredit.Additional, problems);
        CheckRate("incomeTax.additionalMedicalRate", tax.AdditionalMedicalRate, problems);
        CheckRate("incomeTax.retirementRate", tax.RetirementRate, problems);
        CheckPositive("incomeTax.retirementCap", tax.RetirementCap, problems);
        CheckRate("incomeTax.casualRate", tax.CasualRate, problems);
        CheckPositive("incomeTax.casualDailyLimit", tax.CasualDailyLimit, problems);
        CheckPositive("incomeTax.casualHoursPerDay", tax.CasualHoursPerDay, problems);
        CheckRate("incomeTax.nonResidentDirectorRate", tax.NonResidentDirectorRate, problems);
    }

    // The threshold is the income whose bracket tax equals the rebates, so a threshold typed from another year shows up here.
    private static void CheckThreshold(string ages, decimal threshold, decimal rebates, ZaIncomeTaxRates tax, List<string> problems)
    {
        ZaBracket? bracket = tax.Brackets.Where(b => b.Rate > 0 && b.Base <= rebates).OrderBy(b => b.From).LastOrDefault();
        if (bracket == null)
        {
            problems.Add($"No income tax bracket reaches the rebates for {ages}.");
            return;
        }

        decimal income = Rand(bracket.From + (rebates - bracket.Base) / bracket.Rate);
        if (income != threshold)
        {
            problems.Add($"The tax threshold for {ages} is {Amount(threshold)}; the brackets and rebates give {Amount(income)}.");
        }
    }

    private static void CheckAllowances(ZaPayrollRateTable table, List<string> problems)
    {
        ZaAllowanceRates allowances = table.Allowances;
        CheckRate("allowances.travelInclusion", allowances.TravelInclusion, problems);
        CheckRate("allowances.travelInclusionMostlyBusiness", allowances.TravelInclusionMostlyBusiness, problems);
        CheckPositive("allowances.kilometreRate", allowances.KilometreRate, problems);
        CheckPositive("allowances.subsistenceMealsAndIncidentals", allowances.SubsistenceMealsAndIncidentals, problems);
        CheckPositive("allowances.subsistenceIncidentals", allowances.SubsistenceIncidentals, problems);

        ZaFringeBenefitRates benefits = table.FringeBenefits;
        CheckRate("fringeBenefits.carRate", benefits.CarRate, problems);
        CheckRate("fringeBenefits.carRateWithPlan", benefits.CarRateWithPlan, problems);
        CheckRate("fringeBenefits.carInclusion", benefits.CarInclusion, problems);
        CheckRate("fringeBenefits.carInclusionMostlyBusiness", benefits.CarInclusionMostlyBusiness, problems);
        CheckPositive("fringeBenefits.casualLoanLimit", benefits.CasualLoanLimit, problems);
        CheckDated(table, "fringeBenefits.officialRates", benefits.OfficialRates, problems, rates: true);
    }

    private static void CheckUifSdl(ZaPayrollRateTable table, List<string> problems)
    {
        CheckRate("uif.employeeRate", table.Uif.EmployeeRate, problems);
        CheckRate("uif.employerRate", table.Uif.EmployerRate, problems);
        CheckPositive("uif.minimumMonthlyHours", table.Uif.MinimumMonthlyHours, problems);
        CheckDated(table, "uif.monthlyCeiling", table.Uif.MonthlyCeiling, problems);
        CheckRate("sdl.rate", table.Sdl.Rate, problems);
        CheckPositive("sdl.payBillThreshold", table.Sdl.PayBillThreshold, problems);
        CheckPositive("coida.maximumEarnings", table.Coida.MaximumEarnings, problems);
    }

    private static void CheckEti(ZaPayrollRateTable table, List<string> problems)
    {
        ZaEtiRates eti = table.Eti;
        if (eti.MinimumAge <= 0 || eti.MaximumAge < eti.MinimumAge)
        {
            problems.Add("eti.minimumAge and eti.maximumAge must be ages with the minimum first.");
        }

        if (eti.MaximumMonths <= 0)
        {
            problems.Add("eti.maximumMonths must be more than 0.");
        }

        CheckPositive("eti.fullHours", eti.FullHours, problems);
        CheckDated(table, "eti.floor", eti.Floor, problems);

        if (eti.Tables.Count == 0)
        {
            problems.Add("eti has no tables.");
        }

        for (int i = 0; i < eti.Tables.Count; i++)
        {
            ZaEtiTable etiTable = eti.Tables[i];
            string where = $"The ETI table from {etiTable.From:yyyy-MM-dd}";
            if (i > 0 && etiTable.From.Date <= eti.Tables[i - 1].From.Date)
            {
                problems.Add($"eti.tables must be in date order; the table from {etiTable.From:yyyy-MM-dd} comes too late.");
            }

            if (etiTable.From.Date > table.EffectiveTo.Date)
            {
                problems.Add($"{where} starts after {table.EditionId} ends.");
            }

            CheckBands(where, etiTable.Bands, problems);
        }
    }

    // Bands that leave a gap or overlap would give some pay no incentive or two, so each must start where the one below ends.
    private static void CheckBands(string where, List<ZaEtiBand> bands, List<string> problems)
    {
        if (bands.Count == 0)
        {
            problems.Add($"{where} has no bands.");
            return;
        }

        if (bands[0].From != 0)
        {
            problems.Add($"{where} must start its first band at 0.");
        }

        for (int i = 0; i < bands.Count; i++)
        {
            ZaEtiBand band = bands[i];
            bool last = i == bands.Count - 1;
            if (last && band.To != null)
            {
                problems.Add($"{where}: the last band has no upper end, so leave out its 'to'.");
            }
            else if (!last && band.To != bands[i + 1].From)
            {
                problems.Add($"{where}: the band from {Amount(band.From)} must end where the next one starts.");
            }

            if (band.To is { } to && to <= band.From)
            {
                problems.Add($"{where}: the band from {Amount(band.From)} ends before it starts.");
            }

            CheckEtiAmount($"{where}, band from {Amount(band.From)}, first year", band.FirstYear, problems);
            CheckEtiAmount($"{where}, band from {Amount(band.From)}, second year", band.SecondYear, problems);
        }
    }

    private static void CheckEtiAmount(string where, ZaEtiAmount amount, List<string> problems)
    {
        if (amount.Rate is { } rate)
        {
            CheckRate(where + " rate", rate, problems);
        }

        if (amount.Amount < 0)
        {
            problems.Add($"{where}: amount must not be negative.");
        }

        if (amount.Taper is < 0 or > 1)
        {
            problems.Add($"{where}: taper must be between 0 and 1.");
        }
    }

    private static void CheckWages(ZaPayrollRateTable table, List<string> problems)
    {
        CheckDated(table, "minimumWage.national", table.MinimumWage.National, problems);
        CheckDated(table, "minimumWage.publicWorks", table.MinimumWage.PublicWorks, problems);

        ZaBceaRates bcea = table.Bcea;
        CheckMultiplier("bcea.overtime", bcea.Overtime, problems);
        CheckMultiplier("bcea.sunday", bcea.Sunday, problems);
        CheckMultiplier("bcea.sundayOrdinary", bcea.SundayOrdinary, problems);
        CheckMultiplier("bcea.publicHoliday", bcea.PublicHoliday, problems);
        CheckPositive("bcea.leaveDaysPerWorkingDay", bcea.LeaveDaysPerWorkingDay, problems);
        CheckDated(table, "bcea.earningsThreshold", bcea.EarningsThreshold, problems);
    }

    private static void CheckHolidays(ZaPayrollRateTable table, List<string> problems)
    {
        foreach (ZaHoliday holiday in table.Holidays)
        {
            if (!table.Covers(holiday.Date))
            {
                problems.Add($"The holiday on {holiday.Date:yyyy-MM-dd} is outside {table.EditionId}.");
            }

            if (string.IsNullOrWhiteSpace(holiday.Name))
            {
                problems.Add($"The holiday on {holiday.Date:yyyy-MM-dd} has no name.");
            }
        }

        foreach (IGrouping<DateTime, ZaHoliday> twice in table.Holidays.GroupBy(h => h.Date.Date).Where(g => g.Count() > 1))
        {
            problems.Add($"{twice.Key:yyyy-MM-dd} is listed as a holiday more than once.");
        }

        int inside = table.Holidays.Select(h => h.Date.Date).Distinct().Count(table.Covers);
        if (inside < 10)
        {
            problems.Add($"{table.EditionId} has {inside} public holidays inside its tax year; South Africa has at least 10.");
        }
    }

    // Each window is checked against the tax year it belongs to, so a due.json copied from another year is caught.
    private static void CheckDue(ZaPayrollRateTable table, List<string> problems)
    {
        ZaDueRules due = table.Due;
        if (due.MonthlyDay is < 1 or > 28)
        {
            problems.Add("due.monthlyDay must be a day from 1 to 28.");
        }

        if (due.LeaverDays <= 0 || due.YearEndCertificateDays <= 0)
        {
            problems.Add("due.leaverDays and due.yearEndCertificateDays must be more than 0.");
        }

        CheckWindow("due.interimOpens", due.InterimOpens, "due.interimCloses", due.InterimCloses, problems);
        CheckWindow("due.annualOpens", due.AnnualOpens, "due.annualCloses", due.AnnualCloses, problems);

        var interimMonthsEnd = table.EffectiveFrom.Date.AddMonths(6);
        if (due.InterimCloses is { } interimCloses && (interimCloses.Date <= interimMonthsEnd || interimCloses.Date > table.EffectiveTo.Date))
        {
            problems.Add($"due.interimCloses {interimCloses:yyyy-MM-dd} must fall after August and inside {table.EditionId}.");
        }

        CheckAfterYear(table, "due.annualOpens", due.AnnualOpens, problems);
        CheckAfterYear(table, "due.annualCloses", due.AnnualCloses, problems);
        CheckAfterYear(table, "due.coidaCloses", due.CoidaCloses, problems);
    }

    private static void CheckWindow(string opensName, DateTime? opens, string closesName, DateTime? closes, List<string> problems)
    {
        if (opens is { } from && closes is { } to && from.Date > to.Date)
        {
            problems.Add($"{opensName} must not be after {closesName}.");
        }
    }

    private static void CheckAfterYear(ZaPayrollRateTable table, string name, DateTime? date, List<string> problems)
    {
        if (date is { } day && (day.Date <= table.EffectiveTo.Date || day.Date > table.EffectiveTo.Date.AddYears(1)))
        {
            problems.Add($"{name} {day:yyyy-MM-dd} must fall in the year after {table.EditionId} ends.");
        }
    }

    // Values that change during the year are looked up by date, so they must be in date order and none may start after the edition ends.
    private static void CheckDated(ZaPayrollRateTable table, string name, List<ZaDatedValue> values, List<string> problems, bool rates = false)
    {
        if (values.Count == 0)
        {
            problems.Add($"{name} has no values.");
            return;
        }

        for (int i = 0; i < values.Count; i++)
        {
            ZaDatedValue value = values[i];
            if (i > 0 && value.From.Date <= values[i - 1].From.Date)
            {
                problems.Add($"{name} must be in date order; the value from {value.From:yyyy-MM-dd} comes too late.");
            }

            if (value.From.Date > table.EffectiveTo.Date)
            {
                problems.Add($"{name} has a value from {value.From:yyyy-MM-dd}, after {table.EditionId} ends.");
            }

            if (rates)
            {
                CheckRate($"{name} from {value.From:yyyy-MM-dd}", value.Value, problems);
            }
            else
            {
                CheckPositive($"{name} from {value.From:yyyy-MM-dd}", value.Value, problems);
            }
        }
    }

    private static void CheckRate(string name, decimal rate, List<string> problems)
    {
        if (rate is <= 0 or > 1)
        {
            problems.Add($"{name} is {rate}; a rate must be more than 0 and at most 1.");
        }
    }

    private static void CheckMultiplier(string name, decimal multiplier, List<string> problems)
    {
        if (multiplier is < 1 or > 3)
        {
            problems.Add($"{name} is {multiplier}; a pay multiplier must be from 1 to 3.");
        }
    }

    private static void CheckPositive(string name, decimal value, List<string> problems)
    {
        if (value <= 0)
        {
            problems.Add($"{name} must be more than 0.");
        }
    }

    private static decimal Rand(decimal value) => Math.Round(value, 0, MidpointRounding.AwayFromZero);

    private static string Amount(decimal value) => value.ToString("#,0.##", CultureInfo.InvariantCulture);
}
