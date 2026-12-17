using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Mileage;
using ArgoBooks.ViewModels;

namespace ArgoBooks.Tests.Services.Invariants;

/// <summary>
/// Deleting a record the way the app does and undoing it brings back exactly what was there, and redoing the delete
/// and undoing it again does too. The reports are compared as well as the records, since a number the reports read
/// can be left stale by a restore that put the record itself back.
/// </summary>
internal static class DeleteUndoChecks
{
    public static async Task<List<string>> Run(RandomCompany company)
    {
        var failures = new List<string>();
        var data = company.Data;
        var random = new Random(company.Seed * 31 + 7);

        T? Pick<T>(IEnumerable<T> items) where T : class
        {
            var list = items.ToList();
            return list.Count == 0 ? null : list[random.Next(list.Count)];
        }

        // Wage expenses belong to their pay run and pay backs to their trips; the pay back is tried on its own below.
        var tripExpenseIds = data.Trips.Select(t => t.PaidByExpenseId).Where(id => !string.IsNullOrEmpty(id)).ToHashSet();
        var wageExpenseIds = data.PayRuns.SelectMany(r => r.Lines).Select(l => l.ExpenseId).Where(id => !string.IsNullOrEmpty(id)).ToHashSet();

        var expense = Pick(data.Expenses.Where(e => !tripExpenseIds.Contains(e.Id) && !wageExpenseIds.Contains(e.Id)));
        var sale = Pick(data.Revenues.Where(r => string.IsNullOrEmpty(r.InvoiceId) && data.Returns.All(x => x.OriginalTransactionId != r.Id)));
        var saleWithReturn = Pick(data.Revenues.Where(r => string.IsNullOrEmpty(r.InvoiceId) && data.Returns.Any(x => x.OriginalTransactionId == r.Id)));
        var invoice = Pick(data.Invoices.Where(i => data.Payments.All(p => p.InvoiceId != i.Id)));
        var trip = Pick(data.Trips.Where(t => !MileagePayback.IsPaid(data, t)));
        var payBack = Pick(data.Expenses.Where(e => tripExpenseIds.Contains(e.Id)));

        if (expense != null)
            await Try("expense", expense.Id, () => { new ExpenseModalsViewModel().DeleteExpense(expense.Id); return Task.CompletedTask; }, () => data.Expenses.Any(e => e.Id == expense.Id));
        if (sale != null)
            await Try("sale", sale.Id, () => { new RevenueModalsViewModel().DeleteRevenue(sale.Id); return Task.CompletedTask; }, () => data.Revenues.Any(r => r.Id == sale.Id));
        if (saleWithReturn != null)
            await Try("sale with a return", saleWithReturn.Id, () => { new RevenueModalsViewModel().DeleteRevenue(saleWithReturn.Id); return Task.CompletedTask; }, () => data.Revenues.Any(r => r.Id == saleWithReturn.Id));
        if (invoice != null)
            await Try("invoice", invoice.Id, () => { new InvoiceModalsViewModel().DeleteInvoice(invoice); return Task.CompletedTask; }, () => data.Invoices.Any(i => i.Id == invoice.Id));
        if (trip != null)
            await Try("trip", trip.Id, () => TripDeleter.Delete(new MileageModalsViewModel(), trip), () => data.Trips.Any(t => t.Id == trip.Id));
        if (payBack != null)
            await Try("mileage pay back", payBack.Id, () => { new ExpenseModalsViewModel().DeleteExpense(payBack.Id); return Task.CompletedTask; }, () => data.Expenses.Any(e => e.Id == payBack.Id));

        return failures;

        async Task Try(string kind, string id, Func<Task> delete, Func<bool> exists)
        {
            var label = $"{kind} {id}";
            var undo = CompanyScope.Undo;
            undo.Clear();

            var before = BooksSnapshot.Of(data);
            var reportsBefore = ReportChecks.Digest(company);

            await delete();
            if (exists())
            {
                failures.Add($"{label}: the delete did not remove it, so there is nothing to undo");
                undo.Clear();
                return;
            }
            var deleted = BooksSnapshot.Of(data);

            if (!undo.Undo())
            {
                failures.Add($"{label}: the delete recorded nothing to undo");
                return;
            }
            Compare($"{label}: after delete then undo", before, reportsBefore);

            if (!undo.Redo())
            {
                failures.Add($"{label}: the undone delete could not be redone");
                return;
            }
            foreach (var difference in BooksSnapshot.Differences(deleted, BooksSnapshot.Of(data)))
                failures.Add($"{label}: after delete, undo and redo, {difference}");

            undo.Undo();
            Compare($"{label}: after delete, undo, redo and undo", before, reportsBefore);
            undo.Clear();
        }

        void Compare(string when, SortedDictionary<string, string> before, List<string> reportsBefore)
        {
            foreach (var difference in BooksSnapshot.Differences(before, BooksSnapshot.Of(data)))
                failures.Add($"{when}, {difference}");

            var reportsAfter = ReportChecks.Digest(company);
            var changed = reportsBefore.Except(reportsAfter).Concat(reportsAfter.Except(reportsBefore)).Take(4).ToList();
            if (changed.Count > 0)
                failures.Add($"{when}, the reports read differently: {string.Join("; ", changed)}");
        }
    }
}
