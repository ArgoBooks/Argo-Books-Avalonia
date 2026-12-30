using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Modals;
using ArgoBooks.ViewModels;
using ArgoBooks.Views;

namespace ArgoBooks.IndiaScreens;

/// <summary>S14 to S24: the GST Returns page and every return window.</summary>
internal sealed class GstReturnsGroup : IScreenGroup
{
    public void Register(ScreenList screens)
    {
        screens.Add("S14-gst-returns", "GST Returns page, the Returns tab", context =>
        {
            ShowReturnsPage(context);
        });

        screens.Add("S15-gstr1-tables", "GSTR-1, the tables", context =>
        {
            ShowReturnsPage(context);
            OpenGstr1(context);
        });

        screens.Add("S15-gstr1-4a-open", "GSTR-1, table 4A opened to its invoices", context =>
        {
            ShowReturnsPage(context);
            OpenGstr1(context).Window.Tables.First(l => l.Number == "4A").IsExpanded = true;
        });

        screens.Add("S15-gstr1-7-open", "GSTR-1, table 7 opened by place of supply and rate", context =>
        {
            ShowReturnsPage(context);
            OpenGstr1(context).Window.Tables.First(l => l.Number == "7").IsExpanded = true;
        });

        screens.Add("S15-gstr1-tables-end", "GSTR-1, the notes, the tax and how to file", async context =>
        {
            ShowReturnsPage(context);
            var (modal, _) = OpenGstr1(context);
            await context.WaitAsync(800);
            context.ScrollToEnd(modal);
        });

        screens.Add("S15-gstr1-fix-first", "GSTR-1 with an invoice number GST won't take, so the upload file waits", context =>
        {
            ShowReturnsPage(context);
            OpenGstr1(context, SampleGstr1.Window(change: data =>
                data.Invoices.Single(i => i.InvoiceNumber == "INV/26-27/0399").InvoiceNumber = "INVOICE/2026-27/0399"));
        });

        screens.Add("S15-iff", "The IFF for November, sales to businesses only", context =>
        {
            ShowReturnsPage(context);
            OpenGstr1(context, SampleGstr1.Window(iff: true));
        });

        screens.Add("S16-gstr1-hsn-b2b", "GSTR-1, the HSN summary for sales to businesses", context =>
        {
            ShowReturnsPage(context);
            OpenGstr1(context).Window.Tab = 1;
        });

        screens.Add("S16-gstr1-hsn-b2c", "GSTR-1, the HSN summary for sales to consumers", context =>
        {
            ShowReturnsPage(context);
            var window = OpenGstr1(context).Window;
            window.Tab = 1;
            window.HsnShowsBusinesses = false;
        });

        screens.Add("S16-gstr1-documents", "GSTR-1, the documents issued", context =>
        {
            ShowReturnsPage(context);
            OpenGstr1(context).Window.Tab = 2;
        });

        screens.Add("S17-gstr1a-changes", "Changes after filing GSTR-1: a customer GSTIN added, which waits for the next GSTR-1", context =>
        {
            ShowReturnsPage(context);
            context.AddModals(new Gstr1ChangesModal { DataContext = SampleGstr1.Changes() });
        });

        screens.Add("S17-gstr1a-amount", "Changes after filing GSTR-1: an amount for GSTR-1A and a GSTIN for the next GSTR-1", async context =>
        {
            ShowReturnsPage(context);
            var modal = context.AddModals(new Gstr1ChangesModal { DataContext = SampleGstr1.Changes(SampleGstr1.AddLampForCafe) });
            await context.WaitAsync(800);
            context.ScrollToEnd(modal);
        });

        screens.Add("S17-gstr1a-closed", "Changes after filing GSTR-1 once GSTR-3B is filed, so they go in the next GSTR-1", context =>
        {
            ShowReturnsPage(context);
            context.AddModals(new Gstr1ChangesModal
            {
                DataContext = SampleGstr1.Changes(data =>
                {
                    SampleGstr1.AddLampForCafe(data);
                    SampleGstr1.FileGstr3b(data);
                })
            });
        });

        screens.Add("S18-import-gstr2b", "Import GSTR-2B, a file chosen", context =>
        {
            ShowReturnsPage(context);
            var data = SampleGstReturns.Matching(imported: false);
            var import = new ImportGstr2bModalViewModel(() => data, () => IndiaSampleViewModel.Today, () => Task.FromResult<string?>(null), () => true, () => { });
            context.AddModals(new ImportGstr2bModal { DataContext = import });
            import.Open();
            var statement = SampleGstReturns.December2b();
            import.Load(new Gstr2bReadResult(statement, Gstr2bReadError.None), statement.FileName);
        });

        screens.Add("S19-purchase-matching", "Purchase matching, the partly matched document", context =>
        {
            ShowMatching(context, 1);
        });

        screens.Add("S19-purchase-matching-matched", "Purchase matching, the matched documents", context =>
        {
            ShowMatching(context, 0);
        });

        screens.Add("S19-purchase-matching-missing-books", "Purchase matching, documents missing in the books", context =>
        {
            ShowMatching(context, 2);
        });

        screens.Add("S19-purchase-matching-missing-gstr2b", "Purchase matching, a purchase missing in GSTR-2B", context =>
        {
            ShowMatching(context, 3);
        });

        screens.Add("S20-gstr3b", "GSTR-3B, tables 3.1 to 4", context =>
        {
            ShowReturnsPage(context);
            OpenGstr3b(context);
        });

        screens.Add("S20-gstr3b-31d-open", "GSTR-3B, 3.1(d) opened to the two self-invoices", context =>
        {
            ShowReturnsPage(context);
            OpenGstr3b(context).Window.Cards.OfType<GstFormCard>().First(c => c.Number == "3.1").Lines.First(l => l.Number == "(d)").IsExpanded = true;
        });

        screens.Add("S20-gstr3b-credit", "GSTR-3B, credit on purchases and exempt purchases", async context =>
        {
            ShowReturnsPage(context);
            OpenGstr3b(context);
            await context.WaitAsync(800);
            context.ScrollTo("Credit on purchases");
        });

        screens.Add("S20-gstr3b-4a5-open", "GSTR-3B, 4A(5) opened to the GSTR-2B documents it claims", async context =>
        {
            ShowReturnsPage(context);
            OpenGstr3b(context).Window.Cards.OfType<GstFormCard>().First(c => c.Number == "4").Lines.First(l => l.Number == "A(5)").IsExpanded = true;
            await context.WaitAsync(800);
            context.ScrollTo("Credit on purchases");
        });

        screens.Add("S20-gstr3b-payment", "GSTR-3B, paying the tax and how to file", async context =>
        {
            ShowReturnsPage(context);
            var (modal, _) = OpenGstr3b(context);
            await context.WaitAsync(800);
            context.ScrollToEnd(modal);
        });

        screens.Add("S21-composition-page", "GST Returns page for a composition dealer", context =>
        {
            UseCompositionShop(context);
            ShowReturnsPage(context, SampleGstReturns.CompositionShop());
        });

        screens.Add("S21-cmp08", "CMP-08, the quarterly payment", context =>
        {
            UseCompositionShop(context);
            OpenComposition(context, "cmp-08", new DateTime(2026, 10, 1));
        });

        screens.Add("S21-gstr4", "GSTR-4, the annual return", context =>
        {
            UseCompositionShop(context);
            OpenComposition(context, "gstr-4", new DateTime(2026, 4, 1));
        });

        screens.Add("S21-gstr4-end", "GSTR-4, the quarters, sales by rate and TDS", async context =>
        {
            UseCompositionShop(context);
            var modal = OpenComposition(context, "gstr-4", new DateTime(2026, 4, 1));
            await context.WaitAsync(800);
            context.ScrollToEnd(modal);
        });

        screens.Add("S22-gstr9", "GSTR-9 for 2025-26, sales and credit", context =>
        {
            ShowReturnsPage(context);
            OpenGstr9(context);
        });

        screens.Add("S22-gstr9-end", "GSTR-9 for 2025-26, tax paid and how to file", async context =>
        {
            ShowReturnsPage(context);
            var modal = OpenGstr9(context);
            await context.WaitAsync(800);
            context.ScrollToEnd(modal);
        });

        screens.Add("S22-gstr9-hsn", "GSTR-9 for 2025-26, the HSN summary shown", async context =>
        {
            ShowReturnsPage(context);
            var modal = OpenGstr9(context);
            ((Gstr9ModalViewModel)modal.DataContext!).ToggleHsnCommand.Execute(null);
            await context.WaitAsync(800);
            context.ScrollTo("HSN summary of sales (17)");
        });

        screens.Add("S23-due-dates", "Due dates, the next 60 days", context =>
        {
            ShowReturnsPage(context);
            var dueDates = new DueDatesModalViewModel(SampleDueDates.Service(), () => IndiaSampleViewModel.Today);
            context.AddModals(new DueDatesModal { DataContext = dueDates });
            dueDates.Open();
        });

        screens.Add("S24-nil-sms", "A nil GSTR-3B filed by SMS", context =>
        {
            ShowReturnsPage(context);
            var (data, entry) = SampleGstReturns.NilMay();
            var window = new NilReturnSmsModalViewModel(() => data, SalesTaxRulesService.Shared);
            context.AddModals(new NilReturnSmsModal { DataContext = window });
            window.Open(entry);
            window.FiledOn = new DateTimeOffset(2026, 6, 12, 0, 0, 0, TimeSpan.Zero);
        });
    }

    /// <summary>Shows the Purchase matching tab on December's GSTR-2B, with one of its four lists open.</summary>
    private static void ShowMatching(ScreenContext context, int tab)
    {
        var page = ShowReturnsPage(context, SampleGstReturns.Matching(imported: true));
        page.SelectedTab = 1;
        var matching = (PurchaseMatchingViewModel)page.Matching!;
        matching.ShowPeriod(new DateTime(2026, 12, 1));
        matching.MatchTab = tab;
    }

    /// <summary>Shows the GST Returns page on the shop's books, or another shop's, with its matching tab beside it.</summary>
    private static GstReturnsPageViewModel ShowReturnsPage(ScreenContext context, CompanyData? data = null)
    {
        // The return windows belong to other parts of the build, so their buttons show here as the design draws them.
        foreach (var name in new[] { "see:gstr-1", "see:iff", "see:gstr-3b", "see:gstr-9", "see:cmp-08", "see:gstr-4", "changes:gstr-1", "match", "import" })
        {
            if (!GstReturnsPageViewModel.CanOpen(name))
                GstReturnsPageViewModel.RegisterOpener(name, _ => { });
        }

        var books = data ?? SampleGstReturns.PuneShop();
        var page = SampleGstReturns.Page(books);
        page.Matching = new PurchaseMatchingViewModel(() => books, () => IndiaSampleViewModel.Today, () => page.Registration,
            (_, _) => Task.FromResult(false), _ => { });
        context.ShowPage(new GstReturnsPage { DataContext = page }, "SalesTax");
        return page;
    }

    /// <summary>Opens the GSTR-1 window on December's sales, or on another window built from the sample.</summary>
    private static (Gstr1Modal Modal, Gstr1ModalViewModel Window) OpenGstr1(ScreenContext context, Gstr1ModalViewModel? window = null)
    {
        window ??= SampleGstr1.Window();
        return (context.AddModals(new Gstr1Modal { DataContext = window }), window);
    }

    /// <summary>Opens the GSTR-3B window on December's books.</summary>
    private static (Gstr3bModal Modal, Gstr3bModalViewModel Window) OpenGstr3b(ScreenContext context)
    {
        var window = SampleGstr3b.Window();
        return (context.AddModals(new Gstr3bModal { DataContext = window }), window);
    }

    /// <summary>Shows Sai Kirana Stores' GST Returns page with the CMP-08 and GSTR-4 window open on a return.</summary>
    private static CompositionReturnModal OpenComposition(ScreenContext context, string returnId, DateTime periodStart)
    {
        var data = SampleGstReturns.CompositionShop();
        ShowReturnsPage(context, data);
        var window = SampleGstReturns.CompositionWindow(data);
        var modal = context.AddModals(new CompositionReturnModal { DataContext = window });
        window.Open(SampleGstReturns.Entry(data, returnId, periodStart));
        return modal;
    }

    /// <summary>Opens the GSTR-9 window on the shop's 2025-26, filed on 29 December 2026.</summary>
    private static Gstr9Modal OpenGstr9(ScreenContext context) => context.AddModals(new Gstr9Modal { DataContext = SampleGstr9.Window() });

    /// <summary>Shows Sai Kirana Stores, the design's composition dealer, in the sidebar for this screen only.</summary>
    private static void UseCompositionShop(ScreenContext context)
    {
        context.Sample.UseCompositionShop();
        App.MainWindowViewModel!.CurrentCompanyName = IndiaSampleViewModel.CompositionShop;
        context.Shell.SetCompanyInfo(IndiaSampleViewModel.CompositionShop, null, null);
        context.OnDone(() =>
        {
            App.MainWindowViewModel!.CurrentCompanyName = IndiaSampleViewModel.CompanyName;
            context.Shell.SetCompanyInfo(IndiaSampleViewModel.CompanyName, null, null);
        });
    }
}
