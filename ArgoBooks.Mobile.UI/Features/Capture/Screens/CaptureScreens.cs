using System.Runtime.CompilerServices;
using ArgoBooks.Mobile.UI.Features.Capture.Drafts;
using ArgoBooks.Mobile.UI.Features.Capture.Editor;
using ArgoBooks.Mobile.UI.Features.Capture.Flow;
using ArgoBooks.Mobile.UI.Features.Capture.Model;
using ArgoBooks.Mobile.UI.Features.Capture.Photos;
using ArgoBooks.Mobile.UI.Features.Capture.Reading;
using ArgoBooks.Mobile.UI.Features.Capture.Sheets;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Screens;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Avalonia.Controls;

namespace ArgoBooks.Mobile.UI.Features.Capture.Screens;

/// <summary>The capture screens for the renderer, each built from the sample books with no scanner or network.</summary>
internal static class CaptureScreens
{
    [ModuleInitializer]
    internal static void Register()
    {
        ScreenCatalog.Register("capture-reading", ctx => Stage(ctx, SampleReceipts.Fuel, CaptureStage.Reading), "Reading a scanned receipt, photo on screen");
        ScreenCatalog.Register("capture-review", ctx => Review(ctx, SampleReceipts.Bistro, BistroRead()).Root, "Check receipt: pinned photo and the form read from it");
        ScreenCatalog.Register("capture-review-details", ctx => Scrolled(ctx, SampleReceipts.Bistro, BistroRead()), "Check receipt scrolled to tax, payment, category and items");
        ScreenCatalog.Register("capture-review-low-confidence-details", ctx => Scrolled(ctx, SampleReceipts.Hardware, HardwareRead()), "Faint receipt scrolled to the lower fields");
        ScreenCatalog.Register("capture-review-low-confidence", ctx => Review(ctx, SampleReceipts.Hardware, HardwareRead()).Root, "Faint receipt: Check and Needed marks, summary, GST number note");
        ScreenCatalog.Register("capture-review-duplicate", ctx => Review(ctx, SampleReceipts.Northline, NorthlineRead()).Root, "Possible duplicate of a booked expense");
        ScreenCatalog.Register("capture-review-amount-pad", ctx =>
        {
            var (root, editor) = Review(ctx, SampleReceipts.Bistro, BistroRead());
            editor.EditTotalCommand.Execute(null);
            return root;
        }, "Amount pad sheet over the review");
        ScreenCatalog.Register("capture-review-attach-suggestion", ctx => Review(ctx, SampleReceipts.ComputeHub, ComputeHubRead()).Root, "Receipt that matches an expense with no receipt");
        ScreenCatalog.Register("capture-offline-saved", ctx => Stage(ctx, SampleReceipts.Coffee, CaptureStage.Offline), "No connection: the photo is kept, Type it in or Finish later");
        ScreenCatalog.Register("capture-limit", ctx => Stage(ctx, SampleReceipts.Coffee, CaptureStage.LimitReached), "No reads left this month");
        ScreenCatalog.Register("capture-not-a-receipt", ctx => Stage(ctx, SampleReceipts.Coffee, CaptureStage.NotAReceipt), "The picture doesn't look like a receipt");
        ScreenCatalog.Register("capture-attach", ctx => Attach(ctx), "Scanned for an expense: attach the receipt to it");
        ScreenCatalog.Register("capture-seen-before", ctx => Seen(ctx), "The same file was added before");
        ScreenCatalog.Register("capture-import", ctx => Import(ctx), "Several files from Import: separate or pages of one, then Read now");
        ScreenCatalog.Register("capture-unavailable", ctx => Problem(ctx, CaptureStage.Unavailable), "The scanner isn't on this phone");
        ScreenCatalog.Register("capture-several", ctx =>
        {
            var root = Stage(ctx, SampleReceipts.Bistro, CaptureStage.Starting);
            _ = CaptureSheets.Instance.AskSeveralAsync(3, null);
            return root;
        }, "One receipt or several, after a scan of more than one page");
        ScreenCatalog.Register("capture-tips", ctx =>
        {
            var root = Problem(ctx, CaptureStage.Starting);
            _ = CaptureSheets.Instance.ShowTipsAsync();
            return root;
        }, "Scanning tips, shown once before the first scan");
        ScreenCatalog.Register("capture-photo-viewer", ctx =>
        {
            Preload(SampleReceipts.Bistro);
            return ctx.Page(new PhotoViewerPage(new PhotoSet([SampleReceipts.Bistro], 0)));
        }, "Full-screen receipt with pinch zoom");
        ScreenCatalog.Register("capture-drafts", ctx => DraftsScreen(ctx, empty: false), "Receipts to finish, oldest first");
        ScreenCatalog.Register("capture-drafts-empty", ctx => DraftsScreen(ctx, empty: true), "No receipts waiting");
        ScreenCatalog.Register("transaction-new-expense", ctx => Manual(ctx, expense: true, null).Root, "Add expense typed by hand");
        ScreenCatalog.Register("transaction-new-revenue", ctx => Manual(ctx, expense: false, "CUS-007").Root, "Add revenue for a customer, with their usual category");
        ScreenCatalog.Register("sheet-counterparty-picker", ctx =>
        {
            var (root, editor) = Review(ctx, SampleReceipts.Bistro, BistroRead());
            editor.PickCounterpartyCommand.Execute(null);
            return root;
        }, "Supplier picker: the receipt's match first, search, add new");
        ScreenCatalog.Register("sheet-category-picker", ctx =>
        {
            var (root, editor) = Review(ctx, SampleReceipts.Bistro, BistroRead());
            editor.PickCategoryCommand.Execute(null);
            return root;
        }, "Category picker: suggested, recent, then every category");
        ScreenCatalog.Register("sheet-tax-picker", ctx =>
        {
            var (root, editor) = Review(ctx, SampleReceipts.Bistro, BistroRead());
            editor.PickTaxCommand.Execute(null);
            return root;
        }, "Tax picker: as on the receipt, the usual rates, no tax");
    }

    private static CaptureDeps Deps(ScreenContext ctx, int? readsLeft = null) => new(ctx.Scanner, ctx.FilePicker, ctx.SharedFiles, ctx.Connectivity, ctx.Preferences,
        new PreviewReader(), new PreviewAllowance(readsLeft), new CaptureStore(Path.Combine(Path.GetTempPath(), "argo-capture-screens", "store", Guid.NewGuid().ToString("N"))),
        CaptureSheets.Instance, AppCaptureNav.Instance);

    private static PendingItem Draft(ScreenContext ctx, IReadOnlyList<string> files, string kind = PhoneOpKinds.ExpenseAdd, DateTime? created = null)
    {
        var at = created ?? ctx.Now.UtcDateTime.AddMinutes(-1);
        var item = new PendingItem
        {
            Id = Guid.NewGuid().ToString("N"),
            CompanyUid = ctx.Books.CompanyUid,
            Kind = kind,
            State = PendingState.Draft,
            CreatedAt = at,
            UpdatedAt = at,
            Attachments = files.ToList(),
            Title = Strings.ReceiptPhoto,
            Source = PhoneOpSources.Scan
        };
        ctx.Books.Put(item);
        return item;
    }

    private static CaptureRecord Record(PendingItem item, ReceiptRead? read) => new()
    {
        DraftId = item.Id,
        CompanyUid = item.CompanyUid,
        CreatedAt = item.CreatedAt,
        ReadState = read is null ? ReadState.NotRead : ReadState.Read,
        Read = read
    };

    private static void Preload(params string[] files)
    {
        foreach (var file in files)
            PhotoLoader.Load(file, ReceiptPhotos.DisplayWidth);
    }

    private static (Control Root, TransactionEditorViewModel Editor) Review(ScreenContext ctx, string photo, ReceiptRead read, Action<CaptureFlowPage>? then = null)
    {
        Preload(photo);
        var item = Draft(ctx, [photo]);
        var model = new CaptureFlowViewModel(new DraftStart(item.Id), Deps(ctx), ctx.Hub);
        model.ShowForPreview(item, Record(item, read), CaptureStage.Reading);
        model.OpenReviewForPreviewAsync().GetAwaiter().GetResult();
        var page = new CaptureFlowPage(model);
        then?.Invoke(page);
        var root = ctx.Page(page);
        return (root, model.Editor!);
    }

    private static Control Scrolled(ScreenContext ctx, string photo, ReceiptRead read)
    {
        var (root, _) = Review(ctx, photo, read, page => page.ScrollFormForPreview(700));
        return root;
    }

    private static Control Stage(ScreenContext ctx, string photo, CaptureStage stage)
    {
        Preload(photo);
        var item = Draft(ctx, [photo]);
        var model = new CaptureFlowViewModel(new DraftStart(item.Id), Deps(ctx), ctx.Hub);
        model.ShowForPreview(item, Record(item, null), stage);
        return ctx.Page(new CaptureFlowPage(model));
    }

    private static Control Problem(ScreenContext ctx, CaptureStage stage)
    {
        var model = new CaptureFlowViewModel(new ScanStart(), Deps(ctx), ctx.Hub);
        model.ShowStageForPreview(stage);
        return ctx.Page(new CaptureFlowPage(model));
    }

    private static Control Attach(ScreenContext ctx)
    {
        Preload(SampleReceipts.ComputeHub);
        var item = Draft(ctx, [SampleReceipts.ComputeHub], PhoneOpKinds.ReceiptAttach);
        var record = Record(item, null);
        record.AttachTo = "PUR-2025-035";
        record.AttachKind = "expense";
        var model = new CaptureFlowViewModel(new ScanStart("PUR-2025-035", "expense"), Deps(ctx), ctx.Hub);
        model.ShowForPreview(item, record, CaptureStage.Attach);
        return ctx.Page(new CaptureFlowPage(model));
    }

    private static Control Seen(ScreenContext ctx)
    {
        Preload(SampleReceipts.Northline);
        var item = Draft(ctx, [SampleReceipts.Northline]);
        var model = new CaptureFlowViewModel(new ImportStart([SampleReceipts.Northline]), Deps(ctx), ctx.Hub);
        model.ShowSeenForPreview(item, Record(item, null), new SeenFile { Hash = "sample", ItemId = "earlier", AddedAt = new DateTime(2026, 12, 3, 15, 0, 0, DateTimeKind.Utc) });
        return ctx.Page(new CaptureFlowPage(model));
    }

    private static Control Import(ScreenContext ctx)
    {
        string[] files = [SampleReceipts.Coffee, SampleReceipts.Fuel, SampleReceipts.Bistro];
        foreach (var file in files)
            PhotoLoader.Load(file, 300);
        var drafts = files.Select(f => Draft(ctx, [f])).ToList();
        var model = new CaptureFlowViewModel(new ImportStart(files), Deps(ctx), ctx.Hub);
        model.ShowImportForPreview(drafts);
        return ctx.Page(new CaptureFlowPage(model));
    }

    private static Control DraftsScreen(ScreenContext ctx, bool empty)
    {
        var records = new Dictionary<string, CaptureRecord>();
        if (!empty)
        {
            var today = ctx.Now.UtcDateTime;
            foreach (var file in new[] { SampleReceipts.Hardware, SampleReceipts.Fuel, SampleReceipts.Coffee, SampleReceipts.Bistro })
                PhotoLoader.Load(file, 160);
            var hardware = Draft(ctx, [SampleReceipts.Hardware], created: today.AddDays(-9));
            records[hardware.Id] = Record(hardware, HardwareRead());
            var fuel = Draft(ctx, [SampleReceipts.Fuel], created: today.AddDays(-3));
            records[fuel.Id] = Record(fuel, FuelRead());
            var coffee = Draft(ctx, [SampleReceipts.Coffee], created: today.AddDays(-1));
            records[coffee.Id] = Record(coffee, null);
            var bistro = Draft(ctx, [SampleReceipts.Bistro], created: today.AddHours(-2));
            var bistroRecord = Record(bistro, BistroRead());
            bistroRecord.Edits = new EditorState { Kind = "expense", Total = 50.74m, Date = new DateOnly(2026, 12, 21), CounterpartyName = "Harbourfront Bistro", CounterpartyId = "SUP-012" };
            records[bistro.Id] = bistroRecord;
        }
        var model = new DraftsViewModel(ctx.Hub, new CaptureStore(Path.Combine(Path.GetTempPath(), "argo-capture-screens", "store", Guid.NewGuid().ToString("N"))),
            CaptureSheets.Instance, AppCaptureNav.Instance);
        model.Apply(records);
        return ctx.Shell(Routes.Home, nav => nav.Push(new DraftsPage(model)));
    }

    private static (Control Root, TransactionEditorViewModel Editor) Manual(ScreenContext ctx, bool expense, string? counterpartyId)
    {
        var deps = Deps(ctx);
        var editor = new TransactionEditorViewModel(ctx.Hub, deps.Sheets, deps.Nav, deps.Store);
        editor.StartManual(expense, counterpartyId);
        return (ctx.Page(new TransactionPage(editor, deps)), editor);
    }

    private static ReceiptRead BistroRead() => new()
    {
        Supplier = "Harbourfront Bistro",
        Date = new DateOnly(2026, 12, 21),
        Subtotal = 44.90m,
        Tax = 5.84m,
        TaxLines = [new ReadTaxLine { Name = "HST", Amount = 5.84m, Percent = 13 }],
        Total = 50.74m,
        Currency = "CAD",
        PaymentMethod = "Credit Card",
        CardLast4 = "4421",
        ReceiptNumber = "4471",
        SupplierTaxNumber = "81442 7719 RT0001",
        Lines =
        [
            new ReadLine { Description = "Lunch special", Quantity = 2, UnitPrice = 18.50m, Total = 37.00m, Confidence = 0.96 },
            new ReadLine { Description = "Sparkling water", Quantity = 2, UnitPrice = 3.95m, Total = 7.90m, Confidence = 0.94 }
        ],
        Confidence = 0.95,
        SupplierConfidence = 0.97,
        DateConfidence = 0.95,
        TotalConfidence = 0.98,
        TaxConfidence = 0.95,
        HasExtras = true
    };

    private static ReceiptRead HardwareRead() => new()
    {
        Supplier = "Kingsway Hardware",
        Date = new DateOnly(2026, 12, 12),
        Subtotal = 130.44m,
        Tax = 15.65m,
        TaxLines = [new ReadTaxLine { Name = "GST", Amount = 6.52m, Percent = 5 }, new ReadTaxLine { Name = "PST", Amount = 9.13m, Percent = 7 }],
        Total = 146.09m,
        Currency = "CAD",
        PaymentMethod = "Debit Card",
        CardLast4 = "0187",
        Lines =
        [
            new ReadLine { Description = "Deck screws 2in", Quantity = 1, UnitPrice = 24.97m, Total = 24.97m, Confidence = 0.8 },
            new ReadLine { Description = "Exterior stain 3.7L", Quantity = 1, UnitPrice = 64.99m, Total = 64.99m, Confidence = 0.82 },
            new ReadLine { Description = "Brush set", Quantity = 1, UnitPrice = 18.49m, Total = 18.49m, Confidence = 0.55 },
            new ReadLine { Description = "Drop cloth", Quantity = 1, UnitPrice = 27.99m, Total = 27.99m, Confidence = 0.5 }
        ],
        Confidence = 0.6,
        SupplierConfidence = 0.62,
        DateConfidence = 0.45,
        TotalConfidence = 0.9,
        TaxConfidence = 0.6,
        ImageProblems = ["faint"],
        HasExtras = true
    };

    private static ReceiptRead NorthlineRead() => new()
    {
        Supplier = "Northline IT Services",
        Date = new DateOnly(2026, 11, 19),
        Subtotal = 300m,
        Tax = 39m,
        TaxLines = [new ReadTaxLine { Name = "HST", Amount = 39m, Percent = 13 }],
        Total = 339m,
        Currency = "CAD",
        PaymentMethod = "Credit Card",
        ReceiptNumber = "NL-20261119",
        Lines = [new ReadLine { Description = "Monthly support plan", Quantity = 1, UnitPrice = 300m, Total = 300m, Confidence = 0.95 }],
        Confidence = 0.95,
        SupplierConfidence = 0.96,
        DateConfidence = 0.95,
        TotalConfidence = 0.97,
        TaxConfidence = 0.95,
        HasExtras = true
    };

    private static ReceiptRead ComputeHubRead() => new()
    {
        Supplier = "ComputeHub Distributors",
        Date = new DateOnly(2026, 12, 17),
        Subtotal = 131.86m,
        Tax = 17.14m,
        TaxLines = [new ReadTaxLine { Name = "HST", Amount = 17.14m, Percent = 13 }],
        Total = 149m,
        Currency = "CAD",
        PaymentMethod = "Credit Card",
        CardLast4 = "2290",
        Lines = [new ReadLine { Description = "USB-C dock", Quantity = 1, UnitPrice = 131.86m, Total = 131.86m, Confidence = 0.93 }],
        Confidence = 0.93,
        SupplierConfidence = 0.95,
        DateConfidence = 0.95,
        TotalConfidence = 0.97,
        TaxConfidence = 0.93,
        HasExtras = true
    };

    private static ReceiptRead FuelRead() => new()
    {
        Supplier = "Petro Station 0457",
        Date = new DateOnly(2026, 12, 20),
        Tax = 7.16m,
        Total = 62.22m,
        Currency = "CAD",
        PaymentMethod = "Credit Card",
        Confidence = 0.9
    };

    /// <summary>Never reads anything; the screens set each stage themselves.</summary>
    private sealed class PreviewReader : IReceiptReader
    {
        public Task<ReadOutcome> ReadAsync(IReadOnlyList<string> files, bool fromScanner, CancellationToken ct = default) =>
            new TaskCompletionSource<ReadOutcome>().Task;
    }

    private sealed class PreviewAllowance(int? left) : IReadAllowance
    {
        public Task<int?> RemainingAsync(PhoneSnapshot? books) => Task.FromResult(left);

        public Task UsedOneAsync() => Task.CompletedTask;
    }
}
