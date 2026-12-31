using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>Works out one pay's PRSI per insurable week, never cumulatively, at the rates in force on the pay date, as the DSP's SW14 and PRSI Employer Guide say.</summary>
public static class IePrsi
{
    public static IePrsiResult Calculate(IePrsiInput input, IePrsiRates rates)
    {
        IePrsiRatePeriod ratePeriod = rates.RatePeriodOn(input.PayDate)
            ?? throw new ArgumentException($"No PRSI rate period covers the pay date {input.PayDate:yyyy-MM-dd}.", nameof(input));
        IePrsiFrequencyRates own = rates.For(input.Frequency)
            ?? throw new ArgumentException($"The PRSI rates have no bands for {input.Frequency} pay.", nameof(input));
        IePrsiFrequencyRates weekly = rates.For(IeRateFrequency.Weekly)
            ?? throw new ArgumentException("The PRSI rates have no weekly bands.", nameof(rates));

        bool underAge = !input.Exempt && IePrsiClasses.IsUnderClassMAge(input.DateOfBirth, input.PayDate, rates.ClassMUnderAge);
        bool exempt = input.Exempt || underAge;
        IePrsiExemptReason? reason = underAge ? IePrsiExemptReason.Under16 : input.Exempt ? input.ExemptReason : null;
        bool reportsWeeks = !exempt || !IsPostedWorker(reason);
        IePrsiClass prsiClass = exempt && reportsWeeks ? IePrsiClass.M : input.Class;

        var working = new IePrsiWorking { Class = prsiClass, Exempt = exempt, ExemptReason = reason, RatePeriodId = ratePeriod.Id };
        bool overStep = false;
        if (reportsWeeks)
        {
            foreach ((int weeks, decimal pay, IePrsiFrequencyRates bands) in Units(input, own, weekly))
            {
                if (pay <= 0m)
                    continue;
                Charge charge = ChargeFor(prsiClass, bands, ratePeriod, rates.CreditTaperDivisor, pay);
                overStep |= charge.OverEmployerStep;
                Add(working.Weeks, charge, weeks, pay);
            }
        }

        working.Employee = working.Weeks.Sum(w => w.Employee);
        working.Employer = working.Weeks.Sum(w => w.Employer);
        decimal payForPrsi = prsiClass == IePrsiClass.M ? 0m : working.Weeks.Sum(w => w.Pay);
        return new IePrsiResult(working, payForPrsi, overStep, underAge, ratePeriod);
    }

    /// <summary>Half a cent goes up, as the DSP's worked examples round.</summary>
    private static decimal Cents(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    // The PRSI Employer Guide reports no class for a worker covered by another country's social insurance.
    private static bool IsPostedWorker(IePrsiExemptReason? reason) => reason is IePrsiExemptReason.A1PortableDocument
        or IePrsiExemptReason.CertificateOfCoverage or IePrsiExemptReason.PostedWorkerOtherNotification;

    /// <summary>The period's own weeks at its frequency's bands, then each week of holiday pay in advance and untaken leave at the weekly bands.</summary>
    private static List<(int Weeks, decimal Pay, IePrsiFrequencyRates Bands)> Units(IePrsiInput input, IePrsiFrequencyRates own, IePrsiFrequencyRates weekly)
    {
        var extraWeeks = new List<decimal>();
        foreach (IePrsiHolidayPay holiday in input.HolidayPayInAdvance)
            extraWeeks.AddRange(Split(holiday.Amount, holiday.Weeks, 1m));
        if (input.UntakenLeave is { } leave)
            extraWeeks.AddRange(Split(leave.Amount, leave.Days, leave.WorkingDaysPerWeek > 0m ? leave.WorkingDaysPerWeek : 5m));

        var units = new List<(int, decimal, IePrsiFrequencyRates)> { (input.Weeks, input.Pay - extraWeeks.Sum(), own) };
        units.AddRange(extraWeeks.Select(pay => (1, pay, weekly)));
        return units;
    }

    /// <summary>An amount for days or weeks split into whole PRSI weeks, the count rounded up: each full week its share and the last week the rest.</summary>
    private static List<decimal> Split(decimal amount, decimal units, decimal unitsPerWeek)
    {
        if (units <= 0m || amount == 0m)
            return [];
        int weeks = (int)Math.Ceiling(units / unitsPerWeek);
        decimal fullWeek = Cents(amount * unitsPerWeek / units);
        var pays = Enumerable.Repeat(fullWeek, weeks - 1).ToList();
        pays.Add(amount - fullWeek * (weeks - 1));
        return pays;
    }

    private static Charge ChargeFor(IePrsiClass prsiClass, IePrsiFrequencyRates bands, IePrsiRatePeriod ratePeriod, decimal taperDivisor, decimal pay)
    {
        switch (prsiClass)
        {
            case IePrsiClass.A when bands.ClassA.Count > 0 && pay >= bands.ClassA[0].From:
            {
                IePrsiBand band = BandFor(bands.ClassA, pay);
                decimal charge = band.EmployeePays ? Cents(pay * ratePeriod.ClassAEmployeePercent / 100m) : 0m;
                decimal credit = band.CreditApplies ? Credit(bands.Credit, taperDivisor, pay, charge) : 0m;
                bool overStep = pay > bands.EmployerStep;
                decimal employer = Cents(pay * (overStep ? ratePeriod.ClassAEmployerHighPercent : ratePeriod.ClassAEmployerLowPercent) / 100m);
                return new Charge(band.Subclass, charge - credit, employer, credit, overStep);
            }
            // Class A pay below A0's start is insured at Class J, as SW14 says for pay under 38 a week.
            case IePrsiClass.A:
            case IePrsiClass.J:
                return new Charge(BandFor(bands.ClassJ, pay).Subclass, 0m, Cents(pay * ratePeriod.ClassJEmployerPercent / 100m), 0m, false);
            case IePrsiClass.S:
                return new Charge(BandFor(bands.ClassS, pay).Subclass, Cents(pay * ratePeriod.ClassSEmployeePercent / 100m), 0m, 0m, false);
            default:
                return new Charge("M", 0m, 0m, 0m, false);
        }
    }

    /// <summary>The credit's maximum less the pay above its taper start divided by the divisor, that quotient rounded to the cent first as SW14's table shows.</summary>
    private static decimal Credit(IePrsiCredit credit, decimal taperDivisor, decimal pay, decimal charge)
    {
        decimal taper = Cents(Math.Max(pay - credit.TaperFrom, 0m) / taperDivisor);
        return Math.Clamp(credit.Maximum - taper, 0m, Math.Min(credit.Maximum, charge));
    }

    /// <summary>The last band starting at or below the pay, so a pay between two bands' cents still finds one.</summary>
    private static IePrsiBand BandFor(List<IePrsiBand> bands, decimal pay) =>
        bands.LastOrDefault(b => pay >= b.From) ?? bands.FirstOrDefault() ?? new IePrsiBand();

    private static void Add(List<IePrsiWeekLine> lines, Charge charge, int weeks, decimal pay)
    {
        IePrsiWeekLine? line = lines.FirstOrDefault(l => l.Subclass == charge.Subclass);
        if (line == null)
        {
            line = new IePrsiWeekLine { Subclass = charge.Subclass };
            lines.Add(line);
        }

        line.Weeks += weeks;
        line.Pay += pay;
        line.Employee += charge.Employee;
        line.Employer += charge.Employer;
        line.Credit += charge.Credit;
    }

    private readonly record struct Charge(string Subclass, decimal Employee, decimal Employer, decimal Credit, bool OverEmployerStep);
}

/// <summary>What one pay's PRSI is worked out from.</summary>
/// <param name="Class">The employee's class; a pay is charged at M instead when the employee is under 16 on the pay date.</param>
/// <param name="Pay">The pay for PRSI, holiday pay in advance and untaken leave included.</param>
/// <param name="Weeks">The period's own insurable weeks from <see cref="IePrsiWeeks"/>, or 0 for a pay of back pay alone.</param>
public sealed record IePrsiInput(IePrsiClass Class, PayFrequency Frequency, DateTime PayDate, decimal Pay, int Weeks)
{
    /// <summary>Holiday pay in advance, part of <see cref="Pay"/>, whose weeks are added each at its own subclass.</summary>
    public IReadOnlyList<IePrsiHolidayPay> HolidayPayInAdvance { get; init; } = [];

    /// <summary>Untaken annual leave paid on leaving, part of <see cref="Pay"/>, whose weeks are added each at its own subclass.</summary>
    public IePrsiUntakenLeave? UntakenLeave { get; init; }

    /// <summary>Puts an employee under 16 on the pay date on Class M; null leaves the class as it is.</summary>
    public DateTime? DateOfBirth { get; init; }

    public bool Exempt { get; init; }

    public IePrsiExemptReason? ExemptReason { get; init; }
}

/// <summary>Holiday pay paid ahead for the weeks it covers.</summary>
public sealed record IePrsiHolidayPay(decimal Amount, decimal Weeks);

/// <summary>Untaken annual leave paid on leaving: the days become whole PRSI weeks, rounded up.</summary>
public sealed record IePrsiUntakenLeave(decimal Amount, decimal Days, decimal WorkingDaysPerWeek = 5m);

/// <summary>One pay's PRSI.</summary>
/// <param name="Working">The class, a line per subclass with its weeks, the two shares and the rate period, ready for the pay line.</param>
/// <param name="PayForPrsi">The pay to report for employee and employer PRSI, which the PRSI Employer Guide says is 0 at Class M.</param>
/// <param name="OverEmployerStep">Some Class A pay was over the employer step, so the employer paid the higher rate on all of it.</param>
/// <param name="UnderAge">The employee was under 16 on the pay date, so the pay is Class M and reported as exempt for that reason.</param>
/// <param name="RatePeriod">The rates in force on the pay date, which applied to the whole pay.</param>
public sealed record IePrsiResult(IePrsiWorking Working, decimal PayForPrsi, bool OverEmployerStep, bool UnderAge, IePrsiRatePeriod RatePeriod)
{
    public decimal Employee => Working.Employee;

    public decimal Employer => Working.Employer;

    public int Weeks => Working.Weeks.Sum(w => w.Weeks);
}
