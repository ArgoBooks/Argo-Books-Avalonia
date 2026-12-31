using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Italian;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.ViewModels;

/// <summary>Italy's EUR 2 stamp duty line, which the invoice window adds or takes off as the lines and their tax change.</summary>
public partial class InvoiceModalsViewModel
{
    private bool _syncingStampDuty;

    /// <summary>Adds the stamp duty line to an Italian invoice whose lines without VAT pass the threshold, and takes it off when they no longer do.</summary>
    internal void SyncItalyStampDuty()
    {
        if (_syncingStampDuty || IsLoadingDocument || IsViewOnly
            || App.CompanyManager?.CompanyData is not { } data || EInvoiceCountries.For(data) != EInvoiceCountry.Italy)
            return;

        var invoice = new Invoice
        {
            IssueDate = ModalIssueDate?.DateTime ?? DateTime.Today,
            OriginalCurrency = SelectedCurrencyCode,
            LineItems = LineItems.Select(li => new LineItem
            {
                Description = li.Description,
                Quantity = li.Quantity ?? 0,
                UnitPrice = li.UnitPrice ?? 0,
                Discount = li.Discount,
                TaxCodeId = string.IsNullOrEmpty(li.TaxCodeId) ? null : li.TaxCodeId
            }).ToList()
        };
        if (!ItalyStampDuty.Sync(data, invoice, TaxRules))
            return;

        _syncingStampDuty = true;
        try
        {
            var shown = LineItems.FirstOrDefault(li => ItalyStampDuty.IsStampLine(li.Description));
            if (shown != null)
            {
                RemoveLineItem(shown);
            }
            else
            {
                var line = new LineItemDisplayModel
                {
                    Description = ItalyStampDuty.LineName,
                    Quantity = 1,
                    UnitPrice = ItalyStampDuty.Amount,
                    TaxCodeId = ItalyStampDuty.TaxCodeId,
                    InvoiceCurrencyCode = SelectedCurrencyCode
                };
                line.PropertyChanged += OnLineItemPropertyChanged;
                LineItems.Add(line);
                OnTaxChanged();
            }
            RegeneratePaper();
        }
        finally
        {
            _syncingStampDuty = false;
        }
    }
}
