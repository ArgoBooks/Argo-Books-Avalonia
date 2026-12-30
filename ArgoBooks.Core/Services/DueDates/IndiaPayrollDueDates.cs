using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India.Rates;

namespace ArgoBooks.Core.Services.DueDates;

/// <summary>
/// What the pay runs owe each payroll body and by when: PF and ESI on the 15th, salary TDS on the 7th beside supplier TDS, and each state's levies;
/// then the returns: each quarter's Form 138 and the states' Professional Tax and welfare fund returns.
/// </summary>
public sealed class IndiaPayrollDueDates(IndiaPayrollRateService? rates = null) : IDueDateProvider
{
    /// <summary>The Record what you paid window, which the app registers an opener for.</summary>
    public const string Opens = "india-payroll-payments";

    /// <summary>The Payroll filings window, which the app registers an opener for.</summary>
    public const string FilingsOpens = "india-payroll-filings";

    /// <summary>The start of the ids of Form 138 rows, which open the filings window on its Quarterly TDS tab.</summary>
    public const string Form138Prefix = "payroll:form138:";

    public string Id => "payroll";

    public IEnumerable<DueDateItem> DueDates(DueDateQuery query)
    {
        CompanyData data = query.Data;
        if (!IndiaCompany.Is(data) || !data.PayRuns.Any(r => r.Lines.Any(l => l.India != null)))
        {
            yield break;
        }

        IndiaPayrollRateService service = rates ?? IndiaPayrollRateService.Shared;
        foreach (IndiaAgencyOwed owed in IndiaRemittances.ForRuns(data, service.GetForDate))
        {
            if (owed.Due is not { } due || due > query.Until)
            {
                continue;
            }

            string id = $"payroll:{owed.AgencyId}:{owed.PeriodEnd:yyyy-MM}";
            bool tds = owed.AgencyId == IndiaStatutoryCodes.IncomeTax;
            yield return new DueDateItem
            {
                // A part paid apart from the rest of the period, as a final settlement's, keeps a row of its own.
                Id = owed.PaidBy is { } paid ? $"{id}:{paid.Id}" : id,
                Date = due,
                Kind = DueDateKind.Payroll,
                What = What(owed),
                For = owed.KindOrder <= 1 ? Tr("{0} pay", DueText.Month(owed.PeriodStart)) : Period(owed.PeriodStart, owed.PeriodEnd),
                Amount = owed.Amount + IndiaRemittances.ProfessionalTaxStillToTake(data, owed, service.GetForDate),
                Task = DueDateTask.Pay,
                IsReady = owed.PeriodEnd.Date < query.Today,
                DoneOn = owed.PaidBy?.Date,
                Opens = Opens,
                SharedRow = tds ? SupplierTdsDueDates.Deposit(owed.PeriodStart) : null,
            };
        }

        int first = IndiaTaxYear.Start(query.Today).Year - 1;
        int last = IndiaTaxYear.Start(query.Until).Year;
        for (int year = first; year <= last; year++)
        {
            foreach (IndiaSalaryTdsQuarter quarter in IndiaSalaryTdsReturns.Quarters(data, year, query.Today))
            {
                if (quarter.Due > query.Until || (quarter.TdsTaken <= 0m && quarter.Filed == null))
                {
                    continue;
                }

                yield return new DueDateItem
                {
                    Id = Form138Prefix + IndiaSalaryTdsReturns.Key(year, quarter.Quarter),
                    Date = quarter.Due,
                    Kind = DueDateKind.Payroll,
                    What = Tr("Form 138 (was 24Q): TDS on salaries"),
                    For = DueText.Quarter(quarter.Start),
                    Task = DueDateTask.File,
                    IsReady = quarter.State == IndiaSalaryTdsReturnState.Ready,
                    DoneOn = quarter.Filed?.FiledOn,
                    Opens = FilingsOpens,
                };
            }

            if (service.GetForDate(new DateTime(year, 4, 1)) is not { } table)
            {
                continue;
            }

            foreach (IndiaStateReturn ret in IndiaStateReturns.For(data, table, year, query.Today))
            {
                DueText state = new(RegionCodes.NameOf("India", ret.State));
                foreach (IndiaStateReturnPeriod period in ret.Periods)
                {
                    // A period nobody's pay took the levy in has nothing to report, so only one with amounts or a filed mark is listed.
                    if (period.Due > query.Until || (period.Total == 0m && period.Filed == null))
                    {
                        continue;
                    }

                    yield return new DueDateItem
                    {
                        Id = "payroll:return:" + period.Key,
                        Date = period.Due,
                        Kind = DueDateKind.Payroll,
                        What = ret.Kind == IndiaPayrollReturnKind.ProfessionalTax
                            ? Tr("Professional Tax return, {0} ({1})", state, ret.Form)
                            : Tr("Labour Welfare Fund return, {0} ({1})", state, ret.Form),
                        For = Period(period.Start, period.End),
                        Task = DueDateTask.File,
                        IsReady = period.HasEnded(query.Today),
                        DoneOn = period.Filed?.FiledOn,
                        Opens = FilingsOpens,
                    };
                }
            }
        }
    }

    /// <summary>A period as the list shows it: a month, its months such as July–December, or the tax year for twelve months.</summary>
    public static DueText Period(DateTime start, DateTime end)
    {
        int months = (end.Year - start.Year) * 12 + end.Month - start.Month + 1;
        return months switch
        {
            1 => DueText.Month(start),
            12 => DueText.FinancialYear(end),
            _ => new DueText("{0}–{1}", DueText.Month(start), DueText.Month(end)),
        };
    }

    private static DueText What(IndiaAgencyOwed owed)
    {
        DueText state = new(RegionCodes.NameOf("India", owed.State ?? string.Empty));
        return owed.KindOrder switch
        {
            0 => Tr("PF (EPFO): upload ECR and pay"),
            1 => Tr("ESI (ESIC): upload contributions and pay"),
            2 => Tr("TDS deposit: salaries"),
            // A state's second welfare fund or a city corporation is paid apart, so its own name tells the rows apart.
            _ when owed.AgencyId.Contains('/') => DueText.Name(owed.AgencyName),
            3 => Tr("Labour Welfare Fund, {0}", state),
            _ => Tr("Professional Tax, {0}", state),
        };
    }

    private static DueText Tr(string english, params object[] args) => new(english, args);
}
