using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Corrections;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Localization;
using ArgoBooks.Services;

namespace ArgoBooks.ViewModels;

/// <summary>The correction window's part for a Spanish invoice: a factura rectificativa in its own series, whose record goes to the AEAT like the invoice's did.</summary>
public partial class EInvoiceCorrectionModalViewModel
{
    public bool IsSpain => _invoice?.EInvoice?.Country == EInvoiceCountry.Spain;

    private void ShowSpain(Customer? customer)
    {
        if (!IsSpain)
            return;
        var invoice = _invoice!;
        var record = invoice.EInvoice!;
        if ((record.DecidedAt ?? record.SentAt) is { } at)
            Subtitle = "{0} · record accepted by the AEAT on {1}".TranslateFormat(Core.Services.Spain.SpainCompany.PartyName(customer), DateFormatService.Format(at));
        LockInfo = "The AEAT has the record of this invoice, so it stays as it is. The change is a factura rectificativa in its own series, which quotes {0} of {1}."
            .TranslateFormat(invoice.InvoiceNumber, DateFormatService.Format(invoice.IssueDate));
        DeliveryText = "VERI*FACTU record to the AEAT".Translate();
        IssueButtonText = "Issue and send the record".Translate();
    }

    /// <summary>Adds the IRPF the customer withholds and what they pay, and returns how much the withholding changes.</summary>
    private decimal AddSpainWithholding(CorrectionTotals figures, string currency)
    {
        if (!IsSpain || _invoice!.Spain is not { IrpfAmount: > 0 } irpf)
            return 0m;
        var before = Math.Round(figures.Before.Net * irpf.IrpfRate / 100m, 2, MidpointRounding.AwayFromZero);
        var after = Math.Round(figures.After.Net * irpf.IrpfRate / 100m, 2, MidpointRounding.AwayFromZero);
        var label = $"Retención IRPF {irpf.IrpfRate.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture)}%";
        Totals.Add(TotalRow(label, -before, -after, before - after, currency, false));
        Totals.Add(TotalRow("Total a pagar", figures.Before.Total - before, figures.After.Total - after,
            figures.Difference.Total - (after - before), currency, true));
        return after - before;
    }

    private string SpainInfo(string number, decimal difference, string currency)
    {
        var invoice = _invoice!.InvoiceNumber;
        var amount = CurrencyInfo.FormatAmount(Math.Abs(difference), currency);
        return Kind switch
        {
            CorrectionKind.CancelInFull => "Argo issues {0} for the whole of {1}, below zero, and sends its record to the AEAT. The customer then owes nothing. If {1} should never have been issued, cancel its record from the invoice's details instead."
                .TranslateFormat(number, invoice),
            CorrectionKind.FixDetails => "Argo issues {0} by substitution, with the right details and the full amounts, and sends its record to the AEAT. It takes the place of {1}."
                .TranslateFormat(number, invoice),
            CorrectionKind.ChargeMore => "Argo issues {0} by differences and sends its record to the AEAT. The customer then owes {1} more.".TranslateFormat(number, amount),
            _ => "Argo issues {0} by differences, with the amounts below zero, and sends its record to the AEAT. The customer then owes {1} less.".TranslateFormat(number, amount)
        };
    }
}
