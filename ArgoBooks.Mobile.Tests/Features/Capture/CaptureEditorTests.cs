using ArgoBooks.Mobile.UI.Features.Capture.Editor;
using ArgoBooks.Mobile.UI.Features.Capture.Logic;
using ArgoBooks.Mobile.UI.Features.Capture.Model;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Xunit;
using ArgoBooks.Mobile.Tests.UI;

namespace ArgoBooks.Mobile.Tests.Features.Capture;

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class CaptureEditorTests
{
    private readonly FakeBooks _books = CaptureSample.Books();
    private readonly FakeSheets _sheets = new();
    private readonly FakeNav _nav = new();
    private readonly CaptureStore _store = CaptureSample.Store();

    public CaptureEditorTests() => CaptureSample.UseTestThread();

    private TransactionEditorViewModel Editor() => new(new FakeBooksHub(_books), _sheets, _nav, _store);

    private async Task<(TransactionEditorViewModel Editor, PendingItem Draft)> ReviewAsync(ReceiptRead read)
    {
        var draft = await _books.SaveDraftAsync([CaptureSample.Photo()]);
        var record = new CaptureRecord { DraftId = draft.Id, CompanyUid = draft.CompanyUid, ReadState = ReadState.Read, Read = read };
        await _store.SaveAsync(record);
        var editor = Editor();
        editor.StartReview(draft, record);
        return (editor, draft);
    }

    private TransactionAddData Saved(string id) => _books.FindPending(id)!.Op!.DataAs<TransactionAddData>();

    [Fact]
    public async Task AnExpenseTypedByHandSavesWithTheTotalAndCash()
    {
        var editor = Editor();
        editor.StartManual(expense: true);
        Assert.False(editor.CanSave);

        _sheets.Amount = 25m;
        await editor.EditTotalCommand.ExecuteAsync(null);
        Assert.True(editor.CanSave);

        PendingItem? saved = null;
        editor.Saved += (_, item) => saved = item;
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.NotNull(saved);
        Assert.Equal(PhoneOpKinds.ExpenseAdd, saved.Kind);
        var data = Saved(saved.Id);
        Assert.Equal(25m, data.Total);
        Assert.Equal(0m, data.Tax);
        Assert.Equal(25m, data.Subtotal);
        Assert.Equal("Cash", data.PaymentMethod);
        Assert.Equal(PhoneOpSources.Manual, data.Source);
        Assert.Null(data.Currency);
    }

    [Fact]
    public void ANameFromTheSuppliersListIsTheSupplierOfThatName_OrANewOne()
    {
        var known = _books.Snapshot!.Lists.Suppliers[0];
        var matched = Editor();
        var added = Editor();

        matched.StartManual(expense: true, counterpartyName: " " + known.Name.ToUpperInvariant() + " ");
        added.StartManual(expense: true, counterpartyName: " Corner Hardware ");

        Assert.Equal(known.Id, matched.Counterparty?.Id);
        Assert.Equal(("Corner Hardware", true), (added.Counterparty?.Name, added.CounterpartyIsNew));
    }

    [Fact]
    public async Task SavingWithoutATotalJumpsToItInsteadOfSaving()
    {
        var editor = Editor();
        editor.StartManual(expense: true);
        CaptureField? jumped = null;
        editor.JumpRequested += (_, field) => jumped = field;

        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Equal(CaptureField.Total, jumped);
        Assert.Empty(_books.Pending);
    }

    [Fact]
    public async Task AReadFillsTheFormAndTheSupplierFillsWhatTheReceiptLacks()
    {
        var (editor, _) = await ReviewAsync(CaptureSample.BistroRead());

        Assert.Equal("SUP-1", editor.Counterparty?.Id);
        Assert.Equal(50.74m, editor.Total);
        Assert.Equal(5.84m, editor.Tax);
        Assert.Equal(new DateOnly(2026, 12, 21), editor.Date);
        Assert.Equal("CreditCard", editor.PaymentMethod);
        Assert.Equal("PRD-1", editor.Category?.ProductId);
        Assert.Equal(2, editor.Lines.Count);
        Assert.True(editor.SummaryIsReady);
        Assert.Contains("Harbourfront Bistro", editor.MemoryText);
    }

    [Fact]
    public async Task SavingAReviewReplacesItsDraftWithTheExpense()
    {
        var (editor, draft) = await ReviewAsync(CaptureSample.BistroRead());

        await editor.SaveCommand.ExecuteAsync(null);

        var item = Assert.Single(_books.Pending);
        Assert.Equal(draft.Id, item.Id);
        Assert.Equal(PendingState.Ready, item.State);
        var data = Saved(draft.Id);
        Assert.Equal(44.90m, data.Subtotal);
        Assert.Equal(5.84m, data.Tax);
        Assert.Equal("HST", Assert.Single(data.TaxLines).Name);
        Assert.Equal("SUP-1", data.CounterpartyId);
        Assert.Equal("PRD-1", data.ProductId);
        Assert.Equal(PhoneOpSources.Scan, data.Source);
        Assert.Null(await _store.LoadAsync(draft.CompanyUid, draft.Id));
    }

    [Fact]
    public async Task ChangingTheTotalSendsTheNewSubtotal()
    {
        var (editor, draft) = await ReviewAsync(CaptureSample.BistroRead());
        _sheets.Amount = 60m;
        await editor.EditTotalCommand.ExecuteAsync(null);

        await editor.SaveCommand.ExecuteAsync(null);

        var data = Saved(draft.Id);
        Assert.Equal(60m, data.Total);
        Assert.Equal(data.Total - data.Tax, data.Subtotal);
    }

    [Fact]
    public async Task SwitchingToRevenueDropsAnExpenseCategory()
    {
        var (editor, _) = await ReviewAsync(CaptureSample.BistroRead());

        editor.KindIndex = 1;

        Assert.False(editor.IsExpense);
        Assert.Null(editor.Category);
        Assert.Equal("Harbourfront Bistro", editor.Counterparty?.Name);
        Assert.True(editor.Counterparty?.IsNew);
    }

    [Fact]
    public async Task ASupplierNotInTheBooksIsSentAsANewName()
    {
        var read = CaptureSample.BistroRead();
        read.Supplier = "Kingsway Hardware";
        var (editor, draft) = await ReviewAsync(read);

        Assert.True(editor.CounterpartyIsNew);
        await editor.SaveCommand.ExecuteAsync(null);

        var data = Saved(draft.Id);
        Assert.Null(data.CounterpartyId);
        Assert.Equal("Kingsway Hardware", data.CounterpartyName);
    }

    [Fact]
    public async Task AReceiptLikeABookedExpenseShowsAPossibleDuplicate()
    {
        var read = CaptureSample.BistroRead();
        read.Supplier = "Northline IT Services";
        read.Date = new DateOnly(2026, 11, 19);
        read.Total = 339m;
        read.Subtotal = 300m;
        read.Tax = 39m;
        read.TaxLines = [new ReadTaxLine { Name = "HST", Amount = 39m, Percent = 13 }];
        read.Lines = [];
        var (editor, _) = await ReviewAsync(read);

        Assert.True(editor.ShowDuplicate);
        Assert.False(editor.ShowSummary);

        editor.DismissDuplicateCommand.Execute(null);
        Assert.False(editor.ShowDuplicate);
    }

    [Fact]
    public async Task AReceiptForAnExpenseWithoutOneCanBeAttachedInstead()
    {
        var read = CaptureSample.BistroRead();
        read.Supplier = "ComputeHub Distributors";
        read.Date = new DateOnly(2026, 12, 17);
        read.Total = 149m;
        read.Subtotal = 131.86m;
        read.Tax = 17.14m;
        read.TaxLines = [new ReadTaxLine { Name = "HST", Amount = 17.14m, Percent = 13 }];
        read.Lines = [];
        var (editor, draft) = await ReviewAsync(read);

        Assert.True(editor.ShowAttach);
        await editor.AttachInsteadCommand.ExecuteAsync(null);

        var item = Assert.Single(_books.Pending);
        Assert.Equal(draft.Id, item.Id);
        Assert.Equal(PhoneOpKinds.ReceiptAttach, item.Kind);
        Assert.Equal("PUR-2", item.Op!.DataAs<ReceiptAttachData>().TransactionId);
    }

    [Fact]
    public async Task DiscardingAsksFirstAndThenRemovesTheDraft()
    {
        var (editor, draft) = await ReviewAsync(CaptureSample.BistroRead());
        var discarded = false;
        editor.Discarded += (_, _) => discarded = true;

        _sheets.Discard = false;
        await editor.DiscardCommand.ExecuteAsync(null);
        Assert.NotNull(_books.FindPending(draft.Id));

        _sheets.Discard = true;
        await editor.DiscardCommand.ExecuteAsync(null);
        Assert.True(discarded);
        Assert.Null(_books.FindPending(draft.Id));
    }

    [Fact]
    public async Task EditsAreKeptBesideTheDraftAndComeBack()
    {
        var (editor, draft) = await ReviewAsync(CaptureSample.BistroRead());
        _sheets.Amount = 52m;
        await editor.EditTotalCommand.ExecuteAsync(null);
        await editor.PersistNowAsync();

        var record = await _store.LoadAsync(draft.CompanyUid, draft.Id);
        var again = Editor();
        again.StartReview(draft, record!);

        Assert.Equal(52m, again.Total);
        Assert.Equal("SUP-1", again.Counterparty?.Id);
    }

    [Fact]
    public async Task AnItemWaitingToSendOpensWithItsValues()
    {
        var (editor, draft) = await ReviewAsync(CaptureSample.BistroRead());
        await editor.SaveCommand.ExecuteAsync(null);

        var again = Editor();
        again.StartPending(_books.FindPending(draft.Id)!);

        Assert.Equal(EditorMode.EditPending, again.Mode);
        Assert.Equal(50.74m, again.Total);
        Assert.Equal("SUP-1", again.Counterparty?.Id);
        Assert.False(again.ShowDuplicate);
    }

    [Fact]
    public async Task LeavingAChangedItemWaitingToSendAsksToSaveIt()
    {
        var (editor, draft) = await ReviewAsync(CaptureSample.BistroRead());
        await editor.SaveCommand.ExecuteAsync(null);
        var again = Editor();
        again.StartPending(_books.FindPending(draft.Id)!);
        Assert.True(await again.LeavePendingAsync());

        _sheets.Amount = 12m;
        await again.EditTotalCommand.ExecuteAsync(null);
        Assert.False(await again.LeavePendingAsync());

        Assert.Equal(1, _sheets.SaveChangesAsked);
        Assert.Equal(12m, Saved(draft.Id).Total);
    }
}
