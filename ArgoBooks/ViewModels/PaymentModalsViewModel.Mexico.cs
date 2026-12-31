using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The payment window's part for a Mexican invoice paid later: the payment complement each payment on it needs.</summary>
public partial class PaymentModalsViewModel
{
    private Invoice? ComplementInvoice =>
        App.CompanyManager?.CompanyData is { } data ? MexicoComplements.InvoiceNeedingComplement(data, ModalInvoiceId) : null;

    /// <summary>True when only the notes can change: an online payment, or one whose payment complement the SAT holds.</summary>
    public bool IsNotesOnly => IsPortalPayment || IsComplementLocked;

    /// <summary>True while the payment being edited has a payment complement that is with the SAT or stamped.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotesOnly), nameof(ShowsPaymentComplement))]
    private bool _isComplementLocked;

    /// <summary>Why a payment with a stamped complement can only have its notes changed, and how to change it.</summary>
    [ObservableProperty]
    private string? _complementLockedText;

    /// <summary>What stopped the payment's complement, shown until saving sends it again.</summary>
    [ObservableProperty]
    private string? _complementProblemText;

    partial void OnIsPortalPaymentChanged(bool value)
    {
        OnPropertyChanged(nameof(IsNotesOnly));
        OnPropertyChanged(nameof(ShowsPaymentComplement));
    }

    /// <summary>Shown when the payment is on a stamped CFDI paid later, which the SAT expects a payment complement for.</summary>
    public bool ShowsPaymentComplement => ComplementInvoice != null && !IsNotesOnly;

    // A payment complement never says 99, so it starts from the form the payment method names.
    public IReadOnlyList<EInvoicingChoice<string>> ComplementPaymentForms { get; } =
        SatCatalogs.PaymentForms.Where(f => f.Code != SatCatalogs.NotYetKnown)
            .Select(f => new EInvoicingChoice<string>(f.Code, $"{f.Code} · {f.Name}")).ToList();

    [ObservableProperty]
    private EInvoicingChoice<string>? _complementPaymentForm;

    /// <summary>The forma de pago saved on the payment when the window shows its complement.</summary>
    private string? ComplementFormToSave => ShowsPaymentComplement ? ComplementPaymentForm?.Value : null;

    public string ComplementRelatesText => ComplementInvoice is { } invoice
        ? "Pays {0}, folio fiscal {1}".TranslateFormat(invoice.InvoiceNumber, invoice.EInvoice!.Ids.Uuid!)
        : string.Empty;

    private (int Installment, decimal OwedBefore) ComplementFigures =>
        ComplementInvoice is { } invoice && App.CompanyManager?.CompanyData is { } data
            ? MexicoComplements.Figures(data, invoice, _editingPayment == null ? [] : EditingParts(data))
            : (0, 0m);

    public string ComplementInstalmentText => ComplementInvoice != null
        ? ComplementFigures.Installment.ToString(System.Globalization.CultureInfo.CurrentCulture)
        : string.Empty;

    private decimal ComplementBefore => ComplementFigures.OwedBefore;

    private decimal ComplementPaid => decimal.TryParse(ModalAmount, out var amount) ? amount : 0m;

    public string ComplementBeforeText => Money(ComplementBefore);

    public string ComplementPaidText => Money(ComplementPaid);

    public string ComplementAfterText => Money(Math.Max(0m, ComplementBefore - ComplementPaid));

    public string ComplementDueText => ModalDate is { } paid
        ? "Argo stamps the payment complement through Facturapi when you save. The SAT expects it by {0}.".TranslateFormat(
            DateFormatService.Format(SatCatalogs.PaymentComplementDue(paid.Date)))
        : string.Empty;

    private string Money(decimal amount) => CurrencyInfo.FormatAmount(amount, ComplementInvoice?.OriginalCurrency ?? "MXN");

    partial void OnModalDateChanged(DateTimeOffset? value) => RefreshComplement();

    partial void OnModalPaymentMethodChanged(string value)
    {
        var form = MexicoComplements.FormFor(PaymentMethodExtensions.ParseDisplayName(value));
        ComplementPaymentForm = ComplementPaymentForms.FirstOrDefault(f => f.Value == form);
    }

    private void RefreshComplement()
    {
        OnPropertyChanged(nameof(ShowsPaymentComplement));
        OnPropertyChanged(nameof(ComplementRelatesText));
        OnPropertyChanged(nameof(ComplementInstalmentText));
        OnPropertyChanged(nameof(ComplementBeforeText));
        OnPropertyChanged(nameof(ComplementPaidText));
        OnPropertyChanged(nameof(ComplementAfterText));
        OnPropertyChanged(nameof(ComplementDueText));
        ComplementPaymentForm ??= ComplementPaymentForms.FirstOrDefault(f => f.Value == "03");
    }

    /// <summary>Shows where the complement of the payment being edited stands, and the forma de pago it was saved with.</summary>
    private void LoadComplement(CompanyData data, Payment payment)
    {
        var record = MexicoComplements.RecordFor(data, payment);
        IsComplementLocked = record?.IsLocked == true;
        ComplementLockedText = record switch
        {
            { Status: EInvoiceStatus.Sending } =>
                "This payment's complemento de pago is on its way to the SAT. Only notes can be edited until Facturapi answers.".Translate(),
            { IsLocked: true } =>
                "This payment's complemento de pago is stamped (folio fiscal {0}). Only notes can be edited. To change the payment, delete it, which cancels the complement with the SAT, then record it again."
                    .TranslateFormat(record.Ids.Uuid ?? string.Empty),
            _ => null
        };
        ComplementProblemText = record is { Status: EInvoiceStatus.Rejected, Problems: [var problem, ..] }
            ? string.Join(" ", new[] { problem.Meaning.Translate(), problem.SystemText, problem.WhatToDo.FirstOrDefault()?.Translate() }
                .Where(t => !string.IsNullOrWhiteSpace(t)))
            : null;
        if (payment.MexicoPaymentForm is { Length: > 0 } saved && ComplementPaymentForms.FirstOrDefault(f => f.Value == saved) is { } form)
            ComplementPaymentForm = form;
    }

    private void ClearComplement()
    {
        IsComplementLocked = false;
        ComplementLockedText = null;
        ComplementProblemText = null;
    }

    /// <summary>True when the payment's complement was stopped or refused, so saving sends it again even with nothing else changed.</summary>
    private static bool ComplementWaitsForFix(CompanyData data, Payment payment) =>
        MexicoComplements.RecordFor(data, payment) is { Status: EInvoiceStatus.Rejected };

    // The SAT holds a complement as it was stamped, so a step that would change its payment can't be undone once it has gone.
    private static bool ComplementAllows(IEnumerable<Payment> parts, bool undoing)
    {
        if (!MexicoComplements.HasGone(parts))
            return true;
        App.AddNotification((undoing ? "Cannot undo" : "Cannot redo").Translate(),
            "This payment's complemento de pago has gone to the SAT, so this change can no longer be undone.".Translate(),
            NotificationType.Warning);
        return false;
    }

    /// <summary>Deletes a payment whose complement the SAT holds by cancelling the complement first; false when the complement doesn't stand in the way.</summary>
    private async Task<bool> DeletedThroughSatAsync(CompanyData data, Payment payment)
    {
        if (MexicoComplements.RecordFor(data, payment) is not { Country: EInvoiceCountry.Mexico } record)
            return false;
        if (record.Status == EInvoiceStatus.Sending)
        {
            await App.ShowWarningDialogAsync("Payment can't be deleted yet".Translate(),
                "This payment's complemento de pago is on its way to the SAT. Delete the payment once Facturapi has answered.".Translate());
            return true;
        }
        if (record.Status is not (EInvoiceStatus.Accepted or EInvoiceStatus.AcceptedNotDelivered) || MexicoComplements.IsCancelled(record))
            return false;

        if (!await ConfirmDeleteAsync("Delete Payment".Translate(),
                "This payment's complemento de pago is stamped with the SAT. Deleting the payment first cancels the complement with the SAT through Facturapi (motivo 02). This can't be undone.".Translate()))
            return true;

        var result = await MexicoComplements.CancelAsync(data, payment);
        data.MarkAsModified();
        switch (result.Outcome)
        {
            case ComplementCancelOutcome.Cancelled:
                DeleteCancelled(data, PaymentGroups.Parts(data, PaymentGroups.RecordIdOf(payment)));
                App.AddNotification("Payment deleted".Translate(),
                    "The SAT cancelled the payment complement, and the payment was deleted.".Translate(), NotificationType.Success);
                break;
            case ComplementCancelOutcome.WaitingForCustomer:
                await App.ShowInfoDialogAsync("Waiting for your customer".Translate(),
                    "The SAT asked your customer to accept the cancellation in its portal. Delete the payment again once they have accepted it.".Translate());
                break;
            case ComplementCancelOutcome.Unreachable:
                await App.ShowWarningDialogAsync("Payment not deleted".Translate(),
                    "Couldn't reach Facturapi, so the payment complement wasn't cancelled. Try again when you're online.".Translate());
                break;
            default:
                await App.ShowWarningDialogAsync("Payment not deleted".Translate(),
                    "Facturapi didn't cancel the payment complement: {0}".TranslateFormat((result.Message ?? string.Empty).Translate()));
                break;
        }
        return true;
    }

    // The SAT has cancelled the complement, so the payment goes for good; undo can't bring back a CFDI the SAT cancelled.
    private void DeleteCancelled(CompanyData data, List<Payment> parts)
    {
        foreach (var part in parts)
        {
            data.Payments.RemoveRecord(part);
            ForgetConversion(data, part);
        }
        MexicoComplements.Withdraw(data, parts);
        RecalcInvoices(data, parts.Select(p => p.InvoiceId));
        data.MarkAsModified();
        PaymentDeleted?.Invoke(this, EventArgs.Empty);
    }
}
