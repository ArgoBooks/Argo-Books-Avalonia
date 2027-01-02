using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Philippines;
using ArgoBooks.Core.Services.Philippines;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

public partial class CustomerModalsViewModel
{
    private bool _loadingAtc;

    /// <summary>The tax codes a customer can withhold under from this business, from BIR's list.</summary>
    public IReadOnlyList<BirAtc> AtcOptions => BirAtcCodes.For(App.CompanyManager?.CompanyData);

    /// <summary>The code the customer withholds under, as its BIR Form 2307 will show it.</summary>
    [ObservableProperty]
    private BirAtc? _modalWithholdingAtc;

    partial void OnIsBirCompanyChanged(bool value) => OnPropertyChanged(nameof(AtcOptions));

    // Picking a code fills in its rate, which stays editable for a customer that withholds at another one.
    partial void OnModalWithholdingAtcChanged(BirAtc? value)
    {
        if (value != null && !_loadingAtc)
            ModalWithholdingPercent = value.Percent.ToString("0.##", CultureInfo.InvariantCulture);
    }

    private void LoadAtc(BirWithholdingCustomer? withholding)
    {
        OnPropertyChanged(nameof(AtcOptions));
        _loadingAtc = true;
        try
        {
            ModalWithholdingAtc = BirAtcCodes.Find(withholding?.Atc);
        }
        finally
        {
            _loadingAtc = false;
        }
    }

    private static List<BirWithholdingCustomer> WithholdingOf(CompanyPhilippines ph, string oldId, string newId) =>
        [.. ph.WithholdingCustomers.Where(w => w.CustomerId == oldId || w.CustomerId == newId)];

    private static string WithholdingText(IEnumerable<BirWithholdingCustomer> entries) =>
        entries.FirstOrDefault() is { } w
            ? w.Percent.ToString("0.##", CultureInfo.InvariantCulture) + "%" + (w.Atc is { Length: > 0 } atc ? " " + atc : string.Empty)
            : "None";

    /// <summary>
    /// Records a change to how the customer withholds as its own undo step, so the audit trail shows who changed the withholding treatment and when,
    /// as RMC 112-2026 asks of a CAS.
    /// </summary>
    private void RecordWithholdingChange(CompanyData data, CompanyPhilippines ph, List<BirWithholdingCustomer> before, string customerId)
    {
        var entry = ph.WithholdingCustomers.FirstOrDefault(w => w.CustomerId == customerId);
        if (entry != null)
            entry.Atc = ModalWithholds ? ModalWithholdingAtc?.Code : null;
        // A new customer's withholding is saved as part of the step that adds the customer.
        if (_editingCustomer == null)
            return;

        List<BirWithholdingCustomer> after = entry == null ? [] : [entry];
        string oldText = WithholdingText(before), newText = WithholdingText(after);
        if (oldText == newText && before.Count == after.Count)
            return;

        var customer = data.GetCustomer(customerId);
        string name = customer?.CompanyName is { Length: > 0 } company ? company : customer?.Name ?? customerId;
        App.EventLogService?.SetPendingChanges(new Dictionary<string, FieldChange> { ["Withholding"] = new() { OldValue = oldText, NewValue = newText } });
        App.UndoRedoManager.RecordAction(new DelegateAction(
            $"Edit customer '{name}'",
            () =>
            {
                ph.WithholdingCustomers.RemoveAll(after.Contains);
                ph.WithholdingCustomers.AddRange(before);
                data.MarkAsModified();
            },
            () =>
            {
                ph.WithholdingCustomers.RemoveAll(before.Contains);
                ph.WithholdingCustomers.AddRange(after);
                data.MarkAsModified();
            }));
        data.MarkAsModified();
    }
}
