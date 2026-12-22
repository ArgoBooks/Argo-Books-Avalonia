using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services;

/// <summary>The periods each registration files sales tax for, their due dates, and the returns filed for them (docs/Calculations.md §17).</summary>
public static class SalesTaxPeriods
{
    /// <summary>One filing period, with the last day its return and payment are due, or null where Argo Books knows no due date.</summary>
    public sealed record Period(DateTime Start, DateTime End, DateTime? DueDate);

    /// <summary>What a period owes. A negative net is a refund due from the government.</summary>
    public sealed record Amounts(decimal Collected, decimal Refunded, decimal ClaimedBack)
    {
        public decimal Net => Collected - Refunded - ClaimedBack;
    }

    /// <summary>A period on the Sales Tax page, with the return filed for it if there is one.</summary>
    public sealed record Row(Period Period, SalesTaxFrequency Frequency, SalesTaxFiling? Filing)
    {
        /// <summary>Whether something the unfiled period counts is still waiting for its exchange rate, so what it owes isn't known yet.</summary>
        public bool Pending { get; init; }
    }

    private static int MonthsIn(SalesTaxFrequency frequency) => frequency switch
    {
        SalesTaxFrequency.Monthly => 1,
        SalesTaxFrequency.TwoMonthly => 2,
        SalesTaxFrequency.Quarterly => 3,
        SalesTaxFrequency.FourMonthly => 4,
        SalesTaxFrequency.HalfYearly => 6,
        _ => 12
    };

    /// <summary>
    /// The month the business's tax year starts in, which its yearly and quarterly periods count from: the one
    /// it chose, or July in Australia, whose financial year runs July to June, and January anywhere else.
    /// </summary>
    public static int YearStartMonth(CompanyData data) =>
        data.Settings.Company.SalesTaxYearStartMonth is >= 1 and <= 12 and var month
            ? month
            : Countries.NormalizeCountryOrKeep(data.Settings.Company.Country) == "Australia" ? 7 : 1;

    /// <summary>The period that holds <paramref name="date"/>, counted from a tax year starting in <paramref name="yearStartMonth"/>, with no due date.</summary>
    public static Period Containing(DateTime date, SalesTaxFrequency frequency, int yearStartMonth = 1)
    {
        var months = MonthsIn(frequency);
        var sinceYearStart = (date.Month - yearStartMonth + 12) % 12;
        var yearStart = new DateTime(date.Month >= yearStartMonth ? date.Year : date.Year - 1, yearStartMonth, 1);
        var start = yearStart.AddMonths(sinceYearStart / months * months);
        return new Period(start, start.AddMonths(months).AddDays(-1), null);
    }

    /// <summary>The usual deadline in the United States, the United Kingdom and Australia, which registrations there use until their rules files are written; anywhere else the end of the next month.</summary>
    public static DateTime DueDate(DateTime end, SalesTaxFrequency frequency, string? country)
    {
        var nextMonth = end.AddDays(1);
        DateTime EndOfMonth(DateTime month) => new DateTime(month.Year, month.Month, 1).AddMonths(1).AddDays(-1);

        switch (Countries.NormalizeCountryOrKeep(country))
        {
            case "United States":
                return new DateTime(nextMonth.Year, nextMonth.Month, 20);
            case "United Kingdom":
                return frequency == SalesTaxFrequency.Yearly ? EndOfMonth(nextMonth.AddMonths(1)) : EndOfMonth(nextMonth).AddDays(7);
            case "Australia":
                if (frequency == SalesTaxFrequency.Monthly)
                    return new DateTime(nextMonth.Year, nextMonth.Month, 21);
                if (frequency == SalesTaxFrequency.Yearly)
                    return EndOfMonth(end.AddMonths(4));
                var dueMonth = end.Month == 12 ? nextMonth.AddMonths(1) : nextMonth;
                return new DateTime(dueMonth.Year, dueMonth.Month, 28);
            default:
                return EndOfMonth(nextMonth.AddMonths(frequency == SalesTaxFrequency.Yearly ? 2 : 0));
        }
    }

    /// <summary>Every period from the one holding <paramref name="from"/> to the one holding <paramref name="to"/>, newest first.</summary>
    public static List<Period> Between(DateTime from, DateTime to, SalesTaxFrequency frequency, int yearStartMonth = 1)
    {
        var periods = new List<Period>();
        for (var period = Containing(from, frequency, yearStartMonth);
             period.Start <= to;
             period = Containing(period.End.AddDays(1), frequency, yearStartMonth))
            periods.Add(period);
        periods.Reverse();
        return periods;
    }

    /// <summary>The company's sales tax as one return at <paramref name="frequency"/>, for a company with no registrations and the Sales Tax page until it lists them; having no id makes its periods count every record.</summary>
    public static TaxRegistration CompanyWide(CompanyData data, SalesTaxFrequency frequency, SalesTaxRulesService? rules = null)
    {
        var home = SalesTaxRegistrations.Of(data).FirstOrDefault(r => r.IsHome && !r.IsOss)
                   ?? RegistrationSuggestions.For(data.Settings.Company.Country, data.Settings.Company.ProvinceState, rules ?? SalesTaxRulesService.Shared).FirstOrDefault();
        var country = home?.Country ?? Countries.Find(data.Settings.Company.Country)?.Code ?? string.Empty;
        return new TaxRegistration
        {
            Country = country,
            AgencyId = home?.AgencyId ?? TaxCodeCatalog.CustomPrefix + country,
            Frequency = frequency,
            YearStartMonth = YearStartMonth(data),
            IsHome = true
        };
    }

    private static bool IsCompanyWide(TaxRegistration reg) => string.IsNullOrEmpty(reg.Id);

    /// <summary>The registrations a return was filed for, or null for a return filed as one company-wide figure, which counts for every registration.</summary>
    public static List<TaxRegistration>? RegistrationsOf(CompanyData data, SalesTaxFiling filing)
    {
        // A return with no parts and no owed figure reported every record's tax as one figure, whichever registrations it names.
        if (filing.Parts.Count == 0 && filing.Owed == null)
            return null;

        // A return naming no registration the company still has counts as company-wide, so removing a registration never opens its filed periods.
        var named = SalesTaxRegistrations.Of(data).Where(r => filing.RegistrationIds.Contains(r.Id)).ToList();
        return named.Count > 0 ? named : null;
    }

    /// <summary>The returns filed for the registration, including those filed as one company-wide figure.</summary>
    public static List<SalesTaxFiling> FilingsOf(CompanyData data, TaxRegistration reg) =>
        data.SalesTaxFilings
            .Where(f => IsCompanyWide(reg) || RegistrationsOf(data, f) is not { } regs || regs.Any(r => r.Id == reg.Id))
            .ToList();

    /// <summary>The registration's periods newest first, from the first sale or purchase but no more than two years back: every return filed for it, and the periods at its frequency none covers.</summary>
    public static List<Row> Rows(CompanyData data, TaxRegistration reg, DateTime today, SalesTaxRulesService? rules = null)
    {
        var dates = data.Revenues.Select(r => r.Date).Concat(data.Expenses.Select(e => e.Date)).ToList();
        var from = dates.Count > 0 ? dates.Min() : today;
        if (from < today.AddYears(-2)) from = today.AddYears(-2);

        return RowsBetween(data, reg, from, today, FilingsOf(data, reg), rules);
    }

    /// <summary>Each of <paramref name="filings"/>, and the registration's periods between two dates that none of them covers, newest first.</summary>
    public static List<Row> RowsBetween(CompanyData data, TaxRegistration reg, DateTime from, DateTime to, List<SalesTaxFiling> filings,
        SalesTaxRulesService? rules = null)
    {
        var businessType = data.Settings.Company.BusinessType;
        var yearStartMonth = reg.YearStartMonth is >= 1 and <= 12 ? reg.YearStartMonth : 1;
        return Between(from, to, reg.Frequency, yearStartMonth)
            .Select(p => p with { DueDate = SalesTaxDueDates.For(reg, p.End, rules, businessType) })
            .SelectMany(p => Unfiled(p, filings))
            .Select(p => new Row(p, reg.Frequency, null) { Pending = IsPending(data, reg, p, rules) })
            .Concat(filings.Select(f => new Row(new Period(f.PeriodStart, f.PeriodEnd, f.DueDate), f.Frequency, f)))
            .OrderByDescending(r => r.Period.Start)
            .ToList();
    }

    /// <summary>
    /// The parts of <paramref name="period"/> no filed return covers. A return filed at another frequency can
    /// cover part of it, such as January of a quarter after switching from monthly, and the rest is still owed.
    /// </summary>
    private static IEnumerable<Period> Unfiled(Period period, List<SalesTaxFiling> filings)
    {
        var start = period.Start;
        foreach (var filing in filings.Where(f => f.PeriodStart <= period.End && f.PeriodEnd >= period.Start).OrderBy(f => f.PeriodStart))
        {
            if (filing.PeriodStart > start)
                yield return period with { Start = start, End = filing.PeriodStart.AddDays(-1) };
            if (filing.PeriodEnd >= start)
                start = filing.PeriodEnd.AddDays(1);
        }
        if (start <= period.End)
            yield return period with { Start = start };
    }

    // The cash basis counts sales on the days they are paid, so only the registration's own return knows which records a period waits for.
    private static bool IsPending(CompanyData data, TaxRegistration reg, Period period, SalesTaxRulesService? rules) =>
        IsCompanyWide(reg) ? IsWaitingForRate(data, period) : SalesTaxReturns.For(data, reg, period, rules: rules).Pending;

    /// <summary>What the registration's period owes in the currency it files in; for the company-wide stand-in, every record's tax as one figure in USD.</summary>
    public static decimal OwedFor(CompanyData data, TaxRegistration reg, Period period, SalesTaxRulesService? rules = null) =>
        IsCompanyWide(reg) ? For(data, period, (usd, _) => usd).Net : SalesTaxReturns.For(data, reg, period, rules: rules).Owed;

    /// <summary>The unfiled return the dashboard reminds about: the earliest due of the ended periods that owe something and are due within <paramref name="withinDays"/>, across registrations with due dates.</summary>
    public static (TaxRegistration Registration, Row Row)? ComingDue(CompanyData data, DateTime today, int withinDays = 14,
        SalesTaxRulesService? rules = null)
    {
        // Without registrations a frequency is chosen only by a business that collects sales tax, so one that doesn't is never reminded.
        List<TaxRegistration> registrations = SalesTaxRegistrations.Of(data).Count > 0
            ? SalesTaxRegistrations.Of(data).ToList()
            : data.Settings.Company.SalesTaxFrequency is { } frequency ? [CompanyWide(data, frequency, rules)] : [];

        foreach (var (reg, row) in registrations
                     .SelectMany(reg => Rows(data, reg, today, rules).Select(row => (reg, row)))
                     .Where(x => x.row.Filing == null && x.row.Period.End < today && x.row.Period.DueDate <= today.AddDays(withinDays))
                     .OrderBy(x => x.row.Period.DueDate))
        {
            if (OwedFor(data, reg, row.Period, rules) != 0)
                return (reg, row);
        }
        return null;
    }

    /// <summary>
    /// The period as people name it: March 2026, Q1 2026, 2026, or 2025-26 for a year starting after January.
    /// A quarter that isn't a calendar quarter, or part of a period, is named by its months, such as Feb - Apr 2026.
    /// </summary>
    public static string NameOf(Period period, SalesTaxFrequency frequency)
    {
        var whole = period.Start.Day == 1
                    && period.End == period.Start.AddMonths(MonthsIn(frequency)).AddDays(-1);
        if (whole && frequency == SalesTaxFrequency.Monthly)
            return period.Start.ToString("MMMM yyyy");
        if (whole && frequency == SalesTaxFrequency.Quarterly && (period.Start.Month - 1) % 3 == 0)
            return $"Q{(period.Start.Month - 1) / 3 + 1} {period.Start.Year}";
        if (whole && frequency == SalesTaxFrequency.Yearly)
            return period.Start.Month == 1 ? period.Start.Year.ToString() : $"{period.Start.Year}-{period.End.Year % 100:D2}";

        return period.Start.Month == period.End.Month && period.Start.Year == period.End.Year
            ? period.Start.ToString("MMMM yyyy")
            : period.Start.Year == period.End.Year
                ? $"{period.Start:MMM} - {period.End:MMM yyyy}"
                : $"{period.Start:MMM yyyy} - {period.End:MMM yyyy}";
    }

    /// <summary>A filed return as a bank statement or list names it: "Sales tax Q1 2026".</summary>
    public static string Describe(SalesTaxFiling filing) =>
        $"Sales tax {NameOf(new Period(filing.PeriodStart, filing.PeriodEnd, filing.DueDate), filing.Frequency)}";

    /// <summary>What <paramref name="period"/> owes as one company-wide figure, each amount converted by <paramref name="toDisplay"/> and rounded to the cent unless <paramref name="toCents"/> is false.</summary>
    public static Amounts For(CompanyData data, Period period, Func<decimal, DateTime, decimal> toDisplay, bool toCents = true)
    {
        bool InPeriod(DateTime date) => date.Date >= period.Start && date.Date <= period.End;

        var collected = data.Revenues
            .Where(r => InPeriod(r.Date))
            .Sum(r => toDisplay(r.EffectiveTaxAmountUSD, r.Date));
        var refunded = RefundAggregator.GetRefundedTaxInDateRangeDisplay(
            data.Payments, ProfitCalculator.BuildInvoiceLookup(data.Invoices), period.Start, period.End.AddDays(1).AddTicks(-1), toDisplay);
        var rule = PurchaseTax.RuleFor(data);
        var claimedBack = data.Expenses
            .Where(e => InPeriod(e.Date))
            .Sum(e => toDisplay(PurchaseTax.ClaimableUSD(e, rule), e.Date));

        decimal Cents(decimal amount) => toCents ? Math.Round(amount, 2, MidpointRounding.AwayFromZero) : amount;
        return new Amounts(Cents(collected), Cents(refunded), Cents(claimedBack));
    }

    /// <summary>
    /// Whether any sale, purchase or refund in the period is still waiting for its exchange rate, so what the
    /// period owes isn't known yet and it can't be filed.
    /// </summary>
    public static bool IsWaitingForRate(CompanyData data, Period period)
    {
        bool InPeriod(DateTime date) => date.Date >= period.Start && date.Date <= period.End;
        return data.Revenues.Any(r => r.IsPendingConversion && InPeriod(r.Date))
               || data.Expenses.Any(e => e.IsPendingConversion && InPeriod(e.Date))
               || data.Payments.Any(p => p.IsRefund && p.IsPendingConversion && InPeriod(p.Date));
    }

    /// <summary>
    /// What the returns paid by <paramref name="end"/> paid, less refunds received, in <paramref name="displayCode"/>,
    /// each at the rate on the day it was paid. Pending is true when a rate is missing, and that return counts as 0.
    /// </summary>
    public static (decimal Paid, bool Pending) PaidBetween(CompanyData data, DateTime start, DateTime end, string displayCode)
    {
        decimal paid = 0m;
        var pending = false;
        foreach (var filing in data.SalesTaxFilings.Where(f => f.PaidDate.Date >= start.Date && f.PaidDate.Date <= end.Date))
        {
            if (DisplayCurrency.FromNative(filing.Amount, filing.Currency, displayCode, filing.PaidDate.Date) is { } amount)
                paid += amount;
            else
                pending = true;
        }
        return (paid, pending);
    }
}
