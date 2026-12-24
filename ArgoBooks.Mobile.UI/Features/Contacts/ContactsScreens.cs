using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Screens;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace ArgoBooks.Mobile.UI.Features.Contacts;

/// <summary>The renderer's screens for customers, suppliers, products and quotes, each opened from the More tab.</summary>
internal static class ContactsScreens
{
    public static void Register()
    {
        ScreenCatalog.Register("customers", ctx => Open(ctx, ContactsModule.CustomersRoute, pending: true),
            "Customers by name: balances owed, Overdue pills, a new customer from a phone invoice");
        ScreenCatalog.Register("customers-search", ctx => Open(ctx, ContactsModule.CustomersRoute + "?q=group"),
            "Customers searched for \"group\"");
        ScreenCatalog.Register("customers-owing", ctx => Open(ctx, ContactsModule.CustomersRoute + "?filter=owing&sort=balance"),
            "Customers who owe you, biggest balance first");
        ScreenCatalog.Register("customers-filtered", ctx => Open(ctx, ContactsModule.CustomersRoute + "?q=zebra"),
            "Customers filtered to nothing");
        ScreenCatalog.Register("customers-empty", ctx =>
        {
            var books = ctx.CopySnapshot();
            books.Lists.Customers.Clear();
            ctx.Books.SetSnapshot(books);
            return Open(ctx, ContactsModule.CustomersRoute);
        }, "No customers yet");
        ScreenCatalog.Register("customers-first-sync", ctx =>
        {
            ctx.Books.SetSnapshot(null);
            ctx.Books.SetStatus(new SyncStatus { Online = true, WaitingForFirstSync = true, AsOf = ctx.Now.UtcDateTime });
            return Open(ctx, ContactsModule.CustomersRoute);
        }, "Customers while the first copy of the books is on its way");
        ScreenCatalog.Register("customers-offline", ctx =>
        {
            ctx.Books.SetStatus(new SyncStatus { Online = false, BooksUpdatedAt = ctx.Now.UtcDateTime.AddMinutes(-35), AsOf = ctx.Now.UtcDateTime });
            return Open(ctx, ContactsModule.CustomersRoute);
        }, "Customers offline, with the books from earlier today");
        ScreenCatalog.Register("customers-sort", ctx => Open(ctx, ContactsModule.CustomersRoute, then: page =>
            _ = MobileApp.Sheets.ShowAsync(new SortSheet([ContactsText.SortName, ContactsText.SortBalance, ContactsText.SortRecent], 0),
                new Shell.SheetOptions { Title = ContactsText.SortTitle })), "The sort sheet over the customers");
        ScreenCatalog.Register("customers-many", ctx =>
        {
            var books = ctx.CopySnapshot();
            var source = books.Lists.Customers.ToList();
            books.Lists.Customers = Enumerable.Range(0, 600).Select(i => Copy(source[i % source.Count], i)).ToList();
            ctx.Books.SetSnapshot(books);
            return Open(ctx, ContactsModule.CustomersRoute);
        }, "600 customers, to check the list only builds the rows on screen");

        ScreenCatalog.Register("suppliers", ctx => Open(ctx, ContactsModule.SuppliersRoute),
            "Suppliers with what was spent with each this year");
        ScreenCatalog.Register("products", ctx =>
        {
            ctx.Books.SetSnapshot(ContactsSamples.WithPrices(ctx.CopySnapshot()));
            return Open(ctx, ContactsModule.ProductsRoute);
        }, "Products and services with price, cost and stock");
        ScreenCatalog.Register("products-low-stock", ctx =>
        {
            ctx.Books.SetSnapshot(ContactsSamples.WithPrices(ctx.CopySnapshot()));
            return Open(ctx, ContactsModule.ProductsRoute + "?filter=lowstock");
        }, "Products that are low or out of stock");
        ScreenCatalog.Register("quotes", ctx =>
        {
            ctx.Books.SetSnapshot(ContactsSamples.WithQuotes(ContactsSamples.WithPrices(ctx.CopySnapshot())));
            return Open(ctx, ContactsModule.QuotesRoute);
        }, "Quotes, newest first, with status chips");

        DetailScreens("customer-detail", ctx => Detail(ctx, ContactsModule.CustomersRoute, Routes.Customer("CUS-007"), pending: true),
            "A customer with contact actions, this year's figures, invoices, payments and sales");
        DetailScreens("customer-detail-overdue", ctx => Detail(ctx, ContactsModule.CustomersRoute, Routes.Customer("CUS-006")),
            "A customer with overdue invoices");
        ScreenCatalog.Register("customer-detail-missing", ctx => Detail(ctx, ContactsModule.CustomersRoute, Routes.Customer("CUS-999")),
            "A customer link to someone no longer in the books");
        DetailScreens("supplier-detail", ctx => Detail(ctx, ContactsModule.SuppliersRoute, Routes.Supplier("SUP-001"), pending: true),
            "A supplier with spending this year and last, and recent expenses");
        DetailScreens("product-detail", ctx =>
        {
            ctx.Books.SetSnapshot(ContactsSamples.WithPrices(ctx.CopySnapshot()));
            return Detail(ctx, ContactsModule.ProductsRoute, Routes.Product("PRD-002"));
        }, "A product with price, margin, stock and this year's sales");
        DetailScreens("quote-detail", ctx =>
        {
            ctx.Books.SetSnapshot(ContactsSamples.WithQuotes(ContactsSamples.WithPrices(ctx.CopySnapshot())));
            return Detail(ctx, ContactsModule.QuotesRoute, Routes.Quote("QUO-2026-00002"));
        }, "A quote with its lines, taxes, total, customer and history");
    }

    /// <summary>Registers a detail screen at the top, one screen further down, and at the end, since a render shows one screenful.</summary>
    private static void DetailScreens(string name, Func<ScreenContext, Control> open, string description)
    {
        ScreenCatalog.Register(name, open, description);
        ScreenCatalog.Register(name + "-more", ctx => Scrolled(open(ctx), end: false), description + ", one screen down");
        ScreenCatalog.Register(name + "-end", ctx => Scrolled(open(ctx), end: true), description + ", scrolled to the end");
    }

    private static Control Scrolled(Control root, bool end)
    {
        root.LayoutUpdated += (_, _) =>
        {
            if (MobileApp.Navigator.CurrentPage is not { } page || page.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault() is not { } scroll)
                return;
            var y = end ? scroll.Extent.Height - scroll.Viewport.Height : scroll.Viewport.Height * 0.85;
            if (Math.Abs(scroll.Offset.Y - y) > 1)
                scroll.Offset = new Vector(0, Math.Max(0, y));
        };
        return root;
    }

    /// <summary>Opens a detail page over its list, so the back arrow shows as it does in the app.</summary>
    private static Control Detail(ScreenContext ctx, string list, string route, bool pending = false)
    {
        if (pending)
            ctx.Books.WithSamplePending();
        return ctx.Shell(Routes.More, nav =>
        {
            nav.Open(list);
            nav.Open(route);
        });
    }

    /// <summary>Opens a contacts route on the More tab, with the sample phone items when asked.</summary>
    private static Control Open(ScreenContext ctx, string route, bool pending = false, Action<Control>? then = null)
    {
        if (pending)
        {
            ctx.Books.WithSamplePending();
            ctx.Books.Put(NewCustomerInvoice(ctx));
        }
        return ctx.Shell(Routes.More, nav =>
        {
            nav.Open(route);
            if (then is not null && nav.CurrentPage is { } page)
                then(page);
        });
    }

    /// <summary>A phone invoice for someone not in the books yet, waiting to send.</summary>
    internal static PendingItem NewCustomerInvoice(ScreenContext ctx)
    {
        var today = ctx.Snapshot.Today;
        var op = ctx.Books.CreateOp(PhoneOpKinds.InvoiceCreate, new InvoiceCreateData
        {
            NewCustomer = new PhoneNewCustomer { Name = "Nadia Rahman", Email = "nadia@rahmanstudio.ca", Phone = "416-555-0142" },
            IssueDate = today,
            DueDate = today.AddDays(30),
            Lines = [new PhoneLine { Description = "Network setup", Quantity = 1, UnitPrice = 850m }],
            PhoneEstimate = new PhoneEstimate { Subtotal = 850m, Tax = 110.50m, Total = 960.50m }
        });
        var now = ctx.Now.UtcDateTime.AddMinutes(-12);
        op.CreatedAt = now;
        return new PendingItem
        {
            Id = op.OpId,
            CompanyUid = ctx.Books.CompanyUid,
            Kind = PhoneOpKinds.InvoiceCreate,
            State = PendingState.Ready,
            CreatedAt = now,
            UpdatedAt = now,
            Op = op,
            Title = "Nadia Rahman",
            Amount = 960.50m,
            Date = today
        };
    }

    private static SnapCustomer Copy(SnapCustomer c, int i) => new()
    {
        Id = $"{c.Id}-{i}",
        Name = i < 15 ? c.Name : $"{c.Name} {i / 15}",
        CompanyName = c.CompanyName,
        Email = c.Email,
        Phone = c.Phone,
        Status = c.Status,
        Balance = c.Balance,
        Overdue = c.Overdue,
        OpenInvoiceCount = c.OpenInvoiceCount,
        LifetimeSales = c.LifetimeSales,
        LastActivity = c.LastActivity
    };
}
