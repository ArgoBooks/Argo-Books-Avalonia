using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.DueDates;

/// <summary>A Singapore GST-registered business's GST F5 dates: each period's return and payment, due a month after the period ends.</summary>
public sealed class SgGstDueDates(SalesTaxRulesService? rules = null) : IDueDateProvider
{
    public const string AgencyId = "sg-iras";

    public string Id => "gst-sg";

    public IEnumerable<DueDateKind> KindsFor(CompanyData data) => RegistrationOf(data) != null ? [DueDateKind.Gst] : [];

    public static TaxRegistration? RegistrationOf(CompanyData data) =>
        SgPhRelease.Ready ? SalesTaxRegistrations.Of(data).FirstOrDefault(r => r.AgencyId == AgencyId && r.IsHome) : null;

    /// <summary>The day GIRO takes a period's GST: the 15th of the month after the return is due.</summary>
    public static DateTime GiroDeductionOn(DateTime dueDate) => new DateTime(dueDate.Year, dueDate.Month, 15).AddMonths(1);

    public IEnumerable<DueDateItem> DueDates(DueDateQuery query)
    {
        if ((query.Kind is { } kind && kind != DueDateKind.Gst) || RegistrationOf(query.Data) is not { } reg)
            yield break;

        SalesTaxRulesService service = rules ?? SalesTaxRulesService.Shared;
        SingaporeReturnPlan plan = SingaporeReturns.Plan(query.Data, reg, service);
        foreach (SalesTaxPeriods.Row row in SalesTaxPeriods.Rows(query.Data, reg, query.Today, service))
        {
            if (row.Period.DueDate is not { } due || due > query.Until || row.Period.Start > query.Today)
                continue;

            yield return new DueDateItem
            {
                Id = $"gst-sg:f5:{row.Period.Start:yyyy-MM}",
                Date = due,
                Kind = DueDateKind.Gst,
                What = new DueText("GST F5 (IRAS): file and pay"),
                For = row.Frequency == SalesTaxFrequency.Quarterly ? DueText.Quarter(row.Period.Start) : DueText.Month(row.Period.Start),
                Amount = row.Filing?.Amount ?? SingaporeReturns.Form(query.Data, reg, row.Period, service, plan).Result,
                Task = DueDateTask.File,
                IsReady = row.Period.End < query.Today.Date,
                DoneOn = row.Filing?.PaidDate.Date,
            };
        }
    }
}
