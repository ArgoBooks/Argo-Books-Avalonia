using ArgoBooks.Core.Models.Common;

namespace ArgoBooks.Tests.Services.Invariants;

/// <summary>A line holds its tax rate as a fraction, so 13% is 0.13; a whole transaction holds it as a percentage, which a line must never copy.</summary>
internal static class LineRateChecks
{
    public static List<string> Run(RandomCompany company)
    {
        var data = company.Data;
        var lines = data.Revenues.SelectMany(r => r.LineItems.Select(l => (Owner: r.Id, Line: l)))
            .Concat(data.Expenses.SelectMany(e => e.LineItems.Select(l => (Owner: e.Id, Line: l))))
            .Concat(data.Invoices.SelectMany(i => i.LineItems.Select(l => (Owner: i.Id, Line: l))))
            .Concat(data.Quotes.SelectMany(q => q.LineItems.Select(l => (Owner: q.Id, Line: l))))
            .Concat(data.RecurringTransactions.SelectMany(r =>
                ((IEnumerable<LineItem>?)r.ExpenseTemplate?.LineItems ?? r.RevenueTemplate?.LineItems ?? []).Select(l => (Owner: r.Id, Line: l))));

        return lines
            .Where(x => x.Line.TaxRate is < 0m or >= 1m)
            .Select(x => $"{x.Owner}: line \"{x.Line.Description}\" has a tax rate of {x.Line.TaxRate}, which reads as {x.Line.TaxRate * 100}%")
            .ToList();
    }
}
