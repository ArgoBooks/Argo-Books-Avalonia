using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India.Rates;

namespace ArgoBooks.Core.Services.DueDates;

/// <summary>
/// The Professional Tax the business pays each year on its own account, such as Maharashtra's PTEC, in each state it has staff in:
/// the sum its kind, turnover and headcount from payroll setup come to, by the state's date for the tax year.
/// </summary>
public sealed class IndiaBusinessProfessionalTaxDueDates(IndiaPayrollRateService? rates = null) : IDueDateProvider
{
    /// <summary>The payroll setup window, where the answers the sum comes from are kept, which the app registers an opener for.</summary>
    public const string Opens = "india-payroll-setup";

    public string Id => "payroll:pt-own";

    public IEnumerable<DueDateKind> KindsFor(CompanyData data) => IndiaCompany.Is(data) ? [DueDateKind.Payroll] : [];

    public IEnumerable<DueDateItem> DueDates(DueDateQuery query)
    {
        CompanyData data = query.Data;
        Dictionary<string, int> staff = IndiaWorkStates.Staff(data);
        if (!IndiaCompany.Is(data) || (data.Settings.Company.IndiaPayroll == null && staff.Count == 0))
        {
            yield break;
        }

        IndiaStateLevySetup levies = data.Settings.Company.IndiaPayroll?.StateLevies ?? new IndiaStateLevySetup();
        List<string> states = IndiaWorkStates.Of(data);
        IndiaPayrollRateService service = rates ?? IndiaPayrollRateService.Shared;
        foreach (DateTime year in IndiaRemittances.OwnTaxYears(data, query.Today, query.Until))
        {
            if (service.GetForDate(year) is not { } table)
            {
                continue;
            }

            foreach (string state in states.Where(s => !levies.ProfessionalTaxOff.Contains(s, StringComparer.OrdinalIgnoreCase)))
            {
                if (table.ProfessionalTaxFor(state, year) is not { Levied: true, BusinessOwnTax: { } business })
                {
                    continue;
                }

                IndiaStatutoryPayment? paid = IndiaRemittances.OwnTaxPayment(data, state, year);
                decimal amount = paid?.Amount ?? business.AmountFor(staff.GetValueOrDefault(state), levies.BusinessKind, levies.Turnover);
                DateTime due = business.DueDate(year);
                if (amount <= 0m || due > query.Until)
                {
                    continue;
                }

                yield return new DueDateItem
                {
                    Id = $"payroll:pt-own:{state}:{IndiaFinancialYear.NameOf(year)}",
                    Date = due,
                    Kind = DueDateKind.Payroll,
                    What = new DueText("Professional Tax on your business, {0} ({1})", new DueText(RegionCodes.NameOf("India", state)), business.Name),
                    For = DueText.FinancialYear(year),
                    Amount = amount,
                    Task = DueDateTask.Pay,
                    IsReady = year <= query.Today,
                    DoneOn = paid?.PaidOn,
                    Opens = IndiaPayrollDueDates.Opens,
                };
            }
        }
    }
}
