using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Spanish;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Services.Spain;
using ArgoBooks.Localization;
using ArgoBooks.Services;

namespace ArgoBooks.ViewModels;

/// <summary>Spain in the details window: a record the AEAT took with errors is put right with a corrected record, and an invoice issued by mistake has its record cancelled.</summary>
public partial class EInvoiceDetailsModalViewModel
{
    public const string SpainCorrectRecord = "SpainCorrectRecord";
    public const string SpainCancelRecord = "SpainCancelRecord";

    // A Spanish or Colombian invoice is addressed to the company, so its name stands for the customer.
    private string? CustomerShownName => _customer == null ? null
        : _data != null && SpainRelease.IsOn(_data) ? SpainCompany.PartyName(_customer)
        : _data != null && Core.Services.Colombia.ColombiaRelease.IsOn(_data) ? EInvoiceTexts.PartyName(_customer)
        : _customer.Name;

    private void AddSpainActions(EInvoiceRecord record, Action<string, string, bool> add)
    {
        if (DownloadOf(record) != null)
            add(DownloadFile, DownloadText(record), false);
        if (record.Problems.Count > 0)
        {
            if (record.Problems.FirstOrDefault(p => p.Field != null && FixTextFor(p.Field.Target) != null) is { Field: { } field })
                add(FixTarget, FixTextFor(field.Target)!, false);
            if (_invoice?.Spain?.Cancellation == null)
                add(SpainCorrectRecord, "Send a corrected record".Translate(), true);
            return;
        }
        if (_note == null && _invoice is { Spain.Cancellation: null } or { Spain: null })
        {
            add(SpainCancelRecord, "Cancel the record".Translate(), false);
            add(Correct, "Make a factura rectificativa".Translate(), true);
        }
    }

    private async Task RunSpainActionAsync(string key, EInvoiceRecord record)
    {
        if (_data == null || _invoice == null)
            return;
        switch (key)
        {
            case SpainCorrectRecord:
                var correction = VerifactuActions.SendCorrected(_data, _invoice, _note, _now());
                if (correction.Problems.Count > 0)
                {
                    Message = correction.Problems[0].Meaning.Translate() + " " + correction.Problems[0].WhatToDo.FirstOrDefault()?.Translate();
                    return;
                }
                if (correction.Undo != null)
                {
                    var (data, invoice, note, undo) = (_data, _invoice, _note, correction.Undo);
                    App.UndoRedoManager.RecordAction(new DelegateAction("Send a corrected record for {0}".TranslateFormat(note?.Number ?? invoice.InvoiceNumber),
                        () =>
                        {
                            undo?.Invoke();
                            data.MarkAsModified();
                            App.RefreshEInvoiceStatuses();
                        },
                        () =>
                        {
                            undo = VerifactuActions.SendCorrected(data, invoice, note, DateTime.UtcNow).Undo;
                            data.MarkAsModified();
                            App.RefreshEInvoiceStatuses();
                        }));
                }
                Changed("Argo sends the corrected record with the next batch.".Translate());
                await RunOutbox();
                break;
            case SpainCancelRecord when _note == null:
                if (!await ConfirmSpainCancelAsync(record))
                    return;
                App.InvoiceModalsViewModel?.CancelInvoice(_invoice);
                Changed("The invoice is cancelled. Argo sends its cancellation record to the AEAT.".Translate());
                await RunOutbox();
                break;
        }
    }

    private async Task<bool> ConfirmSpainCancelAsync(EInvoiceRecord record)
    {
        if (_data!.Payments.Any(p => p.InvoiceId == _invoice!.Id))
        {
            await App.ShowWarningDialogAsync("Cannot Cancel".Translate(),
                "This invoice has payments recorded, so it can't be cancelled. Delete its payments first.".Translate());
            return false;
        }
        if (App.ConfirmationDialog is not { } dialog)
            return false;
        var message = "Cancel invoice {0}?\n\nArgo sends the AEAT a cancellation record (anulación). Only cancel an invoice that should never have been issued; to change or refund one, make a factura rectificativa."
            .TranslateFormat(_invoice!.InvoiceNumber);
        if (record.Status == EInvoiceStatus.Rejected)
            message += "\n\n" + "The AEAT refused this invoice's record, so the cancellation says it holds none.".Translate();
        var result = await dialog.ShowAsync(new ConfirmationDialogOptions
        {
            Title = "Cancel the record".Translate(),
            Message = message,
            PrimaryButtonText = "Cancel invoice".Translate(),
            CancelButtonText = "Keep it".Translate(),
            IsPrimaryDestructive = true
        });
        return result == ConfirmationResult.Primary;
    }
}
