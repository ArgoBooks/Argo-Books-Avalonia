using ArgoBooks.Core.Services;
using ArgoBooks.Mobile.UI.Features.Capture.Logic;
using ArgoBooks.Mobile.UI.Features.Capture.Model;
using ArgoBooks.Mobile.UI.Features.Capture.Reading;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Xunit;
using ArgoBooks.Mobile.Tests.UI;

namespace ArgoBooks.Mobile.Tests.Features.Capture;

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class CaptureLogicTests
{
    private static string Money(decimal amount) => "$" + amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    private static IReadOnlyList<FieldNote> Check(ReceiptRead read, decimal? total = null, decimal? tax = null, DateOnly? date = null,
        IReadOnlyCollection<CaptureField>? touched = null) =>
        ReceiptChecks.Run(new CheckInput
        {
            Total = total ?? read.Total ?? 0,
            Tax = tax ?? read.Tax ?? 0,
            Date = date ?? read.Date ?? CaptureSample.Today,
            Today = CaptureSample.Today,
            Read = read,
            Touched = touched ?? [],
            ItemCount = read.Lines.Count,
            ItemsSum = read.Lines.Sum(l => l.Total)
        }, Money);

    [Fact]
    public void AClearReceiptHasNothingToCheck()
    {
        Assert.Empty(Check(CaptureSample.BistroRead()));
    }

    [Fact]
    public void AMissingTotalIsNeeded()
    {
        var notes = Check(CaptureSample.BistroRead(), total: 0, tax: 0);

        Assert.Contains(notes, n => n is { Field: CaptureField.Total, Mark: FieldMark.Needed });
    }

    [Theory]
    [InlineData(10, 12)]
    [InlineData(10, 10)]
    public void TaxAsLargeAsTheTotalIsNeeded(decimal total, decimal tax)
    {
        var notes = Check(CaptureSample.BistroRead(), total: total, tax: tax);

        Assert.Contains(notes, n => n is { Field: CaptureField.Tax, Mark: FieldMark.Needed });
    }

    [Fact]
    public void LowConfidenceMarksTheFieldToCheck()
    {
        var read = CaptureSample.BistroRead();
        read.SupplierConfidence = 0.4;
        read.DateConfidence = 0.4;

        var notes = Check(read);

        Assert.Contains(notes, n => n is { Field: CaptureField.Counterparty, Mark: FieldMark.Check });
        Assert.Contains(notes, n => n is { Field: CaptureField.Date, Mark: FieldMark.Check });
    }

    [Fact]
    public void AFieldTheUserSetLosesItsReadMark()
    {
        var read = CaptureSample.BistroRead();
        read.SupplierConfidence = 0.4;

        var notes = Check(read, touched: [CaptureField.Counterparty]);

        Assert.DoesNotContain(notes, n => n.Field == CaptureField.Counterparty);
    }

    [Fact]
    public void AmountsThatDoNotAddUpAreMarked()
    {
        var read = CaptureSample.BistroRead();
        read.Total = 60m;

        var notes = Check(read);

        Assert.Contains(notes, n => n is { Field: CaptureField.Total, Mark: FieldMark.Check });
    }

    [Fact]
    public void ItemsThatMissTheSubtotalAreMarked()
    {
        var read = CaptureSample.BistroRead();
        read.Lines[1].Total = 9.90m;

        var notes = Check(read);

        var items = Assert.Single(notes, n => n.Field == CaptureField.Items);
        Assert.Equal(FieldMark.Check, items.Mark);
        Assert.Contains("$46.90", items.Message);
    }

    [Fact]
    public void FutureAndVeryOldDatesAreMarked()
    {
        Assert.Contains(Check(CaptureSample.BistroRead(), date: CaptureSample.Today.AddDays(5)), n => n.Field == CaptureField.Date);
        Assert.Contains(Check(CaptureSample.BistroRead(), date: CaptureSample.Today.AddYears(-2)), n => n.Field == CaptureField.Date);
    }

    [Fact]
    public void TaxFromATaxIncludedTotalPutsTheRoundingOnTheLastPart()
    {
        var (tax, lines) = TaxMath.FromTotal(112m, [new TaxRate("GST", 5), new TaxRate("PST", 7)]);

        Assert.Equal(12m, tax);
        Assert.Equal(5m, lines[0].Amount);
        Assert.Equal(7m, lines[1].Amount);

        var (hst, single) = TaxMath.FromTotal(50.74m, [new TaxRate("HST", 13)]);
        Assert.Equal(5.84m, hst);
        Assert.Equal(5.84m, Assert.Single(single).Amount);
    }

    [Fact]
    public void TaxChoicesStartWithTheReceiptAndEndWithNoneAndOther()
    {
        var options = TaxChoices.For(CaptureSample.Snapshot(), expense: true, CaptureSample.BistroRead());

        Assert.Equal(TaxOptionKind.Read, options[0].Kind);
        Assert.Contains(options, o => o.Kind == TaxOptionKind.Rates && o.Rates.Any(r => r.Name == "HST" && r.Percent == 13));
        Assert.Equal(TaxOptionKind.None, options[^2].Kind);
        Assert.Equal(TaxOptionKind.Other, options[^1].Kind);
    }

    [Fact]
    public void WithoutAReadTheReceiptOptionIsLeftOut()
    {
        var options = TaxChoices.For(CaptureSample.Snapshot(), expense: true, null);

        Assert.DoesNotContain(options, o => o.Kind == TaxOptionKind.Read);
    }

    [Fact]
    public void SupplierNamesMatchDespiteCaseAndCompanyWords()
    {
        var books = CaptureSample.Snapshot();

        Assert.Equal("SUP-2", CounterpartyMatcher.Match(books, true, "NORTHLINE IT SERVICES")?.Id);
        Assert.Equal("SUP-1", CounterpartyMatcher.Match(books, true, "Harbourfront Bistro Ltd.")?.Id);
        Assert.Null(CounterpartyMatcher.Match(books, true, "Kingsway Hardware"));
        Assert.Equal("CUS-1", CounterpartyMatcher.Match(books, false, "amanda foster")?.Id);
    }

    [Fact]
    public void PaymentWordsFromTheReceiptMapToTheCompanysMethods()
    {
        var books = CaptureSample.Snapshot();

        Assert.Equal("CreditCard", PaymentMethods.ValueFor(books, "Credit Card"));
        Assert.Equal("DebitCard", PaymentMethods.ValueFor(books, "debit card"));
        Assert.Equal("Check", PaymentMethods.ValueFor(books, "Cheque"));
        Assert.Null(PaymentMethods.ValueFor(books, "Barter"));
    }

    [Fact]
    public void TheSameTotalFromTheSameSupplierWithinThreeDaysIsAPossibleDuplicate()
    {
        var books = CaptureSample.Snapshot();
        var candidate = new CaptureCandidate(true, 339m, new DateOnly(2026, 11, 19), "SUP-2", "Northline IT Services Inc.", null, null);

        var hit = DuplicateFinder.Find(books, [], candidate, ownId: null);

        Assert.NotNull(hit);
        Assert.Equal("PUR-1", hit.TransactionId);
        Assert.Null(DuplicateFinder.Find(books, [], candidate with { Date = new DateOnly(2026, 11, 25) }, null));
        Assert.Null(DuplicateFinder.Find(books, [], candidate with { Total = 340m }, null));
    }

    [Fact]
    public void AnItemWaitingToSendCountsAsADuplicateButItsOwnDraftDoesNot()
    {
        var books = CaptureSample.Books();
        var op = books.CreateOp(PhoneOpKinds.ExpenseAdd, new TransactionAddData { Date = new DateOnly(2026, 12, 21), Total = 50.74m, CounterpartyId = "SUP-1", CounterpartyName = "Harbourfront Bistro", PaymentMethod = "CreditCard" });
        books.Put(new PendingItem { Id = op.OpId, CompanyUid = books.CompanyUid, Kind = PhoneOpKinds.ExpenseAdd, State = PendingState.Ready, Op = op, Amount = 50.74m, Date = new DateOnly(2026, 12, 21) });
        var candidate = new CaptureCandidate(true, 50.74m, new DateOnly(2026, 12, 21), "SUP-1", "Harbourfront Bistro", null, null);

        Assert.NotNull(DuplicateFinder.Find(books.Snapshot, books.Pending, candidate, ownId: null));
        Assert.Null(DuplicateFinder.Find(books.Snapshot, books.Pending, candidate, ownId: op.OpId));
    }

    [Fact]
    public void AnExpenseWithNoReceiptAndTheSameTotalIsOfferedForAttaching()
    {
        var books = CaptureSample.Snapshot();
        var candidate = new CaptureCandidate(true, 149m, new DateOnly(2026, 12, 17), "SUP-3", "ComputeHub Distributors", null, null);

        Assert.Equal("PUR-2", DuplicateFinder.FindAttachTarget(books, [], candidate)?.Id);
        Assert.Null(DuplicateFinder.FindAttachTarget(books, [], candidate with { Date = new DateOnly(2026, 12, 25) }));
        Assert.Null(DuplicateFinder.FindAttachTarget(books, [], candidate with { Total = 150m }));
    }

    [Fact]
    public void AReceiptIsOfferedOnlyForAnExpenseFromTheSameSupplierInTheSameCurrency()
    {
        var books = CaptureSample.Snapshot();
        var candidate = new CaptureCandidate(true, 149m, new DateOnly(2026, 12, 17), "SUP-3", "ComputeHub Distributors", null, null);

        Assert.Null(DuplicateFinder.FindAttachTarget(books, [], candidate with { CounterpartyId = "SUP-1", CounterpartyName = "Harbourfront Bistro" }));
        Assert.Null(DuplicateFinder.FindAttachTarget(books, [], candidate with { CounterpartyId = null, CounterpartyName = null }));
        Assert.Null(DuplicateFinder.FindAttachTarget(books, [], candidate with { Currency = "USD" }));
        Assert.Equal("PUR-2", DuplicateFinder.FindAttachTarget(books, [], candidate with { CounterpartyId = null })?.Id);
    }

    [Fact]
    public void CategoriesKeepToTheKindOfTransaction()
    {
        var books = CaptureSample.Snapshot();

        var expense = CategoryChoices.All(books, expense: true);
        var revenue = CategoryChoices.All(books, expense: false);

        Assert.Contains(expense, c => c.ProductId == "PRD-2");
        Assert.DoesNotContain(expense, c => c.ProductId == "PRD-3");
        Assert.Equal("PRD-3", Assert.Single(revenue).ProductId);
        Assert.Equal("Meals and Entertainment", CategoryChoices.Find(books, "PRD-1")?.CategoryName);
    }

    [Fact]
    public void ServiceAnswersBecomePlainOutcomes()
    {
        var read = AiReceiptReader.Outcome(new ReceiptScanResult { IsSuccess = true, SupplierName = "Shop", TotalAmount = 5 }, online: true);
        Assert.Equal(ReadResult.Read, read.Result);
        Assert.Equal("Shop", read.Read?.Supplier);

        Assert.Equal(ReadResult.LimitReached, AiReceiptReader.Outcome(ReceiptScanResult.Failed("Limit", "SCAN_LIMIT_REACHED"), true).Result);
        Assert.Equal(ReadResult.Offline, AiReceiptReader.Outcome(ReceiptScanResult.Failed("Anything"), online: false).Result);
        Assert.Equal(ReadResult.Offline, AiReceiptReader.Outcome(ReceiptScanResult.Failed("Network problem"), true).Result);
        Assert.Equal(ReadResult.NotAReceipt, AiReceiptReader.Outcome(ReceiptScanResult.Failed("This is not a valid receipt"), true).Result);
        Assert.Equal(ReadResult.TryAgain, AiReceiptReader.Outcome(ReceiptScanResult.Failed("Server busy", "SERVER"), true).Result);
    }

    [Fact]
    public async Task TheStoreKeepsReadsAndEditsBesideTheDraft()
    {
        var store = CaptureSample.Store();
        var record = new CaptureRecord
        {
            DraftId = "d1",
            CompanyUid = "co-1",
            CreatedAt = new DateTime(2026, 12, 23, 9, 0, 0, DateTimeKind.Utc),
            ReadState = ReadState.Read,
            Read = CaptureSample.BistroRead(),
            Edits = new EditorState { Kind = "expense", Total = 50.74m, CounterpartyName = "Harbourfront Bistro", Touched = ["Total"] },
            FileHashes = ["abc"]
        };

        await store.SaveAsync(record);
        var back = await store.LoadAsync("co-1", "d1");

        Assert.NotNull(back);
        Assert.Equal(ReadState.Read, back.ReadState);
        Assert.Equal(50.74m, back.Read?.Total);
        Assert.Equal("4421", back.Read?.CardLast4);
        Assert.Equal(["Total"], back.Edits?.Touched);

        await store.MoveAsync(back, "d2");
        Assert.Null(await store.LoadAsync("co-1", "d1"));
        Assert.Equal("d2", (await store.LoadAsync("co-1", "d2"))?.DraftId);
        Assert.Single(await store.LoadAllAsync("co-1"));

        await store.DeleteAsync("co-1", "d2");
        Assert.Empty(await store.LoadAllAsync("co-1"));
    }

    [Fact]
    public async Task TheSameFileIsRecognisedForAYear()
    {
        var store = CaptureSample.Store();
        var photo = CaptureSample.Photo();
        var hashes = await CaptureStore.HashAsync([photo]);
        var added = new DateTime(2026, 12, 3, 15, 0, 0, DateTimeKind.Utc);

        await store.RememberAsync("co-1", "item-1", hashes, added);

        Assert.Equal("item-1", (await store.FindSeenAsync("co-1", hashes, added.AddDays(20)))?.ItemId);
        Assert.Null(await store.FindSeenAsync("co-1", hashes, added.AddDays(400)));
        Assert.Null(await store.FindSeenAsync("co-2", hashes, added.AddDays(1)));
    }
}
