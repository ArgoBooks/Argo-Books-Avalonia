using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za.Rates;

namespace ArgoBooks.Core.Services.DueDates;

/// <summary>South African payroll's dates to pay and file by: the monthly EMP201, UIF declaration and fund payments, the EMP501s, IRP5s, COIDA and each leaver's papers. Its id differs from India's "payroll", because registering a provider replaces the one with the same id.</summary>
public sealed class ZaPayrollDueDates(ZaPayrollRateService? rates = null) : IDueDateProvider
{
    /// <summary>The Record what you paid window, which the app registers an opener for.</summary>
    public const string Opens = "za-payroll-payments";

    /// <summary>The Payroll filings window, which the app registers an opener for.</summary>
    public const string FilingsOpens = "za-payroll-filings";

    /// <summary>The kinds of filings row, which each row's id carries after "payroll-za:" so the filings window knows what to open.</summary>
    public const string Emp201 = "emp201";
    public const string Uif = "uif";
    public const string Emp501 = "emp501";
    public const string Irp5 = "irp5";
    public const string Coida = "coida";
    public const string Leaver = "leaver";

    private const string Prefix = "payroll-za:";

    public string Id => "payroll-za";

    public IEnumerable<DueDateKind> KindsFor(CompanyData data) => PayrollRegions.For(data) == PayrollRegion.SouthAfrica ? [DueDateKind.Payroll] : [];

    /// <summary>The kind of filings row the id names, such as emp201, or null for a payment to a fund.</summary>
    public static string? KindOf(string id)
    {
        if (!id.StartsWith(Prefix, StringComparison.Ordinal))
            return null;

        string kind = id[Prefix.Length..].Split(':')[0];
        return kind is Emp201 or Uif or Emp501 or Irp5 or Coida or Leaver ? kind : null;
    }

    public IEnumerable<DueDateItem> DueDates(DueDateQuery query)
    {
        if (query.Kind is { } kind && kind != DueDateKind.Payroll)
            yield break;

        CompanyData data = query.Data;
        if (PayrollRegions.For(data) != PayrollRegion.SouthAfrica)
            yield break;

        List<PayRun> runs = data.PayRuns.Where(r => r.Status != PayRunStatus.Draft && r.Lines.Any(l => l.Za != null)).ToList();
        if (runs.Count == 0)
            yield break;

        Func<DateTime, ZaPayrollRateTable?> editionFor = (rates ?? ZaPayrollRateService.Shared).GetForDate;
        ZaPayrollSetup setup = data.Settings.Company.ZaPayroll ?? new ZaPayrollSetup();
        IReadOnlyList<ZaAgencyOwed> owed = ZaRemittances.Owed(data, query.Until, editionFor);

        // This month owes an EMP201 and a UIF declaration before any of its runs are made.
        var months = new SortedSet<DateTime>(runs.Where(r => r.PayDate.Date <= query.Until).Select(r => FirstOf(r.PayDate)).Concat(owed.Select(o => o.Month)))
        {
            FirstOf(query.Today),
        };

        foreach (DateTime month in months)
        {
            foreach (DueDateItem item in Monthly(data, setup, editionFor, owed, month, query.Today))
            {
                if (item.Date <= query.Until)
                    yield return item;
            }
        }

        foreach (int taxYear in runs.Select(r => ZaTaxYear.For(r.PayDate)).Distinct().Order())
        {
            foreach (DueDateItem item in Yearly(data, runs, editionFor, taxYear, query.Today))
            {
                if (item.Date <= query.Until)
                    yield return item;
            }
        }

        foreach (Employee employee in data.Employees)
        {
            if (employee.Za?.Leaving is not { } leaving || editionFor(leaving.LastDay) is not { } edition
                || !runs.Any(r => r.Lines.Any(l => l.EmployeeId == employee.Id && l.Za != null)))
                continue;

            DateTime due = leaving.LastDay.Date.AddDays(edition.Due.LeaverDays);
            if (due > query.Until)
                continue;

            int taxYear = ZaTaxYear.For(leaving.LastDay);
            yield return new DueDateItem
            {
                Id = $"{Prefix}{Leaver}:{employee.Id}",
                Date = due,
                Kind = DueDateKind.Payroll,
                What = Tr("IRP5, UI-19 and certificate of service for {0}", employee.Name),
                For = Tr("Left {0}", leaving.LastDay.Date),
                Task = DueDateTask.File,
                IsReady = leaving.LastDay.Date <= query.Today.Date,
                DoneOn = LastIssued(data, c => c.EmployeeId == employee.Id && c.TaxYear == taxYear && c.To.Date == leaving.LastDay.Date),
                Opens = FilingsOpens,
            };
        }
    }

    private static IEnumerable<DueDateItem> Monthly(
        CompanyData data, ZaPayrollSetup setup, Func<DateTime, ZaPayrollRateTable?> editionFor, IReadOnlyList<ZaAgencyOwed> owed, DateTime month, DateTime today)
    {
        List<ZaAgencyOwed> sars = owed.Where(o => o.Month == month && o.AgencyId == ZaStatutoryCodes.SarsAgency).ToList();
        if ((sars.Count > 0 ? sars[0].Due : MonthlyDue(month, setup, editionFor)) is not { } due)
            yield break;

        string key = ZaEmp201.Key(month);
        string year = month.Year.ToString(CultureInfo.InvariantCulture);
        bool ended = month.AddMonths(1) <= today.Date;
        DueText period = Tr("{0} pay", DueText.Month(month));
        PayrollFiledReturn? submitted = ZaEmp201.Submitted(data, month);

        // A month nothing is owed for, as when the ETI covers all its PAYE, still has its EMP201 to submit.
        List<ZaAgencyOwed?> parts = sars.Count > 0 ? [.. sars] : [null];
        foreach (ZaAgencyOwed? part in parts)
        {
            DateTime? paidOn = part == null ? submitted?.FiledOn : part.Payment?.PaidOn;
            yield return new DueDateItem
            {
                Id = Suffixed($"{Prefix}{Emp201}:{key}", part),
                Date = due,
                Kind = DueDateKind.Payroll,
                What = Tr("EMP201 and payment to SARS for {0} {1}", DueText.Month(month), year),
                For = period,
                Amount = part?.Amount,
                Task = DueDateTask.Pay,
                IsReady = ended,
                DoneOn = paidOn is { } paid && submitted != null ? (paid > submitted.FiledOn ? paid : submitted.FiledOn).Date : null,
                Opens = FilingsOpens,
            };
        }

        yield return new DueDateItem
        {
            Id = $"{Prefix}{Uif}:{key}",
            Date = due,
            Kind = DueDateKind.Payroll,
            What = Tr("UIF declaration for {0} {1}", DueText.Month(month), year),
            For = period,
            Task = DueDateTask.File,
            IsReady = ended,
            DoneOn = Filed(data, ZaReturnKinds.Uif, key),
            Opens = FilingsOpens,
        };

        foreach (ZaAgencyOwed fund in owed.Where(o => o.Month == month && o.AgencyId != ZaStatutoryCodes.SarsAgency))
        {
            yield return new DueDateItem
            {
                Id = Suffixed($"{Prefix}{fund.AgencyId}:{key}", fund),
                Date = fund.Due,
                Kind = DueDateKind.Payroll,
                What = Tr("Pay {0} for {1} {2}", fund.AgencyName, DueText.Month(month), year),
                For = period,
                Amount = fund.Amount,
                Task = DueDateTask.Pay,
                IsReady = ended,
                DoneOn = fund.Payment?.PaidOn.Date,
                Opens = Opens,
            };
        }
    }

    private static IEnumerable<DueDateItem> Yearly(CompanyData data, List<PayRun> runs, Func<DateTime, ZaPayrollRateTable?> editionFor, int taxYear, DateTime today)
    {
        if (editionFor(ZaTaxYear.Start(taxYear)) is not { } edition)
            yield break;

        ZaDueRules rules = edition.Due;
        string label = ZaTaxYear.Label(taxYear);
        string key = taxYear.ToString(CultureInfo.InvariantCulture);
        DateTime end = ZaTaxYear.End(taxYear);
        DateTime interimEnd = ZaTaxYear.Start(taxYear).AddMonths(6).AddDays(-1);

        // An edition without SARS's opening day for the interim EMP501 shows it from the day after the half year ends.
        if (rules.InterimCloses is { } interimCloses && today.Date >= (rules.InterimOpens ?? interimEnd.AddDays(1)).Date
            && runs.Any(r => ZaTaxYear.For(r.PayDate) == taxYear && r.PayDate.Date <= interimEnd))
        {
            yield return new DueDateItem
            {
                Id = $"{Prefix}{Emp501}:interim-{key}",
                Date = interimCloses.Date,
                Kind = DueDateKind.Payroll,
                What = Tr("Interim EMP501 for {0} (March to August)", label),
                For = DueText.Name(label),
                Task = DueDateTask.File,
                IsReady = true,
                DoneOn = Filed(data, ZaReturnKinds.Emp501Interim, key),
                Opens = FilingsOpens,
            };
        }

        DateTime? annualFiled = Filed(data, ZaReturnKinds.Emp501Annual, key);
        yield return new DueDateItem
        {
            Id = $"{Prefix}{Irp5}:{key}",
            Date = end.AddDays(rules.YearEndCertificateDays),
            Kind = DueDateKind.Payroll,
            What = Tr("Give employees their {0} IRP5s, once SARS accepts your EMP501", label),
            For = DueText.Name(label),
            Task = DueDateTask.File,
            IsReady = annualFiled != null,
            // A leaver's certificate is given out before the year ends, so only those given out after it count as the year's.
            DoneOn = LastIssued(data, c => c.TaxYear == taxYear && c.Period == ZaCertificates.AnnualPeriod && c.IssuedOn.Date > end),
            Opens = FilingsOpens,
        };

        if (rules.AnnualCloses is { } annualCloses)
        {
            DateTime opens = (rules.AnnualOpens ?? end.AddDays(1)).Date;
            yield return new DueDateItem
            {
                Id = $"{Prefix}{Emp501}:annual-{key}",
                Date = annualCloses.Date,
                Kind = DueDateKind.Payroll,
                What = today.Date < opens
                    ? Tr("Annual EMP501 for {0} (opens {1} {2})", label, opens.Day.ToString(CultureInfo.InvariantCulture), DueText.Month(opens))
                    : Tr("Annual EMP501 for {0}", label),
                For = DueText.Name(label),
                Task = DueDateTask.File,
                IsReady = today.Date >= opens,
                DoneOn = annualFiled,
                Opens = FilingsOpens,
            };
        }

        if (rules.CoidaCloses is { } coidaCloses)
        {
            yield return new DueDateItem
            {
                Id = $"{Prefix}{Coida}:{key}",
                Date = coidaCloses.Date,
                Kind = DueDateKind.Payroll,
                What = Tr("COIDA Return of Earnings for {0}", label),
                For = DueText.Name(label),
                Task = DueDateTask.File,
                IsReady = today.Date > end,
                DoneOn = Filed(data, ZaReturnKinds.Coida, key),
                Opens = FilingsOpens,
            };
        }
    }

    /// <summary>The day the month's EMP201 and UIF declaration are due when no payment to SARS gives it.</summary>
    private static DateTime? MonthlyDue(DateTime month, ZaPayrollSetup setup, Func<DateTime, ZaPayrollRateTable?> editionFor)
    {
        // The due day falls in the next month, which in February belongs to the next tax year's edition.
        DateTime next = month.AddMonths(1);
        ZaPayrollRateTable? edition = editionFor(new DateTime(next.Year, next.Month, 7)) ?? editionFor(next.AddDays(-1));
        return edition == null ? null : ZaRemittances.DueDate(ZaStatutoryCodes.SarsAgency, month, setup, edition);
    }

    /// <summary>A part paid apart from the rest of its month keeps a row of its own.</summary>
    private static string Suffixed(string id, ZaAgencyOwed? owed) => owed?.Payment is { } payment ? $"{id}:{payment.ExpenseId}" : id;

    private static DateTime? Filed(CompanyData data, string kind, string key) =>
        data.ZaPayrollFilings?.Returns.FirstOrDefault(r => r.Kind == kind && r.Key == key)?.FiledOn.Date;

    private static DateTime? LastIssued(CompanyData data, Func<ZaIssuedCertificate, bool> matches)
    {
        List<ZaIssuedCertificate> issued = data.ZaPayrollFilings?.Certificates.Where(c => !c.Cancelled && matches(c)).ToList() ?? [];
        return issued.Count == 0 ? null : issued.Max(c => c.IssuedOn.Date);
    }

    private static DateTime FirstOf(DateTime date) => new(date.Year, date.Month, 1);

    private static DueText Tr(string english, params object[] args) => new(english, args);
}
