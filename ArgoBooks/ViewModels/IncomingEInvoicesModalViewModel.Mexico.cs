using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The incoming window's Mexican parts: a received CFDI shown in the SAT's terms, the warning for one made out to another RFC, and its status with the SAT.</summary>
public partial class IncomingEInvoicesModalViewModel
{
    [ObservableProperty]
    private bool _showSatStatus;

    [ObservableProperty]
    private string? _satStatusText;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SatCheckText))]
    private bool _isCheckingSat;

    public string SatCheckText => IsCheckingSat ? "Checking...".Translate() : "Check with the SAT".Translate();

    /// <summary>The SAT checks started for the files just added, which a test waits on.</summary>
    internal Task SatChecks { get; private set; } = Task.CompletedTask;

    private static string NumberText(IncomingEInvoice item) =>
        (item.Format == EInvoiceSourceFormat.Cfdi && CfdiReader.Facts(item.File)?.Type == CfdiTypes.Egreso ? "Credit note {0}" : "Invoice {0}")
        .TranslateFormat(item.Number);

    private void FillCfdi(CompanyData data, IncomingEInvoice item, EInvoiceDocument? document)
    {
        var facts = CfdiReader.Facts(item.File);
        if (!string.IsNullOrWhiteSpace(item.SupplierTaxId))
            Facts.Add(new IncomingFact("RFC", item.SupplierTaxId));
        if (!string.IsNullOrWhiteSpace(item.SystemId))
            Facts.Add(new IncomingFact("Folio fiscal (UUID)".Translate(), item.SystemId));
        if (document?.DueDate is { } due)
        {
            var text = DateFormatService.Format(due.ToDateTime(TimeOnly.MinValue));
            Facts.Add(new IncomingFact("Due".Translate(), string.IsNullOrWhiteSpace(document.PaymentTerms) ? text : $"{text}, {document.PaymentTerms}"));
        }
        else if (!string.IsNullOrWhiteSpace(document?.PaymentTerms))
        {
            Facts.Add(new IncomingFact("Payment terms".Translate(), document.PaymentTerms));
        }
        if (facts?.Type == CfdiTypes.Egreso && facts.Relations.SelectMany(r => r.Uuids).ToList() is { Count: > 0 } related)
            Facts.Add(new IncomingFact("Related CFDI".Translate(), string.Join(", ", related)));

        if (document != null && facts != null)
            FillCfdiAmounts(facts, document.Currency);
        ShowCfdiStatus(data, item, facts);
    }

    // The lines and totals as the CFDI prints them: each concepto's Importe, then the subtotal, every tax moved or withheld, and the total.
    private void FillCfdiAmounts(CfdiFacts facts, string currency)
    {
        string Amount(decimal value) => CurrencyInfo.FormatAmount(value, currency);

        foreach (var concept in facts.Concepts)
            Lines.Add(new IncomingLineRow(concept.Description,
                $"{concept.Quantity.ToString("0.######", CultureInfo.CurrentCulture)} {UnitSymbol(concept.UnitKey)}".Trim(), Amount(concept.Amount)));

        Totals.Add(new IncomingTotalRow("Subtotal", Amount(facts.SubTotal), false));
        if (facts.Discount != 0)
            Totals.Add(new IncomingTotalRow("Discount".Translate(), Amount(-facts.Discount), false));
        foreach (var tax in facts.Transferred)
            Totals.Add(new IncomingTotalRow(TaxLabel(tax), Amount(tax.Amount), false));
        if (facts.LocalTransferred != 0)
            Totals.Add(new IncomingTotalRow("Impuestos locales", Amount(facts.LocalTransferred), false));
        foreach (var tax in facts.Withheld)
            Totals.Add(new IncomingTotalRow($"{TaxName(tax.Tax)} retenido", Amount(-tax.Amount), false));
        if (facts.LocalWithheld != 0)
            Totals.Add(new IncomingTotalRow("Impuestos locales retenidos", Amount(-facts.LocalWithheld), false));
        Totals.Add(new IncomingTotalRow("Total".Translate(), Amount(facts.Total), true));
    }

    private static string TaxLabel(CfdiTax tax) => tax switch
    {
        { IsExempt: true } => $"{TaxName(tax.Tax)} exento",
        { Factor: CfdiTax.Cuota } => TaxName(tax.Tax),
        _ => $"{TaxName(tax.Tax)} {CfdiReader.RateOf(tax)?.ToString("0.##", CultureInfo.CurrentCulture)}%"
    };

    private static string TaxName(string code) => code switch
    {
        CfdiTax.Isr => "ISR",
        CfdiTax.Iva => "IVA",
        CfdiTax.Ieps => "IEPS",
        _ => code
    };

    // The status line, and the warning box with the CFDI's own note, the receiver check and what the SAT's answer calls for.
    private void ShowCfdiStatus(CompanyData data, IncomingEInvoice item, CfdiFacts? facts)
    {
        var notes = new List<string>();
        if (!string.IsNullOrWhiteSpace(item.Note))
            notes.Add(item.Note.Translate());
        if (facts != null && MexicoIncoming.CompanyRfc(data) is { } own)
        {
            switch (MexicoIncoming.ReceiverOf(data, facts))
            {
                case CfdiAddressee.GeneralPublic:
                    notes.Add(MexicoIncoming.GeneralPublicWarning.TranslateFormat(own));
                    break;
                case CfdiAddressee.OtherRfc:
                    notes.Add(MexicoIncoming.OtherRfcWarning.TranslateFormat(facts.ReceiverRfc, own));
                    break;
            }
        }

        ShowSatStatus = MexicoIncoming.CanCheckStatus(item);
        SatStatusText = null;
        if (ShowSatStatus)
        {
            SatStatusText = StatusLine(item.SatStatus);
            if (item.SatStatus is { } status)
                notes.AddRange(SatStatusMessages.WarningsFor(status).Select(w => w.Translate()));
        }
        PanelNote = notes.Count == 0 ? null : string.Join("\n\n", notes);
    }

    private static string StatusLine(CfdiSatStatus? status)
    {
        if (status == null)
            return SatStatusMessages.NotChecked.Translate();
        var parts = new List<string> { SatStatusMessages.For(status.State).Translate() };
        var detail = status.Cancellation == CfdiCancellationStage.WaitingForAcceptance
            ? null
            : SatStatusMessages.For(status.Cancellation) ?? (status.State == CfdiSatState.Current ? SatStatusMessages.For(status.Cancellable) : null);
        if (detail != null)
            parts.Add(detail.Translate());
        var at = Local(status.CheckedAt);
        parts.Add(SatStatusMessages.CheckedAt.TranslateFormat($"{DateFormatService.Format(at)} {at.ToString("HH:mm", CultureInfo.CurrentCulture)}"));
        return string.Join(" ", parts);
    }

    [RelayCommand]
    private async Task CheckSatStatus()
    {
        if (IsCheckingSat || SelectedRow?.Item is not { } item || _data() is not { } data)
            return;
        IsCheckingSat = true;
        PanelProblem = null;
        try
        {
            if (await MexicoIncoming.CheckStatusAsync(data, item, Http) == null)
            {
                PanelProblem = SatStatusMessages.Unreachable.Translate();
                return;
            }
            MarkChanged(false);
        }
        finally
        {
            IsCheckingSat = false;
        }
        if (SelectedRow?.Item == item)
            ShowCfdiStatus(data, item, CfdiReader.Facts(item.File));
    }

    // Each CFDI just added is checked with the SAT once, so a cancelled or unknown one is flagged before it becomes an expense.
    private async Task CheckWithTheSatAsync(CompanyData data, List<IncomingEInvoice> added)
    {
        var answered = false;
        foreach (var item in added.Where(MexicoIncoming.CanCheckStatus))
            answered |= await MexicoIncoming.CheckStatusAsync(data, item, Http) != null;
        if (!answered)
            return;
        MarkChanged(false);
        if (SelectedRow?.Item is { } shown && added.Contains(shown))
            ShowCfdiStatus(data, shown, CfdiReader.Facts(shown.File));
    }
}
