using ArgoBooks.Mobile.Tests.UI;
using ArgoBooks.Mobile.UI.Features.Capture;
using ArgoBooks.Mobile.UI.Features.Capture.Drafts;
using ArgoBooks.Mobile.UI.Features.Capture.Editor;
using ArgoBooks.Mobile.UI.Features.Capture.Logic;
using ArgoBooks.Mobile.UI.Features.Capture.Model;
using ArgoBooks.Mobile.UI.Features.Capture.Sheets;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Xunit;

namespace ArgoBooks.Mobile.Tests.Features.Capture;

/// <summary>The form refuses a date the computer would refuse, and lets the amounts be typed in another currency.</summary>
[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class FiledDateAndCurrencyTests
{
    private readonly FakeSheets _sheets = new();
    private readonly FakeNav _nav = new();
    private readonly CaptureStore _store = CaptureSample.Store();

    public FiledDateAndCurrencyTests() => CaptureSample.UseTestThread();

    private static SnapSalesTaxRow Quarter(bool filed, bool locked) => new()
    {
        PeriodStart = new DateOnly(2026, 7, 1),
        PeriodEnd = new DateOnly(2026, 9, 30),
        Filed = filed,
        Locked = locked,
        Status = filed ? SnapSalesTaxStatus.Filed : SnapSalesTaxStatus.Due
    };

    private static PhoneSnapshot WithCurrencies()
    {
        var books = CaptureSample.Snapshot();
        books.Capabilities.Currencies =
        [
            new SnapCurrency { Code = "CAD", Symbol = "$", DecimalPlaces = 2, Name = "Canadian Dollar" },
            new SnapCurrency { Code = "EUR", Symbol = "\u20ac", DecimalPlaces = 2, Name = "Euro" },
            new SnapCurrency { Code = "JPY", Symbol = "\u00a5", DecimalPlaces = 0, Name = "Japanese Yen" },
            new SnapCurrency { Code = "USD", Symbol = "$", DecimalPlaces = 2, Name = "US Dollar" }
        ];
        return books;
    }

    private async Task<TransactionEditorViewModel> ManualAsync(PhoneSnapshot books, decimal total = 40m)
    {
        var editor = new TransactionEditorViewModel(new FakeBooksHub(new FakeBooks(books)), _sheets, _nav, _store);
        editor.StartManual(expense: true);
        _sheets.Amount = total;
        await editor.EditTotalCommand.ExecuteAsync(null);
        return editor;
    }

    [Theory]
    [InlineData(2026, 7, 1)]
    [InlineData(2026, 8, 15)]
    [InlineData(2026, 9, 30)]
    public async Task ADateInAFiledReturnTurnsAddOffAndSaysWhy(int year, int month, int day)
    {
        var books = CaptureSample.Snapshot();
        books.Figures.SalesTax.Add(Quarter(filed: true, locked: true));
        var editor = await ManualAsync(books);

        _sheets.Date = new DateOnly(year, month, day);
        await editor.PickDateCommand.ExecuteAsync(null);

        Assert.True(editor.DateState.IsNeeded);
        Assert.Equal(Strings.DateInFiledReturn, editor.DateState.Message);
        Assert.False(editor.CanSave);
        Assert.Equal(Strings.DateInFiledReturn, editor.SaveBlockedText);

        _sheets.Date = new DateOnly(2026, 10, 1);
        await editor.PickDateCommand.ExecuteAsync(null);
        Assert.True(editor.CanSave);
        Assert.False(editor.DateState.IsNeeded);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task AReturnOpenedAgainOrNotFiledLeavesTheDateFree(bool filed, bool locked)
    {
        var books = CaptureSample.Snapshot();
        books.Figures.SalesTax.Add(Quarter(filed, locked));
        var editor = await ManualAsync(books);

        _sheets.Date = new DateOnly(2026, 8, 15);
        await editor.PickDateCommand.ExecuteAsync(null);

        Assert.True(editor.CanSave);
        Assert.False(FiledReturns.Covers(books, new DateOnly(2026, 8, 15)));
    }

    [Fact]
    public async Task AFormStartsInTheCompanysCurrencyAndSendsNoCode()
    {
        var editor = await ManualAsync(WithCurrencies());

        Assert.Equal("CAD \u00b7 Canadian Dollar", editor.CurrencyText);
        Assert.False(editor.IsForeign);
        Assert.Null(editor.BuildData().Currency);
    }

    [Fact]
    public async Task ATypedForeignCurrencyIsSentAndWritesTheAmountsInIt()
    {
        var editor = await ManualAsync(WithCurrencies(), total: 1200m);
        _sheets.Line = new LineEdit("Train ticket", 1, 1200m);
        await editor.EditLineCommand.ExecuteAsync(null);

        _sheets.Currency = "JPY";
        await editor.PickCurrencyCommand.ExecuteAsync(null);

        Assert.True(editor.IsForeign);
        Assert.Equal("JPY \u00b7 Japanese Yen", editor.CurrencyText);
        Assert.Equal(0, editor.EntryCurrency.DecimalPlaces);
        Assert.Equal("JPY", Assert.Single(editor.Lines).Currency.Code);
        Assert.NotNull(editor.ForeignText);
        Assert.Equal("JPY", editor.BuildData().Currency);

        _sheets.Currency = "CAD";
        await editor.PickCurrencyCommand.ExecuteAsync(null);
        Assert.Null(editor.BuildData().Currency);
        Assert.Equal("CAD", Assert.Single(editor.Lines).Currency.Code);
    }

    [Fact]
    public async Task ADraftReadInAnotherCurrencyShowsThatCurrency()
    {
        var books = new FakeBooks(WithCurrencies());
        var draft = await books.SaveDraftAsync([CaptureSample.Photo()]);
        var read = CaptureSample.BistroRead();
        read.Currency = "EUR";
        var record = new CaptureRecord { DraftId = draft.Id, CompanyUid = draft.CompanyUid, ReadState = ReadState.Read, Read = read };
        var model = new DraftsViewModel(new FakeBooksHub(books), _store, _sheets, _nav);

        model.Apply(new Dictionary<string, CaptureRecord> { [draft.Id] = record });

        Assert.StartsWith("EUR", Assert.Single(model.Rows).AmountText);
    }

    [Fact]
    public async Task TaxWorkedOutFromARateInYenIsWholeYen()
    {
        var editor = await ManualAsync(WithCurrencies());
        _sheets.Currency = "JPY";
        await editor.PickCurrencyCommand.ExecuteAsync(null);
        _sheets.Tax = new TaxPick(TaxOption.FromRates([new TaxRate("JCT", 10)]));
        await editor.PickTaxCommand.ExecuteAsync(null);

        _sheets.Amount = 1000m;
        await editor.EditTotalCommand.ExecuteAsync(null);

        Assert.Equal(91m, editor.Tax);
        Assert.Equal(91m, editor.BuildData().Tax);
    }

    [Fact]
    public void ThePickerPutsTheCompanysAndTheReceiptsCurrencyFirst()
    {
        var items = CaptureSheets.CurrencyItems(WithCurrencies(), "USD", "USD", string.Empty);

        var rows = items.Where(i => !i.IsHeader).ToList();
        Assert.Equal("CAD", rows[0].Value);
        Assert.Equal("USD", rows[1].Value);
        Assert.True(rows[1].Selected);
        Assert.Equal(4, rows.Skip(2).Count());
        Assert.Equal(["EUR"], CaptureSheets.CurrencyItems(WithCurrencies(), "CAD", null, "euro").Select(i => i.Value));
    }

    [Fact]
    public void AnOlderComputerWithNoListStillOffersTheCompanysAndTheReceiptsCurrency()
    {
        var books = CaptureSample.Snapshot();

        Assert.Equal(["CAD", "USD"], CurrencyChoices.All(books, "usd").Select(c => c.Code));
        Assert.Equal(["CAD"], CurrencyChoices.All(books).Select(c => c.Code));
    }

    [Fact]
    public async Task AReceiptReadInAnotherCurrencyOpensInIt()
    {
        var hub = new FakeBooksHub(new FakeBooks(WithCurrencies()));
        var books = hub.Current!;
        var draft = await books.SaveDraftAsync([CaptureSample.Photo()]);
        var read = CaptureSample.BistroRead();
        read.Currency = "EUR";
        var record = new CaptureRecord { DraftId = draft.Id, CompanyUid = draft.CompanyUid, ReadState = ReadState.Read, Read = read };
        var editor = new TransactionEditorViewModel(hub, _sheets, _nav, _store);
        editor.StartReview(draft, record);

        Assert.Equal("EUR \u00b7 Euro", editor.CurrencyText);
        Assert.Equal("EUR", editor.BuildData().Currency);
    }
}
