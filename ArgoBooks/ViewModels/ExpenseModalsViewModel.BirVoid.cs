using ArgoBooks.Core.Models.Philippines;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Philippines;
using ArgoBooks.Localization;

namespace ArgoBooks.ViewModels;

public partial class ExpenseModalsViewModel
{
    /// <summary>Opens the void window for an expense of a company whose books are registered with the BIR, and returns true when it took over the edit or delete.</summary>
    private static bool OpenBirVoidInstead(string expenseId, bool enterAgain)
    {
        var data = App.CompanyManager?.CompanyData;
        var purchase = data?.Expenses.FirstOrDefault(e => e.Id == expenseId);
        if (purchase == null || !BirVoids.Locks(data, purchase) || App.SalesTaxModalsViewModel is not { } salesTax)
            return false;
        salesTax.BirVoid.Open(purchase, enterAgain);
        return true;
    }

    /// <summary>
    /// Voids a posted expense: it leaves the list, the totals, the books and the VAT return, and is kept whole with the reason, who voided it and when.
    /// With <paramref name="enterAgain"/> the add form opens filled from it, on its date, to enter it correctly.
    /// </summary>
    internal async Task VoidExpenseAsync(Expense purchase, string reason, string by, bool enterAgain)
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null || !data.Expenses.Contains(purchase))
            return;
        await WaitForReceiptsAsync();

        // The copy is read from the expense, so the form opens before the expense leaves the list.
        if (enterAgain)
            OpenDuplicateModal(new ExpenseDisplayItem { Id = purchase.Id });

        var ph = data.Settings.Company.Philippines ??= new CompanyPhilippines();
        var entry = BirVoids.For(data, purchase, reason, by, DateTime.UtcNow);
        App.EventLogService?.SetPendingNote(entry.Reason);
        DeleteTransactionWithUndo(data, data.Expenses, purchase, isExpense: true, $"Void expense '{entry.Number}'",
            () =>
            {
                if (!ph.Voids.Contains(entry))
                    ph.Voids.Add(entry);
            },
            () => ph.Voids.Remove(entry));

        if (enterAgain && IsAddEditModalOpen)
        {
            ModalTitle = "Enter {0} again".TranslateFormat(entry.Number);
            ModalDate = new DateTimeOffset(purchase.Date);
            CaptureOriginalValues();
        }
    }
}
