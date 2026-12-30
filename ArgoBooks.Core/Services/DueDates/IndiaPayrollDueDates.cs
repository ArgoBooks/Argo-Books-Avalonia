using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India.Rates;

namespace ArgoBooks.Core.Services.DueDates;

/// <summary>What the pay runs owe each payroll body and by when: PF and ESI on the 15th, salary TDS on the 7th beside supplier TDS, and each state's levies.</summary>
public sealed class IndiaPayrollDueDates(IndiaPayrollRateService? rates = null) : IDueDateProvider
{
    /// <summary>The Record what you paid window, which the app registers an opener for.</summary>
    public const string Opens = "india-payroll-payments";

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
