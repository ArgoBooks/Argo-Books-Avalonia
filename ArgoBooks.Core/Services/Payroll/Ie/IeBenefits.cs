using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>What one pay's benefits in kind are worked out from.</summary>
/// <param name="Period">The pay's place in the tax year; its normal pay day sets the pay period and the year's schedule of pay periods.</param>
/// <param name="Rates">The edition covering the pay date.</param>
public sealed record IeBenefitInput(Employee Employee, IePayPeriod Period, IePayrollRateTable Rates)
{
    /// <summary>This employment's recorded lines earlier in the tax year, voids included, for the small benefits and the amounts already charged.</summary>
    public IReadOnlyList<IePayLine> EarlierThisYear { get; init; } = [];

    /// <summary>What the employee still owed on 31 December last year for deductions the pay was too small to cover, which becomes a benefit on 28 February.</summary>
    public decimal OwedAtLastYearEnd { get; init; }

    /// <summary>The employee's expected pay for the year without benefits, for the 1,905 test; null treats the benefits as taxable.</summary>
    public decimal? YearlyPay { get; init; }
}

/// <summary>A company car's cash equivalent for the tax year, step by step as the employee window shows it.</summary>
/// <param name="Category">Revenue's CO2 category, A1 to E.</param>
/// <param name="Percent">The table's percent for the category and business kilometres, 15 meaning 15%.</param>
/// <param name="ReducedValue">The original market value less both reductions, never below zero.</param>
/// <param name="FullYear">The reduced value times the percent, for a car available all year.</param>
/// <param name="DaysAvailable">The days of the tax year the car is available while the employee is employed.</param>
/// <param name="LowKmRelief">What the low business kilometres relief takes off.</param>
/// <param name="EmployeePays">What the employee pays towards the car in the year, which comes off last.</param>
/// <param name="Yearly">The year's cash equivalent, to the cent.</param>
public sealed record IeCarValue(
    string Category,
    decimal Percent,
    decimal OriginalMarketValue,
    decimal CategoryReduction,
    decimal ElectricReduction,
    decimal ReducedValue,
    decimal FullYear,
    int DaysAvailable,
    int DaysInYear,
    decimal LowKmRelief,
    decimal EmployeePays,
    decimal Yearly);

/// <summary>Why a small benefit is or isn't tax free under the small benefit exemption.</summary>
public enum IeSmallBenefitReason { TaxFree, Cash, OverLimit, TakesTotalOver, AfterFifth }

/// <summary>One small benefit given in the year and whether the exemption covers it.</summary>
public sealed record IeSmallBenefitCheck(IeSmallBenefit Benefit, IeSmallBenefitReason Reason)
{
    public bool IsTaxFree => Reason == IeSmallBenefitReason.TaxFree;
}

/// <summary>One pay's benefits in kind: the notional pay lines, the car's working and the review notes.</summary>
/// <param name="Lines">The notional pay lines for <see cref="IePayFigures.WithBenefits"/> and <see cref="IePayLine.Benefits"/>.</param>
/// <param name="Taxable">Whether benefits are taxable at all: always for a director, otherwise from 1,905 of pay a year.</param>
public sealed record IeBenefitsResult(IReadOnlyList<IeBenefitLine> Lines, bool Taxable, IReadOnlyList<IeNote> Notes)
{
    /// <summary>The company car's working; null when the employee has no car available this tax year.</summary>
    public IeCarValue? Car { get; init; }

    /// <summary>The medical insurance in this pay, which the payroll submission also reports as gross medical insurance.</summary>
    public decimal GrossMedicalInsurance { get; init; }

    /// <summary>Every small benefit given this tax year, in date order, with whether it is tax free.</summary>
    public IReadOnlyList<IeSmallBenefitCheck> SmallBenefits { get; init; } = [];

    public decimal NotionalPay => Lines.Sum(l => l.Amount);
}

/// <summary>Benefits in kind as notional pay: company car, medical insurance, vans, accommodation, preferential loans, other benefits, small benefits and tax not repaid.</summary>
public static class IeBenefits
{
    public const string CompanyCar = "Company car";
    public const string MedicalInsurance = "Medical insurance";
    public const string Van = "Van";
    public const string Accommodation = "Accommodation";
    public const string PreferentialLoan = "Preferential loan";
    public const string OtherBenefit = "Other benefit";
    public const string SmallBenefit = "Small benefit";
    public const string UnrecoveredTax = "Tax paid for you and not repaid";

    /// <summary>The employee's name and the car's notional pay this pay.</summary>
    public const string CarSentence = "{0}'s company car adds €{1} of notional pay. Its tax, USC and PRSI come out of the cash pay.";

    /// <summary>The name, the amount and the day given, for a cash gift entered as a small benefit.</summary>
    public const string SmallBenefitCashSentence = "{0}: the €{1} given on {2} is taxed as notional pay, because cash never counts as a small benefit.";

    /// <summary>The name, the amount, the day given and the exemption's limit.</summary>
    public const string SmallBenefitOverLimitSentence = "{0}: the €{1} small benefit given on {2} is taxed as notional pay, because it is worth more than €{3} on its own.";

    /// <summary>The name, the amount, the day given and the exemption's limit.</summary>
    public const string SmallBenefitTakesTotalOverSentence = "{0}: the €{1} small benefit given on {2} is taxed as notional pay, because it takes the year's tax-free small benefits over €{3}.";

    /// <summary>The name, the amount, the day given and how many small benefits a year can be tax free.</summary>
    public const string SmallBenefitAfterFifthSentence = "{0}: the €{1} small benefit given on {2} is taxed as notional pay, because only the first {3} small benefits in a year can be tax free.";

    /// <summary>The name and what was still owed at the end of last year.</summary>
    public const string OwedBecomesBenefitSentence = "{0} still owed €{1} on 31 December, so this pay taxes it as a benefit.";

    public const string NoCarTable = "Argo Books doesn't have Revenue's company car table for this pay date.";

    // Revenue treats what is still owed at 31 December as a benefit given on 28 February of the next year.
    private const int OwedBenefitDay = 28;

    public static IeBenefitsResult Calculate(IeBenefitInput input)
    {
        Employee employee = input.Employee;
        IeEmployee? ie = employee.Ie;
        IeBenefitRates rates = input.Rates.Benefits;
        IePayPeriod period = input.Period;
        int year = period.TaxYear;
        (DateTime Start, DateTime End) span = PeriodSpan(period);
        IReadOnlyList<(DateTime Start, DateTime End)> schedule = PeriodsOfYear(period);

        var lines = new List<IeBenefitLine>();
        var notes = new List<IeNote>();
        decimal yearlyValue = 0m;
        IeCarValue? car = null;
        decimal medical = 0m;

        if (ie?.CompanyCar is { } companyCar && Available(companyCar.AvailableFrom, companyCar.AvailableTo, year, employee) is { } carSpan)
        {
            car = CarValue(companyCar, carSpan, year, rates.Car);
            yearlyValue += car.Yearly;
            Add(lines, IeBenefitKind.CompanyCar, CompanyCar, PeriodShare(car.Yearly, carSpan, span, schedule));
        }

        if (ie?.MedicalInsurance is { } insurance)
        {
            yearlyValue += insurance.YearlyPremium;
            medical = MedicalShare(insurance, period);
            Add(lines, IeBenefitKind.MedicalInsurance, MedicalInsurance, medical);
        }

        foreach (IeOtherBenefit other in ie?.OtherBenefits ?? [])
        {
            (DateTime From, DateTime To)? available = Available(other.From, other.To, year, employee);
            decimal yearly = OtherYearly(other, available, year, rates);
            yearlyValue += yearly;
            decimal amount = other.SpreadOverYear
                ? available is { } within ? PeriodShare(yearly, within, span, schedule) : 0m
                : IsOneOffPeriod(other.From, year, span, schedule) ? OtherYearly(other, (new DateTime(year, 1, 1), new DateTime(year, 12, 31)), year, rates) : 0m;
            Add(lines, KindOf(other.Kind), Described(other.Description) ?? NameOf(other.Kind), amount);
        }

        IReadOnlyList<IeSmallBenefitCheck> small = SmallBenefits(ie?.SmallBenefits ?? [], year, rates);
        yearlyValue += small.Where(c => !c.IsTaxFree).Sum(c => c.Benefit.Amount);
        var smallNotes = new List<IeNote>();
        // Earlier pays charged the oldest taxed benefits first, so what they charged is taken off in date order.
        decimal chargedEarlier = Charged(input.EarlierThisYear, IeBenefitKind.SmallBenefit);
        foreach (IeSmallBenefitCheck check in small.Where(c => !c.IsTaxFree && c.Benefit.Date.Date <= period.NormalPayDay.Date))
        {
            decimal covered = Math.Clamp(chargedEarlier, 0m, check.Benefit.Amount);
            chargedEarlier -= covered;
            decimal amount = check.Benefit.Amount - covered;
            if (amount <= 0m)
                continue;
            Add(lines, IeBenefitKind.SmallBenefit, Described(check.Benefit.Description) ?? SmallBenefit, amount);
            smallNotes.Add(new IeNote(IeNoteKind.SmallBenefitTaxed, employee.Id, Blocks: false, Amount: amount, Date: check.Benefit.Date.Date, Detail: check.Reason.ToString()));
        }

        decimal owed = 0m;
        if (input.OwedAtLastYearEnd > 0m && span.End >= new DateTime(year, 2, OwedBenefitDay))
        {
            owed = Math.Max(0m, input.OwedAtLastYearEnd - Charged(input.EarlierThisYear, IeBenefitKind.UnrecoveredDeductions));
            yearlyValue += owed;
            Add(lines, IeBenefitKind.UnrecoveredDeductions, UnrecoveredTax, owed);
        }

        bool taxable = IsTaxable(ie?.Director ?? IeDirector.NotDirector, input.YearlyPay, yearlyValue, rates);
        if (!taxable)
            return new IeBenefitsResult([], false, []) { Car = car, SmallBenefits = small };

        if (lines.FirstOrDefault(l => l.Kind == IeBenefitKind.CompanyCar) is { } carLine)
            notes.Add(new IeNote(IeNoteKind.CompanyCarNotionalPay, employee.Id, Blocks: false, Amount: carLine.Amount));
        notes.AddRange(smallNotes);
        if (owed > 0m)
            notes.Add(new IeNote(IeNoteKind.OwedBecomesBenefit, employee.Id, Blocks: false, Amount: owed, Date: new DateTime(year - 1, 12, 31)));

        return new IeBenefitsResult(lines, true, notes) { Car = car, GrossMedicalInsurance = medical, SmallBenefits = small };
    }

    /// <summary>Benefits are taxable for a director whatever the pay, and for anyone else whose pay for the year with the benefits is the edition's 1,905 or more.</summary>
    public static bool IsTaxable(IeDirector director, decimal? yearlyPay, decimal yearlyBenefits, IeBenefitRates rates) =>
        director != IeDirector.NotDirector || yearlyPay is not { } pay || pay + yearlyBenefits >= rates.TaxableFromPay;

    /// <summary>The expected pay for the year: what was paid so far and this pay for each pay period left, this one included.</summary>
    public static decimal ExpectedYearlyPay(decimal paidThisYear, decimal periodPay, int periodsLeft) => paidThisYear + periodPay * Math.Max(1, periodsLeft);

    /// <summary>The car's cash equivalent for the tax year, pro rata to the days it is available and less what the employee pays.</summary>
    /// <param name="available">The days of the tax year the car is available while the employee is employed.</param>
    public static IeCarValue CarValue(IeCompanyCar car, (DateTime From, DateTime To) available, int taxYear, IeCarRates rates)
    {
        IeCo2Category named = car.Co2Category ?? (car.Fuel == IeCarFuel.BatteryElectric ? IeCo2Category.A1 : IeCo2Category.E);
        IeCarCategory category = (car.Co2GramsPerKm is { } grams ? rates.CategoryForCo2(grams) : rates.Category(named.ToString()))
            ?? throw new IePayrollNotSupportedException(NoCarTable);
        if (category.Percents.Count == 0)
            throw new IePayrollNotSupportedException(NoCarTable);

        int band = Math.Clamp((int)car.BusinessKm, 0, category.Percents.Count - 1);
        decimal percent = category.Percents[band];
        decimal categoryReduction = category.ReductionApplies ? rates.CategoryReduction : 0m;
        decimal electricReduction = car.Fuel == IeCarFuel.BatteryElectric ? rates.ElectricReduction : 0m;
        decimal reduced = Math.Max(0m, car.OriginalMarketValue - categoryReduction - electricReduction);
        decimal fullYear = reduced * percent / 100m;

        int days = IeWorkCalendar.CalendarDays(available.From, available.To);
        int daysInYear = DateTime.IsLeapYear(taxYear) ? 366 : 365;
        decimal partYear = fullYear * days / daysInYear;
        // The relief needs 24,000 business kilometres or fewer, so it can only apply in the first band.
        decimal relief = car.LowKmRelief && band == 0 ? partYear * rates.LowKmRelief.ReductionPercent / 100m : 0m;
        decimal yearly = Math.Max(0m, Cents(partYear - relief - car.EmployeePaysYearly));

        return new IeCarValue(category.Category, percent, car.OriginalMarketValue, categoryReduction, electricReduction, reduced, Cents(fullYear),
            days, daysInYear, Cents(relief), car.EmployeePaysYearly, yearly);
    }

    /// <summary>A yearly value's share in this pay: spread equally over the year's pay periods that overlap the days available, nothing in a pay period outside them.</summary>
    public static decimal PeriodShare(decimal yearly, (DateTime From, DateTime To) available, IePayPeriod period) =>
        PeriodShare(yearly, available, PeriodSpan(period), PeriodsOfYear(period));

    /// <summary>The days of the tax year a benefit is available while the employee is employed; null when there are none.</summary>
    public static (DateTime From, DateTime To)? Available(DateTime? from, DateTime? to, int taxYear, Employee employee)
    {
        DateTime start = Latest(new DateTime(taxYear, 1, 1), from?.Date, employee.StartDate?.Date);
        DateTime end = Earliest(new DateTime(taxYear, 12, 31), to?.Date, IeWorkCalendar.LastDay(employee));
        return end >= start ? (start, end) : null;
    }

    /// <summary>The year's small benefits in date order, each checked against the exemption: the first five non-cash benefits are tax free while they come to no more than 1,500 together.</summary>
    public static IReadOnlyList<IeSmallBenefitCheck> SmallBenefits(IEnumerable<IeSmallBenefit> benefits, int taxYear, IeBenefitRates rates)
    {
        var checks = new List<IeSmallBenefitCheck>();
        int given = 0;
        decimal taxFree = 0m;
        foreach (IeSmallBenefit benefit in benefits.Where(b => b.Date.Year == taxYear).OrderBy(b => b.Date.Date))
        {
            IeSmallBenefitReason reason;
            if (benefit.IsCash)
            {
                reason = IeSmallBenefitReason.Cash;
            }
            else
            {
                given++;
                if (given > rates.SmallBenefitsMaxCount)
                    reason = IeSmallBenefitReason.AfterFifth;
                else if (benefit.Amount > rates.SmallBenefitsMaxTotal)
                    reason = IeSmallBenefitReason.OverLimit;
                else if (taxFree + benefit.Amount > rates.SmallBenefitsMaxTotal)
                    reason = IeSmallBenefitReason.TakesTotalOver;
                else
                {
                    reason = IeSmallBenefitReason.TaxFree;
                    taxFree += benefit.Amount;
                }
            }

            checks.Add(new IeSmallBenefitCheck(benefit, reason));
        }

        return checks;
    }

    /// <summary>The English sentence for a <see cref="IeNoteKind.SmallBenefitTaxed"/> note, whose Detail holds the reason.</summary>
    public static string SmallBenefitSentence(IeNote note) =>
        Enum.TryParse(note.Detail, out IeSmallBenefitReason reason) ? SmallBenefitSentence(reason) : SmallBenefitOverLimitSentence;

    public static string SmallBenefitSentence(IeSmallBenefitReason reason) => reason switch
    {
        IeSmallBenefitReason.Cash => SmallBenefitCashSentence,
        IeSmallBenefitReason.TakesTotalOver => SmallBenefitTakesTotalOverSentence,
        IeSmallBenefitReason.AfterFifth => SmallBenefitAfterFifthSentence,
        _ => SmallBenefitOverLimitSentence,
    };

    /// <summary>The pay period a normal pay day closes: the week, fortnight or four weeks up to it, or its calendar month.</summary>
    public static (DateTime Start, DateTime End) PeriodSpan(IePayPeriod period) => Span(period.Frequency, period.NormalPayDay.Date);

    /// <summary>The pay periods of the tax year on the payroll's schedule, in order.</summary>
    public static IReadOnlyList<(DateTime Start, DateTime End)> PeriodsOfYear(IePayPeriod period)
    {
        if (period.Frequency == PayFrequency.Monthly)
            return [.. Enumerable.Range(1, 12).Select(m => Span(PayFrequency.Monthly, new DateTime(period.TaxYear, m, 1)))];
        DateTime payDay = period.NormalPayDay.Date;
        return [.. IePeriods.PayDays(period.Frequency, period.TaxYear, payDay.DayOfWeek, payDay).Select(d => Span(period.Frequency, d))];
    }

    private static decimal PeriodShare(decimal yearly, (DateTime From, DateTime To) available, (DateTime Start, DateTime End) span,
        IReadOnlyList<(DateTime Start, DateTime End)> schedule)
    {
        int periods = schedule.Count(s => Overlaps(s, available));
        return periods > 0 && Overlaps(span, available) ? Cents(yearly / periods) : 0m;
    }

    // The premium pays for a policy year that can run into the next tax year, so it is shared over the pay days of that policy year.
    private static decimal MedicalShare(IeMedicalInsurance insurance, IePayPeriod period)
    {
        DateTime payDay = period.NormalPayDay.Date;
        DateTime first = insurance.PolicyStart?.Date ?? new DateTime(period.TaxYear, 1, 1);
        if (insurance.YearlyPremium == 0m || payDay < first)
            return 0m;

        DateTime start = first.AddYears(payDay.Year - first.Year);
        if (start > payDay)
            start = start.AddYears(-1);
        DateTime end = start.AddYears(1).AddDays(-1);

        int periods = period.Frequency == PayFrequency.Monthly
            ? 12
            : Enumerable.Range(start.Year, end.Year - start.Year + 1)
                .SelectMany(y => IePeriods.PayDays(period.Frequency, y, payDay.DayOfWeek, payDay))
                .Count(d => d >= start && d <= end);
        return periods > 0 ? Cents(insurance.YearlyPremium / periods) : 0m;
    }

    private static decimal OtherYearly(IeOtherBenefit other, (DateTime From, DateTime To)? available, int taxYear, IeBenefitRates rates)
    {
        if (available is not { } within)
            return 0m;
        decimal share = (decimal)IeWorkCalendar.CalendarDays(within.From, within.To) / (DateTime.IsLeapYear(taxYear) ? 366 : 365);
        if (other.Kind == IeOtherBenefitKind.PreferentialLoan && other.LoanBalance > 0m)
        {
            decimal rate = other.LoanKind == IeLoanKind.QualifyingHomeLoan ? rates.QualifyingHomeLoanPercent : rates.OtherLoanPercent;
            return Math.Max(0m, Cents(other.LoanBalance * rate / 100m * share - other.InterestPaid));
        }

        return Cents(other.YearlyValue * share);
    }

    // A benefit that isn't spread is charged once, in the first pay period of the year that runs to its date.
    private static bool IsOneOffPeriod(DateTime? from, int taxYear, (DateTime Start, DateTime End) span, IReadOnlyList<(DateTime Start, DateTime End)> schedule)
    {
        DateTime given = from?.Date ?? new DateTime(taxYear, 1, 1);
        if (given.Year != taxYear)
            return false;
        int index = schedule.ToList().FindIndex(s => s.End >= given);
        return index >= 0 && schedule[index] == span;
    }

    private static decimal Charged(IEnumerable<IePayLine> lines, IeBenefitKind kind) =>
        lines.SelectMany(l => l.Benefits).Where(b => b.Kind == kind).Sum(b => b.Amount);

    private static (DateTime Start, DateTime End) Span(PayFrequency frequency, DateTime day)
    {
        if (frequency == PayFrequency.Monthly)
        {
            DateTime start = new(day.Year, day.Month, 1);
            return (start, start.AddMonths(1).AddDays(-1));
        }

        return (day.AddDays(1 - 7 * IePeriods.UnitsPerPeriod(frequency)), day);
    }

    private static bool Overlaps((DateTime Start, DateTime End) span, (DateTime From, DateTime To) available) =>
        span.Start <= available.To && span.End >= available.From;

    private static IeBenefitKind KindOf(IeOtherBenefitKind kind) => kind switch
    {
        IeOtherBenefitKind.Van => IeBenefitKind.Van,
        IeOtherBenefitKind.Accommodation => IeBenefitKind.Accommodation,
        IeOtherBenefitKind.PreferentialLoan => IeBenefitKind.PreferentialLoan,
        _ => IeBenefitKind.Other,
    };

    private static string NameOf(IeOtherBenefitKind kind) => kind switch
    {
        IeOtherBenefitKind.Van => Van,
        IeOtherBenefitKind.Accommodation => Accommodation,
        IeOtherBenefitKind.PreferentialLoan => PreferentialLoan,
        _ => OtherBenefit,
    };

    private static string? Described(string description) => string.IsNullOrWhiteSpace(description) ? null : description.Trim();

    private static DateTime Latest(DateTime day, params DateTime?[] others) =>
        others.Aggregate(day, (latest, other) => other is { } d && d > latest ? d : latest);

    private static DateTime Earliest(DateTime day, params DateTime?[] others) =>
        others.Aggregate(day, (earliest, other) => other is { } d && d < earliest ? d : earliest);

    private static void Add(List<IeBenefitLine> lines, IeBenefitKind kind, string name, decimal amount)
    {
        if (amount != 0m)
            lines.Add(new IeBenefitLine { Kind = kind, Name = name, Amount = amount });
    }

    private static decimal Cents(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}
