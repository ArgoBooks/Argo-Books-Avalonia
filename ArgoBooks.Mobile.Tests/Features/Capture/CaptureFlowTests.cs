using ArgoBooks.Mobile.UI.Features.Capture;
using ArgoBooks.Mobile.UI.Features.Capture.Flow;
using ArgoBooks.Mobile.UI.Features.Capture.Model;
using ArgoBooks.Mobile.UI.Features.Capture.Reading;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Mobile.UI.Platform.Fakes;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Xunit;
using ArgoBooks.Mobile.Tests.UI;

namespace ArgoBooks.Mobile.Tests.Features.Capture;

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class CaptureFlowTests
{
    private readonly FakeBooks _books = CaptureSample.Books();
    private readonly FakeDocumentScanner _scanner = new();
    private readonly FakeFilePicker _picker = new();
    private readonly FakeSharedFileInbox _shared = new();
    private readonly FakeConnectivity _connectivity = new();
    private readonly FakePreferences _preferences = new();
    private readonly FakeReader _reader = new();
    private readonly FakeAllowance _allowance = new();
    private readonly CaptureStore _store = CaptureSample.Store();
    private readonly FakeSheets _sheets = new();
    private readonly FakeNav _nav = new();

    public CaptureFlowTests() => CaptureSample.UseTestThread();

    private CaptureFlowViewModel Flow(CaptureStart start) =>
        new(start, new CaptureDeps(_scanner, _picker, _shared, _connectivity, _preferences, _reader, _allowance, _store, _sheets, _nav), new FakeBooksHub(_books));

    private void Scans(params string[] pages) => _scanner.NextResult = new ScanResult(ScanOutcome.Scanned, pages);

    private static ReadOutcome Read() => new(ReadResult.Read, CaptureSample.BistroRead());

    [Fact]
    public async Task ACancelledScanClosesQuietly()
    {
        var flow = Flow(new ScanStart());

        await flow.StartAsync();

        Assert.Equal(1, _nav.Closed);
        Assert.Empty(_books.Pending);
        Assert.Empty(_nav.Toasts);
    }

    [Fact]
    public async Task APhoneWithoutTheScannerOffersImport()
    {
        _scanner.IsAvailable = false;
        var flow = Flow(new ScanStart());

        await flow.StartAsync();

        Assert.Equal(CaptureStage.Unavailable, flow.Stage);
        Assert.Equal(0, _nav.Closed);
    }

    [Fact]
    public async Task AScannerThatIsNotReadyYetSaysSoInsteadOfSayingThePhoneCantRunIt()
    {
        const string notReady = "The scanner isn't ready on this phone yet. Check your connection, or import a photo for now.";
        _scanner.NextResult = new ScanResult(ScanOutcome.Unavailable, [], Message: notReady);
        var flow = Flow(new ScanStart());

        await flow.StartAsync();

        Assert.Equal(CaptureStage.Unavailable, flow.Stage);
        Assert.Equal(notReady, flow.ProblemText);
        Assert.Equal(Strings.ScannerProblemTitle, flow.ProblemTitle);
    }

    [Fact]
    public async Task AScanIsSavedThenReadThenReviewed()
    {
        Scans(CaptureSample.Photo());
        _reader.Next.Enqueue(Read());
        var flow = Flow(new ScanStart());

        await flow.StartAsync();

        var draft = Assert.Single(_books.Pending);
        Assert.Equal(PendingState.Draft, draft.State);
        Assert.Equal(CaptureStage.Review, flow.Stage);
        Assert.Equal("SUP-1", flow.Editor?.Counterparty?.Id);
        Assert.Equal(ReadState.Read, (await _store.LoadAsync(draft.CompanyUid, draft.Id))?.ReadState);
        Assert.Equal(1, _allowance.Used);
        Assert.Equal(1, _sheets.TipsShown);
    }

    [Fact]
    public async Task ScansFinishedWhileTheAppWasClosedBecomeDraftsWithoutTheScanner()
    {
        _reader.Next.Enqueue(Read());
        var flow = Flow(new RecoveredStart([new ScanResult(ScanOutcome.Scanned, [CaptureSample.Photo()]), new ScanResult(ScanOutcome.Scanned, [CaptureSample.Photo()])]));

        await flow.StartAsync();

        Assert.Equal(2, _books.Pending.Count);
        Assert.All(_books.Pending, p => Assert.Equal(PendingState.Draft, p.State));
        Assert.Equal(CaptureStage.Review, flow.Stage);
        Assert.Equal(0, _sheets.TipsShown);
    }

    [Fact]
    public async Task TipsShowOnlyBeforeTheFirstScan()
    {
        await Flow(new ScanStart()).StartAsync();
        await Flow(new ScanStart()).StartAsync();

        Assert.Equal(1, _sheets.TipsShown);
    }

    [Fact]
    public async Task WithoutSignalThePhotoIsKeptForLater()
    {
        _connectivity.IsOnline = false;
        Scans(CaptureSample.Photo());
        var flow = Flow(new ScanStart());

        await flow.StartAsync();
        Assert.Equal(CaptureStage.Offline, flow.Stage);
        Assert.Equal(0, _reader.Reads);

        flow.FinishLaterCommand.Execute(null);

        Assert.Equal(1, _nav.Closed);
        Assert.Contains(_nav.Toasts, t => t.Message == Strings.KeptForLater);
        Assert.Equal(PendingState.Draft, Assert.Single(_books.Pending).State);
    }

    [Fact]
    public async Task NoReadsLeftStillLetsTheUserTypeItIn()
    {
        _allowance.Left = 0;
        Scans(CaptureSample.Photo());
        var flow = Flow(new ScanStart());

        await flow.StartAsync();
        Assert.Equal(CaptureStage.LimitReached, flow.Stage);

        await flow.TypeItInCommand.ExecuteAsync(null);

        Assert.Equal(CaptureStage.Review, flow.Stage);
        Assert.Equal(0m, flow.Editor?.Total);
        Assert.Single(flow.Editor!.Photos);
    }

    [Fact]
    public async Task ATroubledReadCanBeTriedAgain()
    {
        Scans(CaptureSample.Photo());
        _reader.Next.Enqueue(new ReadOutcome(ReadResult.TryAgain));
        _reader.Next.Enqueue(Read());
        var flow = Flow(new ScanStart());

        await flow.StartAsync();
        Assert.Equal(CaptureStage.TryAgain, flow.Stage);

        await flow.TryAgainCommand.ExecuteAsync(null);
        Assert.Equal(CaptureStage.Review, flow.Stage);
    }

    [Fact]
    public async Task SeveralReceiptsInOneScanBecomeOneDraftEach()
    {
        Scans(CaptureSample.Photo("a.jpg"), CaptureSample.Photo("b.jpg"), CaptureSample.Photo("c.jpg"));
        _sheets.Several = SeveralChoice.Several;
        _reader.Next.Enqueue(Read());
        var flow = Flow(new ScanStart());

        await flow.StartAsync();

        Assert.Equal(1, _sheets.SeveralAsked);
        Assert.Equal(3, flow.Queue.Count);
        Assert.Equal(3, _books.Pending.Count);
        Assert.All(_books.Pending, p => Assert.Single(p.Attachments));
        Assert.Equal(Strings.QueuePosition(1, 3), flow.Title);
    }

    [Fact]
    public async Task OneLongReceiptKeepsAllItsPages()
    {
        Scans(CaptureSample.Photo("a.jpg"), CaptureSample.Photo("b.jpg"));
        _sheets.Several = SeveralChoice.One;
        _reader.Next.Enqueue(Read());
        var flow = Flow(new ScanStart());

        await flow.StartAsync();

        Assert.Equal(2, Assert.Single(_books.Pending).Attachments.Count);
    }

    [Fact]
    public async Task SavingMovesToTheNextReceiptThenClosesWithScanAnother()
    {
        Scans(CaptureSample.Photo("a.jpg"), CaptureSample.Photo("b.jpg"));
        _sheets.Several = SeveralChoice.Several;
        _reader.Next.Enqueue(Read());
        _reader.Next.Enqueue(Read());
        var flow = Flow(new ScanStart());
        await flow.StartAsync();

        await flow.Editor!.SaveCommand.ExecuteAsync(null);
        await Task.Delay(50);
        Assert.Equal(1, flow.QueueIndex);
        Assert.Equal(CaptureStage.Review, flow.Stage);
        Assert.Equal(0, _nav.Closed);

        await flow.Editor!.SaveCommand.ExecuteAsync(null);
        Assert.Equal(1, _nav.Closed);
        Assert.Equal(Strings.ScanAnother, _nav.Toasts[^1].Action);
        _nav.LastToastAction!();
        Assert.Equal(Routes.Scan, _nav.Opened[^1]);
        Assert.All(_books.Pending, p => Assert.Equal(PendingState.Ready, p.State));
    }

    [Fact]
    public async Task AddingAPartReadsTheReceiptAgainWithTheNewPage()
    {
        Scans(CaptureSample.Photo("a.jpg"));
        _reader.Next.Enqueue(Read());
        var flow = Flow(new ScanStart());
        await flow.StartAsync();

        var whole = CaptureSample.BistroRead();
        whole.Total = 80.00m;
        Scans(CaptureSample.Photo("b.jpg"));
        _reader.Next.Enqueue(new ReadOutcome(ReadResult.Read, whole));
        await flow.AddPartCommand.ExecuteAsync(null);

        Assert.Equal(CaptureStage.Review, flow.Stage);
        Assert.Equal(2, _reader.Reads);
        Assert.Equal(80.00m, flow.Editor?.Total);
        Assert.Equal(2, flow.Editor!.Photos.Count);
    }

    [Fact]
    public async Task ASavedReceiptLeavesNoCaptureRecordBehind()
    {
        Scans(CaptureSample.Photo());
        _reader.Next.Enqueue(Read());
        var flow = Flow(new ScanStart());
        await flow.StartAsync();
        var id = Assert.Single(_books.Pending).Id;

        await flow.Editor!.SaveCommand.ExecuteAsync(null);
        flow.OnClosed();
        await Task.Delay(50);

        Assert.Null(await _store.LoadAsync(_books.CompanyUid, id));
    }

    [Fact]
    public async Task ScanningForAnExpenseAttachesTheReceipt()
    {
        Scans(CaptureSample.Photo());
        var flow = Flow(new ScanStart("PUR-2", "expense"));

        await flow.StartAsync();
        Assert.Equal(CaptureStage.Attach, flow.Stage);
        Assert.Equal("PUR-2", flow.AttachTarget?.Id);
        Assert.Equal(0, _reader.Reads);

        await flow.AttachCommand.ExecuteAsync(null);

        var item = Assert.Single(_books.Pending);
        Assert.Equal(PhoneOpKinds.ReceiptAttach, item.Kind);
        Assert.Equal(PendingState.Ready, item.State);
        Assert.Equal(1, _nav.Closed);
    }

    [Fact]
    public async Task ImportedFilesAreSavedBeforeAskingHowTheyGoTogether()
    {
        var files = new[] { CaptureSample.Photo("a.jpg"), CaptureSample.Photo("b.jpg") };
        _reader.Next.Enqueue(Read());
        var flow = Flow(new ImportStart(files));

        await flow.StartAsync();

        Assert.Equal(CaptureStage.ImportChoice, flow.Stage);
        Assert.Equal(2, _books.Pending.Count);
        Assert.True(flow.CanCombine);

        flow.ImportModeIndex = 1;
        await flow.ReadNowCommand.ExecuteAsync(null);

        Assert.Equal(2, Assert.Single(_books.Pending).Attachments.Count);
        Assert.Equal(CaptureStage.Review, flow.Stage);
    }

    [Fact]
    public async Task TheSameFileAddedAgainIsPointedOut()
    {
        var photo = CaptureSample.Photo();
        await _store.RememberAsync(_books.CompanyUid, "earlier", await CaptureStore.HashAsync([photo]), DateTime.UtcNow.AddDays(-3));
        var flow = Flow(new ImportStart([photo]));

        await flow.StartAsync();

        Assert.Equal(CaptureStage.SeenBefore, flow.Stage);
        Assert.Equal(0, _reader.Reads);

        _reader.Next.Enqueue(Read());
        await flow.AddAnywayCommand.ExecuteAsync(null);
        Assert.Equal(CaptureStage.Review, flow.Stage);
    }

    [Fact]
    public async Task NothingSharedSaysSo()
    {
        var flow = Flow(new SharedStart());

        await flow.StartAsync();

        Assert.Equal(CaptureStage.Nothing, flow.Stage);
    }

    [Fact]
    public async Task ASavedDraftOpensStraightToReviewWithoutReadingAgain()
    {
        var draft = await _books.SaveDraftAsync([CaptureSample.Photo()]);
        await _store.SaveAsync(new CaptureRecord { DraftId = draft.Id, CompanyUid = draft.CompanyUid, ReadState = ReadState.Read, Read = CaptureSample.BistroRead() });
        var flow = Flow(new DraftStart(draft.Id));

        await flow.StartAsync();

        Assert.Equal(CaptureStage.Review, flow.Stage);
        Assert.Equal(0, _reader.Reads);
        Assert.Equal(50.74m, flow.Editor?.Total);
    }

    [Fact]
    public async Task BackKeepsTheDraft()
    {
        Scans(CaptureSample.Photo());
        _reader.Next.Enqueue(Read());
        var flow = Flow(new ScanStart());
        await flow.StartAsync();

        Assert.True(flow.OnBackRequested());

        Assert.Equal(1, _nav.Closed);
        Assert.Single(_books.Pending);
    }
}
