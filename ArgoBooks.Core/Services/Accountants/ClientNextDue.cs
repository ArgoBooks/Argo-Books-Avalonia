using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.Accountants;

/// <summary>A client's next return to file or payment to make, as the client list shows it.</summary>
/// <param name="For">The period or body it is for, such as December or Q4 2026.</param>
public sealed record ClientDue(DateTime Date, DueText What, DueText For);

/// <summary>The earliest unfiled return or unpaid payroll payment, from the Due dates list, sales tax returns, and CRA and IRS remittances.</summary>
public static class ClientNextDue
{
    /// <summary>How far ahead the list looks for a date still to do.</summary>
    public const int LookAheadDays = 400;

    public static ClientDue? For(CompanyData data, DateTime today, DueDatesService? service = null, SalesTaxRulesService? rules = null)
    {
        today = today.Date;
        var candidates = new List<ClientDue>();

        if (FromDueDates(data, today, service ?? DueDatesService.Shared) is { } listed)
            candidates.Add(listed);
        if (SalesTaxReturn(data, today, rules) is { } salesTax)
            candidates.Add(salesTax);
        if (CanadianRemittance(data, today) is { } remittance)
            candidates.Add(remittance);
        if (UsDeposit(data, today) is { } deposit)
            candidates.Add(deposit);

        return candidates.OrderBy(c => c.Date).FirstOrDefault();
    }

    private static ClientDue? FromDueDates(CompanyData data, DateTime today, DueDatesService service) =>
        service.Between(data, today, today.AddDays(LookAheadDays))
            .Where(r => r.Status != DueDateStatus.Done)
            .Select(r => new ClientDue(r.Date, r.What, r.For))
            .FirstOrDefault();

    /// <summary>The earliest unfiled sales tax return: an ended period that owes something, as the dashboard reminds about, or the period running now.</summary>
    internal static ClientDue? SalesTaxReturn(CompanyData data, DateTime today, SalesTaxRulesService? rules = null)
    {
        // Without registrations a frequency is chosen only by a business that collects sales tax, so one that doesn't has no returns.
        List<TaxRegistration> registrations = SalesTaxRegistrations.Of(data).Count > 0
            ? SalesTaxRegistrations.Of(data).ToList()
            : data.Settings.Company.SalesTaxFrequency is { } frequency ? [SalesTaxPeriods.CompanyWide(data, frequency, rules)] : [];

        var unfiled = registrations
            .SelectMany(reg => SalesTaxPeriods.Rows(data, reg, today, rules).Select(row => (reg, row)))
            .Where(x => x.row.Filing == null && x.row.Period.DueDate != null)
            .OrderBy(x => x.row.Period.DueDate);

        foreach (var (reg, row) in unfiled)
        {
            var ended = row.Period.End < today;
            if (ended && SalesTaxPeriods.OwedFor(data, reg, row.Period, rules) == 0)
                continue;

            return new ClientDue(row.Period.DueDate!.Value, new DueText("Sales tax return"),
                DueText.Name(SalesTaxPeriods.NameOf(row.Period, row.Frequency)));
        }
        return null;
    }

    /// <summary>The earliest remittance to CRA or Revenu Quebec still owed for pay runs already paid.</summary>
    internal static ClientDue? CanadianRemittance(CompanyData data, DateTime today)
    {
        var remitter = data.Settings.Company.RemitterType;
        // A voided run leaves a credit rather than anything to pay, so only runs that owe money count.
        var earliest = PayrollBooks.Unremitted(data, PayrollBooks.Agency.Cra, today).Where(r => r.CraRemittance > 0)
            .Concat(PayrollBooks.Unremitted(data, PayrollBooks.Agency.Quebec, today).Where(r => r.QuebecRemittance > 0))
            .Select(run => (run.PayDate, Due: PayrollService.RemittanceDueFor(run.PayDate, remitter)))
            .OrderBy(x => x.Due)
            .FirstOrDefault();

        return earliest.Due == default
            ? null
            : new ClientDue(earliest.Due, new DueText("Payroll remittance"), DueText.Month(earliest.PayDate));
    }

    /// <summary>The earliest deposit still owed to a US tax agency for pay runs already paid.</summary>
    internal static ClientDue? UsDeposit(CompanyData data, DateTime today)
    {
        if (!data.PayRuns.Any(r => r.Lines.Any(l => l.Us != null)))
            return null;

        return UsRemittances.Owed(data, today).Where(o => o.Amount > 0).MinBy(o => o.DueDate) is { } owed
            ? new ClientDue(owed.DueDate, new DueText("Payroll deposit"), DueText.Name(owed.AgencyName))
            : null;
    }
}
