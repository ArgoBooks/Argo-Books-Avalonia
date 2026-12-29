using System.Diagnostics;
using System.Reflection;
using ArgoBooks.Controls;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Modals;
using ArgoBooks.ViewModels;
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

        screens.Add("S9-credit-note-editor", "Credit note CN/26-27/0009 in the editor", context => ShowNoteEditorAsync(context));

        screens.Add("S9-debit-note-editor", "Debit note DN/26-27/0001 in the editor", context =>
        {
            context.Sample.ShowDebitNote();
            return ShowNoteEditorAsync(context);
        });

        screens.Add("S10-reverse-charge-expense", "December's shop rent, with the reverse charge card", ShowReverseChargeExpenseAsync);

        screens.Add("S11-share-on-whatsapp", "Share INV/26-27/0438 on WhatsApp", context =>
        {
            context.ShowAppPage("Invoices");
            context.AddModals(new ShareOnWhatsAppModal { DataContext = context.Sample });
            context.Sample.IsWhatsAppOpen = true;
        });

        screens.Add("S12-eway-bills", "E-way bills for December 2026", context =>
        {
            context.ShowAppPage("Invoices");
            context.AddModals(new EwayBillsModal { DataContext = context.Sample });
            context.Sample.IsEwayBillsOpen = true;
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

    private static async Task<(Grid Body, StackPanel Sidebar)> OpenEditorAsync(ScreenContext context, string title, string taxCode)
    {
        context.ShowAppPage("Invoices");
        var editor = context.Shell.InvoiceModalsViewModel;
        editor.OpenCreateModal();
        editor.IsPortalReady = true;
        editor.ModalTitle = title;
        editor.PricesIncludeTax = false;
        if (editor.TaxPicker.Options.FirstOrDefault(o => o.Id == $"IN:{taxCode}") is { } gst)
            editor.TaxPicker.SelectedOption = gst;
        await context.WaitAsync(500);

        var preview = context.Window.GetVisualDescendants().OfType<InvoicePreviewControl>().First(p => p.Name == "EditorPreview");
        var body = preview.Parent as Grid ?? throw new InvalidOperationException("The editor's paper is not where it was.");
        var scroller = body.GetVisualDescendants().OfType<ScrollViewer>().First();
        return (body, (StackPanel)scroller.Content!);
    }

    private static async Task ShowInvoiceEditorAsync(ScreenContext context)
    {
        var sample = context.Sample;
        var interState = sample.EditorDocument == IndiaSampleDocument.EwayBillInvoice;
        var (body, sidebar) = await OpenEditorAsync(context, "Create Invoice", interState ? "igst-18" : "cgst-sgst-18");

        var currency = sidebar.Children.OfType<StackPanel>()
            .First(s => s.Children.OfType<TextBlock>().FirstOrDefault()?.Text == "CURRENCY");
        var options = new IndiaInvoiceOptions { DataContext = sample };
        sidebar.Children.Insert(sidebar.Children.IndexOf(currency) + 1, options);
        context.OnDone(() => sidebar.Children.Remove(options));

        await CoverPaperAsync(context, body, sample.DocumentHtml(sample.EditorDocument, editable: true), isNote: false);
        if (interState)
        {
            // Scrolled to the GST sections, so the whole of TRANSPORT shows with its e-way bill fields.
            await context.WaitAsync(200);
            var scroller = (ScrollViewer)sidebar.Parent!;
            scroller.Offset = new Vector(0, (options.TranslatePoint(default, sidebar)?.Y ?? 0) - 12);
        }
    }

    private static async Task ShowNoteEditorAsync(ScreenContext context)
    {
        var sample = context.Sample;
        var (body, sidebar) = await OpenEditorAsync(context, sample.NoteTitle, sample.IsDebitNote ? "igst-18" : "cgst-sgst-18");

        var scroller = (ScrollViewer)sidebar.Parent!;
        scroller.Content = new IndiaNoteSidebar { DataContext = sample };
        context.OnDone(() => scroller.Content = sidebar);

        await CoverPaperAsync(context, body, sample.DocumentHtml(sample.NoteDocument, editable: true), isNote: true);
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
