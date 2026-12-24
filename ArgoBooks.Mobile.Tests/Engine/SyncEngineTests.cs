using System.Security.Cryptography;
using System.Text;
using ArgoBooks.Core.Services.Sync;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Mobile.V2.Engine;
using ArgoBooks.Shared.Mobile.V2.Storage;
using ArgoBooks.Shared.Sync;
using ArgoBooks.Shared.Sync.V2;
using Xunit;

namespace ArgoBooks.Mobile.Tests.Engine;

public class SyncEngineTests
{
    private static async Task<CompanyBooks> SyncedAsync(EngineHarness h, PhoneSnapshot? books = null)
    {
        h.Server.Publish(books ?? Books.Make(1));
        var company = await h.OpenLoadedAsync();
        await company.RefreshAsync();
        return company;
    }

    private static async Task<string> SaveExpenseAsync(CompanyBooks books, decimal total = 12.50m, params string[] photos)
    {
        var op = Books.Expense(books, total);
        await books.SaveAsync(op, photos);
        return op.OpId;
    }

    private static PendingState StateOf(IBooks books, string id) => books.FindPending(id)!.State;

    [Fact]
    public async Task An_item_saved_offline_is_kept_through_a_restart_and_sent_once_online()
    {
        await using var h = new EngineHarness();
        h.Server.Publish(Books.Make(1));
        h.Server.Offline = true;
        var books = await h.OpenLoadedAsync();

        var op = Books.Expense(books);
        var saved = await books.SaveAsync(op, [h.Photo()]);
        await books.WhenIdleAsync();

        Assert.Equal(PendingState.Ready, saved.State);
        Assert.Equal(PendingState.Ready, StateOf(books, op.OpId));
        Assert.False(books.Status.Online);
        Assert.Equal(EngineText.Offline, books.Status.Problem);
        Assert.Empty(h.Server.Queue);

        books = await h.RestartAsync(books);
        Assert.Equal(PendingState.Ready, StateOf(books, op.OpId));
        h.Server.Offline = false;
        await books.RefreshAsync();

        Assert.Equal(PendingState.Sent, StateOf(books, op.OpId));
        Assert.True(books.Status.Online);
        Assert.Null(books.Status.Problem);
        var pushed = Assert.Single(h.Server.OpenQueue());
        Assert.Equal(op.OpId, pushed.OpId);
        Assert.Equal(PhoneOpKinds.ExpenseAdd, pushed.Kind);
        Assert.Equal("install-1", pushed.DeviceId);
        var data = pushed.DataAs<TransactionAddData>();
        Assert.Equal(12.50m, data.Total);
        Assert.Equal("Staples", data.CounterpartyName);
        Assert.Equal("image/jpeg", data.Receipt!.MimeType);
        Assert.NotEmpty(Convert.FromBase64String(data.Receipt.Base64));
    }

    [Fact]
    public async Task Photos_wait_while_held_and_items_without_photos_still_go()
    {
        await using var h = new EngineHarness();
        var books = await SyncedAsync(h);
        h.HoldPhotos = true;

        var withPhoto = await SaveExpenseAsync(books, 12.50m, h.Photo());
        var plain = await SaveExpenseAsync(books, 8m);
        await books.RefreshAsync();

        Assert.Equal(PendingState.Ready, StateOf(books, withPhoto));
        Assert.Equal(PendingState.Sent, StateOf(books, plain));
        // A held photo says what it waits for, so Send now doesn't look like it did nothing.
        Assert.True(books.FindPending(withPhoto)!.WaitingForWifi);
        Assert.Equal("Waiting for Wi-Fi", books.FindPending(withPhoto)!.StatusLabel);

        h.HoldPhotos = false;
        await books.RefreshAsync();
        Assert.Equal(PendingState.Sent, StateOf(books, withPhoto));
    }

    [Fact]
    public async Task Discarding_an_item_the_computer_holds_sends_a_cancel_the_lists_dont_show()
    {
        await using var h = new EngineHarness();
        var books = await SyncedAsync(h);
        var id = await SaveExpenseAsync(books);
        await books.WhenIdleAsync();
        h.Server.Publish(Books.Make(2, results: [Books.Result(id, PhoneOpStatus.Held, h.Time.Now, PhoneOpCodes.CheckTax)]));
        await books.RefreshAsync();
        Assert.Equal(PendingState.Held, StateOf(books, id));

        Assert.True(await books.DiscardAsync(id));
        await books.WhenIdleAsync();

        var cancel = h.Server.OpenQueue().Single(op => op.Kind == PhoneOpKinds.OpCancel);
        Assert.Equal([id], cancel.DataAs<OpCancelData>().OpIds);
        Assert.Empty(books.Pending);

        // When the computer had booked it already, the cancel comes back refused and says so.
        h.Server.Publish(Books.Make(3, results: [Books.Result(cancel.OpId, PhoneOpStatus.Rejected, h.Time.Now, PhoneOpCodes.Conflict,
            "Already booked on your computer.")]));
        await books.RefreshAsync();
        var shown = Assert.Single(books.Pending);
        Assert.Equal("Already booked on your computer.", shown.Error);
    }

    [Fact]
    public async Task Items_the_receiving_copy_hasnt_collected_for_three_days_name_the_computer()
    {
        await using var h = new EngineHarness();
        var books = await SyncedAsync(h);
        h.Server.ReceiverKnown = true;
        h.Server.ReceiverLabel = new PhoneReceiverLabel { FileName = "Books.argo", ComputerName = "OFFICE-PC", Path = "C:\\Books.argo", InstallHash = "abc", LineageId = "lineage-1" }
            .Seal(h.SyncKey, EngineHarness.Uid);
        h.Server.ReceiverLastPullAt = h.Time.Now.AddDays(-1);
        await SaveExpenseAsync(books);
        await books.WhenIdleAsync();
        Assert.Null(books.Status.NotCollected);

        h.Time.Advance(TimeSpan.FromDays(4));
        await books.RefreshAsync();
        Assert.Equal("Your computer hasn't collected these yet. Open Argo Books on OFFICE-PC to book them.", books.Status.NotCollected);

        h.Server.ReceiverLastPullAt = h.Time.Now;
        await books.RefreshAsync();
        Assert.Null(books.Status.NotCollected);
    }

    [Fact]
    public async Task A_push_that_never_answers_gives_up_so_later_refreshes_and_sends_still_run()
    {
        await using var h = new EngineHarness { PushWatchdog = TimeSpan.FromMilliseconds(300) };
        var books = await SyncedAsync(h);

        h.Server.HangPushes = true;
        var id = await SaveExpenseAsync(books, 12.50m, h.Photo());
        await books.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(PendingState.Ready, StateOf(books, id));
        Assert.Equal(EngineText.NotReachingServer, books.Status.Problem);

        h.Server.HangPushes = false;
        var snapshots = h.Server.SnapshotCalls;
        await books.RetryAsync(id);
        await books.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(h.Server.SnapshotCalls > snapshots);
        Assert.Equal(PendingState.Sent, StateOf(books, id));
    }

    [Fact]
    public async Task A_wait_the_server_asked_for_shows_on_the_status_until_it_ends()
    {
        await using var h = new EngineHarness();
        var books = await SyncedAsync(h);

        h.Server.NextPushAnswer = () => new PushAnswer
        {
            Kind = SyncAnswerKind.RateLimited, HttpStatus = 429, ErrorCode = "RATE_LIMITED", RetryAfter = TimeSpan.FromMinutes(15)
        };
        var id = await SaveExpenseAsync(books);
        await books.WhenIdleAsync();
        await books.RetryAsync(id);
        await books.WhenIdleAsync();

        Assert.Equal(PendingState.Ready, StateOf(books, id));
        Assert.Equal(1, h.Server.PushCalls);
        Assert.Equal(h.Time.Now.AddMinutes(15), books.Status.SendsHeldUntil);

        h.Time.Advance(TimeSpan.FromMinutes(16));
        await books.RetryAsync(id);
        await books.WhenIdleAsync();
        Assert.Equal(PendingState.Sent, StateOf(books, id));
        Assert.Null(books.Status.SendsHeldUntil);
    }

    [Fact]
    public async Task One_revoked_answer_is_not_revocation_and_two_apart_are()
    {
        await using var h = new EngineHarness();
        var books = await SyncedAsync(h);

        h.Server.Revoked = true;
        await books.RefreshAsync();
        Assert.False(books.Status.Revoked);
        Assert.Equal(EngineText.NotChecked, books.Status.Problem);

        // A second answer moments later is the same hiccup, not a second strike.
        h.Time.Advance(TimeSpan.FromSeconds(5));
        await books.RefreshAsync();
        Assert.False(books.Status.Revoked);

        h.Time.Advance(TimeSpan.FromMinutes(1));
        await books.RefreshAsync();
        Assert.True(books.Status.Revoked);
        Assert.Equal(EngineText.Revoked, books.Status.Problem);
        Assert.Equal(1, books.Snapshot!.Revision);

        // It is still revoked after a restart, and the minute timer leaves the server alone.
        books = await h.RestartAsync(books);
        Assert.True(books.Status.Revoked);
        var calls = h.Server.SnapshotCalls;
        await books.RequestRun(RunRequest.WhenDue);
        Assert.Equal(calls, h.Server.SnapshotCalls);
    }

    [Fact]
    public async Task A_good_answer_between_two_revoked_answers_starts_the_count_again()
    {
        await using var h = new EngineHarness();
        var books = await SyncedAsync(h);

        h.Server.Revoked = true;
        await books.RefreshAsync();
        h.Server.Revoked = false;
        h.Time.Advance(TimeSpan.FromMinutes(1));
        await books.RefreshAsync();
        h.Server.Revoked = true;
        h.Time.Advance(TimeSpan.FromMinutes(1));
        await books.RefreshAsync();

        Assert.False(books.Status.Revoked);
    }

    [Fact]
    public async Task A_photo_too_large_for_the_server_is_rejected_and_goes_once_saved_smaller()
    {
        await using var h = new EngineHarness();
        h.Server.PushLimitBytes = 60_000;
        var books = await SyncedAsync(h);

        var id = await SaveExpenseAsync(books, 12.50m, h.NoisyPhoto(600, 800));
        await books.WhenIdleAsync();

        var rejected = books.FindPending(id)!;
        Assert.Equal(PendingState.Rejected, rejected.State);
        Assert.Equal(PendingCodes.TooLarge, rejected.Code);
        Assert.Equal(EngineText.TooLarge, rejected.Error);
        Assert.True(rejected.IsOnlyOnPhone);
        Assert.True(rejected.CanEdit);
        Assert.Empty(h.Server.Queue);

        var again = Books.Expense(books);
        again.OpId = id;
        await books.SaveAsync(again, [h.Photo()]);
        await books.WhenIdleAsync();

        Assert.Equal(PendingState.Sent, StateOf(books, id));
        Assert.Equal(id, Assert.Single(h.Server.OpenQueue()).OpId);
        Assert.Single(books.FindPending(id)!.Attachments);
    }

    [Fact]
    public async Task A_pdf_too_large_to_send_gets_advice_for_a_pdf()
    {
        await using var h = new EngineHarness();
        var books = await SyncedAsync(h, Books.Make(1, maxReceiptBytes: 20_000));
        var pdf = new byte[30_000];
        "%PDF-1.4\n"u8.ToArray().CopyTo(pdf, 0);

        var id = await SaveExpenseAsync(books, 12.50m, h.WriteCameraFile(".pdf", pdf));
        await books.WhenIdleAsync();

        var item = books.FindPending(id)!;
        Assert.Equal(PendingState.Rejected, item.State);
        Assert.Equal(PendingCodes.TooLarge, item.Code);
        Assert.Equal(EngineText.PdfTooLarge, item.Error);
    }

    [Fact]
    public async Task A_page_the_phone_cant_open_stops_after_three_tries_and_says_which()
    {
        await using var h = new EngineHarness();
        var books = await SyncedAsync(h);

        var id = await SaveExpenseAsync(books, 12.50m, h.Photo(), h.WriteCameraFile(".jpg", [1, 2, 3, 4, 5]));
        await books.WhenIdleAsync();
        Assert.Equal(PendingState.Ready, StateOf(books, id));
        for (var i = 0; i < 3; i++)
        {
            h.Time.Advance(TimeSpan.FromHours(3));
            await books.RefreshAsync();
            await books.WhenIdleAsync();
        }

        var item = books.FindPending(id)!;
        Assert.Equal(PendingState.Rejected, item.State);
        Assert.Equal(PendingCodes.Unreadable, item.Code);
        Assert.Equal(EngineText.PageUnreadable(2), item.Error);
        Assert.True(item.CanEdit);
        Assert.Equal(0, h.Server.PushCalls);
    }

    [Fact]
    public async Task A_receipt_over_the_computers_limit_is_stopped_on_the_phone()
    {
        await using var h = new EngineHarness();
        var books = await SyncedAsync(h, Books.Make(1, maxReceiptBytes: 20_000));

        var id = await SaveExpenseAsync(books, 12.50m, h.NoisyPhoto(600, 800));
        await books.WhenIdleAsync();

        Assert.Equal(PendingState.Rejected, StateOf(books, id));
        Assert.Equal(PendingCodes.TooLarge, books.FindPending(id)!.Code);
        Assert.Equal(0, h.Server.PushCalls);
    }

    [Fact]
    public async Task A_lost_reply_after_the_server_stored_an_item_only_sends_it_again()
    {
        await using var h = new EngineHarness();
        var books = await SyncedAsync(h);

        h.Server.DropPushReply = true;
        var id = await SaveExpenseAsync(books);
        await books.WhenIdleAsync();
        Assert.Equal(PendingState.Ready, StateOf(books, id));
        Assert.Single(h.Server.Queue);

        h.Server.DropPushReply = false;
        await books.RefreshAsync();
        Assert.Equal(PendingState.Sent, StateOf(books, id));

        // Both copies carry the same op id, which the computer books once.
        Assert.Equal(new[] { id, id }, h.Server.OpenQueue().Select(op => op.OpId));
        h.Server.Publish(Books.Make(2, results: [Books.Result(id, PhoneOpStatus.Booked, h.Time.Now)], phoneUids: [id]));
        await books.RefreshAsync();
        Assert.Equal(PendingState.Booked, StateOf(books, id));
    }

    [Fact]
    public async Task A_crash_after_the_push_and_before_the_phone_noted_it_sends_the_item_again_harmlessly()
    {
        await using var h = new EngineHarness();
        var books = await SyncedAsync(h);

        // The app dies after the server stored the item and before the phone wrote down that it went.
        var op = Books.Expense(books);
        AtomicFile.BeforeReplace.Value = path =>
        {
            if (h.Server.Queue.Count > 0 && Path.GetFileName(path) == OpStore.RecordFile)
                throw new IOException("The app was killed.");
        };
        await books.SaveAsync(op, []);
        await books.WhenIdleAsync();
        AtomicFile.BeforeReplace.Value = null;
        Assert.Single(h.Server.Queue);

        var restarted = await h.OpenLoadedAsync();
        Assert.Equal(PendingState.Ready, StateOf(restarted, op.OpId));
        await restarted.RefreshAsync();
        Assert.Equal(PendingState.Sent, StateOf(restarted, op.OpId));

        // The resend carries the same op id, and the computer dedupes by op id, so the item is booked once.
        Assert.Equal(new[] { op.OpId, op.OpId }, h.Server.OpenQueue().Select(o => o.OpId));
        h.Server.Publish(Books.Make(2, results: [Books.Result(op.OpId, PhoneOpStatus.Booked, h.Time.Now)], phoneUids: [op.OpId]));
        await restarted.RefreshAsync();
        Assert.Equal(PendingState.Booked, StateOf(restarted, op.OpId));
    }

    [Fact]
    public async Task Keeping_the_newer_books_drops_the_older_copy_and_it_is_not_offered_again()
    {
        await using var h = new EngineHarness();
        var books = await SyncedAsync(h, Books.Make(5));
        h.Server.Publish(Books.Make(3));
        await books.RefreshAsync();
        Assert.True(books.Status.OlderCopy);

        await books.KeepNewerCopyAsync();
        Assert.False(books.Status.OlderCopy);
        Assert.Equal(5, books.Snapshot!.Revision);

        await books.RefreshAsync();
        books = await h.RestartAsync(books);
        await books.RefreshAsync();
        Assert.False(books.Status.OlderCopy);
        Assert.Equal(5, books.Snapshot!.Revision);
        Assert.Equal(h.Server.UpdatedAt, h.Server.KnownSent[^1]);

        h.Server.Publish(Books.Make(6));
        await books.RefreshAsync();
        Assert.Equal(6, books.Snapshot!.Revision);
    }

    [Fact]
    public async Task An_older_revision_waits_aside_and_a_new_lineage_replaces_with_a_notice()
    {
        await using var h = new EngineHarness();
        var books = await SyncedAsync(h, Books.Make(5));
        Assert.Equal(5, books.Snapshot!.Revision);

        // A copy saved before the one shown, such as from a computer restored from a backup.
        h.Server.Publish(Books.Make(3));
        await books.RefreshAsync();
        Assert.Equal(5, books.Snapshot!.Revision);
        Assert.True(books.Status.OlderCopy);
        Assert.Equal(Books.Make(3).GeneratedAt, books.Status.OlderCopyGeneratedAt);

        books = await h.RestartAsync(books);
        Assert.Equal(5, books.Snapshot!.Revision);
        Assert.True(books.Status.OlderCopy);
        await books.RefreshAsync();
        Assert.True(books.Status.OlderCopy);
        Assert.Equal(h.Server.UpdatedAt, h.Server.KnownSent[^1]);

        await books.AcceptOlderCopyAsync();
        Assert.Equal(3, books.Snapshot!.Revision);
        Assert.False(books.Status.OlderCopy);

        // A Save As copy has its own lineage, so it replaces the books with a notice.
        h.Server.Publish(Books.Make(1, lineage: "lineage-2"));
        await books.RefreshAsync();
        Assert.Equal("lineage-2", books.Snapshot!.LineageId);
        Assert.True(books.Status.CopyReplaced);
        await books.DismissNoticeAsync();
        Assert.False(books.Status.CopyReplaced);

        // The same revision built earlier is passed over, and a higher one shows without a notice.
        var shownAt = books.Snapshot!.GeneratedAt;
        h.Server.Publish(Books.Make(1, lineage: "lineage-2", generatedAt: shownAt.AddHours(-1)));
        await books.RefreshAsync();
        Assert.Equal(shownAt, books.Snapshot!.GeneratedAt);
        h.Server.Publish(Books.Make(2, lineage: "lineage-2"));
        await books.RefreshAsync();
        Assert.Equal(2, books.Snapshot!.Revision);
        Assert.False(books.Status.CopyReplaced);
        Assert.False(books.Status.OlderCopy);
    }

    [Fact]
    public async Task A_newer_copy_clears_an_older_one_waiting_aside()
    {
        await using var h = new EngineHarness();
        var books = await SyncedAsync(h, Books.Make(5));
        h.Server.Publish(Books.Make(4));
        await books.RefreshAsync();
        Assert.True(books.Status.OlderCopy);

        h.Server.Publish(Books.Make(6));
        await books.RefreshAsync();

        Assert.Equal(6, books.Snapshot!.Revision);
        Assert.False(books.Status.OlderCopy);
        Assert.False(File.Exists(Path.Combine(h.Folder, "snapshot.older.bin")));
    }

    [Fact]
    public async Task A_damaged_copy_of_the_books_falls_back_to_the_one_before()
    {
        await using var h = new EngineHarness();
        var books = await SyncedAsync(h);
        h.Server.Publish(Books.Make(2));
        await books.RefreshAsync();
        await books.CloseAsync();

        StorageTests.Damage(Path.Combine(h.Folder, "snapshot.bin"));
        var reopened = await h.OpenLoadedAsync();
        Assert.Equal(1, reopened.Snapshot!.Revision);

        // The copy the phone names is gone, so the books come whole.
        await reopened.RefreshAsync();
        Assert.Equal(2, reopened.Snapshot!.Revision);
        Assert.Null(h.Server.KnownSent[^1]);
    }

    [Fact]
    public async Task With_both_copies_damaged_the_books_are_fetched_whole()
    {
        await using var h = new EngineHarness();
        var books = await SyncedAsync(h);
        h.Server.Publish(Books.Make(2));
        await books.RefreshAsync();
        await books.CloseAsync();

        StorageTests.Damage(Path.Combine(h.Folder, "snapshot.bin"));
        StorageTests.Damage(Path.Combine(h.Folder, "snapshot.prev.bin"));
        var reopened = await h.OpenLoadedAsync();
        Assert.Null(reopened.Snapshot);
        Assert.True(reopened.Status.WaitingForFirstSync);

        await reopened.RefreshAsync();
        Assert.Equal(2, reopened.Snapshot!.Revision);
    }

    [Fact]
    public async Task A_crash_while_saving_new_books_keeps_the_copy_already_saved()
    {
        await using var h = new EngineHarness();
        var books = await SyncedAsync(h);

        AtomicFile.BeforeReplace.Value = path =>
        {
            if (Path.GetFileName(path) == "snapshot.bin")
                throw new IOException("The app was killed.");
        };
        h.Server.Publish(Books.Make(2));
        await books.RefreshAsync();
        AtomicFile.BeforeReplace.Value = null;

        // A real crash also leaves its temp file behind.
        File.WriteAllBytes(Path.Combine(h.Folder, "snapshot.bin" + AtomicFile.TempMarker + "deadbeef"), [1, 2, 3]);
        var restarted = await h.OpenLoadedAsync();
        Assert.Equal(1, restarted.Snapshot!.Revision);
        Assert.Empty(Directory.GetFiles(h.Folder, "*" + AtomicFile.TempMarker + "*"));

        await restarted.RefreshAsync();
        Assert.Equal(2, restarted.Snapshot!.Revision);
    }

    [Fact]
    public async Task Results_in_the_books_settle_each_item_and_survive_a_restart()
    {
        await using var h = new EngineHarness();
        var books = await SyncedAsync(h);
        var booked = await SaveExpenseAsync(books, 10m);
        var onRow = await SaveExpenseAsync(books, 11m);
        var rejected = await SaveExpenseAsync(books, 12m);
        var held = await SaveExpenseAsync(books, 13m);
        await books.WhenIdleAsync();
        Assert.All(new[] { booked, onRow, rejected, held }, id => Assert.Equal(PendingState.Sent, StateOf(books, id)));

        var at = h.Time.Now;
        PhoneOpResult[] results =
        [
            Books.Result(booked, PhoneOpStatus.Booked, at),
            Books.Result(rejected, PhoneOpStatus.Rejected, at, PhoneOpCodes.Invalid, "The date is outside the company's fiscal years."),
            Books.Result(held, PhoneOpStatus.Held, at, PhoneOpCodes.UnsupportedKind)
        ];
        h.Server.Publish(Books.Make(2, results: results, phoneUids: [onRow]));
        await books.RefreshAsync();

        Assert.Equal(PendingState.Booked, StateOf(books, booked));
        Assert.NotNull(books.FindPending(booked)!.BookedAt);
        Assert.Equal(PendingState.Booked, StateOf(books, onRow));
        var refused = books.FindPending(rejected)!;
        Assert.Equal(PendingState.Rejected, refused.State);
        Assert.Equal(PhoneOpCodes.Invalid, refused.Code);
        Assert.Equal("The date is outside the company's fiscal years.", refused.Error);
        Assert.True(refused.NeedsAttention);
        var kept = books.FindPending(held)!;
        Assert.Equal(PendingState.Held, kept.State);
        Assert.Equal(EngineText.DefaultHeld, kept.Error);

        // Fixed and sent again, it goes as a new item naming the refused one, so the answer to its old version can't land on it.
        h.Time.Advance(TimeSpan.FromMinutes(5));
        var fixedOp = Books.Expense(books, 12m);
        fixedOp.OpId = rejected;
        var edited = (await books.SaveAsync(fixedOp, [])).Id;
        await books.WhenIdleAsync();
        Assert.NotEqual(rejected, edited);
        Assert.Null(books.FindPending(rejected));
        Assert.Equal(PendingState.Sent, StateOf(books, edited));
        Assert.Equal([rejected], h.Server.OpenQueue().Single(op => op.OpId == edited).Replaces!);
        h.Server.Publish(Books.Make(3, results: results, phoneUids: [onRow]));
        await books.RefreshAsync();
        Assert.Equal(PendingState.Sent, StateOf(books, edited));

        books = await h.RestartAsync(books);
        Assert.Equal(PendingState.Booked, StateOf(books, booked));
        Assert.Equal(PendingState.Booked, StateOf(books, onRow));
        Assert.Equal(PendingState.Held, StateOf(books, held));
        Assert.Equal(PendingState.Sent, StateOf(books, edited));

        // Only a result naming the edit's own id books it.
        h.Server.Publish(Books.Make(4, results: [.. results, Books.Result(rejected, PhoneOpStatus.Booked, h.Time.Now)]));
        await books.RefreshAsync();
        Assert.Equal(PendingState.Sent, StateOf(books, edited));
        h.Server.Publish(Books.Make(5, results: [.. results, Books.Result(edited, PhoneOpStatus.Booked, h.Time.Now)]));
        await books.RefreshAsync();
        Assert.Equal(PendingState.Booked, StateOf(books, edited));
    }

    [Fact]
    public async Task Runs_asked_for_together_never_overlap_and_send_each_item_once()
    {
        await using var h = new EngineHarness();
        h.Server.Publish(Books.Make(1));
        h.Server.Delay = TimeSpan.FromMilliseconds(30);
        var books = await h.OpenLoadedAsync();
        await books.RefreshAsync();

        var saves = Enumerable.Range(0, 3).Select(i => books.SaveAsync(Books.Expense(books, 10m + i), [])).ToList();
        var refreshes = Enumerable.Range(0, 4).Select(_ => books.RefreshAsync()).ToList();
        await Task.WhenAll(saves);
        await Task.WhenAll(refreshes);
        await books.WhenIdleAsync();

        Assert.Equal(1, h.Server.MaxInFlight);
        Assert.Equal(3, books.Pending.Count(p => p.State == PendingState.Sent));
        Assert.Equal(3, h.Server.Queue.Count);
        Assert.Equal(3, h.Server.Queue.Select(q => q.OpId).Distinct().Count());
    }

    [Fact]
    public async Task Draft_photos_survive_the_scanner_clearing_its_cache_and_a_restart()
    {
        await using var h = new EngineHarness();
        var books = await h.OpenLoadedAsync();
        var first = h.Photo();
        var second = h.Photo();

        var draft = await books.SaveDraftAsync([first, second]);
        File.Delete(first);
        File.Delete(second);
        Assert.Equal(PendingState.Draft, draft.State);

        books = await h.RestartAsync(books);
        var kept = books.FindPending(draft.Id)!;
        Assert.Equal(PendingState.Draft, kept.State);
        Assert.Equal(2, kept.Attachments.Count);
        Assert.All(kept.Attachments, path => Assert.True(File.Exists(path)));

        // A draft is never sent; finishing it sends its two photos as one PDF.
        h.Server.Publish(Books.Make(1));
        await books.RefreshAsync();
        Assert.Empty(h.Server.Queue);

        var op = Books.Expense(books);
        op.OpId = draft.Id;
        await books.SaveAsync(op, kept.Attachments);
        await books.WhenIdleAsync();

        Assert.Equal(PendingState.Sent, StateOf(books, draft.Id));
        Assert.Equal(kept.Attachments, books.FindPending(draft.Id)!.Attachments);
        var receipt = Assert.Single(h.Server.OpenQueue()).DataAs<TransactionAddData>().Receipt!;
        Assert.Equal("application/pdf", receipt.MimeType);
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(Convert.FromBase64String(receipt.Base64), 0, 4));
    }

    [Fact]
    public async Task A_kind_the_computer_does_not_take_yet_waits_without_holding_up_the_rest()
    {
        await using var h = new EngineHarness();
        var books = await SyncedAsync(h, Books.Make(1, kinds: [PhoneOpKinds.ExpenseAdd]));
        Assert.True(books.Supports(PhoneOpKinds.ExpenseAdd));
        Assert.False(books.Supports(PhoneOpKinds.TripAdd));

        var trip = Books.Trip(books);
        await books.SaveAsync(trip, []);
        var expense = await SaveExpenseAsync(books);
        await books.WhenIdleAsync();

        var waiting = books.FindPending(trip.OpId)!;
        Assert.Equal(PendingState.Ready, waiting.State);
        Assert.True(waiting.WaitingForComputerUpdate);
        Assert.Equal("Needs an update on your computer", waiting.StatusLabel);
        Assert.Equal(new[] { PhoneOpKinds.TripAdd }, books.Status.KindsNeedingUpdate);
        Assert.True(books.Status.ComputerNeedsUpdate);
        Assert.Equal(PendingState.Sent, StateOf(books, expense));

        h.Server.Publish(Books.Make(2));
        await books.RefreshAsync();
        Assert.Equal(PendingState.Sent, StateOf(books, trip.OpId));
        Assert.False(books.Status.ComputerNeedsUpdate);
    }

    [Fact]
    public async Task An_item_missing_from_newer_books_a_week_later_is_flagged_never_dropped_and_can_go_again()
    {
        await using var h = new EngineHarness();
        var books = await SyncedAsync(h);
        var id = await SaveExpenseAsync(books);
        await books.WhenIdleAsync();

        // A computer that hasn't uploaded since says nothing about the item.
        h.Time.Advance(TimeSpan.FromDays(8));
        await books.RefreshAsync();
        Assert.False(books.FindPending(id)!.StillWaiting);

        h.Server.Publish(Books.Make(2));
        await books.RefreshAsync();
        var item = books.FindPending(id)!;
        Assert.Equal(PendingState.Sent, item.State);
        Assert.True(item.StillWaiting);
        Assert.Equal("Still waiting for your computer", item.StatusLabel);
        Assert.True(item.CanRetry);
        Assert.True(item.CanDiscard);

        await books.RetryAsync(id);
        await books.WhenIdleAsync();
        var again = books.FindPending(id)!;
        Assert.Equal(PendingState.Sent, again.State);
        Assert.False(again.StillWaiting);
        Assert.Equal(new[] { id, id }, h.Server.Queue.Select(q => q.OpId));
    }

    [Fact]
    public async Task Booked_items_are_kept_30_days_then_cleaned_up()
    {
        await using var h = new EngineHarness();
        var books = await SyncedAsync(h);
        var id = await SaveExpenseAsync(books, 12.50m, h.Photo());
        await books.WhenIdleAsync();
        h.Server.Publish(Books.Make(2, phoneUids: [id]));
        await books.RefreshAsync();
        Assert.Equal(PendingState.Booked, StateOf(books, id));

        h.Time.Advance(TimeSpan.FromDays(29));
        await books.RefreshAsync();
        Assert.NotNull(books.FindPending(id));
        Assert.True(Directory.Exists(h.OpFolder(id)));

        h.Time.Advance(TimeSpan.FromDays(2));
        await books.RefreshAsync();
        Assert.Null(books.FindPending(id));
        Assert.False(Directory.Exists(h.OpFolder(id)));
    }

    [Fact]
    public async Task Books_from_a_computer_before_sync_v2_ask_for_its_update_and_nothing_is_sent()
    {
        await using var h = new EngineHarness();
        h.Server.PublishRaw(SyncCrypto.Encrypt("{}"u8.ToArray(), h.SyncKey));
        var books = await h.OpenLoadedAsync();
        await books.RefreshAsync();
        var id = await SaveExpenseAsync(books);
        await books.WhenIdleAsync();

        Assert.Null(books.Snapshot);
        Assert.True(books.Status.ComputerNeedsUpdate);
        Assert.Equal(EngineText.ComputerTooOld, books.Status.Problem);
        Assert.True(books.FindPending(id)!.WaitingForComputerUpdate);
        Assert.Equal(0, h.Server.PushCalls);

        h.Server.Publish(Books.Make(1));
        await books.RefreshAsync();
        Assert.Equal(PendingState.Sent, StateOf(books, id));
        Assert.False(books.Status.ComputerNeedsUpdate);
        Assert.Null(books.Status.Problem);
    }

    [Fact]
    public async Task Books_in_a_newer_schema_ask_for_an_app_update_and_sending_carries_on()
    {
        await using var h = new EngineHarness();
        var books = await SyncedAsync(h);
        h.Server.Publish(Books.Make(2, schema: PhoneSnapshot.CurrentSchema + 1));
        await books.RefreshAsync();

        Assert.Equal(1, books.Snapshot!.Revision);
        Assert.True(books.Status.AppNeedsUpdate);
        Assert.Equal(EngineText.AppTooOld, books.Status.Problem);

        var id = await SaveExpenseAsync(books);
        await books.WhenIdleAsync();
        Assert.Equal(PendingState.Sent, StateOf(books, id));
    }

    [Fact]
    public async Task Books_that_do_not_open_leave_the_last_copy_showing_and_are_not_downloaded_again()
    {
        await using var h = new EngineHarness();
        var books = await SyncedAsync(h);

        var sealedText = h.Server.Seal(Books.Make(2));
        var bytes = Convert.FromBase64String(sealedText[SyncEnvelope.Prefix.Length..]);
        bytes[^1] ^= 0x55;
        h.Server.PublishRaw(SyncEnvelope.Prefix + Convert.ToBase64String(bytes));
        await books.RefreshAsync();

        Assert.Equal(1, books.Snapshot!.Revision);
        Assert.Equal(EngineText.LatestCopyUnreadable, books.Status.Problem);
        await books.RefreshAsync();
        Assert.Equal(h.Server.UpdatedAt, h.Server.KnownSent[^1]);

        h.Server.Publish(Books.Make(3));
        await books.RefreshAsync();
        Assert.Equal(3, books.Snapshot!.Revision);
        Assert.Null(books.Status.Problem);
    }

    [Fact]
    public async Task Books_sealed_with_another_key_ask_to_pair_again_and_hold_sending()
    {
        await using var h = new EngineHarness();
        var books = await SyncedAsync(h);
        var otherKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        h.Server.PublishRaw(h.Server.Seal(Books.Make(2), otherKey));
        await books.RefreshAsync();

        Assert.True(books.Status.NeedsPairing);
        Assert.Equal(EngineText.NeedsPairing, books.Status.Problem);
        Assert.Equal(1, books.Snapshot!.Revision);

        var id = await SaveExpenseAsync(books);
        await books.WhenIdleAsync();
        Assert.Equal(PendingState.Ready, StateOf(books, id));
        Assert.Equal(0, h.Server.PushCalls);
    }

    [Fact]
    public async Task The_phone_names_the_copy_it_holds_so_unchanged_books_are_not_downloaded_again()
    {
        await using var h = new EngineHarness();
        var books = await SyncedAsync(h);
        await books.RefreshAsync();
        Assert.Equal(new[] { null, h.Server.UpdatedAt }, h.Server.KnownSent);

        books = await h.RestartAsync(books);
        await books.RefreshAsync();
        Assert.Equal(h.Server.UpdatedAt, h.Server.KnownSent[^1]);
        Assert.Equal(1, books.Snapshot!.Revision);
    }

    [Fact]
    public async Task A_wait_the_server_asks_for_is_kept_even_by_pull_to_refresh()
    {
        await using var h = new EngineHarness();
        var books = await SyncedAsync(h);
        h.Server.NextSnapshotAnswer = () => new SnapshotAnswer
        {
            Kind = SyncAnswerKind.RateLimited, HttpStatus = 429, ErrorCode = "RATE_LIMITED", RetryAfter = TimeSpan.FromMinutes(2)
        };

        await books.RefreshAsync();
        Assert.Equal(EngineText.ServerBusy, books.Status.Problem);
        Assert.True(books.Status.Online);
        await books.RefreshAsync();
        Assert.Equal(2, h.Server.SnapshotCalls);

        h.Time.Advance(TimeSpan.FromMinutes(2) + TimeSpan.FromSeconds(1));
        await books.RefreshAsync();
        Assert.Equal(3, h.Server.SnapshotCalls);
        Assert.Null(books.Status.Problem);
    }

    [Fact]
    public async Task Before_the_computers_first_upload_the_phone_waits_without_a_problem()
    {
        await using var h = new EngineHarness();
        var books = await h.OpenLoadedAsync();
        await books.RefreshAsync();

        Assert.Null(books.Snapshot);
        Assert.True(books.Status.WaitingForFirstSync);
        Assert.Null(books.Status.Problem);
        Assert.Equal(0, books.Status.ServerQueueCount);
    }

    [Fact]
    public async Task Saving_checks_the_item_and_an_item_on_its_way_cannot_change()
    {
        await using var h = new EngineHarness();
        var books = await SyncedAsync(h);

        await Assert.ThrowsAsync<ArgumentException>(() => books.SaveAsync(Books.Trip(books), [h.Photo()]));
        var pdfs = new[] { h.WriteCameraFile(".pdf", "%PDF-1.4"u8.ToArray()), h.WriteCameraFile(".pdf", "%PDF-1.4"u8.ToArray()) };
        await Assert.ThrowsAsync<ArgumentException>(() => books.SaveAsync(Books.Expense(books), pdfs));
        var badId = Books.Expense(books);
        badId.OpId = "not/a/valid/id";
        await Assert.ThrowsAsync<ArgumentException>(() => books.SaveAsync(badId, []));
        Assert.Empty(books.Pending);

        var id = await SaveExpenseAsync(books);
        await books.WhenIdleAsync();
        var edit = Books.Expense(books, 99m);
        edit.OpId = id;
        await Assert.ThrowsAsync<InvalidOperationException>(() => books.SaveAsync(edit, []));
        Assert.False(await books.DiscardAsync(id));
        Assert.Equal(12.50m, books.FindPending(id)!.Amount);
    }

    [Fact]
    public async Task Discarding_a_draft_removes_it_and_its_photos()
    {
        await using var h = new EngineHarness();
        var books = await h.OpenLoadedAsync();
        var draft = await books.SaveDraftAsync([h.Photo()]);
        Assert.True(Directory.Exists(h.OpFolder(draft.Id)));

        Assert.True(await books.DiscardAsync(draft.Id));
        Assert.Null(books.FindPending(draft.Id));
        Assert.False(Directory.Exists(h.OpFolder(draft.Id)));
    }

    // Holds a file open for a moment from another thread, as a virus scanner does with a file just written.
    private static void HoldOpenBriefly(string file)
    {
        var handle = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        _ = Task.Delay(150).ContinueWith(_ => handle.Dispose(), TaskScheduler.Default);
    }

    [Fact]
    public async Task A_photo_another_program_holds_open_for_a_moment_does_not_stop_a_discard()
    {
        await using var h = new EngineHarness();
        var books = await h.OpenLoadedAsync();
        var draft = await books.SaveDraftAsync([h.Photo()]);

        HoldOpenBriefly(draft.Attachments[0]);
        Assert.True(await books.DiscardAsync(draft.Id));
        Assert.False(Directory.Exists(h.OpFolder(draft.Id)));
    }

    [Fact]
    public async Task An_item_whose_details_do_not_open_is_shown_with_its_photos_kept()
    {
        await using var h = new EngineHarness();
        var books = await h.OpenLoadedAsync();
        var draft = await books.SaveDraftAsync([h.Photo()]);
        await books.CloseAsync();

        File.WriteAllBytes(Path.Combine(h.OpFolder(draft.Id), OpStore.RecordFile), [1, 2, 3, 4]);
        var reopened = await h.OpenLoadedAsync();

        var item = reopened.FindPending(draft.Id)!;
        Assert.Equal(PendingState.Rejected, item.State);
        Assert.Equal(PendingCodes.Unreadable, item.Code);
        Assert.True(File.Exists(Assert.Single(item.Attachments)));
    }

    [Fact]
    public async Task Photos_from_a_save_cut_short_come_back_as_a_draft()
    {
        await using var h = new EngineHarness();
        var incoming = Path.Combine(h.Folder, "ops", ".incoming-abc123");
        Directory.CreateDirectory(incoming);
        File.Copy(h.Photo(), Path.Combine(incoming, "att-0123456789.jpg"));

        var books = await h.OpenLoadedAsync();

        var draft = books.FindPending("abc123")!;
        Assert.Equal(PendingState.Draft, draft.State);
        Assert.True(File.Exists(Assert.Single(draft.Attachments)));
        Assert.False(Directory.Exists(incoming));
    }

    [Fact]
    public void Waits_double_with_jitter_up_to_a_cap()
    {
        var baseDelay = TimeSpan.FromSeconds(30);
        var cap = TimeSpan.FromMinutes(15);

        Assert.Equal(TimeSpan.FromSeconds(15), Backoff.DelayFor(1, baseDelay, cap, 0));
        Assert.Equal(TimeSpan.FromSeconds(60), Backoff.DelayFor(2, baseDelay, cap, 1));
        Assert.Equal(cap, Backoff.DelayFor(30, baseDelay, cap, 1));

        var backoff = new Backoff(baseDelay, cap);
        var now = EngineHarness.Start;
        backoff.Failed(now, TimeSpan.FromHours(5), 0.5);
        Assert.True(backoff.IsWaiting(now.AddMinutes(59), forced: true));
        Assert.False(backoff.IsWaiting(now.AddHours(1).AddSeconds(1), forced: true));
    }
}
