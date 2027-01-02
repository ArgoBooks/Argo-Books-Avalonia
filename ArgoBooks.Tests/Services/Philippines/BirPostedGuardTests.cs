using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Philippines;
using ArgoBooks.Services;
using Xunit;

namespace ArgoBooks.Tests.Services.Philippines;

/// <summary>The guard that puts back any step which changed or removed a posted invoice or expense of a BIR company other than through a void.</summary>
[Collection(BirVoidsReleaseCollection.Name)]
public class BirPostedGuardTests : IDisposable
{
    private readonly BirVoidsReleaseScope _release = new(true);
    private readonly UndoRedoManager _undo = new();
    private readonly CompanyData _data = BirVoidsStudio.Company();
    private readonly List<string> _messages = [];
    private readonly List<Exception> _errors = [];

    public void Dispose()
    {
        _release.Dispose();
        Assert.Empty(_errors);
    }

    private BirPostedGuard Guard() => new(_undo, () => _data, _messages.Add, _errors.Add);

    /// <summary>Makes a change and records it as the app does: applied first, then recorded with its undo and redo.</summary>
    private void Step(string description, Action apply, Action undo)
    {
        apply();
        _undo.RecordAction(new DelegateAction(description, undo, apply));
    }

    [Fact]
    public void EditingAPostedExpense_IsPutBack()
    {
        var bill = BirVoidsStudio.Purchase(_data, "EXP-1", "MPD-202612", new DateTime(2026, 12, 14), 19050m);
        using var guard = Guard();

        Step("Edit expense 'EXP-1'", () => bill.Total = 22344m, () => bill.Total = 21336m);

        Assert.Equal(21336m, bill.Total);
        Assert.Equal(0, _undo.UndoCount);
        Assert.False(_undo.CanRedo);
        Assert.Contains("Void it", Assert.Single(_messages));
    }

    [Fact]
    public void DeletingOrCancellingAPostedInvoiceWithoutAVoid_IsPutBack()
    {
        var invoice = BirVoidsStudio.Invoice(_data, "SI-000147", "CUS-002", new DateTime(2026, 12, 21), 92000m);
        using var guard = Guard();

        Step("Delete invoice 'SI-000147'", () => _data.Invoices.Remove(invoice), () => _data.Invoices.Add(invoice));
        Assert.Contains(invoice, _data.Invoices);

        Step("Cancel invoice 'SI-000147'", () => invoice.Status = InvoiceStatus.Cancelled, () => invoice.Status = InvoiceStatus.Sent);
        Assert.Equal(InvoiceStatus.Sent, invoice.Status);
        Assert.Equal(2, _messages.Count);
    }

    [Fact]
    public void AVoidStays_AndUndoAndRedoOfItPassThrough()
    {
        var bill = BirVoidsStudio.Purchase(_data, "EXP-1", "MPD-202612", new DateTime(2026, 12, 14), 19050m);
        var ph = _data.Settings.Company.Philippines!;
        var entry = BirVoids.For(_data, bill, "Keyed from the meter estimate.", "Maria Santos", DateTime.UtcNow);
        using var guard = Guard();

        Step("Void expense 'MPD-202612'", () => { _data.Expenses.Remove(bill); ph.Voids.Add(entry); }, () => { ph.Voids.Remove(entry); _data.Expenses.Add(bill); });
        Assert.Empty(_data.Expenses);
        Assert.Equal(1, _undo.UndoCount);

        _undo.Undo();
        Assert.Contains(bill, _data.Expenses);
        _undo.Redo();
        Assert.Empty(_data.Expenses);
        Assert.Same(bill, Assert.Single(ph.Voids).Purchase);
        Assert.Empty(_messages);
    }

    [Fact]
    public void UndoingAVoidOrAnAddThatIsSaved_IsRefused()
    {
        var bill = BirVoidsStudio.Purchase(_data, "EXP-1", "MPD-202612", new DateTime(2026, 12, 14), 19050m);
        var ph = _data.Settings.Company.Philippines!;
        var entry = BirVoids.For(_data, bill, "Keyed from the meter estimate.", "Maria Santos", DateTime.UtcNow);
        using var guard = Guard();
        var invoice = new Invoice { Id = "INV-9", InvoiceNumber = "SI-000149", CustomerId = "CUS-002", Status = InvoiceStatus.Sent, IssueDate = new DateTime(2026, 12, 28) };

        Step("Void expense 'MPD-202612'", () => { _data.Expenses.Remove(bill); ph.Voids.Add(entry); }, () => { ph.Voids.Remove(entry); _data.Expenses.Add(bill); });
        Step("Add invoice 'SI-000149'", () => _data.Invoices.Add(invoice), () => _data.Invoices.Remove(invoice));
        guard.MarkSaved();

        _undo.Undo();
        Assert.Contains(invoice, _data.Invoices);
        _undo.Undo();
        Assert.Single(ph.Voids);
        Assert.Empty(_data.Expenses);
        Assert.Equal(2, _messages.Count);
    }

    [Fact]
    public void UndoingAnAddSinceTheSave_GoesThrough()
    {
        using var guard = Guard();
        var invoice = new Invoice { Id = "INV-9", InvoiceNumber = "SI-000149", CustomerId = "CUS-002", Status = InvoiceStatus.Sent, IssueDate = new DateTime(2026, 12, 28) };

        Step("Add invoice 'SI-000149'", () => _data.Invoices.Add(invoice), () => _data.Invoices.Remove(invoice));
        _undo.Undo();

        Assert.Empty(_data.Invoices);
        Assert.Empty(_messages);
    }

    [Fact]
    public void BeforeTheCasApplication_PostedRecordsStayEditable()
    {
        _data.Settings.Company.Philippines!.Cas = null;
        var bill = BirVoidsStudio.Purchase(_data, "EXP-1", "MPD-202612", new DateTime(2026, 12, 14), 19050m);
        using var guard = Guard();

        Step("Edit expense 'EXP-1'", () => bill.Total = 22344m, () => bill.Total = 21336m);

        Assert.Equal(22344m, bill.Total);
        Assert.False(BirVoids.Locks(_data, bill));
        Assert.Empty(_messages);
    }

    [Fact]
    public void ADraftInvoiceStaysEditable()
    {
        var draft = BirVoidsStudio.Invoice(_data, "SI-000148", "CUS-002", new DateTime(2026, 12, 22), 10000m);
        draft.Status = InvoiceStatus.Draft;
        using var guard = Guard();

        Step("Edit invoice 'SI-000148'", () => draft.LineItems[0].UnitPrice = 12000m, () => draft.LineItems[0].UnitPrice = 10000m);
        Step("Delete invoice 'SI-000148'", () => _data.Invoices.Remove(draft), () => _data.Invoices.Add(draft));

        Assert.Empty(_data.Invoices);
        Assert.Empty(_messages);
    }

    [Fact]
    public void WithTheSwitchOff_EveryChangeGoesThrough()
    {
        SgPhRelease.Ready = false;
        var bill = BirVoidsStudio.Purchase(_data, "EXP-1", "MPD-202612", new DateTime(2026, 12, 14), 19050m);
        using var guard = Guard();

        Step("Delete expense 'EXP-1'", () => _data.Expenses.Remove(bill), () => _data.Expenses.Add(bill));

        Assert.Empty(_data.Expenses);
        Assert.Empty(_messages);
    }
}
