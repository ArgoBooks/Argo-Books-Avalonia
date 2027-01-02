namespace ArgoBooks.ViewModels;

public partial class ExpenseModalsViewModel
{
    public override ItalySelfInvoiceViewModel ItalySelfInvoice { get; }

    public override ColombiaSupportDocumentViewModel ColombiaSupportDocument { get; }

    // The self-invoice card follows the supplier and date as they change, and whether the form has unsaved edits.
    private void OnSelfInvoiceFieldsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (!IsAddEditModalOpen)
            return;
        if (e.PropertyName is nameof(IsAddEditModalOpen) or nameof(SelectedCounterparty) or nameof(ModalDate) or nameof(TaxParts)
            or nameof(EditingTransactionId))
        {
            ItalySelfInvoice.Refresh();
            ColombiaSupportDocument.Refresh();
        }
    }
}
