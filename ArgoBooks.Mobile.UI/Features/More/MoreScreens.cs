using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Screens;
using ArgoBooks.Shared.Mobile;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Mobile.UI.Features.More;

/// <summary>The renderer's screens for the More tab, settings, sync and activity, and companies.</summary>
internal static class MoreScreens
{
    internal static void Register()
    {
        ScreenCatalog.Register("more", ctx =>
        {
            Fresh(ctx);
            ctx.Books.SetPending(MoreSamples.Waiting(ctx));
            return ctx.Shell(Routes.More);
        }, "The More tab: company and plan, record sections with counts, sync, companies, settings, help");

        ScreenCatalog.Register("more-first-sync", ctx =>
        {
            ctx.Books.SetSnapshot(null);
            ctx.Books.SetStatus(new SyncStatus { Online = true, WaitingForFirstSync = true, AsOf = ctx.Now.UtcDateTime });
            return ctx.Shell(Routes.More);
        }, "More right after pairing, before the first books arrive");

        ScreenCatalog.Register("more-revoked", ctx =>
        {
            var now = ctx.Now.UtcDateTime;
            ctx.Books.SetStatus(new SyncStatus
            {
                Online = true, Revoked = true, BooksUpdatedAt = now.AddDays(-2), ComputerLastSeenAt = now.AddDays(-2),
                LastRefreshAt = now, AsOf = now
            });
            return ctx.Shell(Routes.More);
        }, "More when the computer disconnected this phone");

        ScreenCatalog.Register("settings", ctx =>
        {
            Fresh(ctx);
            UseFreePlan(ctx);
            UseScans(3);
            return ctx.Shell(Routes.More, nav => nav.Open(Routes.Settings));
        }, "Settings: app lock, theme, hide amounts, photos on mobile data, AI reads this month, about, remove");

        ScreenCatalog.Register("settings-lock-off", ctx =>
        {
            Fresh(ctx);
            ctx.Preferences.SetBool(PhoneSettings.LockEnabledKey, false);
            ctx.Preferences.SetBool(PhoneSettings.PhotosOnMobileDataKey, false);
            UseFreePlan(ctx);
            UseScans(10);
            return ctx.Shell(Routes.More, nav => nav.Open(Routes.Settings));
        }, "Settings with the lock off, photos on Wi-Fi only and every AI read used");

        ScreenCatalog.Register("sheet-lock-after", ctx =>
        {
            Fresh(ctx);
            return ctx.Shell(Routes.More, nav =>
            {
                nav.Open(Routes.Settings);
                _ = ChoiceSheet.PickIndexAsync("Lock after", PhoneSettings.LockAfterChoices.Select(PhoneSettings.LockAfterText).ToList(), 1);
            });
        }, "The Lock after choices");

        ScreenCatalog.Register("sheet-confirm-remove", ctx =>
        {
            Fresh(ctx);
            ctx.Books.SetPending(MoreSamples.Waiting(ctx));
            return ctx.Shell(Routes.More, nav =>
            {
                nav.Open(Routes.Settings);
                _ = ConfirmSheet.ShowAsync(CompanyRemoval.Confirmation(ctx.Books, isCurrent: true));
            });
        }, "Removing the phone while two items haven't reached the computer");

        ScreenCatalog.Register("sheet-confirm-remove-clear", ctx =>
        {
            Fresh(ctx);
            return ctx.Shell(Routes.More, nav =>
            {
                nav.Open(Routes.Settings);
                _ = ConfirmSheet.ShowAsync(CompanyRemoval.Confirmation(ctx.Books, isCurrent: true));
            });
        }, "Removing the phone with nothing waiting");
        ScreenCatalog.Register("activity", ctx =>
        {
            Fresh(ctx);
            ctx.Books.SetPending([.. MoreSamples.Waiting(ctx), .. MoreSamples.Sent(ctx), .. MoreSamples.Booked(ctx)]);
            return ctx.Shell(Routes.More, nav => nav.Open(MoreRoutes.Activity));
        }, "Sync and activity: online, freshness, items waiting and items in the books");

        ScreenCatalog.Register("activity-needs-a-look", ctx =>
        {
            Fresh(ctx);
            ctx.Books.SetPending([.. MoreSamples.NeedALook(ctx), .. MoreSamples.Waiting(ctx).Take(1)]);
            return ctx.Shell(Routes.More, nav => nav.Open(MoreRoutes.Activity));
        }, "Items that need a look, with their messages and Edit, Retry and Discard");

        ScreenCatalog.Register("activity-older-copy", ctx =>
        {
            var now = ctx.Now.UtcDateTime;
            ctx.Books.SetStatus(new SyncStatus
            {
                Online = true, LastRefreshAt = now, BooksUpdatedAt = now.AddMinutes(-20), ComputerLastSeenAt = now.AddMinutes(-2),
                OlderCopy = true, OlderCopyGeneratedAt = now.AddDays(-9), AsOf = now
            });
            ctx.Books.SetPending(MoreSamples.Booked(ctx).Take(2).ToList());
            return ctx.Shell(Routes.More, nav => nav.Open(MoreRoutes.Activity));
        }, "The computer sent an older copy of the books: use it or keep the newer one");

        ScreenCatalog.Register("activity-offline", ctx =>
        {
            Fresh(ctx, minutesAgo: 95, online: false);
            ctx.Books.SetPending(MoreSamples.Waiting(ctx));
            return ctx.Shell(Routes.More, nav => nav.Open(MoreRoutes.Activity));
        }, "Sync and activity with no connection and two items waiting to send");

        ScreenCatalog.Register("activity-revoked", ctx =>
        {
            var now = ctx.Now.UtcDateTime;
            ctx.Books.SetStatus(new SyncStatus
            {
                Online = true, Revoked = true, BooksUpdatedAt = now.AddDays(-2), ComputerLastSeenAt = now.AddDays(-2), LastRefreshAt = now, AsOf = now
            });
            ctx.Books.SetPending(MoreSamples.Waiting(ctx));
            return ctx.Shell(Routes.More, nav => nav.Open(MoreRoutes.Activity));
        }, "The computer disconnected this phone; items wait until it pairs again");

        ScreenCatalog.Register("activity-empty", ctx =>
        {
            Fresh(ctx);
            return ctx.Shell(Routes.More, nav => nav.Open(MoreRoutes.Activity));
        }, "Sync and activity with nothing made on this phone");

        ScreenCatalog.Register("sheet-discard", ctx =>
        {
            Fresh(ctx);
            ctx.Books.SetPending(MoreSamples.NeedALook(ctx));
            return ctx.Shell(Routes.More, nav =>
            {
                nav.Open(MoreRoutes.Activity);
                _ = ConfirmSheet.ShowAsync(new ConfirmRequest("Discard this payment?", ActivityViewModel.DiscardWords, "Discard"));
            });
        }, "Confirming a discard");

        ScreenCatalog.Register("companies", ctx =>
        {
            Fresh(ctx);
            ctx.Books.SetPending(MoreSamples.Waiting(ctx));
            var second = Company(ctx, "uid-maple", "Maple Street Bakery");
            second.SetStatus(new SyncStatus { Online = true, BooksUpdatedAt = ctx.Now.UtcDateTime.AddHours(-3), AsOf = ctx.Now.UtcDateTime });
            var third = Company(ctx, "uid-north", "Northside Rentals");
            third.SetStatus(new SyncStatus { Online = true, Revoked = true, BooksUpdatedAt = ctx.Now.UtcDateTime.AddDays(-12), AsOf = ctx.Now.UtcDateTime });
            return ctx.Shell(Routes.More, nav => nav.Open(MoreRoutes.Companies));
        }, "Three paired companies: the current one, one fresh from 3 hours ago, one disconnected");

        ScreenCatalog.Register("sheet-company-actions", ctx =>
        {
            Fresh(ctx);
            Company(ctx, "uid-maple", "Maple Street Bakery");
            return ctx.Shell(Routes.More, nav =>
            {
                nav.Open(MoreRoutes.Companies);
                _ = ActionSheet.ShowAsync("Maple Street Bakery",
                    [new SheetAction("Switch to this company", Icons.SwapVert), new SheetAction("Remove from this phone", Icons.Logout, "Your computer keeps everything")]);
            });
        }, "The actions for a company that isn't the current one");

        ScreenCatalog.Register("about", ctx => ctx.Shell(Routes.More, nav => nav.Open(MoreRoutes.About)), "About Argo Books: version and links");

        ScreenCatalog.Register("privacy", ctx => ctx.Shell(Routes.More, nav => nav.Open(MoreRoutes.Privacy)), "How the phone keeps the books private");
    }

    /// <summary>Books fresh from the computer 4 minutes ago, on the renderer's fixed clock.</summary>
    internal static void Fresh(ScreenContext ctx, int minutesAgo = 4, bool online = true)
    {
        var now = ctx.Now.UtcDateTime;
        ctx.Books.SetStatus(new SyncStatus
        {
            Online = online,
            LastRefreshAt = online ? now : now.AddMinutes(-minutesAgo),
            LastAttemptAt = now,
            SnapshotGeneratedAt = ctx.Books.Snapshot?.GeneratedAt,
            BooksUpdatedAt = now.AddMinutes(-minutesAgo),
            ComputerLastSeenAt = now.AddMinutes(-minutesAgo),
            ServerQueueCount = 0,
            AsOf = now
        });
    }

    /// <summary>Adds another paired company with no books yet, keeping the sample one current.</summary>
    private static FakeBooks Company(ScreenContext ctx, string uid, string name)
    {
        var books = new FakeBooks(null, uid, name);
        ctx.Hub.Add(books);
        return books;
    }

    /// <summary>Puts the sample company on the free plan, whose AI reads Settings counts.</summary>
    private static void UseFreePlan(ScreenContext ctx)
    {
        var books = ctx.CopySnapshot();
        books.Company.Plan = SnapPlans.Free;
        ctx.Books.SetSnapshot(books);
    }

    /// <summary>Records AI receipt reads this month in the fresh fake secure store.</summary>
    private static void UseScans(int count)
    {
        for (var i = 0; i < count; i++)
            ScanUsageStore.IncrementAsync(MobileApp.SecureStore).GetAwaiter().GetResult();
    }
}

/// <summary>Items made on the phone for the renders, timed from the renderer's clock so every run looks the same.</summary>
internal static class MoreSamples
{
    public static IReadOnlyList<PendingItem> Waiting(ScreenContext ctx)
    {
        var books = ctx.Books;
        var snapshot = books.Snapshot;
        var now = ctx.Now.UtcDateTime;
        var today = snapshot?.Today ?? DateOnly.FromDateTime(ctx.Now.LocalDateTime);
        var supplier = snapshot?.Lists.Suppliers.FirstOrDefault();
        return
        [
            Item(books, PhoneOpKinds.ExpenseAdd, new TransactionAddData
            {
                Date = today, CounterpartyId = supplier?.Id, CounterpartyName = supplier?.Name ?? "Staples", Description = "Office supplies",
                Subtotal = 37.66m, Tax = 4.52m, Total = 42.18m, PaymentMethod = "CreditCard", Source = PhoneOpSources.Scan
            }, PendingState.Ready, now.AddMinutes(-12), "w-expense", source: PhoneOpSources.Scan),
            Item(books, PhoneOpKinds.TripAdd, new TripAddData
            {
                Date = today, WhereTo = "Client site", Purpose = "Site visit", Distance = 42.5m
            }, PendingState.Ready, now.AddMinutes(-35), "w-trip")
        ];
    }

    public static IReadOnlyList<PendingItem> Sent(ScreenContext ctx)
    {
        var books = ctx.Books;
        var snapshot = books.Snapshot;
        var now = ctx.Now.UtcDateTime;
        var today = snapshot?.Today ?? DateOnly.FromDateTime(ctx.Now.LocalDateTime);
        var customer = snapshot?.Lists.Customers.FirstOrDefault();
        return
        [
            Item(books, PhoneOpKinds.RevenueAdd, new TransactionAddData
            {
                Date = today, CounterpartyId = customer?.Id, CounterpartyName = customer?.Name ?? "Walk-in customer", Description = "Consulting",
                Subtotal = 350m, Total = 350m, PaymentMethod = "BankTransfer", Source = PhoneOpSources.Manual
            }, PendingState.Sent, now.AddHours(-2), "s-revenue", source: PhoneOpSources.Manual)
        ];
    }

    public static IReadOnlyList<PendingItem> Booked(ScreenContext ctx)
    {
        var books = ctx.Books;
        var snapshot = books.Snapshot;
        var now = ctx.Now.UtcDateTime;
        var today = snapshot?.Today ?? DateOnly.FromDateTime(ctx.Now.LocalDateTime);
        var customer = snapshot?.Lists.Customers.Skip(1).FirstOrDefault() ?? snapshot?.Lists.Customers.FirstOrDefault();
        var invoice = snapshot?.Lists.Invoices.FirstOrDefault(i => !i.IsOpen) ?? snapshot?.Lists.Invoices.FirstOrDefault();
        return
        [
            Item(books, PhoneOpKinds.PaymentRecord, new PaymentRecordData
            {
                InvoiceId = invoice?.Id ?? "inv-1", Date = today.AddDays(-1), Amount = 480m, PaymentMethod = "BankTransfer"
            }, PendingState.Booked, now.AddDays(-1).AddHours(-3), "b-payment",
                result: new PhoneOpResult { Status = PhoneOpStatus.Booked, RecordKind = PhoneRecordKinds.Payment, Message = "Added to the invoice's payments.", At = now.AddDays(-1) }),
            Item(books, PhoneOpKinds.ExpenseAdd, new TransactionAddData
            {
                Date = today.AddDays(-2), CounterpartyName = "Shell", Description = "Fuel", Subtotal = 61.90m, Tax = 3.10m, Total = 65.00m,
                PaymentMethod = "DebitCard", Source = PhoneOpSources.Scan
            }, PendingState.Booked, now.AddDays(-2).AddHours(-1), "b-expense", source: PhoneOpSources.Scan,
                result: new PhoneOpResult { Status = PhoneOpStatus.Booked, RecordKind = PhoneRecordKinds.Expense, RecordId = "tx-shell", Message = "Added to your expenses.", At = now.AddDays(-2) }),
            Item(books, PhoneOpKinds.InvoiceCreate, new InvoiceCreateData
            {
                CustomerId = customer?.Id, IssueDate = today.AddDays(-4), DueDate = today.AddDays(26), Send = true,
                Lines = [new PhoneLine { Description = "Website design", Quantity = 1, UnitPrice = 1200m }],
                PhoneEstimate = new PhoneEstimate { Subtotal = 1200m, Tax = 156m, Total = 1356m }
            }, PendingState.Booked, now.AddDays(-4), "b-invoice",
                result: new PhoneOpResult { Status = PhoneOpStatus.Booked, RecordKind = PhoneRecordKinds.Invoice, RecordId = invoice?.Id, Message = "Added as an invoice and sent.", At = now.AddDays(-4) })
        ];
    }

    public static IReadOnlyList<PendingItem> NeedALook(ScreenContext ctx)
    {
        var books = ctx.Books;
        var snapshot = books.Snapshot;
        var now = ctx.Now.UtcDateTime;
        var today = snapshot?.Today ?? DateOnly.FromDateTime(ctx.Now.LocalDateTime);
        var customer = snapshot?.Lists.Customers.FirstOrDefault();
        var invoice = snapshot?.Lists.Invoices.FirstOrDefault(i => i.IsOpen) ?? snapshot?.Lists.Invoices.FirstOrDefault();
        return
        [
            Item(books, PhoneOpKinds.PaymentRecord, new PaymentRecordData
            {
                InvoiceId = invoice?.Id ?? "inv-1", Date = today, Amount = (invoice?.Balance ?? 120m) + 50m, PaymentMethod = "BankTransfer"
            }, PendingState.Rejected, now.AddHours(-5), "n-payment",
                result: new PhoneOpResult { Status = PhoneOpStatus.Rejected, Code = PhoneOpCodes.Overpayment, Message = "The payment is more than what is left to pay on this invoice.", At = now.AddHours(-4) }),
            Item(books, PhoneOpKinds.InvoiceCreate, new InvoiceCreateData
            {
                CustomerId = customer?.Id, IssueDate = today.AddDays(-1), DueDate = today.AddDays(29), Send = true,
                Lines = [new PhoneLine { Description = "Monthly bookkeeping", Quantity = 1, UnitPrice = 450m }],
                PhoneEstimate = new PhoneEstimate { Subtotal = 450m, Tax = 58.50m, Total = 508.50m }
            }, PendingState.Held, now.AddDays(-1), "n-invoice",
                result: new PhoneOpResult { Status = PhoneOpStatus.Held, Code = PhoneOpCodes.UnsupportedKind, Message = "Your computer needs a newer version of Argo Books to add this.", At = now.AddDays(-1) }),
            Item(books, null, PendingState.Draft, now.AddMinutes(-3), "n-draft", PhoneOpSources.Scan)
        ];
    }

    private static PendingItem Item<T>(FakeBooks books, string kind, T data, PendingState state, DateTime createdUtc, string id,
        string? source = null, PhoneOpResult? result = null)
    {
        var op = books.CreateOp(kind, data);
        op.OpId = id;
        op.CreatedAt = createdUtc;
        if (result is not null)
            result.OpId = id;
        return Build(books, kind, op, state, createdUtc, id, source, result);
    }

    private static PendingItem Item(FakeBooks books, PhoneOp? op, PendingState state, DateTime createdUtc, string id, string? source) =>
        Build(books, PhoneOpKinds.ExpenseAdd, op, state, createdUtc, id, source, null);

    private static PendingItem Build(FakeBooks books, string kind, PhoneOp? op, PendingState state, DateTime createdUtc, string id, string? source, PhoneOpResult? result)
    {
        var (title, amount, date) = PendingDescriber.Describe(kind, op, books.Snapshot);
        var settled = state is PendingState.Sent or PendingState.Booked or PendingState.Rejected or PendingState.Held;
        return new PendingItem
        {
            Id = id,
            CompanyUid = books.CompanyUid,
            Kind = kind,
            State = state,
            CreatedAt = createdUtc,
            UpdatedAt = result?.At ?? createdUtc,
            LastAttemptAt = settled ? createdUtc : null,
            SentAt = settled ? createdUtc : null,
            BookedAt = state == PendingState.Booked ? result?.At : null,
            Code = result?.Status is PhoneOpStatus.Rejected or PhoneOpStatus.Held ? result.Code : null,
            Error = result?.Status is PhoneOpStatus.Rejected or PhoneOpStatus.Held ? result.Message : null,
            Op = op,
            Result = result,
            Title = title,
            Amount = amount,
            Date = date,
            Source = source,
            WaitingForComputerUpdate = state == PendingState.Ready && !books.Supports(kind)
        };
    }
}
