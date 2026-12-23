using ArgoBooks.Core.Services;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Screens;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Avalonia.Controls;

namespace ArgoBooks.Mobile.UI.Features.Transactions;

/// <summary>The screenshot tool's Transactions screens, built on the sample books plus a few phone items.</summary>
internal static class TransactionsScreens
{
    private const string ValleyId = "PUR-2025-00121";
    private const string ValleyPhoneId = "7d41b2c0-phone-valley";
    private const string LakesideId = "9e03c6aa-phone-lakeside";

    internal static void Register()
    {
        ScreenCatalog.Register("transactions", ctx => List(ctx, Routes.Transactions), "Transactions tab, All");
        ScreenCatalog.Register("transactions-in", ctx => List(ctx, Routes.Transactions + "?segment=in"), "Money in");
        ScreenCatalog.Register("transactions-out", ctx => List(ctx, Routes.Transactions + "?segment=out"), "Money out");
        ScreenCatalog.Register("transactions-search", ctx => List(ctx, Routes.Transactions, vm => vm.SearchText = "computehub"), "Searching by name");
        ScreenCatalog.Register("transactions-filtered-empty", ctx => List(ctx, Routes.Transactions + "?segment=out&category=Loan%20Interest&receipt=with"),
            "Filters that match nothing");
        ScreenCatalog.Register("transactions-empty", ctx =>
        {
            var books = ctx.CopySnapshot();
            books.Lists.Transactions.Clear();
            ctx.Books.SetSnapshot(books);
            return List(ctx, Routes.Transactions);
        }, "A company with no transactions yet");
        ScreenCatalog.Register("transactions-with-pending", ctx =>
        {
            AddPhoneItems(ctx);
            return List(ctx, Routes.Transactions);
        }, "Phone items at the top of their day");
        ScreenCatalog.Register("transactions-first-sync", ctx =>
        {
            ctx.Books.SetSnapshot(null);
            ctx.Books.SetStatus(new SyncStatus { Online = true, WaitingForFirstSync = true, AsOf = ctx.Now.UtcDateTime });
            return ctx.Shell(Routes.Transactions);
        }, "Before the first copy of the books arrives");
        ScreenCatalog.Register("transactions-stale", ctx =>
        {
            var updated = ctx.Now.UtcDateTime.AddDays(-3);
            ctx.Books.SetStatus(new SyncStatus
            {
                Online = true,
                LastRefreshAt = ctx.Now.UtcDateTime,
                LastAttemptAt = ctx.Now.UtcDateTime,
                SnapshotGeneratedAt = updated,
                BooksUpdatedAt = updated,
                ComputerLastSeenAt = updated,
                Stale = true,
                AsOf = ctx.Now.UtcDateTime
            });
            return ctx.Shell(Routes.Transactions);
        }, "Books not updated for three days");

        ScreenCatalog.Register("transaction-detail-expense", ctx =>
        {
            AddValleyHardware(ctx);
            return ctx.Shell(Routes.Transactions, nav => nav.Open(Routes.Transaction(ValleyId)));
        }, "Expense scanned on this phone: lines, two taxes, photo");
        ScreenCatalog.Register("transaction-detail-expense-end", ctx =>
        {
            AddValleyHardware(ctx);
            return ctx.Shell(Routes.Transactions, nav => ScrollToEnd(nav, Routes.Transaction(ValleyId)));
        }, "The same expense scrolled to its receipt");
        ScreenCatalog.Register("transaction-detail-pending-needs-a-look-end", ctx =>
        {
            AddPhoneItems(ctx);
            return ctx.Shell(Routes.Transactions, nav => ScrollToEnd(nav, Routes.Pending(LakesideId)));
        }, "The same phone expense scrolled to its photo");
        ScreenCatalog.Register("transaction-detail-revenue", ctx =>
        {
            SetFreshStatus(ctx);
            return ctx.Shell(Routes.Transactions, nav => nav.Open(Routes.Transaction("SAL-2025-043")));
        }, "Sale from an invoice with GST and PST");
        ScreenCatalog.Register("transaction-detail-refund", ctx =>
        {
            SetFreshStatus(ctx);
            return ctx.Shell(Routes.Transactions, nav => nav.Open(Routes.Transaction("PUR-2026-00041")));
        }, "A supplier refund");
        ScreenCatalog.Register("transaction-detail-on-computer", ctx =>
        {
            SetFreshStatus(ctx);
            return ctx.Shell(Routes.Transactions, nav => nav.Open(Routes.Transaction("PUR-2025-034")));
        }, "Receipt kept on the computer");
        ScreenCatalog.Register("transaction-detail-pending-needs-a-look", ctx =>
        {
            AddPhoneItems(ctx);
            return ctx.Shell(Routes.Transactions, nav => nav.Open(Routes.Pending(LakesideId)));
        }, "Phone expense the computer sent back");
        ScreenCatalog.Register("transaction-detail-pending-sent", ctx =>
        {
            AddPhoneItems(ctx);
            return ctx.Shell(Routes.Transactions, nav => nav.Open(Routes.Pending("5b8e1f20-phone-rent")));
        }, "Phone expense waiting for the computer");

        ScreenCatalog.Register("sheet-filters", ctx =>
        {
            SetFreshStatus(ctx);
            return ctx.Shell(Routes.Transactions + "?segment=out&period=this-year", nav =>
            {
                if (nav.CurrentPage is TransactionsPage page)
                    page.Model.OpenFiltersCommand.Execute(null);
            });
        }, "Every filter in one sheet");
        ScreenCatalog.Register("sheet-period-range", ctx =>
        {
            SetFreshStatus(ctx);
            return ctx.Shell(Routes.Transactions, nav =>
            {
                if (nav.CurrentPage is not TransactionsPage page)
                    return;
                var vm = page.Model;
                var today = vm.Today;
                var model = new RangeSheetModel(new DayRange(new DateOnly(today.Year, today.Month, 1), today), today,
                    range => vm.Count(vm.Filter with { Period = PeriodChoice.Custom, Custom = range }), weekStartsMonday: false);
                var sheet = new RangeSheet(model);
                _ = MobileApp.Sheets.ShowAsync(sheet, sheet.SheetOptions);
            });
        }, "Custom dates calendar");

        ScreenCatalog.Register("viewer", ctx =>
        {
            ReceiptPhotos.LoadAtOnce = true;
            var photos = Photos();
            return ctx.Shell(Routes.Transactions, nav => nav.Open(TransactionRoutes.Viewer + "?start=0", photos));
        }, "Full-screen receipt photos");
    }

    private static Control List(ScreenContext ctx, string route, Action<TransactionsViewModel>? then = null)
    {
        if (ctx.Books.Snapshot is not null)
            SetFreshStatus(ctx);
        return ctx.Shell(route, nav =>
        {
            if (then is not null && nav.CurrentPage is TransactionsPage page)
                then(page.Model);
        });
    }

    private static void ScrollToEnd(Navigator nav, string route)
    {
        nav.Open(route);
        if (nav.CurrentPage is TransactionDetailPage page)
            page.LayoutUpdated += (_, _) => page.ScrollViewer?.ScrollToEnd();
    }

    private static void SetFreshStatus(ScreenContext ctx) => ctx.Books.SetStatus(Status(ctx, ctx.Now.UtcDateTime.AddMinutes(-2)));

    private static SyncStatus Status(ScreenContext ctx, DateTime booksUpdated)
    {
        var now = ctx.Now.UtcDateTime;
        return new SyncStatus
        {
            Online = true,
            LastRefreshAt = now,
            LastAttemptAt = now,
            SnapshotGeneratedAt = booksUpdated,
            BooksUpdatedAt = booksUpdated,
            ComputerLastSeenAt = booksUpdated,
            ServerQueueCount = 0,
            AsOf = now
        };
    }

    /// <summary>The two sample receipts in the repository's TestData folder, found by walking up from the tool.</summary>
    private static IReadOnlyList<string> Photos()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "TestData", "Receipts")))
            dir = dir.Parent;
        if (dir is null)
            return [];
        var folder = Path.Combine(dir.FullName, "TestData", "Receipts");
        return [Path.Combine(folder, "receipt_photo.jpg"), Path.Combine(folder, "receipt_scan.png")];
    }

    private static PendingItem Item(ScreenContext ctx, string id, string kind, PendingState state, TransactionAddData? data, string title,
        DateTimeOffset created, string? source = PhoneOpSources.Manual, IReadOnlyList<string>? attachments = null,
        string? code = null, string? error = null, PhoneOpResult? result = null, DateTimeOffset? sent = null)
    {
        var op = data is null ? null : ctx.Books.CreateOp(kind, data);
        if (op is not null)
        {
            op.OpId = id;
            op.CreatedAt = created.UtcDateTime;
        }
        var sentAt = sent ?? (state is PendingState.Sent or PendingState.Booked or PendingState.Rejected or PendingState.Held ? created.AddMinutes(1) : null);
        return new PendingItem
        {
            Id = id,
            CompanyUid = ctx.Books.CompanyUid,
            Kind = kind,
            State = state,
            CreatedAt = created.UtcDateTime,
            UpdatedAt = (sentAt ?? created).UtcDateTime,
            LastAttemptAt = sentAt?.UtcDateTime,
            Attempts = sentAt is null ? 0 : 1,
            SentAt = sentAt?.UtcDateTime,
            BookedAt = state == PendingState.Booked ? (result?.At ?? sentAt?.UtcDateTime) : null,
            Code = code,
            Error = error,
            Op = op,
            Result = result,
            Title = title,
            Amount = data?.Total,
            Date = data?.Date,
            Source = source,
            Attachments = attachments ?? []
        };
    }

    private static DateTimeOffset At(ScreenContext ctx, int daysAgo, int hour, int minute)
    {
        var local = ctx.Now.Date.AddDays(-daysAgo).AddHours(hour).AddMinutes(minute);
        return new DateTimeOffset(local, ctx.Now.Offset);
    }

    private static void AddPhoneItems(ScreenContext ctx)
    {
        ReceiptPhotos.LoadAtOnce = true;
        SetFreshStatus(ctx);
        var photos = Photos();
        var today = DateOnly.FromDateTime(ctx.Now.Date);
        var items = new List<PendingItem>
        {
            Item(ctx, "a1c90d55-phone-draft", PhoneOpKinds.ExpenseAdd, PendingState.Draft, null, PendingDescriber.DraftTitle,
                At(ctx, 0, 9, 38), PhoneOpSources.Scan, photos.Skip(1).Take(1).ToList()),
            Item(ctx, "c2f7e810-phone-valley", PhoneOpKinds.ExpenseAdd, PendingState.Ready, Expense(today, null, "Valley Home Hardware",
                "Tools for the workshop", "CreditCard", 216.43m, [("GST", 10.82m, 5m), ("PST", 15.15m, 7m)], 242.40m),
                "Valley Home Hardware", At(ctx, 0, 9, 31), PhoneOpSources.Scan, photos.Take(1).ToList()),
            Item(ctx, "e4d2a7b9-phone-sale", PhoneOpKinds.RevenueAdd, PendingState.Sending, Expense(today, null, "Nicole Garcia",
                "Network setup, 4 hours", "BankTransfer", 480m, [], 480m), "Nicole Garcia", At(ctx, 0, 8, 52)),
            Item(ctx, "5b8e1f20-phone-rent", PhoneOpKinds.ExpenseAdd, PendingState.Sent, Expense(today.AddDays(-1), "SUP-009",
                "Lakeshore Property Management", "January rent", "BankTransfer", 2150m, [], 2150m),
                "Lakeshore Property Management", At(ctx, 1, 16, 5)),
            Item(ctx, "0f6a3d41-phone-datastream", PhoneOpKinds.ExpenseAdd, PendingState.Rejected, Expense(today.AddDays(-4), "SUP-003",
                "DataStream Supply", "Patch cables and keystones", "CreditCard", 284.29m, [("HST", 34.11m, 13m)], 318.40m),
                "DataStream Supply", At(ctx, 3, 14, 20), code: PhoneOpCodes.NotFound,
                error: "That supplier was removed from your books. Pick another supplier and send it again."),
            Item(ctx, LakesideId, PhoneOpKinds.ExpenseAdd, PendingState.Rejected, Lakeside(), "Lakeside Roasters Cafe", At(ctx, 1, 8, 54),
                PhoneOpSources.Scan, photos.Skip(1).Take(1).ToList(), PhoneOpCodes.Conflict,
                "That date is in a sales tax return that's already filed. Change the date and send it again."),
            Item(ctx, "3f2a9c1e-phone-sample", PhoneOpKinds.ExpenseAdd, PendingState.Booked, Expense(new DateOnly(2026, 12, 18), "SUP-002",
                "ComputeHub Distributors", "Returned laptop", "CreditCard", -79.64m, [], -79.64m), "ComputeHub Distributors", At(ctx, 5, 11, 0),
                result: new PhoneOpResult { Status = PhoneOpStatus.Booked, RecordKind = PhoneRecordKinds.Expense, RecordId = "PUR-2026-00041", At = At(ctx, 4, 9, 0).UtcDateTime })
        };
        items.Sort((a, b) => b.CreatedAt.CompareTo(a.CreatedAt));
        ctx.Books.SetPending(items);
    }

    private static TransactionAddData Lakeside() => new()
    {
        Date = new DateOnly(2025, 9, 3),
        CounterpartyName = "Lakeside Roasters Cafe",
        Description = "Coffee with a client",
        PaymentMethod = "DebitCard",
        Lines =
        [
            new PhoneLine { Description = "Latte 16oz", Quantity = 1, UnitPrice = 5.75m },
            new PhoneLine { Description = "Americano 12oz", Quantity = 1, UnitPrice = 3.95m },
            new PhoneLine { Description = "Blueberry muffin", Quantity = 1, UnitPrice = 3.85m },
            new PhoneLine { Description = "Breakfast wrap", Quantity = 1, UnitPrice = 8.95m }
        ],
        Subtotal = 22.50m,
        TaxLines = [new ScannedTaxLine("GST", 1.13m, 5m)],
        Tax = 1.13m,
        Total = 23.63m,
        ReceiptNumber = "0912-4471",
        Notes = "Met Priya about the spring network upgrade."
    };

    private static TransactionAddData Expense(DateOnly date, string? counterpartyId, string name, string description, string method,
        decimal subtotal, (string Name, decimal Amount, decimal Percent)[] taxes, decimal total) => new()
    {
        Date = date,
        CounterpartyId = counterpartyId,
        CounterpartyName = name,
        Description = description,
        PaymentMethod = method,
        Lines = [new PhoneLine { Description = description, Quantity = 1, UnitPrice = subtotal }],
        Subtotal = subtotal,
        TaxLines = taxes.Select(t => new ScannedTaxLine(t.Name, t.Amount, t.Percent)).ToList(),
        Tax = taxes.Sum(t => t.Amount),
        Total = total
    };

    /// <summary>The Valley Home Hardware receipt, scanned on this phone and booked by the computer.</summary>
    private static void AddValleyHardware(ScreenContext ctx)
    {
        ReceiptPhotos.LoadAtOnce = true;
        SetFreshStatus(ctx);
        var books = ctx.CopySnapshot();
        books.Lists.Suppliers.Add(new SnapSupplier { Id = "SUP-013", Name = "Valley Home Hardware" });
        var category = books.Lists.Categories.FirstOrDefault(c => c.Name == "Equipment and Vehicles");
        var lines = new (string Description, decimal Quantity, decimal Price)[]
        {
            ("Cordless Drill 20V", 1, 129.00m), ("Drill Bit Set 29pc", 1, 34.99m), ("Wood Glue 500ml", 1, 9.49m),
            ("Clamp 12in", 2, 13.99m), ("Masking Tape", 3, 4.99m)
        };
        books.Lists.Transactions.Insert(0, new SnapTransaction
        {
            Id = ValleyId,
            Kind = SnapTransactionKind.Expense,
            Date = new DateOnly(2025, 9, 8),
            Description = "Workshop tools",
            CounterpartyId = "SUP-013",
            CounterpartyName = "Valley Home Hardware",
            CategoryId = category?.Id,
            CategoryName = category?.Name ?? "Equipment and Vehicles",
            Lines = lines.Select(l => new SnapLine
            {
                Description = l.Description, Quantity = l.Quantity, UnitPrice = l.Price, Amount = l.Quantity * l.Price
            }).ToList(),
            Subtotal = 216.43m,
            Tax = 25.97m,
            Total = 242.40m,
            TaxParts = [new SnapTaxPart { Name = "GST", Percent = 5, Amount = 10.82m }, new SnapTaxPart { Name = "PST", Percent = 7, Amount = 15.15m }],
            Currency = books.Company.Currency.Code,
            OriginalTotal = 242.40m,
            PaymentMethod = "CreditCard",
            PaymentMethodLabel = "Credit Card",
            IsPaid = true,
            Notes = "Drill and clamps for the new server rack shelving.",
            PhoneUid = ValleyPhoneId
        });
        ctx.Books.SetSnapshot(books);
        var data = Expense(new DateOnly(2025, 9, 8), "SUP-013", "Valley Home Hardware", "Workshop tools", "CreditCard", 216.43m,
            [("GST", 10.82m, 5m), ("PST", 15.15m, 7m)], 242.40m);
        ctx.Books.SetPending(
        [
            Item(ctx, ValleyPhoneId, PhoneOpKinds.ExpenseAdd, PendingState.Booked, data, "Valley Home Hardware", At(ctx, 2, 11, 15),
                PhoneOpSources.Scan, Photos().Take(1).ToList(),
                result: new PhoneOpResult { Status = PhoneOpStatus.Booked, RecordKind = PhoneRecordKinds.Expense, RecordId = ValleyId, At = At(ctx, 2, 11, 40).UtcDateTime })
        ]);
    }
}
