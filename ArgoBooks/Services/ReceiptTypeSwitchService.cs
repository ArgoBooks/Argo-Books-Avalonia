using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Services;
using ArgoBooks.Localization;
using ArgoBooks.ViewModels;

namespace ArgoBooks.Services;

/// <summary>
/// Drives the confirm-convert-undo flow for switching a receipt between expense and revenue.
/// Shared so the receipts page and the receipt viewer offer identical behaviour.
/// </summary>
public static class ReceiptTypeSwitchService
{
    /// <summary>Runs the switch end to end. Returns true when the books were changed.</summary>
    public static async Task<bool> SwitchAsync(string receiptId)
    {
        try
        {
            var companyData = App.CompanyManager?.CompanyData;
            var dialog = App.ConfirmationDialog;
            if (companyData == null || dialog == null) return false;

            var receipt = companyData.Receipts.FirstOrDefault(r => r.Id == receiptId);
            if (receipt == null) return false;

            var block = ReceiptTypeConverter.GetBlockReason(companyData, receipt);
            if (block != ReceiptSwitchBlock.None)
            {
                await App.ShowWarningDialogAsync("Cannot Change Type".Translate(), BlockMessage(block, receipt));
                return false;
            }

            if (FiledReason(companyData, receipt) is { } filed)
            {
                await App.ShowWarningDialogAsync("Cannot Change Type".Translate(), filed);
                return false;
            }

            var target = receipt.TransactionType == ReceiptTypeConverter.Revenue
                ? ReceiptTypeConverter.Expense
                : ReceiptTypeConverter.Revenue;

            var message = "This will replace {0} with a new {1} transaction carrying the same amounts. The old transaction number will not be reused."
                .TranslateFormat(receipt.TransactionId, target.ToLowerInvariant());

            var result = await dialog.ShowAsync(new ConfirmationDialogOptions
            {
                Title = "Change to {0}".TranslateFormat(target),
                Message = message,
                PrimaryButtonText = "Change".Translate(),
                CancelButtonText = "Cancel".Translate()
            });

            if (result != ConfirmationResult.Primary) return false;

            var history = HistoryFields.Receipt.Capture(receipt);
            var switched = ReceiptTypeConverter.Switch(companyData, receipt);

            HistoryFields.Receipt.Note(history, receipt);
            App.UndoRedoManager.RecordAction(new DelegateAction(
                $"Change receipt {receipt.Id} to {target.ToLowerInvariant()}",
                () => ReceiptTypeConverter.Revert(companyData, receipt, switched),
                () => ReceiptTypeConverter.Reapply(companyData, receipt, switched)));

            App.CompanyManager?.MarkAsChanged();
            return true;
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Receipt.SwitchType");
            return false;
        }
    }

    /// <summary>Why the receipt's sale or purchase can't be replaced, or null when it isn't in a filed period.</summary>
    public static string? FiledReason(CompanyData data, Receipt receipt)
    {
        DateTime? date = receipt.TransactionType == ReceiptTypeConverter.Revenue
            ? data.Revenues.FirstOrDefault(r => r.Id == receipt.TransactionId)?.Date
            : data.Expenses.FirstOrDefault(e => e.Id == receipt.TransactionId)?.Date;
        return date is { } day ? FiledPeriodText.Tooltip(data, day) : null;
    }

    private static string BlockMessage(ReceiptSwitchBlock block, Receipt receipt) => block switch
    {
        ReceiptSwitchBlock.NoTransaction =>
            "This receipt is not linked to a transaction, so there is nothing to move.".Translate(),
        ReceiptSwitchBlock.HasPayments =>
            "Payments have been recorded against {0}. Remove them first.".TranslateFormat(receipt.TransactionId),
        ReceiptSwitchBlock.FromInvoice =>
            "{0} came from an invoice and has to stay revenue.".TranslateFormat(receipt.TransactionId),
        ReceiptSwitchBlock.HasReturns =>
            "A return refers to {0}. Remove it first.".TranslateFormat(receipt.TransactionId),
        ReceiptSwitchBlock.UsedByPayRun =>
            "{0} is a payroll expense and is referenced by a pay run.".TranslateFormat(receipt.TransactionId),
        ReceiptSwitchBlock.LoanInterest =>
            "Loan interest is changed on the Loans page.".Translate(),
        ReceiptSwitchBlock.BankMatched =>
            "{0} is matched to a bank statement line. Unmatch it first.".TranslateFormat(receipt.TransactionId),
        ReceiptSwitchBlock.MovedStock =>
            "{0} changed stock levels, so it cannot be moved. Delete it and enter it again on the other side.".TranslateFormat(receipt.TransactionId),
        ReceiptSwitchBlock.BoughtAsset =>
            "{0} bought an asset, so it has to stay an expense.".TranslateFormat(receipt.TransactionId),
        _ => string.Empty
    };
}
