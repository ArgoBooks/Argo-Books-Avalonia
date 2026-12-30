using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Sg.Rates;

namespace ArgoBooks.Core.Services.DueDates;

/// <summary>Singapore payroll's dates to pay and file by: each month's CPF and the funds paid directly on the 14th, IR21 for a foreign employee leaving, an IR21 directive's tax, and the year's IR8A. Its id differs from India's "payroll", because registering a provider replaces the one with the same id.</summary>
public sealed class SgPayrollDueDates(SgPayrollRateService? rates = null) : IDueDateProvider
{
    /// <summary>The Record what you paid window, which the app registers an opener for.</summary>
    public const string Opens = "sg-payroll-payments";

    /// <summary>The Payroll filings window, which the app registers an opener for.</summary>
    public const string FilingsOpens = "sg-payroll-filings";

    /// <summary>The Leaving window, which the app registers an opener for; the row's id names the employee.</summary>
    public const string LeavingOpens = "sg-payroll-leaving";

    /// <summary>The start of the ids of IR21 rows, followed by the employee's id.</summary>
    public const string Ir21Prefix = "payroll-sg:ir21:";

    /// <summary>The start of the ids of the rows for paying an IR21 directive's tax, followed by the employee's id.</summary>
    public const string DirectivePrefix = "payroll-sg:directive:";

    /// <summary>The day of the year after the income year the IR8A is due when no edition covers the year: 1 March.</summary>
    private static readonly (int Month, int Day) DefaultIr8aDue = (3, 1);

    /// <summary>The days IRAS gives to pay a directive's tax when no edition covers the day it came.</summary>
    private const int DefaultDirectivePayDays = 10;

    public string Id => "payroll-sg";

    public IEnumerable<DueDateKind> KindsFor(CompanyData data) => PayrollRegions.For(data) == PayrollRegion.Singapore ? [DueDateKind.Payroll] : [];

    /// <summary>The employee an IR21 or directive row is for, or null for any other row.</summary>
    public static string? EmployeeIdOf(string rowId) =>
        rowId.StartsWith(Ir21Prefix, StringComparison.Ordinal) ? rowId[Ir21Prefix.Length..]
        : rowId.StartsWith(DirectivePrefix, StringComparison.Ordinal) ? rowId[DirectivePrefix.Length..]
        : null;

    public IEnumerable<DueDateItem> DueDates(DueDateQuery query)
    {
        if ((query.Kind is { } kind && kind != DueDateKind.Payroll) || PayrollRegions.For(query.Data) != PayrollRegion.Singapore)
        {
            return [];
        }

        SgPayrollRateService service = rates ?? SgPayrollRateService.Shared;
        return [.. Payments(query, service), .. Leavings(query, service), .. Ir8as(query, service)];
    }

    private static IEnumerable<DueDateItem> Payments(DueDateQuery query, SgPayrollRateService service)
    {
        CompanyData data = query.Data;
        foreach (int year in PaidYears(data).Where(y => y <= query.Until.Year))
        {
            foreach (SgDue due in SgRemittances.Dues(data, year, service))
            {
                if (due.DueOn > query.Until)
                {
                    continue;
                }

                string id = $"payroll-sg:{due.AgencyId}:{due.WageMonth:yyyy-MM}";
                yield return new DueDateItem
                {
                    // A part paid apart from the rest of the month, as a second run's, keeps a row of its own.
                    Id = due.Paid is { ExpenseId.Length: > 0 } paid ? $"{id}:{paid.ExpenseId}" : id,
                    Date = due.DueOn,
                    Kind = DueDateKind.Payroll,
                    What = What(due),
                    For = Tr("{0} pay", DueText.Month(due.WageMonth)),
                    Amount = due.Amount,
                    Task = DueDateTask.Pay,
                    IsReady = due.WageMonth.AddMonths(1) <= query.Today.Date,
                    DoneOn = due.Paid?.PaidOn,
                    Opens = Opens,
                };
            }
        }
    }

    private static IEnumerable<DueDateItem> Leavings(DueDateQuery query, SgPayrollRateService service)
    {
        foreach (Employee employee in query.Data.Employees)
        {
            if (employee.Sg is not { Leaving: { } leaving } sg || !NeedsIr21(sg))
            {
                continue;
            }

            DateTime ir21Due = SgDueDays.Ir21Due(leaving.LastDay);
            if (ir21Due <= query.Until)
            {
                yield return new DueDateItem
                {
                    Id = Ir21Prefix + employee.Id,
                    Date = ir21Due,
                    Kind = DueDateKind.Payroll,
                    What = Tr("Form IR21 (IRAS): tax clearance"),
                    For = DueText.Name(employee.Name),
                    Task = DueDateTask.File,
                    IsReady = leaving.NoticeGivenOn is not { } notice || notice.Date <= query.Today.Date,
                    DoneOn = leaving.Ir21?.FiledOn,
                    Opens = LeavingOpens,
                };
            }

            if (leaving.Ir21 is { DirectiveOn: { } directiveOn } ir21)
            {
                int days = service.GetForDate(directiveOn)?.Ir21 is { DirectivePayDays: > 0 } rules ? rules.DirectivePayDays : DefaultDirectivePayDays;
                DateTime payBy = SgDueDays.DirectivePayBy(new() { DirectivePayDays = days }, directiveOn);
                if (payBy <= query.Until)
                {
                    yield return new DueDateItem
                    {
                        Id = DirectivePrefix + employee.Id,
                        Date = payBy,
                        Kind = DueDateKind.Payroll,
                        What = Tr("IR21 directive (IRAS): pay the tax"),
                        For = DueText.Name(employee.Name),
                        Amount = ir21.TaxToPay,
                        Task = DueDateTask.Pay,
                        IsReady = true,
                        DoneOn = ir21.TaxPaidOn,
                        Opens = LeavingOpens,
                    };
                }
            }
        }
    }

    private static IEnumerable<DueDateItem> Ir8as(DueDateQuery query, SgPayrollRateService service)
    {
        CompanyData data = query.Data;
        HashSet<int> paid = [.. PaidYears(data), .. data.Employees.SelectMany(e => e.Sg?.EarlierMonths ?? []).Select(m => m.Month.Year)];
        for (int year = query.Today.Year - 1; year < query.Until.Year; year++)
        {
            if (!paid.Contains(year))
            {
                continue;
            }

            (int month, int day) = service.GetForDate(new DateTime(year, 12, 1))?.Ir8a is { DueMonth: > 0, DueDay: > 0 } rules ? (rules.DueMonth, rules.DueDay) : DefaultIr8aDue;
            DateTime due = SgDueDays.Ir8aDue(new() { DueMonth = month, DueDay = day }, year);
            if (due > query.Until)
            {
                continue;
            }

            string key = year.ToString(CultureInfo.InvariantCulture);
            PayrollFiledReturn? filed = data.SgPayrollFilings?.Returns.FirstOrDefault(r => r.Kind == SgFilingKinds.Ir8a && r.Key == key);
            yield return new DueDateItem
            {
                Id = "payroll-sg:ir8a:" + key,
                Date = due,
                Kind = DueDateKind.Payroll,
                What = Tr("IR8A (IRAS): employment income"),
                For = DueText.Name(key),
                Task = DueDateTask.File,
                IsReady = year < query.Today.Year && SgIr8a.Problems(data, year).Count == 0,
                DoneOn = filed?.FiledOn,
                Opens = FilingsOpens,
            };
        }
    }

    /// <summary>The years of the wage months that recorded runs paid Singapore pay in.</summary>
    private static SortedSet<int> PaidYears(CompanyData data) =>
        [.. data.PayRuns.Where(r => r.Status != PayRunStatus.Draft).SelectMany(r => r.Lines.Where(l => l.Sg != null).Select(l => SgRemittances.WageMonthOf(r, l).Year))];

    // Anyone but a citizen needs tax clearance on leaving, unless a reason not to was ticked.
    private static bool NeedsIr21(SgEmployee sg) => sg.Citizenship != SgCitizenship.Citizen && (sg.Leaving?.Ir21?.Exemptions.Count ?? 0) == 0;

    private static DueText What(SgDue due) => due.AgencyId switch
    {
        SgAgencies.Cpf => Tr("CPF, funds and SDL (CPF Board)"),
        SgAgencies.Muis => Tr("MBMF paid directly (MUIS)"),
        SgAgencies.Sinda => Tr("SINDA paid directly"),
        SgAgencies.Swda => Tr("SDL paid by PayNow (Skills and Workforce Development Agency)"),
        _ => DueText.Name(due.AgencyName),
    };

    private static DueText Tr(string english, params object[] args) => new(english, args);
}
