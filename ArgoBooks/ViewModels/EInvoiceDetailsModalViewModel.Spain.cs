using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Spanish;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Spain;
using ArgoBooks.Core.Services.Spain;
using ArgoBooks.Localization;

namespace ArgoBooks.ViewModels;

/// <summary>Spain in the details window: a record the AEAT took with errors is put right with a corrected record, and an invoice issued by mistake has its record cancelled.</summary>
public partial class EInvoiceDetailsModalViewModel
{
    public const string SpainCorrectRecord = "SpainCorrectRecord";
    public const string SpainCancelRecord = "SpainCancelRecord";

    // A Spanish invoice is addressed to the company, so its name stands for the customer.
    private string? CustomerShownName => _customer == null ? null
        : _data != null && SpainCompany.Is(_data) ? SpainCompany.PartyName(_customer) : _customer.Name;

    private void AddSpainActions(EInvoiceRecord record, Action<string, string, bool> add)
    {
        if (DownloadOf(record) != null)
            add(DownloadFile, DownloadText(record), false);
        if (record.Problems.Count > 0)
        {
            if (record.Problems.FirstOrDefault(p => p.Field != null && FixTextFor(p.Field.Target) != null) is { Field: { } field })
                add(FixTarget, FixTextFor(field.Target)!, false);
            add(SpainCorrectRecord, "Send a corrected record".Translate(), true);
            return;
        }
        if (_note == null && _invoice is { Spain.Cancellation: null } or { Spain: null })
        {
            add(SpainCancelRecord, "Cancel the record".Translate(), false);
            add(Correct, "Make a factura rectificativa".Translate(), true);
        }
    }

    private void RunSpainAction(string key, EInvoiceRecord record)
    {
        if (_data == null)
            return;
        switch (key)
        {
            case SpainCorrectRecord:
                record.Status = EInvoiceStatus.WaitingToSend;
                record.Log(_now(), "Corrected record (subsanación) waiting to go to the AEAT".Translate(), EInvoiceHistoryState.Waiting);
                Changed("Argo sends the corrected record with the next batch.".Translate());
                break;
            case SpainCancelRecord when _invoice != null && SpainCompany.Nif(_data) is { } nif:
                var ids = VerifactuChain.Anulacion(nif, _invoice.InvoiceNumber, _invoice.IssueDate, VerifactuChain.LastHuella(_data), _now());
                var cancellation = new EInvoiceRecord
                {
                    Country = EInvoiceCountry.Spain, Format = EInvoiceFormat.Verifactu, Route = record.Route, Environment = record.Environment,
                    Status = EInvoiceStatus.WaitingToSend, Ids = ids, IssuedAt = _now()
                };
                cancellation.Log(_now(), "Cancellation record waiting to go to the AEAT".Translate(), EInvoiceHistoryState.Waiting);
                (_invoice.Spain ??= new InvoiceSpain()).Cancellation = cancellation;
                _invoice.Status = InvoiceStatus.Cancelled;
                Changed("The invoice is cancelled. Argo sends its cancellation record to the AEAT.".Translate());
                break;
        }
    }
}
