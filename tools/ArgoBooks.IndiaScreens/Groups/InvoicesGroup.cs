using System.Diagnostics;
using System.Reflection;
using ArgoBooks.Controls;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Inventory;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Modals;
using ArgoBooks.ViewModels;
using ArgoBooks.Views;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace ArgoBooks.IndiaScreens;

/// <summary>S7 to S12: invoices and other sales documents.</summary>
internal sealed class InvoicesGroup : IScreenGroup
{
    private static readonly (string Name, string Description, IndiaSampleDocument Document)[] Documents =
    [
        ("S8-tax-invoice", "Tax invoice INV/26-27/0438 to Café Mocha, ₹42,480", IndiaSampleDocument.TaxInvoice),
        ("S8-interstate-invoice", "Tax invoice INV/26-27/0445 to Goa Coastal Resorts, IGST and an e-way bill", IndiaSampleDocument.InterStateInvoice),
        ("S8-three-copies", "Tax invoice INV/26-27/0412 to Kothari Developers, in three copies", IndiaSampleDocument.ThreeCopies),
        ("S8-bill-of-supply", "Bill of supply, the same sale from a composition dealer", IndiaSampleDocument.BillOfSupply),
        ("S8-export-invoice", "Export invoice INV/26-27/0470 to Dubai under LUT, in dollars", IndiaSampleDocument.ExportInvoice),
        ("S8-reverse-charge", "Tax invoice with reverse charge, the GST left to the customer", IndiaSampleDocument.ReverseChargeInvoice),
        ("S9-credit-note", "Credit note CN/26-27/0009 against INV/26-27/0412", IndiaSampleDocument.CreditNote),
        ("S9-debit-note", "Debit note DN/26-27/0001 against INV/26-27/0445", IndiaSampleDocument.DebitNote),
        ("S10-self-invoice", "Self-invoice SI/26-27/0010 for December's shop rent", IndiaSampleDocument.SelfInvoice),
        ("S10-payment-voucher", "Payment voucher PV/26-27/0010 for December's shop rent", IndiaSampleDocument.PaymentVoucher),
    ];

    public void Register(ScreenList screens)
    {
        screens.Add("S7-invoice-editor", "Invoice editor for INV/26-27/0438, with the GST sections in the sidebar",
            context => ShowInvoiceEditorAsync(context));

        screens.Add("S7-invoice-editor-eway-bill", "Invoice editor for INV/26-27/0451 to Bengaluru, which needs an e-way bill", context =>
        {
            context.Sample.ShowEwayBillInvoice();
            return ShowInvoiceEditorAsync(context);
        });

        screens.Add("S9-credit-note-editor", "Credit note CN/26-27/0009 in the editor", context => ShowNoteEditorAsync(context, debit: false));

        screens.Add("S9-debit-note-editor", "Debit note DN/26-27/0001 in the editor", context => ShowNoteEditorAsync(context, debit: true));

        screens.Add("S9-credit-notes-tab", "The Credit notes tab with CN/26-27/0009 and a draft DN/26-27/0001", ShowCreditNotesTabAsync);

        screens.Add("S10-reverse-charge-expense", "December's shop rent, with the reverse charge card", ShowReverseChargeExpenseAsync);

        screens.Add("S11-share-on-whatsapp", "Share INV/26-27/0438 on WhatsApp", ShowShareOnWhatsApp);

        screens.Add("S12-eway-bills", "E-way bills for December 2026", context =>
        {
            context.ShowAppPage("Invoices");
            var ewayBills = new EwayBillsModalViewModel(() => IndiaSampleViewModel.Today);
            context.AddModals(new EwayBillsModal { DataContext = ewayBills });
            ewayBills.Open(SampleEwayBills.Company());
        });

        foreach (var (name, description, document) in Documents)
            screens.AddDocument(name, description, context => context.SaveHtmlAsync(AsDownloaded(context.Sample.DocumentHtml(document))));
    }

    // Download PDF prints from the preview, whose page sits in a zoom wrapper that the print styles use to drop the grey backdrop.
    private static string AsDownloaded(string html)
    {
        const string wrap = "<script>(function () { var w = document.createElement('div'); w.id = '__zoomWrapper';"
                            + " while (document.body.firstChild) w.appendChild(document.body.firstChild); document.body.appendChild(w); })();</script>";
        var end = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        return end < 0 ? html + wrap : html.Insert(end, wrap);
    }

    private static async Task<(Grid Body, StackPanel Sidebar)> OpenEditorAsync(ScreenContext context, string title, string? taxCode)
    {
        context.ShowAppPage("Invoices");
        var editor = context.Shell.InvoiceModalsViewModel;
        editor.OpenCreateModal();
        editor.IsPortalReady = true;
        editor.ModalTitle = title;
        editor.PricesIncludeTax = false;
        if (taxCode != null && editor.TaxPicker.Options.FirstOrDefault(o => o.Id == $"IN:{taxCode}") is { } gst)
            editor.TaxPicker.SelectedOption = gst;
        await context.WaitAsync(500);

        var preview = context.Window.GetVisualDescendants().OfType<InvoicePreviewControl>().First(p => p.Name == "EditorPreview");
        var body = preview.Parent as Grid ?? throw new InvalidOperationException("The editor's paper is not where it was.");
        var scroller = body.GetVisualDescendants().OfType<ScrollViewer>().First();
        return (body, (StackPanel)scroller.Content!);
    }

    private static async Task ShowInvoiceEditorAsync(ScreenContext context)
    {
        var interState = context.Sample.EditorDocument == IndiaSampleDocument.EwayBillInvoice;
        var (number, date, customerName, lines) = interState
            ? (IndiaSampleViewModel.RaviInvoice, IndiaSampleViewModel.RaviInvoiceDate, "Ravi Menon", IndiaSampleViewModel.RaviInvoiceLines)
            : (IndiaSampleViewModel.SampleInvoice, IndiaSampleViewModel.SampleInvoiceDate, "Café Mocha Hospitality LLP", IndiaSampleViewModel.SampleInvoiceLines);
        var data = App.CompanyManager!.CompanyData!;
        AddSampleBooks(context, data);
        // The series is moved on to the sample's number, so the paper prints the number the design shows.
        new DocumentNumbering(data).SetNextNumber(IndiaDocumentKind.TaxInvoice, date, int.Parse(number[(number.LastIndexOf('/') + 1)..]));

        var (body, sidebar) = await OpenEditorAsync(context, "Create Invoice", taxCode: null);
        var editor = context.Shell.InvoiceModalsViewModel;
        editor.ModalIssueDate = new DateTimeOffset(date);
        editor.ModalDueDate = new DateTimeOffset(date.AddDays(15));
        editor.SelectedCustomer = editor.CustomerOptions.First(c => c.Name == customerName);
        editor.PricesIncludeTax = false;
        for (var i = 0; i < lines.Count; i++)
        {
            if (i > 0)
                editor.AddLineFromPaper();
            editor.LineItems[i].Quantity = lines[i].Quantity;
            editor.LineItems[i].UnitPrice = lines[i].Rate;
            editor.SelectProductForLine(i, editor.ProductOptions.First(p => p.Name == lines[i].Description).Id!);
        }
        if (interState)
            editor.DistanceKm = "840";
        await context.WaitAsync(500);

        await CoverPaperAsync(context, body, editor.PreviewHtml, isNote: false);
        if (interState)
        {
            // Scrolled to the GST sections, so the whole of TRANSPORT shows with its e-way bill fields.
            await context.WaitAsync(200);
            var options = sidebar.GetVisualDescendants().OfType<IndiaInvoiceOptions>().First();
            var scroller = (ScrollViewer)sidebar.Parent!;
            scroller.Offset = new Vector(0, (options.TranslatePoint(default, sidebar)?.Y ?? 0) - 12);
        }
    }

    /// <summary>The real Share on WhatsApp window on INV/26-27/0438, sent to Café Mocha and published to the payment portal.</summary>
    private static void ShowShareOnWhatsApp(ScreenContext context)
    {
        var data = App.CompanyManager!.CompanyData!;
        AddSampleBooks(context, data);
        var cafe = data.GetCustomer("CUS-IN-CAFE")!;
        cafe.Phone = IndiaSampleViewModel.Customers.First(c => c.Name == cafe.Name).Mobile!;
        var invoice = new Invoice
        {
            Id = IndiaSampleViewModel.SampleInvoice, InvoiceNumber = IndiaSampleViewModel.SampleInvoice, CustomerId = cafe.Id,
            IssueDate = IndiaSampleViewModel.SampleInvoiceDate, DueDate = IndiaSampleViewModel.SampleInvoiceDue, OriginalCurrency = "INR",
            Total = IndiaSampleViewModel.SampleInvoiceTotal, Balance = IndiaSampleViewModel.SampleInvoiceTotal, Status = InvoiceStatus.Sent,
            PortalUrl = "https://argorobots.com/invoice/9c4e7a1b2d3f6a8e0b5c7d9f1a2e4b6c8d0f2a4c6e8b1d3f"
        };
        data.Invoices.Add(invoice);
        context.OnDone(() => data.Invoices.Remove(invoice));

        context.ShowAppPage("Invoices");
        var share = context.Shell.ShareOnWhatsAppViewModel;
        share.Open(invoice.Id);
        context.OnDone(() => share.IsOpen = false);
    }

    /// <summary>Puts the sample shop's products and the two customers S7 bills into the company, so the real editor can pick them.</summary>
    private static void AddSampleBooks(ScreenContext context, CompanyData data)
    {
        var products = IndiaSampleViewModel.Products.Select((p, i) => new Product
        {
            Id = $"PRD-IN-{i + 1}", Name = p.Name, UnitPrice = p.Price, ItemType = p.IsService ? "Service" : "Product",
            India = new ProductIndia { HsnCode = p.Hsn, GstUnit = p.GstUnit, GstRate = p.GstRate }
        }).ToList();
        var customers = new List<Customer>
        {
            SampleCustomer("CUS-IN-CAFE", "Café Mocha Hospitality LLP", "14 Lane 5, Koregaon Park", "Pune", "411001"),
            SampleCustomer("CUS-IN-RAVI", "Ravi Menon", "No. 42, 8th Cross, Indiranagar", "Bengaluru", "560038")
        };
        data.Products.AddRange(products);
        data.Customers.AddRange(customers);
        context.OnDone(() =>
        {
            data.Products.RemoveAll(products.Contains);
            data.Customers.RemoveAll(customers.Contains);
        });
    }

    private static Customer SampleCustomer(string id, string name, string street, string city, string pin)
    {
        var sample = IndiaSampleViewModel.Customers.First(c => c.Name == name);
        return new Customer
        {
            Id = id, Name = name, TaxNumber = sample.Gstin,
            Address = new Address { Street = street, City = city, ZipCode = pin, State = GstStates.ByCode(sample.StateCode)!.IsoCode!, Country = "India" }
        };
    }

    private static async Task ShowNoteEditorAsync(ScreenContext context, bool debit)
    {
        var data = App.CompanyManager!.CompanyData!;
        var (kothari, goa) = AddNoteBooks(context, data);
        // The chairs are kept in stock, so the sidebar offers to put the returned ones back.
        var chair = data.Products.First(p => p.Name == IndiaSampleViewModel.KothariInvoiceLines[0].Description);
        var stock = new InventoryItem { Id = "INV-ITM-IN-CHAIR", ProductId = chair.Id, InStock = 40 };
        chair.TrackInventory = true;
        data.Inventory.Add(stock);
        context.OnDone(() => data.Inventory.Remove(stock));
        context.ShowAppPage("Invoices");
        var notes = context.Shell.GstNoteModalViewModel;
        notes.OpenNew(debit ? goa.Id : kothari.Id, debit ? IndiaDocumentKind.DebitNote : IndiaDocumentKind.CreditNote);
        notes.NoteDate = new DateTimeOffset(debit ? IndiaSampleViewModel.DebitNoteDate : IndiaSampleViewModel.CreditNoteDate);
        if (debit)
        {
            notes.NoteReason = notes.NoteReasons.First(r => r.Reason == GstNoteReason.Mistake);
            notes.ApplyPaperEdit("quantity", 1, "2");
        }
        else
        {
            notes.ApplyPaperEdit("quantity", 0, "2");
            notes.ApplyPaperEdit("amount", 1, "5200");
            notes.PutBackInStock = true;
        }
        notes.RedrawPaper();
        context.OnDone(() => notes.CloseCommand.Execute(null));
        await context.WaitAsync(500);

        var preview = context.Window.GetVisualDescendants().OfType<InvoicePreviewControl>().First(p => p.Name == "NotePaper");
        await CoverPaperAsync(context, (Grid)preview.Parent!, notes.PreviewHtml, isNote: true);
    }

    private static async Task ShowCreditNotesTabAsync(ScreenContext context)
    {
        var data = App.CompanyManager!.CompanyData!;
        var (kothari, goa) = AddNoteBooks(context, data);
        var credit = GstNotes.Start(data, kothari, IndiaDocumentKind.CreditNote, IndiaSampleViewModel.CreditNoteDate);
        credit.Lines[0].Quantity = 2;
        credit.Lines[0].Taxable = 12_800m;
        credit.Lines[1].Taxable = 5_200m;
        GstNotes.Figure(data, kothari, credit, roundToRupees: true);
        GstNotes.Issue(data, kothari, credit).Note.SentAt = IndiaSampleViewModel.CreditNoteDate;
        var debit = GstNotes.Start(data, goa, IndiaDocumentKind.DebitNote, IndiaSampleViewModel.DebitNoteDate);
        debit.Reason = GstNoteReason.Mistake;
        debit.Lines[1].Quantity = 2;
        debit.Lines[1].Taxable = 9_000m;
        GstNotes.Figure(data, goa, debit, roundToRupees: true);
        GstNotes.AddDraft(data, debit);

        context.ShowAppPage("Invoices");
        await context.WaitAsync(300);
        var page = context.All<InvoicesPage>().First();
        ((InvoicesPageViewModel)page.DataContext!).SelectedTabIndex = 4;
        await context.WaitAsync(300);
    }

    /// <summary>The two invoices section 3 corrects, INV/26-27/0412 to Kothari Developers and INV/26-27/0445 to Goa Coastal Resorts, sent, with the note series moved on to the design's numbers.</summary>
    private static (Invoice Kothari, Invoice Goa) AddNoteBooks(ScreenContext context, CompanyData data)
    {
        AddSampleBooks(context, data);
        var customers = new List<Customer>
        {
            SampleCustomer("CUS-IN-KOTHARI", "Kothari Developers LLP", "Survey 112, Baner Road", "Pune", "411045"),
            SampleCustomer("CUS-IN-GOA", "Goa Coastal Resorts Pvt Ltd", "Candolim Beach Road, Candolim", "Bardez", "403515")
        };
        data.Customers.AddRange(customers);
        var (invoices, payments, revenues, returns) = (data.Invoices.ToList(), data.Payments.ToList(), data.Revenues.ToList(), data.Returns.ToList());
        var (series, notes) = (data.Settings.DocumentSeries, data.GstNotes);
        data.Settings.DocumentSeries = null;
        data.GstNotes = null;
        context.OnDone(() =>
        {
            data.Customers.RemoveAll(customers.Contains);
            data.Invoices.RemoveAll(i => !invoices.Contains(i));
            data.Payments.RemoveAll(p => !payments.Contains(p));
            data.Revenues.RemoveAll(r => !revenues.Contains(r));
            data.Returns.RemoveAll(r => !returns.Contains(r));
            data.Settings.DocumentSeries = series;
            data.GstNotes = notes;
        });

        var numbering = new DocumentNumbering(data);
        numbering.SetNextNumber(IndiaDocumentKind.CreditNote, IndiaSampleViewModel.CreditNoteDate, 9);
        numbering.SetNextNumber(IndiaDocumentKind.DebitNote, IndiaSampleViewModel.DebitNoteDate, 1);
        return (Sent(data, IndiaSampleViewModel.CreditedInvoice, IndiaSampleViewModel.KothariInvoiceDate, customers[0], "cgst-sgst-18", IndiaSampleViewModel.KothariInvoiceLines),
            Sent(data, IndiaSampleViewModel.GoaInvoice, IndiaSampleViewModel.GoaInvoiceDate, customers[1], "igst-18", IndiaSampleViewModel.GoaInvoiceLines));
    }

    private static Invoice Sent(CompanyData data, string number, DateTime date, Customer customer, string code, IReadOnlyList<IndiaSampleLine> lines)
    {
        var items = lines.Select(l =>
        {
            var product = data.Products.First(p => p.Name == l.Description);
            return new LineItem
            {
                ProductId = product.Id, Description = l.Description, Quantity = l.Quantity, UnitPrice = l.Rate, TaxCodeId = $"IN:{code}",
                HsnCode = l.Hsn, GstUnit = l.Unit, GstRate = l.GstRate
            };
        }).ToList();
        var taxable = items.Sum(i => i.Subtotal);
        var parts = TaxPartMath.Compute(new TaxCodeCatalog(data, SalesTaxRulesService.Shared).Resolve($"IN:{code}", date)!, taxable, amountIncludesTax: false);
        var tax = TaxPartMath.Tax(parts);
        var invoice = new Invoice
        {
            Id = number, InvoiceNumber = number, CustomerId = customer.Id, IssueDate = date, DueDate = date.AddDays(30), LineItems = items,
            Subtotal = taxable, TaxAmount = tax, TaxParts = parts, Total = taxable + tax, Balance = taxable + tax, OriginalCurrency = "INR",
            Status = InvoiceStatus.Sent, Series = new SeriesNumber { Kind = IndiaDocumentKind.TaxInvoice, Year = 2026, Number = int.Parse(number[^4..]) },
            India = new InvoiceIndia { Kind = IndiaDocumentKind.TaxInvoice }
        };
        data.Invoices.Add(invoice);
        InvoiceSendService.BookRevenue(invoice, data);
        return invoice;
    }

    private static async Task ShowReverseChargeExpenseAsync(ScreenContext context)
    {
        var data = App.CompanyManager!.CompanyData!;
        var landlord = new Supplier
        {
            Id = "SUP-IN-RENT",
            Name = "Suresh Bhosale",
            Address = new Address { Street = "Flat 7, Shivneri Apartments, Karve Road", City = "Pune", State = "MH", ZipCode = "411038", Country = "India" },
            India = new SupplierIndia { GstStatus = GstStatus.Unregistered, ReverseCharge = ReverseChargeSupply.ShopRent, Pan = "ALQPB3306H" }
        };
        data.Suppliers.Add(landlord);
        var series = data.Settings.DocumentSeries;
        data.Settings.DocumentSeries = null;
        var numbering = DocumentNumbering.For(data)!;
        numbering.SetNextNumber(IndiaDocumentKind.SelfInvoice, IndiaSampleViewModel.RentDate, 10);
        numbering.SetNextNumber(IndiaDocumentKind.PaymentVoucher, IndiaSampleViewModel.RentDate, 10);
        context.OnDone(() =>
        {
            data.Suppliers.Remove(landlord);
            data.Settings.DocumentSeries = series;
        });

        context.ShowAppPage("Expenses");
        var expense = context.Shell.ExpenseModalsViewModel;
        expense.OpenAddModal();
        expense.ModalDate = new DateTimeOffset(IndiaSampleViewModel.RentDate);
        expense.SelectedPaymentMethod = "Bank Transfer";
        expense.SelectedSupplier = expense.SupplierOptions.First(s => s.Id == landlord.Id);
        var line = expense.LineItems[0];
        line.ItemText = "Shop rent, December 2026";
        line.CategoryText = "Rent";
        line.Quantity = 1;
        line.UnitPrice = IndiaSampleViewModel.Rent;
        expense.ModalPricesIncludeTax = false;
        await context.WaitAsync(300);

        var lines = context.Window.GetVisualDescendants().OfType<StackPanel>().First(s => s.Name == "LineItemsSection");
        var form = (StackPanel)lines.Parent!;
        var card = form.GetVisualDescendants().OfType<ReverseChargeCard>().First();
        await context.WaitAsync(400);

        // Scrolled so the whole card shows with as much of the form above it as fits.
        var scroller = form.FindAncestorOfType<ScrollViewer>()!;
        var top = card.TranslatePoint(default, form)?.Y ?? 0;
        scroller.Offset = new Vector(0, Math.Max(0, top + card.Bounds.Height + 24 - scroller.Viewport.Height));
    }

    /// <summary>Covers the editor's web view, which draws nothing without a window, with Edge's picture of the editable paper.</summary>
    private static async Task CoverPaperAsync(ScreenContext context, Grid body, string html, bool isNote)
    {
        var preview = body.Children.OfType<InvoicePreviewControl>().First();
        var size = preview.Bounds.Size;
        var picture = await EditablePaper.TakeAsync(html, size, isNote);
        var cover = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#F3F4F6")),
            Child = new Image { Source = picture, Stretch = Stretch.Fill, Width = size.Width, Height = size.Height },
        };
        Grid.SetColumn(cover, 0);
        body.Children.Add(cover);
        context.OnDone(() => body.Children.Remove(cover));
    }

    /// <summary>Takes a picture of invoice HTML as the editor shows it: editable fields outlined, and the page fitted to the view.</summary>
    private static class EditablePaper
    {
        // The scale every screen is saved at, so the paper is as sharp as the rest of the window.
        private const double Scale = 1.5;

        private static readonly string[] EdgePlaces =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application\msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Microsoft\Edge\Application\msedge.exe"),
        ];

        // The editor's fit: the page scaled to show whole and centred across, as its interaction script does when the paper opens.
        private const string FitScript = """
            <script>
            (function () {
                function fit() {
                    if (window.__notePaper)
                        document.querySelectorAll('div[data-editor-chrome]').forEach(function (d) { if (d.textContent.indexOf('Add line') >= 0) d.remove(); });
                    var wrapper = document.createElement('div');
                    wrapper.id = '__zoomWrapper';
                    wrapper.style.cssText = 'transform-origin: 0 0; min-height: 100%;';
                    while (document.body.firstChild) wrapper.appendChild(document.body.firstChild);
                    document.body.appendChild(wrapper);
                    document.body.style.overflow = 'hidden';
                    var width = wrapper.scrollWidth, height = wrapper.scrollHeight;
                    var scale = Math.max(0.25, Math.min(5, Math.min(window.innerWidth / width, window.innerHeight / height)));
                    var left = width * scale < window.innerWidth ? (window.innerWidth - width * scale) / 2 : 0;
                    wrapper.style.transform = 'translate(' + left + 'px, 0px) scale(' + scale + ')';
                }
                if (document.readyState === 'loading') window.addEventListener('DOMContentLoaded', fit); else fit();
            })();
            </script>
            """;

        public static async Task<Bitmap> TakeAsync(string html, Size size, bool isNote)
        {
            var folder = Path.Combine(Path.GetTempPath(), "argo-india-invoices-paper");
            Directory.CreateDirectory(folder);
            var htmlPath = Path.Combine(folder, "paper.html");
            var pngPath = Path.Combine(folder, "paper.png");
            await File.WriteAllTextAsync(htmlPath, WithEditing(html, isNote));
            File.Delete(pngPath);

            var edge = EdgePlaces.FirstOrDefault(File.Exists) ?? throw new FileNotFoundException("Microsoft Edge is needed for the editor's paper.");
            var start = new ProcessStartInfo(edge)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            };
            foreach (var argument in new[]
                     {
                         "--headless", "--disable-gpu", "--no-first-run", "--hide-scrollbars", "--run-all-compositor-stages-before-draw",
                         "--virtual-time-budget=4000", $"--force-device-scale-factor={Scale.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
                         $"--window-size={(int)Math.Round(size.Width)},{(int)Math.Round(size.Height)}",
                         $"--user-data-dir={Path.Combine(folder, "profile")}", $"--screenshot={pngPath}", new Uri(htmlPath).AbsoluteUri,
                     })
                start.ArgumentList.Add(argument);

            using var process = Process.Start(start)!;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            await process.WaitForExitAsync(timeout.Token);
            if (!File.Exists(pngPath))
                throw new InvalidOperationException($"Edge took no picture of the paper: {await process.StandardError.ReadToEndAsync()}");
            await using var stream = File.OpenRead(pngPath);
            return new Bitmap(stream);
        }

        private static string WithEditing(string html, bool isNote)
        {
            var paper = new InvoicePreviewControl
            {
                ProductsJson = "[]",
                CustomersJson = "[]",
                // A zero-width symbol, since an empty one falls back to a dollar sign and Indian line amounts print without one.
                TotalsConfigJson = """{"symbol":"\u200b","code":"","locale":"en-IN","decimals":2}""",
            };
            var editing = (string)typeof(InvoicePreviewControl)
                .GetMethod("BuildEditingScript", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(paper, null)!;
            var scripts = "<script>window.__argoPost = function () {};" + (isNote ? "window.__notePaper = true;" : "") + "</script>"
                          + editing + FitScript;
            var end = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
            return end < 0 ? html + scripts : html.Insert(end, scripts);
        }
    }
}
