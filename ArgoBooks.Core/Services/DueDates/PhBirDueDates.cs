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

    public IEnumerable<DueDateKind> KindsFor(CompanyData data) =>
        Registered(data) != null || VatRegistration(data) != null || BirWithholding.IsWithholdingAgent(data) ? [DueDateKind.Gst] : [];

    private static TaxRegistration? VatRegistration(CompanyData data) =>
        !SgPhRelease.Ready ? null : SalesTaxRegistrations.Of(data).FirstOrDefault(r => r.AgencyId == AgencyId && r.IsHome);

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

        foreach (DueDateItem item in WithholdingDueDates(query))
            yield return item;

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

    // RR 11-2018 Sec. 2.58(A) and (B) and the 0619-E guidelines: https://bir-cdn.bir.gov.ph/local/pdf/RR%20No.%2011-2018.pdf
    /// <summary>The last day to file and pay BIR Form 0619-E for the tax withheld in the first or second month of a quarter: the 10th of the month after.</summary>
    public static DateTime MonthlyRemittanceDue(DateTime month) => new DateTime(month.Year, month.Month, 10).AddMonths(1);

    /// <summary>The last day to give each payee its BIR Form 2307 for a quarter: the 20th day after the quarter closes.</summary>
    public static DateTime CertificatesDue(DateTime quarterStart) => quarterStart.AddMonths(3).AddDays(19);

    /// <summary>The last day to file and pay BIR Form 1601-EQ with its Quarterly Alphalist of Payees: the last day of the month after the quarter.</summary>
    public static DateTime WithholdingReturnDue(DateTime quarterStart) => quarterStart.AddMonths(4).AddDays(-1);

    /// <summary>A withholding agent's dates for the tax it keeps back from suppliers, for last quarter and this one.</summary>
    private static IEnumerable<DueDateItem> WithholdingDueDates(DueDateQuery query)
    {
        if (!BirWithholding.IsWithholdingAgent(query.Data))
            yield break;

        DateTime quarter = BirWithholding.QuarterOf(query.Today).AddMonths(-3);
        for (int i = 0; i < 2; i++, quarter = quarter.AddMonths(3))
        {
            if (quarter > query.Today)
                continue;
            var withheld = new BirWithholdingQuarter(query.Data, quarter);
            for (int m = 0; m < 2; m++)
            {
                DateTime month = withheld.Month(m);
                DateTime due = MonthlyRemittanceDue(month);
                if (month > query.Today || due > query.Until)
                    continue;
                yield return new DueDateItem
                {
                    Id = RemittanceKey(month),
                    Date = due,
                    Kind = DueDateKind.Gst,
                    What = new DueText("Withholding tax remittance 0619-E (BIR): file and pay"),
                    For = DueText.Month(month),
                    Amount = withheld.TaxIn(m),
                    Task = DueDateTask.Pay,
                    IsReady = month.AddMonths(1) <= query.Today.Date,
                    DoneOn = FiledOn(query.Data, RemittanceKey(month)),
                    Opens = Opens,
                };
            }

            if (withheld.Payees.Count > 0 && CertificatesDue(quarter) <= query.Until)
            {
                yield return new DueDateItem
                {
                    Id = CertificatesKey(quarter),
                    Date = CertificatesDue(quarter),
                    Kind = DueDateKind.Gst,
                    What = new DueText("Certificates 2307 (BIR): give one to each payee"),
                    For = DueText.Quarter(quarter),
                    Task = DueDateTask.File,
                    IsReady = quarter.AddMonths(3) <= query.Today.Date,
                    DoneOn = FiledOn(query.Data, CertificatesKey(quarter)),
                    Opens = Opens,
                };
            }

            if (WithholdingReturnDue(quarter) <= query.Until)
            {
                yield return new DueDateItem
                {
                    Id = WithholdingReturnKey(quarter),
                    Date = WithholdingReturnDue(quarter),
                    Kind = DueDateKind.Gst,
                    What = new DueText("Withholding tax return 1601-EQ and alphalist of payees (BIR): file and pay"),
                    For = DueText.Quarter(quarter),
                    Amount = withheld.TaxIn(2),
                    Task = DueDateTask.File,
                    IsReady = quarter.AddMonths(3) <= query.Today.Date,
                    DoneOn = FiledOn(query.Data, WithholdingReturnKey(quarter)),
                    Opens = Opens,
                };
            }
        }
    }

    public static string RemittanceKey(DateTime month) => $"bir-ph:ewt-0619e:{month:yyyy-MM}";

    public static string CertificatesKey(DateTime quarter) => $"bir-ph:ewt-2307:{quarter:yyyy-MM}";

    public static string WithholdingReturnKey(DateTime quarter) => $"bir-ph:ewt-1601eq:{quarter:yyyy-MM}";

    /// <summary>The day the owner recorded the form as filed, or null while it is still to do.</summary>
    public static DateTime? FiledOn(CompanyData? data, string key) =>
        data?.Settings.Company.Philippines?.FiledWithholding.FirstOrDefault(f => f.Key == key)?.FiledOn.Date;
}
