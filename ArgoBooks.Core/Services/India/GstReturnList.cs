using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.India;

/// <summary>Where a GST return stands on the GST Returns page.</summary>
public enum GstReturnStatus
{
    /// <summary>Its period isn't over yet.</summary>
    Open,

    /// <summary>Its period is over and it can be filed, more than a week before its due date.</summary>
    Ready,

    /// <summary>Something in the books has to be fixed before it can be filed.</summary>
    NeedsFixing,

    /// <summary>GSTR-2B is imported and has documents still to check.</summary>
    Checking,

    /// <summary>Each GSTR-2B document is matched.</summary>
    Matched,

    /// <summary>Due within the next week.</summary>
    Due,

    Overdue,

    Filed,

    /// <summary>Nothing to report, so it can be filed as a nil return.</summary>
    Nil,

    /// <summary>An optional return, such as the IFF, whose day passed without it.</summary>
    NotFiled
}

/// <summary>One return on the GST Returns page: what it is for, where it stands, and its figures now.</summary>
public sealed record GstReturnEntry(TaxRegistration Registration, ScheduledReturn Return, GstReturnStatus Status, GstReturnFigures Figures)
{
    public GstFiledReturn? Filed { get; init; }

    /// <summary>The sales tax payment recorded for a GSTR-3B's or CMP-08's period.</summary>
    public SalesTaxFiling? Payment { get; init; }

    public bool IsFiled => Filed != null || Payment != null;

    public DateTime? FiledOn => Filed?.FiledOn.Date ?? Payment?.PaidDate.Date;

    /// <summary>What it was filed with: the tax paid, or the tax on sales for a sales return.</summary>
    public decimal? FiledAmount => Filed != null ? Filed.Amount : Payment?.Amount;

    /// <summary>What has changed in the books since it was filed.</summary>
    public IReadOnlyList<GstLineChange> Changes { get; init; } = [];

    public int ChangeCount => GstFilings.CountOf(Changes);

    /// <summary>Days past its due date while it is still to file.</summary>
    public int DaysLate { get; init; }

    /// <summary>The late fee it has run up so far, from the rules file, or null when it has none.</summary>
    public decimal? LateFee { get; init; }

    public bool IsAnnual => Return.Rule.Due.Frequency == SalesTaxFrequency.Yearly;

    public bool IsStatement => Return.Rule.Kind == ReturnRule.KindStatement;

    /// <summary>True when it can be marked as filed: its period is over, it isn't filed, and it isn't a statement or an optional return whose day has passed.</summary>
    public bool CanMarkFiled { get; init; }

    /// <summary>True for a nil return the portal takes by SMS, before its due date passes and a late fee has to be paid on the portal.</summary>
    public bool CanFileBySms => Status == GstReturnStatus.Nil && GstNilSms.CodeOf(Return.Rule.Id) != null;
}

/// <summary>A heading band on the GST Returns page: a month, a quarter, or the annual returns.</summary>
public sealed record GstReturnGroup(DateTime Start, DateTime End, SalesTaxFrequency Frequency, IReadOnlyList<GstReturnEntry> Entries)
{
    public bool IsAnnual => Frequency == SalesTaxFrequency.Yearly;
}

/// <summary>The GST returns of a registration for a financial year, from the returns India's rules file lists, with their statuses on a given day.</summary>
public static class GstReturnList
{
    public const string AgencyId = "in-gst";

    /// <summary>Days before the due date a return counts as due.</summary>
    public const int DueSoonDays = DueDatesService.DueSoonDays;

    /// <summary>The GST registrations the page lists returns for.</summary>
    public static IReadOnlyList<TaxRegistration> RegistrationsOf(CompanyData data) =>
        SalesTaxRegistrations.Of(data).Where(r => r.AgencyId == AgencyId && !r.IsOss).ToList();

    /// <summary>The financial years with returns, newest first: from the year of the first sale or purchase to the year holding today.</summary>
    public static IReadOnlyList<DateTime> Years(CompanyData data, DateTime today)
    {
        DateTime first = IndiaFinancialYear.StartOf(FirstRecord(data) ?? today);
        DateTime last = IndiaFinancialYear.StartOf(today);
        var years = new List<DateTime>();
        for (DateTime year = last; year >= first && years.Count < 10; year = year.AddYears(-1))
        {
            years.Add(year);
        }

        return years;
    }

    /// <summary>The returns for the financial year from <paramref name="yearStart"/> whose periods ended before today, from the first record on, with the annual returns for that year and the year before.</summary>
    public static IReadOnlyList<GstReturnEntry> For(CompanyData data, TaxRegistration reg, DateTime yearStart, DateTime today,
        SalesTaxRulesService? rules = null, GstReturnBooks? books = null)
    {
        books ??= GstReturnBooks.Shared;
        return For(data, reg, yearStart, today, rules ?? SalesTaxRulesService.Shared, books, books.Work());
    }

    private static IReadOnlyList<GstReturnEntry> For(CompanyData data, TaxRegistration reg, DateTime yearStart, DateTime today, SalesTaxRulesService rules,
        GstReturnBooks books, GstReturnWork work)
    {
        today = today.Date;
        var turnover = work.TurnoversOf(data, reg, rules, today);
        return Listed(data, reg, yearStart, today, rules, turnover).Select(r => Entry(data, reg, r, today, rules, books, work, turnover)).ToList();
    }

    /// <summary>The entry for one return of the year's list, worked out without the others, or null when the list doesn't show it.</summary>
    public static GstReturnEntry? Find(CompanyData data, TaxRegistration reg, DateTime yearStart, DateTime today, Func<ScheduledReturn, bool> which,
        SalesTaxRulesService? rules = null, GstReturnBooks? books = null)
    {
        rules ??= SalesTaxRulesService.Shared;
        books ??= GstReturnBooks.Shared;
        today = today.Date;
        var work = books.Work();
        var turnover = work.TurnoversOf(data, reg, rules, today);
        return Listed(data, reg, yearStart, today, rules, turnover).Where(which).Select(r => Entry(data, reg, r, today, rules, books, work, turnover)).FirstOrDefault();
    }

    private static List<ScheduledReturn> Listed(CompanyData data, TaxRegistration reg, DateTime yearStart, DateTime today, SalesTaxRulesService rules, GstTurnovers turnover)
    {
        DateTime yearEnd = yearStart.AddYears(1).AddDays(-1);
        DateTime from = StartOf(data, reg, today);
        var listed = GstSchemes.EndingBetween(data, reg, yearStart.AddYears(-1), yearEnd, rules, turnover.ForFloor)
            .Where(r => r.Rule.Due.Frequency == SalesTaxFrequency.Yearly
                ? r.PeriodEnd >= from && r.PeriodStart >= yearStart.AddYears(-1)
                : r.PeriodStart >= yearStart && r.PeriodEnd < today && r.PeriodEnd >= from)
            .Where(r => !FiledAtAnotherFrequency(data, reg, r))
            .ToList();

        // A return filed for a period the schedule no longer gives, such as after a change from monthly to quarterly, still shows.
        var file = rules.For(reg.Country);
        foreach (GstFiledReturn filed in GstFilings.Of(data, reg).Where(f => f.PeriodEnd <= yearEnd && f.PeriodStart >= yearStart.AddYears(-1)))
        {
            if (listed.Any(r => r.Rule.Id == filed.ReturnId && r.PeriodStart == filed.PeriodStart.Date && r.PeriodEnd == filed.PeriodEnd.Date)
                || file?.Agency(reg.AgencyId)?.Returns?.Where(r => r.Id == filed.ReturnId).OrderBy(r => r.Due.Frequency == FrequencyOf(filed) ? 0 : 1).FirstOrDefault() is not { } rule
                || (rule.Due.Frequency != SalesTaxFrequency.Yearly && filed.PeriodStart < yearStart))
            {
                continue;
            }

            DateTime due = filed.DueDate ?? filed.PeriodEnd;
            listed.Add(new ScheduledReturn(rule, filed.PeriodStart.Date, filed.PeriodEnd.Date, due, due));
        }

        return listed;
    }

    /// <summary>The returns in heading bands: newest month or quarter first at the registration's frequency, then the annual returns, oldest year first.</summary>
    public static IReadOnlyList<GstReturnGroup> Groups(IReadOnlyList<GstReturnEntry> entries, TaxRegistration reg)
    {
        int yearStartMonth = reg.YearStartMonth is >= 1 and <= 12 ? reg.YearStartMonth : 4;
        var periodic = entries.Where(e => !e.IsAnnual)
            .GroupBy(e => SalesTaxPeriods.Containing(e.Return.PeriodStart, Wider(reg.Frequency, e.Return.Rule.Due.Frequency), yearStartMonth))
            .OrderByDescending(g => g.Key.Start)
            .Select(g => new GstReturnGroup(g.Key.Start, g.Key.End, Wider(reg.Frequency, g.First().Return.Rule.Due.Frequency), Ordered(g)));
        var annual = entries.Where(e => e.IsAnnual).ToList();
        return annual.Count == 0
            ? periodic.ToList()
            : [.. periodic, new GstReturnGroup(annual.Min(e => e.Return.PeriodStart), annual.Max(e => e.Return.PeriodEnd), SalesTaxFrequency.Yearly,
                annual.OrderBy(e => e.Return.PeriodStart).ThenBy(e => e.Return.Due).ToList())];
    }

    /// <summary>The returns still to file on the day, oldest due date first, from the year before through the next year's running periods.</summary>
    public static IReadOnlyList<GstReturnEntry> StillToFile(CompanyData data, TaxRegistration reg, DateTime today,
        SalesTaxRulesService? rules = null, GstReturnBooks? books = null)
    {
        rules ??= SalesTaxRulesService.Shared;
        books ??= GstReturnBooks.Shared;
        var work = books.Work();
        DateTime year = IndiaFinancialYear.StartOf(today);
        var entries = For(data, reg, year.AddYears(-1), today, rules, books, work).Concat(For(data, reg, year, today, rules, books, work))
            .Where(e => !e.IsFiled && !e.IsStatement && e.Status != GstReturnStatus.NotFiled && e.Return.PeriodEnd < today)
            // An optional return or a payment with nothing in it is nothing to do, as the Due dates window treats it.
            .Where(e => !((e.Return.Rule.Optional || e.Return.Rule.Kind == ReturnRule.KindPayment) && e.Figures.IsNil))
            .GroupBy(e => (e.Return.Rule.Id, e.Return.PeriodStart))
            .Select(g => g.First())
            .ToList();

        // The running period's returns come next once everything before it is filed.
        var turnover = work.TurnoversOf(data, reg, rules, today);
        var running = GstSchemes.EndingBetween(data, reg, today, today.AddYears(1), rules, turnover.ForFloor)
            .Where(r => r.Rule.Kind != ReturnRule.KindStatement && !r.Rule.Optional && r.PeriodStart <= today)
            .Select(r => Entry(data, reg, r, today, rules, books, work, turnover))
            .Where(e => !e.IsFiled);
        return entries.Concat(running).OrderBy(e => e.Return.Due).ThenBy(e => e.IsAnnual).ToList();
    }

    private static GstReturnEntry Entry(CompanyData data, TaxRegistration reg, ScheduledReturn ret, DateTime today, SalesTaxRulesService rules,
        GstReturnBooks books, GstReturnWork work, GstTurnovers turnover)
    {
        reg = GstSchemes.For(reg, ret);
        var figures = books.For(new GstReturnQuery(data, reg, ret, rules) { Work = work });
        GstFiledReturn? filed = GstFilings.Find(data, reg, ret);
        SalesTaxFiling? payment = GstFilings.PaymentFor(data, reg, ret, filed);
        bool isFiled = filed != null || payment != null;
        bool ended = ret.PeriodEnd < today;
        bool statement = ret.Rule.Kind == ReturnRule.KindStatement;
        // A payment with nothing to pay, such as a PMT-06 month that credit covers, is never late.
        bool nothingToPay = ret.Rule.Kind == ReturnRule.KindPayment && figures.IsNil;
        int daysLate = !isFiled && !statement && !ret.Rule.Optional && !nothingToPay && today > ret.Due ? (today - ret.Due).Days : 0;

        GstReturnStatus status;
        if (isFiled)
        {
            status = GstReturnStatus.Filed;
        }
        else if (statement)
        {
            status = figures.Matched switch
            {
                true => GstReturnStatus.Matched,
                false => GstReturnStatus.Checking,
                null => today >= ret.Due ? GstReturnStatus.Ready : GstReturnStatus.Open
            };
        }
        else if (!ended)
        {
            status = GstReturnStatus.Open;
        }
        else if (ret.Rule.Optional && today > ret.Due)
        {
            // The portal closes an optional return such as the IFF at its due date, so nothing in it can still be fixed and filed.
            status = GstReturnStatus.NotFiled;
        }
        else if (figures.Problems.Count > 0)
        {
            status = GstReturnStatus.NeedsFixing;
        }
        else if (daysLate > 0)
        {
            status = GstReturnStatus.Overdue;
        }
        else if (figures.IsNil)
        {
            status = GstReturnStatus.Nil;
        }
        else
        {
            status = (ret.Due - today).Days <= DueSoonDays ? GstReturnStatus.Due : GstReturnStatus.Ready;
        }

        decimal? lateFee = null;
        if (daysLate > 0)
        {
            // GSTR-9's fee is capped by the year's own turnover; the others are banded by the turnover of the financial year before.
            decimal? feeTurnover = ret.Rule.Due.Frequency == SalesTaxFrequency.Yearly
                ? turnover.Between(ret.PeriodStart, ret.PeriodEnd)
                : turnover.YearBefore(ret.PeriodStart);
            lateFee = ret.Rule.LateFeeFor(daysLate, figures.IsNil, feeTurnover);
        }

        return new GstReturnEntry(reg, ret, status, figures)
        {
            Filed = filed,
            Payment = payment,
            Changes = filed != null && filed.Lines.Count > 0 ? Gstr1Amendments.ChangesSince(data, filed, figures) : [],
            DaysLate = daysLate,
            LateFee = lateFee,
            CanMarkFiled = !isFiled && ended && !statement && status != GstReturnStatus.NotFiled
        };
    }

    private static IReadOnlyList<GstReturnEntry> Ordered(IEnumerable<GstReturnEntry> entries) =>
        entries.OrderBy(e => e.Return.Due).ThenBy(e => e.Return.PeriodStart).ToList();

    private static SalesTaxFrequency Wider(SalesTaxFrequency a, SalesTaxFrequency b) =>
        a == SalesTaxFrequency.Quarterly || b == SalesTaxFrequency.Quarterly ? SalesTaxFrequency.Quarterly : SalesTaxFrequency.Monthly;

    internal static DateTime? FirstRecord(CompanyData data)
    {
        var dates = data.Revenues.Select(r => r.Date).Concat(data.Expenses.Select(e => e.Date)).ToList();
        return dates.Count > 0 ? dates.Min().Date : null;
    }

    /// <summary>The first day the registration owes returns for: its first sale or purchase, or the day it was registered when that is later.</summary>
    internal static DateTime StartOf(CompanyData data, TaxRegistration reg, DateTime today)
    {
        DateTime first = FirstRecord(data) ?? today.Date;
        return reg.India?.RegisteredFrom?.Date is { } registered && registered > first ? registered : first;
    }

    /// <summary>True when a period was already filed at the registration's other frequency, such as months filed monthly before a switch to quarterly returns.</summary>
    internal static bool FiledAtAnotherFrequency(CompanyData data, TaxRegistration reg, ScheduledReturn ret)
    {
        string family = ret.Rule.Id switch { "iff" => "gstr-1", "pmt-06" or "gstr-2b" => "gstr-3b", _ => ret.Rule.Id };
        if (ret.Rule.Due.Frequency == SalesTaxFrequency.Yearly || family is not ("gstr-1" or "gstr-3b"))
        {
            return false;
        }

        var frequency = reg.Frequency == SalesTaxFrequency.Quarterly ? SalesTaxFrequency.Quarterly : SalesTaxFrequency.Monthly;
        return GstFilings.Of(data, reg).Any(f => f.ReturnId == family
            && f.PeriodStart.Date <= ret.PeriodEnd && f.PeriodEnd.Date >= ret.PeriodStart && FrequencyOf(f) != frequency);
    }

    internal static SalesTaxFrequency FrequencyOf(GstFiledReturn filed)
    {
        if (filed.Frequency is { } frequency)
        {
            return frequency;
        }

        int months = (filed.PeriodEnd.Year - filed.PeriodStart.Year) * 12 + filed.PeriodEnd.Month - filed.PeriodStart.Month + 1;
        return months switch { >= 12 => SalesTaxFrequency.Yearly, >= 3 => SalesTaxFrequency.Quarterly, _ => SalesTaxFrequency.Monthly };
    }
}

/// <summary>A registration's turnovers, each worked out once, as each one reads every sale.</summary>
internal sealed class GstTurnovers(CompanyData data, TaxRegistration reg, SalesTaxRulesService rules, DateTime today)
{
    private readonly Dictionary<(DateTime, DateTime), decimal> _known = [];

    public decimal Between(DateTime from, DateTime to)
    {
        if (!_known.TryGetValue((from, to), out decimal amount))
        {
            amount = GstReturnBooks.Turnover(data, reg, from, to, rules);
            _known[(from, to)] = amount;
        }

        return amount;
    }

    public decimal YearBefore(DateTime date)
    {
        DateTime start = IndiaFinancialYear.StartOf(date).AddYears(-1);
        return Between(start, start.AddYears(1).AddDays(-1));
    }

    /// <summary>A year's turnover for a return due only above a floor; a year still running counts at least the year before's, as it is likely to reach it.</summary>
    public decimal? ForFloor(DateTime from, DateTime to) =>
        to < today ? Between(from, to) : Math.Max(Between(from, today), YearBefore(from));
}
