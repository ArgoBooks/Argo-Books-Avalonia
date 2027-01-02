using ArgoBooks.Mobile.Tests.UI;
using ArgoBooks.Mobile.UI.Features.Capture;
using ArgoBooks.Mobile.UI.Features.Capture.Editor;
using ArgoBooks.Mobile.UI.Features.Capture.Logic;
using ArgoBooks.Mobile.UI.Features.Capture.Model;
using ArgoBooks.Mobile.UI.Features.Capture.Sheets;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync;
using ArgoBooks.Shared.Sync.V2;
using Xunit;

namespace ArgoBooks.Mobile.Tests.Features.Capture;

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class NewCategoryTests
{
    private readonly FakeSheets _sheets = new();
    private readonly FakeNav _nav = new();
    private readonly CaptureStore _store = CaptureSample.Store();

    public NewCategoryTests() => CaptureSample.UseTestThread();

    private static PhoneSnapshot Snapshot(bool takesNewCategories = true)
    {
        var books = CaptureSample.Snapshot();
        books.Capabilities.NewCategories = takesNewCategories;
        return books;
    }

    private TransactionEditorViewModel Editor(FakeBooks books) => new(new FakeBooksHub(books), _sheets, _nav, _store);

    private static IReadOnlyList<PickItem> Items(PhoneSnapshot books, string text = "", CategoryChoice? current = null) =>
        CaptureSheets.CategoryItems(books, expense: true, current, suggested: null, suggestedNote: null, text);

    [Fact]
    public void ThePickerOffersANewCategoryWhenTheComputerTakesThem()
    {
        var items = Items(Snapshot());

        Assert.Same(CaptureSheets.NewCategoryRequest.Instance, items[0].Value);
        Assert.Equal(Strings.NewCategory, items[0].Title);
        var typed = Assert.Single(Items(Snapshot(), "Fuel"), i => i.Value is CategoryChoice { IsNew: true });
        Assert.Equal("Fuel", ((CategoryChoice)typed.Value!).CategoryName);
    }

    [Fact]
    public void ThePickerHidesNewCategoryWhenTheComputerIsOlder()
    {
        var books = Snapshot(takesNewCategories: false);

        Assert.DoesNotContain(Items(books), i => i.Value is CaptureSheets.NewCategoryRequest);
        Assert.DoesNotContain(Items(books, "Fuel"), i => i.Value is CategoryChoice { IsNew: true });
        Assert.False(CategoryChoices.CanAdd(books));
    }

    [Fact]
    public void ATypedNameThatIsAlreadyACategoryOrProductPicksIt()
    {
        var books = Snapshot();

        Assert.Equal("PRD-2", CategoryChoices.FromName(books, expense: true, "  printer PAPER ")?.ProductId);
        var category = CategoryChoices.FromName(books, expense: true, "office supplies");
        Assert.Equal(CategoryChoice.Existing("Office Supplies"), category);
        Assert.False(category!.IsAdded);
        Assert.Null(CategoryChoices.FromName(books, expense: true, "   "));
        Assert.True(CategoryChoices.FromName(books, expense: true, "Consulting")?.IsNew);
        Assert.DoesNotContain(Items(books, "OFFICE SUPPLIES"), i => i.Value is CategoryChoice { IsNew: true });
    }

    [Fact]
    public async Task ANewCategorySavesByNameAndShowsInTheForm()
    {
        var books = new FakeBooks(Snapshot());
        var editor = Editor(books);
        editor.StartManual(expense: true);
        _sheets.Category = CategoryChoice.New(" Fuel ");
        await editor.PickCategoryCommand.ExecuteAsync(null);
        _sheets.Amount = 60m;
        await editor.EditTotalCommand.ExecuteAsync(null);

        Assert.Equal("Fuel", editor.CategoryText);
        Assert.Equal(Strings.NewCategoryHelper, editor.CategoryHelper);
        PendingItem? saved = null;
        editor.Saved += (_, item) => saved = item;
        await editor.SaveCommand.ExecuteAsync(null);

        var data = books.FindPending(saved!.Id)!.Op!.DataAs<TransactionAddData>();
        Assert.Null(data.ProductId);
        Assert.Equal("Fuel", data.NewCategoryName);
        Assert.Equal("Fuel", PendingDescriber.Describe(PhoneOpKinds.ExpenseAdd, books.FindPending(saved.Id)!.Op, books.Snapshot).Title);

        var reopened = Editor(books);
        reopened.StartPending(books.FindPending(saved.Id)!);
        Assert.True(reopened.Category?.IsNew);
        Assert.Equal("Fuel", reopened.CategoryText);
    }

    [Fact]
    public async Task AnExistingCategoryTypedAsNewIsSentByItsOwnName()
    {
        var books = new FakeBooks(Snapshot());
        books.Snapshot!.Lists.Categories.Add(new SnapCategory { Id = "CAT-9", Name = "Travel", Type = "Expense" });
        var editor = Editor(books);
        editor.StartManual(expense: true);
        _sheets.Category = CategoryChoices.FromName(books.Snapshot, expense: true, "office SUPPLIES");
        await editor.PickCategoryCommand.ExecuteAsync(null);

        Assert.Equal("Office Supplies", editor.CategoryText);
        Assert.Null(editor.CategoryHelper);
        var data = editor.BuildData();
        Assert.Null(data.ProductId);
        Assert.Equal("Office Supplies", data.NewCategoryName);
        Assert.Equal("Travel", CategoryChoices.FromName(books.Snapshot, expense: true, "travel")?.CategoryName);
        Assert.True(CategoryChoices.FromName(books.Snapshot, expense: true, "travel")?.InBooks);
        Assert.Null(CategoryChoices.Match(books.Snapshot, expense: false, "travel"));
    }

    [Fact]
    public void ThePayloadLeavesTheNewCategoryOutForAnExistingOne()
    {
        var editor = Editor(new FakeBooks(Snapshot()));
        editor.StartManual(expense: true);
        editor.Category = CategoryChoices.Find(editor.Snapshot, "PRD-2");

        var json = System.Text.Encoding.UTF8.GetString(SyncJson.Serialize(editor.BuildData()));

        Assert.Contains("\"productId\":\"PRD-2\"", json);
        Assert.DoesNotContain("newCategoryName", json);
    }

    [Fact]
    public async Task TheMissingFieldsAndTheReasonFollowTheRuleThatTurnsAddOff()
    {
        var editor = Editor(new FakeBooks(Snapshot()));
        editor.StartManual(expense: true);

        Assert.Equal(new[] { CaptureField.Total }, TransactionEditorViewModel.RequiredFields);
        Assert.True(editor.IsTotalRequired);
        Assert.EndsWith(Strings.RequiredMark, editor.TotalCaption);
        Assert.Equal(new[] { CaptureField.Total }, editor.MissingFields);
        Assert.False(editor.CanSave);
        Assert.Equal("Enter the total to add this expense.", editor.SaveBlockedText);

        _sheets.Amount = 20m;
        await editor.EditTotalCommand.ExecuteAsync(null);
        Assert.Empty(editor.MissingFields);
        Assert.True(editor.CanSave);
        Assert.Null(editor.SaveBlockedText);

        editor.Tax = 25m;
        Assert.Empty(editor.MissingFields);
        Assert.False(editor.CanSave);
        Assert.Equal(Strings.TaxOverTotal, editor.SaveBlockedText);

        editor.Tax = 20m;
        Assert.False(editor.CanSave);
        Assert.Equal(Strings.TaxOverTotal, editor.SaveBlockedText);
        Assert.True(editor.TaxState.IsNeeded);

        editor.Tax = 19.99m;
        Assert.True(editor.CanSave);
    }

    [Fact]
    public void AFormWithNoBooksSaysToPairFirst()
    {
        var editor = new TransactionEditorViewModel(new FakeBooksHub(), _sheets, _nav, _store);
        editor.StartManual(expense: false);

        Assert.False(editor.CanSave);
        Assert.Equal(Strings.PairToAdd, editor.SaveBlockedText);
    }
}
