using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.DueDates;

/// <summary>
/// The GST returns and payments of an Indian business with a GST registration, dated by the due rules in India's sales tax rules file:
/// GSTR-3B (or CMP-08 under the composition scheme) for each period, and PMT-06 for the first two months of a quarterly filer's quarter.
/// </summary>
public sealed class GstDueDates(SalesTaxRulesService? rules = null) : IDueDateProvider
{
    public const string AgencyId = "in-gst";

    public string Id => "gst";

    public IEnumerable<DueDateItem> DueDates(DueDateQuery query)
    {
        var data = query.Data;
        foreach (var reg in SalesTaxRegistrations.Of(data).Where(r => r.AgencyId == AgencyId && !r.IsOss))
        {
            // The same periods the Sales Tax page lists: from the first sale or purchase up to the one running today.
            foreach (var row in SalesTaxPeriods.Rows(data, reg, query.Today, rules))
            {
                if (row.Period.DueDate is { } due && (due >= query.Today || row.Filing == null))
                    yield return Return(data, reg, row, due, query.Today);

                foreach (var payment in row.Period.Payments)
                {
                    // Argo Books keeps no record of a PMT-06 payment, so one whose day has passed can't be known to be late.
                    if (payment.Due >= query.Today)
                        yield return PaymentAhead(reg, payment, query.Today);
                }
            }
        }
    }

    private DueDateItem Return(CompanyData data, TaxRegistration reg, SalesTaxPeriods.Row row, DateTime due, DateTime today)
    {
        var period = row.Period;
        var composition = reg.FilingMethodId == "composition";
        var ended = period.End < today;
        decimal? amount = row.Filing != null
            ? row.Filing.Amount
            : ended && !row.Pending ? SalesTaxReturns.For(data, reg, period, rules: rules).Owed : null;

        return new DueDateItem
        {
            Id = $"gst:{(composition ? "cmp08" : "gstr3b")}:{reg.Id}:{period.Start:yyyy-MM}",
            Date = due,
            Kind = DueDateKind.Gst,
            What = composition ? Tr("CMP-08: quarterly GST payment") : Tr("GSTR-3B and GST payment"),
            For = period.Start.Month == period.End.Month ? DueText.Month(period.Start) : DueText.Quarter(period.Start),
            Amount = amount > 0 ? amount : null,
            Task = DueDateTask.File,
            IsReady = ended && !row.Pending,
            DoneOn = row.Filing?.PaidDate.Date,
        };
    }

    private static DueDateItem PaymentAhead(TaxRegistration reg, MonthlyPayment payment, DateTime today) => new()
    {
        Id = $"gst:pmt06:{reg.Id}:{payment.Month:yyyy-MM}",
        Date = payment.Due,
        Kind = DueDateKind.Gst,
        What = Tr("PMT-06: monthly GST payment"),
        For = DueText.Month(payment.Month),
        Task = DueDateTask.Pay,
        IsReady = payment.Month.AddMonths(1) <= today,
    };

    private static DueText Tr(string english) => new(english);
}
