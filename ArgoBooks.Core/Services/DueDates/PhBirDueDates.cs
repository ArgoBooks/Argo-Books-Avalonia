using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Philippines;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.Philippines;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.DueDates;

/// <summary>A Philippine business's BIR dates: each quarter's VAT return, and for a CAS user each year's books through ORUS, each quarter's Summary List of Sales and Purchases, and any system change notice.</summary>
public sealed class PhBirDueDates(SalesTaxRulesService? rules = null) : IDueDateProvider
{
    public const string Opens = "bir-cas";

    public const string AgencyId = "ph-bir";

    public string Id => "bir-ph";

    public IEnumerable<DueDateKind> KindsFor(CompanyData data) => Registered(data) != null || VatRegistration(data) != null ? [DueDateKind.Gst] : [];

    private static TaxRegistration? VatRegistration(CompanyData data) =>
        SalesTaxRegistrations.Of(data).FirstOrDefault(r => r.AgencyId == AgencyId && r.IsHome);

    private static CompanyPhilippines? Registered(CompanyData data) =>
        BirPack.IsOn(data) && data.Settings.Company.Philippines is { Cas.AcNumber.Length: > 0 } ph ? ph : null;

    /// <summary>The last day to register a year's computerized books through ORUS: 30 days after the year ends.</summary>
    public static DateTime BooksDue(int year) => new DateTime(year, 12, 31).AddDays(30);

    /// <summary>The last day for a quarter's Summary List of Sales and Purchases: the 25th of the month after it.</summary>
    public static DateTime SummaryListDue(DateTime quarterStart) => new DateTime(quarterStart.Year, quarterStart.Month, 25).AddMonths(3);

    public IEnumerable<DueDateItem> DueDates(DueDateQuery query)
    {
        if (query.Kind is { } kind && kind != DueDateKind.Gst)
            yield break;

        if (VatRegistration(query.Data) is { } reg)
        {
            SalesTaxRulesService service = rules ?? SalesTaxRulesService.Shared;
            foreach (SalesTaxPeriods.Row row in SalesTaxPeriods.Rows(query.Data, reg, query.Today, service))
            {
                if (row.Period.DueDate is not { } vatDue || vatDue > query.Until || row.Period.Start > query.Today)
                    continue;
                yield return new DueDateItem
                {
                    Id = $"bir-ph:2550q:{row.Period.Start:yyyy-MM}",
                    Date = vatDue,
                    Kind = DueDateKind.Gst,
                    What = new DueText("VAT return 2550Q (BIR): file and pay"),
                    For = DueText.Quarter(row.Period.Start),
                    Amount = row.Filing?.Owed ?? SalesTaxPeriods.OwedFor(query.Data, reg, row.Period, service),
                    Task = DueDateTask.File,
                    IsReady = row.Period.End < query.Today.Date,
                    DoneOn = row.Filing?.PaidDate.Date,
                };
            }
        }

        if (Registered(query.Data) is not { } ph)
            yield break;

        for (int year = query.Today.Year - 1; year <= query.Today.Year; year++)
        {
            DateTime due = BooksDue(year);
            if (due > query.Until || new DateTime(year, 1, 1) > query.Today)
                continue;
            yield return new DueDateItem
            {
                Id = $"bir-ph:books:{year}",
                Date = due,
                Kind = DueDateKind.Gst,
                What = new DueText("Books of accounts (BIR): register through ORUS"),
                For = DueText.Name(year.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                Task = DueDateTask.File,
                IsReady = new DateTime(year, 12, 31) < query.Today.Date,
                DoneOn = ph.RegisteredBooks.FirstOrDefault(b => b.Year == year)?.RegisteredOn.Date,
                Opens = Opens,
            };
        }

        DateTime quarter = new DateTime(query.Today.Year, ((query.Today.Month - 1) / 3 * 3) + 1, 1).AddMonths(-3);
        for (int i = 0; i < 2; i++, quarter = quarter.AddMonths(3))
        {
            DateTime due = SummaryListDue(quarter);
            if (due > query.Until || quarter > query.Today)
                continue;
            yield return new DueDateItem
            {
                Id = $"bir-ph:slsp:{quarter:yyyy-MM}",
                Date = due,
                Kind = DueDateKind.Gst,
                What = new DueText("Summary List of Sales and Purchases (BIR)"),
                For = DueText.Quarter(quarter),
                Task = DueDateTask.File,
                IsReady = quarter.AddMonths(3) <= query.Today.Date,
                Opens = Opens,
            };
        }

        foreach (BirSystemChange change in ph.Cas!.ChangeNotices.Where(c => c.DueBy is { } by && by <= query.Until))
        {
            yield return new DueDateItem
            {
                Id = $"bir-ph:notice:{change.DueBy:yyyy-MM-dd}",
                Date = change.DueBy!.Value,
                Kind = DueDateKind.Gst,
                What = new DueText("Notice of system change (BIR): send to your RDO"),
                For = new DueText("Withholding tax line"),
                Task = DueDateTask.File,
                IsReady = true,
                DoneOn = change.NotifiedOn?.Date,
                Opens = Opens,
            };
        }
    }
}
