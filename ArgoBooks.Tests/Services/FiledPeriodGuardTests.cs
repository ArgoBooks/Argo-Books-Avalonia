using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>The guard that puts back a step which changed a record locked by a filed return.</summary>
public class FiledPeriodGuardTests : IDisposable
{
    private readonly UndoRedoManager _undo = new();
    private readonly CompanyData _data = new();
    private readonly List<string> _messages = [];
    private readonly List<Exception> _errors = [];

    private static SalesTaxFiling Q1() => new()
    {
        Id = "STX-001", Frequency = SalesTaxFrequency.Quarterly, PeriodStart = new DateTime(2026, 1, 1),
        PeriodEnd = new DateTime(2026, 3, 31), DueDate = new DateTime(2026, 4, 30), PaidDate = new DateTime(2026, 4, 10), Currency = "USD"
    };

    private static Revenue Sale(string id, DateTime date, decimal total = 113m) => new()
    {
        Id = id, Date = date, OriginalCurrency = "USD", Amount = total - 13m, TaxAmount = 13m, Total = total, TotalUSD = total,
        LineItems = [new LineItem { Description = "Chair", Quantity = 1, UnitPrice = total - 13m }]
    };

    private static Expense Purchase(string id, DateTime date) => new()
    {
        Id = id, Date = date, OriginalCurrency = "USD", Amount = 50m, Total = 50m, TotalUSD = 50m
    };

    public void Dispose() => Assert.Empty(_errors);

    private FiledPeriodGuard Guard()
    {
        return new FiledPeriodGuard(_undo, () => _data, _messages.Add, _errors.Add);
    }

    [Fact]
    public void ChangeCompleted_FiresForRecordCoalesceUndoRedo_AfterTheFlagIsCleared()
    {
        var kinds = new List<ChangeKind>();
        _undo.ChangeCompleted += (_, e) => kinds.Add(e.Kind);
        _undo.RecordAction(new CoalescingPropertyChangeAction<int>("a", "k", _ => { }, 0, 1));
        _undo.RecordAction(new CoalescingPropertyChangeAction<int>("a", "k", _ => { }, 1, 2));
        _undo.Undo();
        _undo.Redo();
        Assert.Equal([ChangeKind.Recorded, ChangeKind.Coalesced, ChangeKind.Undone, ChangeKind.Redone], kinds);

        var undone = false;
        var other = new UndoRedoManager();
        other.ChangeCompleted += (_, e) => { if (e.Kind == ChangeKind.Recorded) undone = other.Undo(); };
        other.RecordAction(new DelegateAction("x", () => { }, () => { }));
        Assert.True(undone);
    }

    [Fact]
    public void Forget_RemovesTopOfEitherStack_KeepsSavedStateRules()
    {
        var earlier = new DelegateAction("earlier", () => { }, () => { });
        var step = new DelegateAction("step", () => { }, () => { });
        _undo.RecordAction(earlier);
        _undo.RecordAction(step);
        _undo.MarkSaved();
        _undo.Forget(step);
        Assert.Equal(1, _undo.UndoCount);
        Assert.True(_undo.IsAtSavedState);

        _undo.RecordAction(step);
        _undo.MarkSaved();
        _undo.Undo();
        _undo.Forget(step);
        Assert.False(_undo.CanRedo);
        Assert.False(_undo.IsAtSavedState);
    }

    [Fact]
    public void Forget_UnsavedStepOnUndoTop_StaysUnsaved()
    {
        var a = new DelegateAction("a", () => { }, () => { });
        var b = new DelegateAction("b", () => { }, () => { });
        _undo.RecordAction(a);
        _undo.MarkSaved();
        _undo.RecordAction(b);

        _undo.Forget(b);

        Assert.True(_undo.HasUnsavedChanges);
        Assert.False(_undo.IsAtSavedState);
    }

    [Fact]
    public void DisposedGuard_NoLongerPutsChangesBack()
    {
        var sale = Sale("SAL-1", new DateTime(2026, 2, 10));
        _data.Revenues.Add(sale);
        _data.SalesTaxFilings.Add(Q1());
        Guard().Dispose();

        sale.Total = 200m;
        _undo.RecordAction(new DelegateAction("edit", () => sale.Total = 113m, () => sale.Total = 200m));

        Assert.Equal(200m, sale.Total);
        Assert.Empty(_messages);
    }

    [Fact]
    public void EditOfALockedSale_IsPutBack_AndForgotten()
    {
        var sale = Sale("SAL-1", new DateTime(2026, 2, 10));
        _data.Revenues.Add(sale);
        _data.SalesTaxFilings.Add(Q1());
        Guard();

        sale.Total = 200m;
        _undo.RecordAction(new DelegateAction("edit", () => sale.Total = 113m, () => sale.Total = 200m));

        Assert.Equal(113m, sale.Total);
        Assert.False(_undo.CanUndo);
        Assert.False(_undo.CanRedo);
        Assert.Single(_messages);
        Assert.Contains("Q1 2026", _messages[0]);
    }

    [Fact]
    public void UndoThatChangesALockedSale_IsRefused()
    {
        var sale = Sale("SAL-1", new DateTime(2026, 2, 1));
        var guard = Guard();
        _data.Revenues.Add(sale);
        _undo.RecordAction(new DelegateAction("add", () => _data.Revenues.Remove(sale), () => _data.Revenues.Add(sale)));
        _data.SalesTaxFilings.Add(Q1());
        guard.Rebaseline();

        _undo.Undo();

        Assert.Contains(sale, _data.Revenues);
        Assert.False(_undo.CanUndo);
        Assert.Single(_messages);
    }

    [Fact]
    public void UnrelatedChange_AfterOutsideDrift_IsKept()
    {
        var april = Sale("SAL-2", new DateTime(2026, 4, 10));
        _data.Revenues.Add(april);
        _data.SalesTaxFilings.Add(Q1());
        Guard();

        _data.Expenses.Add(Purchase("EXP-1", new DateTime(2026, 2, 1)));
        var undos = 0;
        var redos = 0;
        april.Total = 300m;
        _undo.RecordAction(new DelegateAction("edit", () => { undos++; april.Total = 113m; }, () => { redos++; april.Total = 300m; }));
        Assert.Equal(300m, april.Total);
        Assert.True(_undo.CanUndo);
        Assert.Empty(_messages);
        Assert.Equal(1, undos);
        Assert.Equal(1, redos);

        _undo.RecordAction(new DelegateAction("again", () => undos++, () => redos++));
        Assert.Equal(1, undos);
        Assert.Equal(1, redos);
    }

    [Fact]
    public void ConversionFillingIn_IsNotAChange()
    {
        var sale = Sale("SAL-1", new DateTime(2026, 2, 10));
        _data.Revenues.Add(sale);
        _data.SalesTaxFilings.Add(Q1());
        Guard();

        var undone = false;
        _undo.RecordAction(new DelegateAction("convert", () => undone = true, () => { }));
        sale.TotalUSD = 99m;
        sale.IsPendingConversion = false;
        _undo.RecordAction(new DelegateAction("other", () => undone = true, () => { }));

        Assert.False(undone);
        Assert.Empty(_messages);
        Assert.Equal(2, _undo.UndoCount);
    }

    [Fact]
    public void AddingALockedFiling_IsNotPutBack()
    {
        _data.Revenues.Add(Sale("SAL-1", new DateTime(2026, 2, 10)));
        Guard();

        var filing = Q1();
        var undone = false;
        _data.SalesTaxFilings.Add(filing);
        _undo.RecordAction(new DelegateAction("file", () => { undone = true; _data.SalesTaxFilings.Remove(filing); }, () => _data.SalesTaxFilings.Add(filing)));

        Assert.Contains(filing, _data.SalesTaxFilings);
        Assert.False(undone);
        Assert.Empty(_messages);
        Assert.Equal(1, _undo.UndoCount);
    }

    [Fact]
    public void ARegistrationChange_IsKept_ThoughItMovesWhatAFilingLocks()
    {
        var sale = Sale("SAL-1", new DateTime(2026, 2, 10));
        sale.TaxParts = [new RecordedTaxPart { AgencyId = "ca-cra", PartId = "ca-gst", Amount = 13m, Taxable = 100m }];
        _data.Revenues.Add(sale);
        var filing = Q1();
        filing.RegistrationIds = ["bc"];
        filing.Owed = 7m;
        _data.SalesTaxFilings.Add(filing);
        Guard();

        var registrations = _data.Settings.Company.SalesTaxRegistrations;
        var bc = new TaxRegistration { Id = "bc", Country = "CA", AgencyId = "ca-bc", IsHome = true };
        registrations.Add(bc);
        _undo.RecordAction(new RegistrationChangeAction("add", () => registrations.Remove(bc), () => registrations.Add(bc)));

        Assert.Contains(bc, registrations);
        Assert.Empty(_messages);

        _undo.Undo();
        Assert.DoesNotContain(bc, registrations);
        Assert.Empty(_messages);
        Assert.True(_undo.CanRedo);
    }

    [Fact]
    public void PayingAFiledInvoiceLater_IsKept()
    {
        var sale = Sale("SAL-1", new DateTime(2026, 2, 10));
        _data.Revenues.Add(sale);
        _data.SalesTaxFilings.Add(Q1());
        Guard();

        sale.PaymentStatus = RevenuePaymentStatus.Pending;
        _undo.RecordAction(new DelegateAction("pay", () => sale.PaymentStatus = RevenuePaymentStatus.Paid, () => sale.PaymentStatus = RevenuePaymentStatus.Pending));

        Assert.Equal(RevenuePaymentStatus.Pending, sale.PaymentStatus);
        Assert.Equal(1, _undo.UndoCount);
        Assert.Empty(_messages);
    }

    [Fact]
    public void RefusedEdit_AfterSave_StaysSaved()
    {
        var sale = Sale("SAL-1", new DateTime(2026, 2, 10));
        _data.Revenues.Add(sale);
        _data.SalesTaxFilings.Add(Q1());
        Guard();
        _undo.RecordAction(new DelegateAction("earlier", () => { }, () => { }));
        _undo.MarkSaved();

        sale.Total = 200m;
        _undo.RecordAction(new DelegateAction("edit", () => sale.Total = 113m, () => sale.Total = 200m));

        Assert.Equal(113m, sale.Total);
        Assert.True(_undo.IsAtSavedState);
        Assert.False(_undo.HasUnsavedChanges);
    }

    [Fact]
    public void RefusedRedo_IsForgotten_DataStaysUndone()
    {
        var sale = Sale("SAL-1", new DateTime(2026, 2, 10));
        _data.Revenues.Add(sale);
        var guard = Guard();
        var step = new DelegateAction("edit", () => sale.Total = 113m, () => sale.Total = 200m);
        sale.Total = 200m;
        _undo.RecordAction(step);
        _undo.Undo();
        _data.SalesTaxFilings.Add(Q1());
        guard.Rebaseline();

        _undo.Redo();

        Assert.Equal(113m, sale.Total);
        Assert.False(_undo.CanUndo);
        Assert.False(_undo.CanRedo);
        Assert.Single(_messages);
        Assert.False(_undo.HasUnsavedChanges);
    }
}
