using System.Globalization;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Localization;

namespace ArgoBooks.ViewModels;

public partial class ExpenseModalsViewModel
{
    /// <summary>Opens the expense window filled from a GSTR-2B document the books don't have: its supplier, date, number, value and GST.</summary>
    public void OpenFromGstr2b(Gstr2bDocument document, string? supplierId)
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null) return;

        LoadCounterpartyOptions();
        LoadCategoryOptions();
        LoadProductOptions();
        ResetForm();

        var expense = new Expense
        {
            Date = document.Date,
            SupplierId = supplierId,
            OriginalCurrency = data.Settings.Localization.Currency,
            LineItems = [new LineItem { Description = document.SupplierName, Quantity = 1, UnitPrice = document.Taxable }],
            Total = document.Taxable,
        };

        SelectedSupplier = SupplierOptions.FirstOrDefault(s => s.Id == supplierId);
        PopulateFormFromTransaction(expense);
        StartNewTax();
        ModalPricesIncludeTax = false;

        // The code follows GSTR-2B's rate and heads, so the form charges what the supplier reported.
        if (document.Taxable != 0 && document.Igst + document.Cgst + document.Sgst != 0)
        {
            var rate = Math.Round((document.Igst + document.Cgst + document.Sgst) / document.Taxable * 100m, 2);
            var code = $"IN:{(document.Igst != 0 ? "igst" : "cgst-sgst")}-{rate.ToString("0.##", CultureInfo.InvariantCulture)}";
            if (new TaxCodeCatalog(data, TaxRules).Resolve(code, document.Date) != null)
                ModalTaxCodeId = code;
        }

        StartFromTax(document.Tax);
        IsEditMode = false;
        ModalTitle = "Add {0} from GSTR-2B".TranslateFormat(document.Number);
        SaveButtonText = $"Add {TransactionTypeName}";
        IsAddEditModalOpen = true;
        IndiaExpense.SupplierInvoiceNumber = document.Number.Length > 16 ? document.Number[..16] : document.Number;
        CaptureOriginalValues();
    }
}
