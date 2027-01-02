using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Printing;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.CentralBankRates;

namespace ArgoBooks.Core.Services.InvoiceTemplates;

/// <summary>
/// Renders invoice HTML from templates and data.
/// Uses a simple mustache-like template syntax.
/// </summary>
public partial class InvoiceHtmlRenderer(
    SalesTaxRulesService? rules = null,
    ITranslationProvider? translations = null,
    Func<string, string, DateTime, decimal?>? exchangeRate = null,
    Func<HomeCurrencyRate, CentralBankRate?>? centralBankRate = null)
{
    private readonly SalesTaxRulesService _rules = rules ?? SalesTaxRulesService.Shared;
    // The templates print their own labels in English, so the tax wording is English too and the whole invoice reads in one language.
    private readonly ITranslationProvider _t = translations ?? DefaultTranslationProvider.Instance;
    // Rendering never waits on the network, so it reads only rates already fetched; the windows that show an invoice fetch the one it needs first.
    private readonly Func<string, string, DateTime, decimal?> _rate = exchangeRate ?? InvoiceParticulars.CachedRate;
    private readonly Func<HomeCurrencyRate, CentralBankRate?> _bankRate = centralBankRate ?? InvoiceParticulars.CachedBankRate;

    // All money amounts on an invoice are formatted with InvariantCulture so a non-US machine locale can't render a hybrid like "$1.234,56" on a customer-facing document.
    private static string Money(decimal amount, int decimals, string? currency) =>
        MoneyFormat.IsRupees(currency)
            ? MoneyFormat.Number(amount, "INR", decimals)
            : amount.ToString($"N{decimals}", System.Globalization.CultureInfo.InvariantCulture);

    private static int DecimalsFor(Invoice invoice) =>
        Models.Common.CurrencyInfo.GetByCode(
            string.IsNullOrEmpty(invoice.OriginalCurrency) ? "USD" : invoice.OriginalCurrency).DecimalPlaces;

    // Dates carry the same decision as the money: the labels around them are hardcoded English, so a
    // French or German machine must not print "14 août 2026" next to "Invoice Date".
    private static string InvoiceDate(DateTime date) =>
        date.ToString("MMMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture);

    // Raw numbers for the editable paper's own fields. The browser parses these with parseFloat, so a
    // comma decimal separator from the machine locale would be read as a whole number.
    private static string Raw(decimal value) =>
        value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    private static string PartLabel(RecordedTaxPart part) => PartLabel(part.Name, part.Percent);

    /// <summary>The label a tax part's row is printed with, such as "GST 5%".</summary>
    public static string PartLabel(string name, decimal percent) => $"{name} {TaxCodeNames.Percent(percent)}";

    /// <summary>The note a reverse-charge sale prints when its code carries no wording of its own.</summary>
    public const string ReverseChargeNote = "Reverse charge: the customer accounts for the tax.";

    /// <summary>The sentence a document whose prices hold the tax prints above the tax they include.</summary>
    public const string PricesIncludeTaxNote = "Prices include tax.";

    private sealed record TaxWording(IReadOnlyList<string> Notes, string? RegistrationNumbers)
    {
        public static readonly TaxWording None = new([], null);
    }

    // A document with no codes and no parts was never worked out from codes, so it prints only what it always printed.
    private static bool IsHealed(Invoice invoice, IReadOnlyList<LineItem> taxLines) =>
        InvoiceMath.HasTaxCodes(taxLines) || invoice.TaxParts.Count > 0;

    private TaxWording WordingFor(Invoice invoice, CompanyData data, IReadOnlyList<LineItem> taxLines, Models.Entities.Customer? customer)
    {
        if (!IsHealed(invoice, taxLines))
            return TaxWording.None;

        var catalog = new TaxCodeCatalog(data, _rules);
        var notes = new List<string>();
        var reverseChargeNoted = false;
        foreach (var id in taxLines.Select(l => l.TaxCodeId).OfType<string>().Where(id => id.Length > 0).Distinct())
        {
            var code = catalog.Resolve(id, InvoiceParticulars.TaxPoint(invoice));
            var reverseCharge = IsReverseChargeSale(id, code);
            reverseChargeNoted |= reverseCharge;
            var note = code?.InvoiceNote;
            AddNote(notes, string.IsNullOrWhiteSpace(note) && reverseCharge ? ReverseChargeNote : note);
        }

        if (!reverseChargeNoted && invoice.TaxParts.Any(p => p.ReverseCharge))
            AddNote(notes, ReverseChargeNote);

        foreach (var cashBasis in InvoiceParticulars.CashBasisNotes(data, _rules))
            AddNote(notes, cashBasis);
        AddNote(notes, InvoiceParticulars.BusinessNote(data, customer, _rules));

        var numbers = RegistrationLines(data);
        return new TaxWording(notes, numbers.Count > 0 ? string.Join(" \u2022 ", numbers) : null);
    }

    private static void AddNote(List<string> notes, string? note)
    {
        if (!string.IsNullOrWhiteSpace(note) && !notes.Contains(note.Trim()))
            notes.Add(note.Trim());
    }

    // Rules files name their reverse-charge sale codes "reverse-charge" and mostly file them as zero-rated, so the id says what the treatment does not.
    private static bool IsReverseChargeSale(string codeId, ResolvedTaxCode? code) =>
        code?.Treatment == TaxTreatment.ReverseCharge || codeId.Contains("reverse-charge", StringComparison.OrdinalIgnoreCase);

    // A part at 0% that comes to nothing is a levy not charged at present, so it is left off while another part carries the tax.
    private static List<RecordedTaxPart> PrintedParts(IReadOnlyList<RecordedTaxPart> charged) =>
        charged.Any(p => p.Percent != 0 || p.Amount != 0)
            ? charged.Where(p => p.Percent != 0 || p.Amount != 0).ToList()
            : charged.ToList();

    // "Each" is what a thing is counted in, which is what a bare number already says, so only a real unit is printed.
    private static string UnitLabel(string? unit) =>
        string.IsNullOrWhiteSpace(unit) || unit == Models.Inventory.StockUnits.Each ? string.Empty : unit;

    // A quantity is read against a price, so a fraction shows both of its decimal places, a third only when there is one, and a whole count stays whole.
    private static string Quantity(decimal value, System.Globalization.NumberFormatInfo? numbers = null)
    {
        var rounded = decimal.Round(value, 3, MidpointRounding.AwayFromZero);
        return rounded.ToString(rounded == decimal.Truncate(rounded) ? "0" : "0.00#",
            numbers ?? System.Globalization.NumberFormatInfo.InvariantInfo);
    }

    // A stored figure that went negative (an older save, an imported sheet) is still not something to
    // put in front of a customer. The math that produces them cannot go below zero any more.
    private static decimal NonNegative(decimal amount) => Math.Max(0m, amount);

    /// <summary>
    /// Renders an invoice to HTML using the specified template.
    /// </summary>
    /// <param name="invoice">The invoice to render.</param>
    /// <param name="template">The template to use for rendering.</param>
    /// <param name="companyData">Company data for company info and customer lookup.</param>
    /// <param name="currencySymbol">Currency symbol to use (defaults to $).</param>
    /// <param name="editable">True when rendering for the in-app editor, which keeps the tax, shipping and discount rows and the on-paper input fields.</param>
    /// <param name="labels">The wording to print around the figures. Defaults to the invoice wording.</param>
    /// <param name="taxLines">The lines the tax is worked out from, when the editor prints rows a save leaves out. Defaults to every line.</param>
    /// <param name="india">The Indian document's particulars. Defaults to those an Indian company's invoice has.</param>
    /// <param name="freePlanLine">True when the page is printed on the free plan, which adds the free plan's line at its foot.</param>
    /// <returns>The rendered HTML string.</returns>
    public string RenderInvoice(
        Invoice invoice,
        InvoiceTemplate template,
        CompanyData companyData,
        string currencySymbol = "$",
        bool editable = false,
        DocumentLabels? labels = null,
        IReadOnlyList<LineItem>? taxLines = null,
        IndiaInvoiceDetails? india = null,
        bool freePlanLine = false) =>
        // A Brazilian invoice is its NFS-e, so it prints as the DANFSe, and the editor shows the DANFSe it will issue.
        labels?.IsQuote != true && Brazil.BrazilCompany.PrintsAsDanfse(companyData, invoice)
            ? Brazil.DanfseHtml.Render(companyData, invoice)
            // A Pakistani sales tax invoice prints FBR's particulars, logo and QR code; the editor keeps the paper it can edit.
            : labels?.IsQuote != true && !editable && Pakistan.FbrInvoiceHtml.PrintsAsFbr(companyData, invoice)
            ? FreePlanLine(Pakistan.FbrInvoiceHtml.Render(companyData, invoice), freePlanLine)
            : Render(invoice, template, companyData, currencySymbol, editable, labels, taxLines, india, freePlanLine,
                editable ? null : labels?.IsQuote == true ? EInvoicePrint.ForQuote(companyData) : EInvoicePrint.For(companyData, invoice, _t));

    private string Render(Invoice invoice, InvoiceTemplate template, CompanyData companyData, string currencySymbol, bool editable,
        DocumentLabels? labels, IReadOnlyList<LineItem>? taxLines, IndiaInvoiceDetails? india, bool freePlanLine, EInvoicePrintout? marks,
        Models.Entities.Customer? sampleCustomer = null)
    {
        var customer = sampleCustomer ?? companyData.GetCustomer(invoice.CustomerId);
        var companySettings = companyData.Settings;
        taxLines ??= invoice.LineItems;
        var preparedInSource = labels?.IsQuote == true ? PreparedInArgoBooks.QuoteSource : PreparedInArgoBooks.InvoiceSource;

        var html = InvoiceHtmlTemplates.GetTemplate(template.BaseTemplate);
        var wording = WordingFor(invoice, companyData, taxLines, customer);
        // A quote asks for no payment and is no GST document, so only an invoice prints the Indian blocks.
        if (labels?.HidePaymentDetails != true)
            india ??= Services.India.IndiaInvoices.Details(invoice, companyData, _rules, _rate);

        if (india == null)
        {
            var czech = Czech.CzechPack.IsOn(companyData);
            var colombia = Colombia.ColombiaInvoiceHtml.IsOn(companyData);
            var spain = Spain.SpainRelease.IsOn(companyData);
            if (czech)
                labels = Czech.CzechInvoiceHtml.Labels(labels ?? DocumentLabels.Invoice, template, companyData, editable);
            else if (colombia)
                labels = Colombia.ColombiaInvoiceHtml.Labels(labels ?? DocumentLabels.Invoice, template, editable);
            else if (spain)
                labels = Spain.SpanishInvoiceHtml.Labels(labels ?? DocumentLabels.Invoice, template, editable);
            var context = BuildContext(invoice, template, customer, companySettings, currencySymbol, lockAspectRatio: true, companyData.Payments, editable, labels,
                taxLines, wording, companyData, marks);
            if (czech)
                Czech.CzechInvoiceHtml.AddTo(context, invoice, template, customer, companyData, labels!, editable, _rules, labels!.Wording.TaxWords ?? _t);
            else if (colombia)
                Colombia.ColombiaInvoiceHtml.AddTo(context, customer, companyData, labels!);
            else if (spain)
                Spain.SpanishInvoiceHtml.AddTo(context, invoice, customer, companyData, labels!, editable);
            var bir = !czech && !editable && labels?.HidePaymentDetails != true && Philippines.BirPack.IsOn(companyData);
            if (bir)
                Philippines.BirInvoiceHtml.AddTo(context, invoice, template, customer, companyData);
            if (bir)
                Philippines.BirInvoiceSeller.TakeFromFooter(context, template);
            var page = ProcessTemplate(html, context);
            if (bir)
                page = Philippines.BirInvoiceHtml.AddWithholdingLine(page, invoice, companyData, template);
            if (bir)
                page = Philippines.BirInvoiceSeller.AddTo(page, template, companyData);
            return Finish(czech ? Czech.CzechInvoiceHtml.WidenDescriptions(page) : colombia ? Colombia.ColombiaInvoiceHtml.Finish(page, marks, Colombia.ColombiaInvoiceHtml.HasNoDueDate(labels!)) : page);
        }

        // Three copies print the whole document once for each label, one after another in the same file.
        var copies = IndiaInvoiceHtml.CopyLabels(india, template).Select(copyLabel =>
        {
            var context = BuildContext(invoice, template, customer, companySettings, currencySymbol, lockAspectRatio: true, companyData.Payments, editable, labels,
                taxLines, wording, companyData, marks);
            IndiaInvoiceHtml.AddTo(context, invoice, template, customer, companySettings.Company, india, editable, copyLabel, context["LogoSrc"] as string ?? "");
            return ProcessTemplate(html, context);
        }).ToList();
        return Finish(JoinCopies(copies));

        string Finish(string page) => freePlanLine ? MadeWithArgoBooks.AddFreePlanLine(page, preparedInSource) : page;
    }

    private static string FreePlanLine(string page, bool freePlanLine) =>
        freePlanLine ? MadeWithArgoBooks.AddFreePlanLine(page, PreparedInArgoBooks.InvoiceSource) : page;

    private static string JoinCopies(IReadOnlyList<string> copies)
    {
        if (copies.Count == 1)
            return copies[0];
        var bodies = copies.Skip(1).Select(copy =>
        {
            var start = copy.IndexOf('>', copy.IndexOf("<body", StringComparison.OrdinalIgnoreCase)) + 1;
            var end = copy.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
            return "<div style=\"break-before: page; page-break-before: always;\"></div>" + copy[start..end];
        });
        var first = copies[0];
        return first.Insert(first.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase), string.Concat(bodies));
    }

    /// <summary>
    /// Renders a quote to HTML with the same templates an invoice uses, so the customer sees the
    /// layout the business already chose. The quote is mapped onto a throwaway invoice because the
    /// templates take one; nothing about it is stored.
    /// </summary>
    /// <param name="freePlanLine">True when the page is printed on the free plan, which adds the free plan's line at its foot.</param>
    public string RenderQuote(
        Quote quote,
        InvoiceTemplate template,
        CompanyData companyData,
        string currencySymbol = "$",
        bool freePlanLine = false) =>
        RenderInvoice(quote.ToRenderableInvoice(), template, companyData, currencySymbol,
            editable: false, DocumentLabels.ForQuote(template.HeaderText), freePlanLine: freePlanLine);

    /// <summary>
    /// Renders a preview invoice (for template designer) with sample data.
    /// </summary>
    public string RenderPreview(InvoiceTemplate template, CompanySettings companySettings, bool lockAspectRatio = true)
    {
        // Create sample invoice data for preview
        var sampleInvoice = new Invoice
        {
            Id = "INV-0001",
            InvoiceNumber = "INV-0001",
            IssueDate = DateTime.Today,
            DueDate = DateTime.Today.AddDays(30),
            Subtotal = 1250.00m,
            TaxRate = 10m,
            TaxAmount = 125.00m,
            Total = 1375.00m,
            AmountPaid = 0m,
            Balance = 1375.00m,
            Notes = !string.IsNullOrWhiteSpace(template.DefaultNotes)
                ? template.DefaultNotes
                : "Example notes section. This area can contain additional information for your customer.",
            LineItems =
            [
                new() { Description = "Example Product 1", Quantity = 1, UnitPrice = 800.00m },
                new() { Description = "Example Product 2", Quantity = 1, UnitPrice = 250.00m },
                new() { Description = "Example Product 3", Quantity = 2, UnitPrice = 100.00m }
            ]
        };

        var sampleCustomer = new Models.Entities.Customer
        {
            Name = "Example Customer",
            Email = "customer@example.com",
            Address = new Models.Common.Address
            {
                Street = "123 Example Street",
                City = "Example City",
                State = "EX",
                ZipCode = "12345",
                Country = "Example Country"
            }
        };

        // Override company info with generic placeholders for the preview
        var previewCompanySettings = new CompanySettings
        {
            Company = new CompanyInfo
            {
                Name = "Your Company",
                Address = companySettings.Company.Address ?? "Your Address",
                Email = companySettings.Company.Email ?? "your@email.com",
                Phone = companySettings.Company.Phone ?? "Your Phone",
                City = companySettings.Company.City ?? "Your City",
                ProvinceState = companySettings.Company.ProvinceState ?? "Your Province",
                Country = companySettings.Company.Country ?? "Your Country"
            }
        };

        var html = InvoiceHtmlTemplates.GetTemplate(template.BaseTemplate);
        var context = BuildContext(sampleInvoice, template, sampleCustomer, previewCompanySettings, "$", lockAspectRatio, payments: null);
        return ProcessTemplate(html, context);
    }

    /// <summary>Renders the template designer's preview as an Indian invoice from sample lines, so its Indian options show, or returns null for any other company.</summary>
    public string? RenderIndiaPreview(InvoiceTemplate template, CompanyData companyData)
    {
        if (!Services.India.IndiaCompany.Is(companyData) || Services.India.IndiaInvoices.HomeState(companyData) is not { } home)
            return null;

        var kind = Services.India.IndiaCompany.GstRegistration(companyData) == null ? DocumentKind.Invoice : DocumentKind.TaxInvoice;
        var number = DocumentNumbering.Format(DocumentNumbering.DefaultPattern(kind),
            DocumentNumbering.FinancialYearOf(DateTime.Today), 1);
        var invoice = new Invoice
        {
            Id = number,
            InvoiceNumber = number,
            IssueDate = DateTime.Today,
            DueDate = DateTime.Today.AddDays(30),
            OriginalCurrency = "INR",
            Balance = 1m,
            Notes = !string.IsNullOrWhiteSpace(template.DefaultNotes)
                ? template.DefaultNotes
                : "Example notes section. This area can contain additional information for your customer.",
            LineItems =
            [
                new() { Description = "Example Product 1", Quantity = 1, UnitPrice = 800.00m },
                new() { Description = "Example Product 2", Quantity = 1, UnitPrice = 250.00m },
                new() { Description = "Example Product 3", Quantity = 2, UnitPrice = 100.25m }
            ]
        };
        var customer = new Models.Entities.Customer
        {
            Name = "Example Customer",
            Address = new Address { Street = "123 Example Street", City = "Example City", State = home.Name, Country = "India" }
        };
        var rate = kind == DocumentKind.TaxInvoice ? 18m : 0m;
        var india = new IndiaInvoiceDetails
        {
            Kind = kind,
            Gstin = Services.India.IndiaCompany.Gstin(companyData),
            State = home,
            PartyState = home,
            PlaceOfSupply = home,
            Lines = [new("9403", "NOS", rate), new("9401", "NOS", rate), new("9405", "NOS", rate)],
            UpiId = companyData.Settings.Company.India?.UpiId is { Length: > 0 } upi ? upi.Trim() : null
        };

        var html = InvoiceHtmlTemplates.GetTemplate(template.BaseTemplate);
        var copies = IndiaInvoiceHtml.CopyLabels(india, template).Select(copyLabel =>
        {
            var context = BuildContext(invoice, template, customer, companyData.Settings, "₹", lockAspectRatio: true, payments: null);
            IndiaInvoiceHtml.AddTo(context, invoice, template, customer, companyData.Settings.Company, india, editable: false, copyLabel,
                context["LogoSrc"] as string ?? "");
            return ProcessTemplate(html, context);
        }).ToList();
        return JoinCopies(copies);
    }

    /// <summary>Renders the template designer's preview as a Czech invoice from sample lines, with the company's own IČO, register entry, VAT state and account, or returns null for any other company.</summary>
    public string? RenderCzechPreview(InvoiceTemplate template, CompanyData companyData)
    {
        if (!Czech.CzechPack.IsOn(companyData))
            return null;

        var (invoice, customer) = Czech.CzechInvoiceHtml.PreviewSample(template, companyData, _rules);
        return Render(invoice, template, companyData, CurrencyInfo.GetSymbol(invoice.OriginalCurrency), editable: false, labels: null, taxLines: null,
            india: null, freePlanLine: false, marks: null, customer);
    }

    /// <summary>
    /// Generates plain text version of the invoice for email fallback.
    /// </summary>
    public string RenderPlainText(
        Invoice invoice,
        InvoiceTemplate template,
        CompanyData companyData,
        string currencySymbol = "$",
        DocumentLabels? labels = null)
    {
        labels ??= DocumentLabels.Invoice;
        var customer = companyData.GetCustomer(invoice.CustomerId);
        var companySettings = companyData.Settings;
        var decimals = DecimalsFor(invoice);
        var sb = new StringBuilder();

        var coded = InvoiceMath.HasTaxCodes(invoice.LineItems);
        var printedParts = coded ? PrintedParts(invoice.TaxParts.Where(p => !p.ReverseCharge).ToList()) : [];
        var included = coded && invoice.PricesIncludeTax && printedParts.Count > 0;
        var extras = ExtrasFor(invoice, template, companyData, customer, labels, editable: false, coded, printedParts, included, currencySymbol, decimals);

        // Header
        sb.AppendLine($"{labels.HeaderText ?? extras.Title ?? template.HeaderText}");
        sb.AppendLine(new string('=', 50));
        sb.AppendLine();

        var wording = WordingFor(invoice, companyData, invoice.LineItems, customer);

        // Company info
        sb.AppendLine(companySettings.Company.Name);
        if (!string.IsNullOrWhiteSpace(companySettings.Company.Address))
            sb.AppendLine(companySettings.Company.Address);
        if (wording.RegistrationNumbers != null)
            sb.AppendLine(wording.RegistrationNumbers);
        if (!string.IsNullOrWhiteSpace(companySettings.Company.Email))
            sb.AppendLine(companySettings.Company.Email);
        sb.AppendLine();

        // Invoice details
        sb.AppendLine($"{labels.NumberLabel}: {invoice.InvoiceNumber}");
        sb.AppendLine($"Date: {InvoiceDate(invoice.IssueDate)}");
        sb.AppendLine($"{labels.DueDateLabel}: {InvoiceDate(invoice.DueDate)}");
        if (extras.ShowSupplyDate)
            sb.AppendLine($"{_t.Translate("Date of supply")}: {extras.SupplyDate}");
        sb.AppendLine();

        // Bill to
        sb.AppendLine("BILL TO:");
        sb.AppendLine(customer?.Name ?? "Unknown Customer");
        if (extras.CustomerCompanyName != null)
            sb.AppendLine(extras.CustomerCompanyName);
        var customerAddress = customer?.Address.ToString();
        if (!string.IsNullOrWhiteSpace(customerAddress))
            sb.AppendLine(customerAddress);
        if (!string.IsNullOrWhiteSpace(customer?.Email))
            sb.AppendLine(customer.Email);
        if (extras.CustomerTaxNumberLine != null)
            sb.AppendLine(extras.CustomerTaxNumberLine);
        sb.AppendLine();

        // Line items
        sb.AppendLine(new string('-', 50));
        sb.AppendLine("ITEMS:");
        sb.AppendLine(new string('-', 50));

        foreach (var (item, index) in invoice.LineItems.Select((item, index) => (item, index)))
        {
            sb.AppendLine($"{item.Description}");
            var unit = UnitLabel(item.Unit);
            var qty = Quantity(item.Quantity) + (unit.Length > 0 ? $" {unit}" : string.Empty);
            var rate = extras.ShowLineRates && extras.LineRates[index].Length > 0 ? $" ({extras.LineRateHeader.TrimEnd('%', ' ')} {extras.LineRates[index]})" : string.Empty;
            sb.AppendLine($"  {qty} x {currencySymbol}{Money(item.UnitPrice, decimals, invoice.OriginalCurrency)} = {currencySymbol}{Money(item.Subtotal, decimals, invoice.OriginalCurrency)}{rate}");
        }

        sb.AppendLine(new string('-', 50));

        foreach (var note in wording.Notes)
            sb.AppendLine(note);
        if (included)
        {
            sb.AppendLine(PricesIncludeTaxNote);
            if (extras.Summary.Count == 0)
            {
                foreach (var part in printedParts)
                    sb.AppendLine($"{PartLabel(part)}: {currencySymbol}{Money(NonNegative(part.Amount), decimals, invoice.OriginalCurrency)}");
            }
        }
        foreach (var (label, net, tax) in extras.Summary)
            sb.AppendLine($"{label}: {_t.Translate("Net")} {net}, {extras.SummaryTaxHeader} {tax}");
        if (extras.HomeCurrencyTaxLine != null)
        {
            sb.AppendLine(extras.HomeCurrencyTaxLine);
            sb.AppendLine(extras.HomeCurrencyRateLine);
        }
        if (wording.Notes.Count > 0 || included || extras.Summary.Count > 0 || extras.HomeCurrencyTaxLine != null)
            sb.AppendLine(new string('-', 50));

        // Totals
        sb.AppendLine($"Subtotal: {currencySymbol}{Money(NonNegative(invoice.Subtotal), decimals, invoice.OriginalCurrency)}");
        if (coded)
        {
            // Tax the prices already hold is listed above the totals, since adding it here would not sum to the total.
            if (!included)
            {
                foreach (var part in printedParts)
                    sb.AppendLine($"{PartLabel(part)}: {currencySymbol}{Money(NonNegative(part.Amount), decimals, invoice.OriginalCurrency)}");
            }
        }
        else if (invoice.TaxRate > 0)
        {
            var taxLabel = TaxName(companySettings.Company.Country);
            // A fixed tax stores a dollar amount in TaxRate, so only a percent tax gets a "(x%)" suffix.
            var taxRateSuffix = invoice.TaxIsFixed ? "" : $" ({invoice.TaxRate}%)";
            sb.AppendLine($"{taxLabel}{taxRateSuffix}: {currencySymbol}{Money(NonNegative(invoice.TaxAmount), decimals, invoice.OriginalCurrency)}");
        }
        // Shipping is part of the stored Total, so the breakdown must list it or it won't sum to TOTAL.
        if (invoice.ShippingAmount > 0)
            sb.AppendLine($"Shipping: {currencySymbol}{Money(invoice.ShippingAmount, decimals, invoice.OriginalCurrency)}");
        if (invoice.SecurityDeposit > 0)
            sb.AppendLine($"Security Deposit: {currencySymbol}{Money(invoice.SecurityDeposit, decimals, invoice.OriginalCurrency)}");
        if (invoice.CustomFeeAmount > 0)
            sb.AppendLine($"{BuildFeeLabel(invoice)}: {currencySymbol}{Money(CalculateCustomFee(invoice), decimals, invoice.OriginalCurrency)}");
        if (invoice.DiscountAmount > 0)
        {
            var discountLabel = invoice.DiscountIsPercent ? $"Discount ({invoice.DiscountAmount}%)" : "Discount";
            sb.AppendLine($"{discountLabel}: -{currencySymbol}{Money(CalculateDiscount(invoice), decimals, invoice.OriginalCurrency)}");
        }
        sb.AppendLine($"TOTAL: {currencySymbol}{Money(NonNegative(invoice.Total), decimals, invoice.OriginalCurrency)}");

        if (invoice.AmountPaid > 0)
            sb.AppendLine($"Amount Paid: -{currencySymbol}{Money(invoice.AmountPaid, decimals, invoice.OriginalCurrency)}");
        if (invoice.AmountCredited > 0)
            sb.AppendLine($"Credit: -{currencySymbol}{Money(invoice.AmountCredited, decimals, invoice.OriginalCurrency)}");
        if (invoice.AmountWrittenOff > 0)
            sb.AppendLine($"Written off: -{currencySymbol}{Money(invoice.AmountWrittenOff, decimals, invoice.OriginalCurrency)}");
        if (invoice.AmountPaid > 0 || invoice.AmountCredited > 0 || invoice.AmountWrittenOff > 0)
            sb.AppendLine($"Balance Due: {currencySymbol}{Money(invoice.Balance, decimals, invoice.OriginalCurrency)}");

        sb.AppendLine();

        // The customer message, which the HTML invoice always prints in its footer.
        if (!string.IsNullOrWhiteSpace(invoice.Notes))
        {
            sb.AppendLine("NOTES:");
            sb.AppendLine(invoice.Notes);
            sb.AppendLine();
        }

        if (!labels.HidePaymentDetails && template.ShowPaymentInstructions && !string.IsNullOrWhiteSpace(template.PaymentInstructions))
        {
            sb.AppendLine("PAYMENT INSTRUCTIONS:");
            sb.AppendLine(template.PaymentInstructions);
            sb.AppendLine();
        }

        if ((labels.IsQuote ? EInvoicePrint.ForQuote(companyData) : EInvoicePrint.For(companyData, invoice, _t)) is { } marks)
        {
            foreach (var line in marks.TextLines(_t))
                sb.AppendLine(line);
            sb.AppendLine();
        }

        // Footer
        sb.AppendLine(new string('=', 50));
        sb.AppendLine(template.FooterText);

        return sb.ToString();
    }

    /// <summary>The particulars a country's law adds to an invoice, worked out once for the HTML and the plain text.</summary>
    private sealed record Extras(
        string? Title,
        string? CustomerCompanyName,
        string? CustomerTaxNumberLine,
        bool ShowSupplyDate,
        string SupplyDate,
        string SupplyDateIso,
        IReadOnlyList<string> LineRates,
        bool ShowLineRates,
        string LineRateHeader,
        IReadOnlyList<(string Label, string Net, string Tax)> Summary,
        string SummaryTaxHeader,
        string? HomeCurrencyTaxLine,
        string? HomeCurrencyRateLine,
        IReadOnlyList<(string Label, string Net, string Tax)> HomeSummary,
        string HomeSummaryNetHeader,
        string HomeSummaryTaxHeader)
    {
        public static readonly Extras None = new(null, null, null, false, string.Empty, string.Empty, [], false, string.Empty, [], string.Empty, null, null,
            [], string.Empty, string.Empty);
    }

    private Extras ExtrasFor(Invoice invoice, InvoiceTemplate template, CompanyData data, Models.Entities.Customer? customer, DocumentLabels labels,
        bool editable, bool coded, IReadOnlyList<RecordedTaxPart> printedParts, bool taxIncluded, string currencySymbol, int decimals)
    {
        var w = labels.Wording;
        var t = w.TaxWords ?? _t;
        var system = TaxSystems.For(data.Settings.Company.Country);
        var systemLabel = w.TaxName ?? TaxName(data.Settings.Company.Country);
        // A Canadian or US line can carry a provincial, state or combined rate, which the name of one tax would misstate.
        var rateLabel = system is TaxSystem.GstHst or TaxSystem.SalesTax ? w.TaxName ?? TaxSystems.InvoiceLabel(TaxSystem.Tax) : systemLabel;

        var companyName = customer?.CompanyName?.Trim();
        if (string.IsNullOrEmpty(companyName) || string.Equals(companyName, customer!.Name.Trim(), StringComparison.OrdinalIgnoreCase))
            companyName = null;
        var taxLine = customer == null || string.IsNullOrWhiteSpace(customer.TaxNumber)
            ? null
            : InvoiceParticulars.CustomerNumberLine(data, customer, _rules)
              ?? $"{PeruChileNumberWord(InvoiceParticulars.CustomerCountry(data, customer), customer) ?? NumberWord(InvoiceParticulars.CustomerCountry(data, customer), t)}: {customer.TaxNumber.Trim()}";

        var title = labels.HeaderText == null
            ? PeruChileTitle(data, invoice, template.HeaderText)
              ?? InvoiceParticulars.Title(template.HeaderText, data, customer, _rules, invoice.LineItems.Select(l => l.TaxCodeId))
            : null;

        var supplied = invoice.SupplyDate ?? invoice.IssueDate;
        var showSupply = labels.ShowsSupplyDate && (editable || supplied.Date != invoice.IssueDate.Date);

        var catalog = new TaxCodeCatalog(data, _rules);
        var taxPoint = InvoiceParticulars.TaxPoint(invoice);
        var codes = invoice.LineItems.Select(l => catalog.Resolve(l.TaxCodeId, taxPoint)).ToList();
        var lineRates = invoice.LineItems.Select((l, i) => LineRate(l.TaxCodeId, codes[i], w, t)).ToList();
        var showLineRates = coded && codes.Any(InvoiceParticulars.ShowsRate);

        string? homeTax = null, homeRate = null;
        HomeCurrencyRate? home = null;
        decimal homeRateValue = 0;
        if (!editable && InvoiceParticulars.HomeCurrencyRateFor(invoice, data, _rules) is { } need
            && InvoiceParticulars.TaxFor(invoice, need.AgencyId) is var tax && tax > 0
            && InvoiceParticulars.ConversionRate(need, _bankRate, _rate) is (var rate, var bank))
        {
            (home, homeRateValue) = (need, rate);
            var places = CurrencyInfo.GetByCode(need.To).DecimalPlaces;
            var converted = InvoiceParticulars.Convert(tax, rate, need.To);
            homeTax = $"{string.Format(t.Translate("{0} in {1}"), systemLabel, need.To)}: {w.Money(converted, CurrencyInfo.GetSymbol(need.To), places, need.To)}{w.CodeSuffix(need.To)}";
            var source = bank == null
                ? string.Format(t.Translate("Exchange rate on {0}"), w.FormatDate(need.Date))
                : string.Format(t.Translate("{0} rate on {1}"), w.TaxWords?.Translate(bank.Bank) ?? bank.Bank, w.FormatDate(bank.PublishedOn)) + (bank.Table == null ? string.Empty : $" ({bank.Table})");
            homeRate = $"{source}: 1 {need.From} = {w.Number(rate)} {need.To}";
        }

        List<(string, string, string)> summary = [];
        List<(string, string, string)> homeSummary = [];
        if (!editable && coded && InvoiceParticulars.SummaryAddsUp(codes))
        {
            string Amount(decimal value) => w.Money(NonNegative(value), currencySymbol, decimals, invoice.OriginalCurrency);
            var rows = printedParts.Where(p => p.Percent != 0)
                .Select(p => new TaxSummaryRow(PartLabel(p, w), p.Taxable, p.Amount))
                .Concat(InvoiceParticulars.UntaxedRows(invoice, id => catalog.Resolve(id, taxPoint), t))
                .ToList();
            var mixed = lineRates.Where((r, i) => InvoiceParticulars.ShowsRate(codes[i])).Distinct().Count() > 1;
            // The totals name the amount before tax only when one rate covers the whole subtotal, which a discount, fee, shipping or an untaxed line breaks.
            var baseHidden = labels.ShowsTaxBaseAtEveryRate && rows.Count > 0 && (rows.Count > 1 || rows[0].Net != NonNegative(invoice.Subtotal));
            if (rows.Count > 0 && (mixed || taxIncluded || baseHidden))
                summary = rows.Select(r => (r.Label, Amount(r.Net), Amount(r.Tax))).ToList();
            if (labels.ShowsTaxBaseAtEveryRate && home != null)
            {
                var places = CurrencyInfo.GetByCode(home.To).DecimalPlaces;
                string HomeAmount(decimal value) => w.Money(InvoiceParticulars.Convert(NonNegative(value), homeRateValue, home.To), CurrencyInfo.GetSymbol(home.To), places, home.To);
                homeSummary = rows.Select(r => (r.Label, HomeAmount(r.Net), HomeAmount(r.Tax))).ToList();
            }
        }

        return new Extras(title, companyName, taxLine, showSupply, w.FormatDate(supplied),
            supplied.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            lineRates, showLineRates, $"{rateLabel} %", summary, rateLabel, homeTax, homeRate, homeSummary,
            home == null ? string.Empty : string.Format(t.Translate("{0} in {1}"), t.Translate("Net"), home.To),
            home == null ? string.Empty : string.Format(t.Translate("{0} in {1}"), rateLabel, home.To));
    }

    // The rate column writes a percent the document's own way; a word such as "Exempt" comes from the tax wording.
    private static string LineRate(string? codeId, ResolvedTaxCode? code, DocumentWording w, ITranslationProvider t)
    {
        var text = InvoiceParticulars.LineRate(codeId, code, t);
        return code != null && text == TaxCodeNames.Percent(code.Percent) ? w.Percent(code.Percent) : text;
    }

    private static string PartLabel(RecordedTaxPart part, DocumentWording w) => $"{w.TaxName ?? part.Name} {w.Percent(part.Percent)}";

    // A customer in a country with a value added tax knows its number by that name, and a Mexican one as its RFC.
    private string NumberWord(string? country, ITranslationProvider t) =>
        IsMexico(country) ? MexicanNumberName
        : TaxSystems.For(Countries.Find(country)?.Name ?? country) == TaxSystem.VAT || _rules.MemberOf(country) != null ? t.Translate("VAT number") : t.Translate("Tax number");

    // Built here rather than in each template, since every template prints the summary the same way under its tax notes.
    private static string? TaxDetailsHtml(Extras extras, InvoiceTemplate template, ITranslationProvider t)
    {
        if (extras.Summary.Count == 0 && extras.HomeCurrencyTaxLine == null)
            return null;

        static string E(string text) => WebUtility.HtmlEncode(text);
        var color = E(template.TextColor);
        var sb = new StringBuilder();
        void Table(IReadOnlyList<(string Label, string Net, string Tax)> rows, string netHeader, string taxHeader)
        {
            var cell = $"padding: 2px 0 2px 18px; font-size: 12px; color: {color}; text-align: right;";
            sb.Append($"<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin: 6px 0 6px 0; border-collapse: collapse;\">");
            sb.Append($"<tr><td style=\"padding: 2px 0; font-size: 12px; font-weight: 600; color: {color};\">{E(t.Translate("Rate"))}</td>");
            sb.Append($"<td style=\"{cell} font-weight: 600;\">{E(netHeader)}</td><td style=\"{cell} font-weight: 600;\">{E(taxHeader)}</td></tr>");
            foreach (var (label, net, tax) in rows)
                sb.Append($"<tr><td style=\"padding: 2px 0; font-size: 12px; color: {color};\">{E(label)}</td><td style=\"{cell}\">{E(net)}</td><td style=\"{cell}\">{E(tax)}</td></tr>");
            sb.Append("</table>");
        }

        if (extras.Summary.Count > 0)
            Table(extras.Summary, t.Translate("Net"), extras.SummaryTaxHeader);

        if (extras.HomeSummary.Count > 0)
            Table(extras.HomeSummary, extras.HomeSummaryNetHeader, extras.HomeSummaryTaxHeader);

        if (extras.HomeCurrencyTaxLine != null)
        {
            sb.Append($"<p style=\"margin: 0 0 4px 0; font-size: 13px; color: {color};\">{E(extras.HomeCurrencyTaxLine)}</p>");
            sb.Append($"<p style=\"margin: 0 0 4px 0; font-size: 12px; color: {color};\">{E(extras.HomeCurrencyRateLine!)}</p>");
        }

        return sb.ToString();
    }

    private Dictionary<string, object?> BuildContext(
        Invoice invoice,
        InvoiceTemplate template,
        Models.Entities.Customer? customer,
        CompanySettings companySettings,
        string currencySymbol,
        bool lockAspectRatio,
        IEnumerable<Payment>? payments,
        bool editable = false,
        DocumentLabels? labels = null,
        IReadOnlyList<LineItem>? taxLines = null,
        TaxWording? wording = null,
        CompanyData? data = null,
        EInvoicePrintout? marks = null)
    {
        labels ??= DocumentLabels.Invoice;
        wording ??= TaxWording.None;
        var w = labels.Wording;
        var t = w.TaxWords ?? _t;
        // The logo the document went out with, which is not always the one on the template today.
        var logo = LogoHistory.LogoFor(invoice.LogoId, companySettings, template);
        // A quote renders as a draft, which is never overdue.
        var isOverdue = invoice.IsOverdue;
        var decimals = DecimalsFor(invoice);
        string Cash(decimal amount) => w.Money(amount, currencySymbol, decimals, invoice.OriginalCurrency);

        // Processing-fee row logic: - If the customer has already paid online with a fee (sum of Payment.ProcessingFee > 0), show the actual fee, even when Balance == 0.
        var invoiceCurrency = string.IsNullOrEmpty(invoice.OriginalCurrency)
            ? "USD" : invoice.OriginalCurrency;
        var actualProcessingFee = payments?
            .Where(p => p.InvoiceId == invoice.Id
                        && !p.IsRefund
                        && string.Equals(
                            string.IsNullOrEmpty(p.OriginalCurrency) ? "USD" : p.OriginalCurrency,
                            invoiceCurrency,
                            StringComparison.OrdinalIgnoreCase))
            .Sum(p => p.ProcessingFee) ?? 0m;

        var portalConfigured = IsPortalConfigured(companySettings);
        // Passing the fee to the customer is a per-invoice setting, defaulting to on.
        var passProcessingFee = invoice.PassProcessingFee ?? true;
        var feesActive = portalConfigured && passProcessingFee && ProcessingFee.AppliesTo(invoiceCurrency);
        // IsPaidInFull, not Balance alone: a paid invoice can keep a fraction of a cent of balance,
        // and the fee's fixed part would turn that into a charge.
        var hasUnpaidBalance = invoice.Balance > 0 && !invoice.IsPaidInFull;
        var estimatedProcessingFee = hasUnpaidBalance && feesActive
            ? ProcessingFee.For(invoice.Balance)
            : 0m;
        // Fees already charged AND the estimate on what is still owed.
        var displayProcessingFee = actualProcessingFee + estimatedProcessingFee;
        // In the editor, keep the fee row present whenever the fee applies so the
        // live recompute can fill it in as the user types (even from a $0 start).
        var showProcessingFeeRow = (displayProcessingFee > 0 || (editable && feesActive))
                                   && !labels.HidePaymentDetails;

        // A coded document lists each part it charges; the editor keeps one box for the whole tax, so a typed tax can scale the parts.
        var coded = InvoiceMath.HasTaxCodes(taxLines ?? invoice.LineItems);
        var chargedParts = coded ? invoice.TaxParts.Where(p => !p.ReverseCharge).ToList() : [];
        // The editor's script rebuilds the part rows from every part it works out, so only the customer's copy leaves a part out.
        if (!editable)
            chargedParts = PrintedParts(chargedParts);
        // Tax the prices already hold sits under the items, since a row among the totals would read as added to them.
        var taxIncluded = coded && invoice.PricesIncludeTax && chargedParts.Count > 0;
        var includedInNote = taxIncluded && !editable;
        var onePartInBox = coded && editable && chargedParts.Count == 1;
        var taxPartRows = coded && !onePartInBox && !includedInNote && (template.ShowTaxBreakdown || editable)
            ? chargedParts.Select(p => new Dictionary<string, object?>
            {
                ["PartLabel"] = PartLabel(p, w),
                ["PartAmount"] = Cash(NonNegative(p.Amount)),
                ["PartKey"] = TaxPartMath.KeyOf(p)
            }).ToList()
            : [];
        var includedTaxRows = includedInNote && template.ShowTaxBreakdown
            ? chargedParts.Select(p => new Dictionary<string, object?>
            {
                ["PartLabel"] = PartLabel(p, w),
                ["PartAmount"] = Cash(NonNegative(p.Amount))
            }).ToList()
            : [];
        var extras = data == null
            ? Extras.None
            : ExtrasFor(invoice, template, data, customer, labels, editable, coded, chargedParts, taxIncluded, currencySymbol, decimals);
        // The summary names the net and tax at each rate, so the included-tax lines would say the same thing twice.
        if (extras.Summary.Count > 0)
            includedTaxRows = [];
        var taxDetailsHtml = TaxDetailsHtml(extras, template, t);
        var taxNotes = wording.Notes.Select(n => new Dictionary<string, object?> { ["NoteText"] = n }).ToList();
        var taxLabel = w.TaxName ?? TaxName(companySettings.Company.Country);
        if (onePartInBox)
            taxLabel = PartLabel(chargedParts[0], w);
        else if (coded && editable && chargedParts.Count > 1)
            taxLabel = labels.TotalTaxLabel;

        var context = new Dictionary<string, object?>
        {
            // Document wording. Invoice by default, so the templates read as they always did.
            ["DocumentName"] = labels.DocumentName,
            ["NumberLabel"] = labels.NumberLabel,
            ["ReceiptNumberLabel"] = labels.ReceiptNumberLabel,
            ["DueDateLabel"] = labels.DueDateLabel,
            ["DueLabelShort"] = labels.DueLabelShort,
            ["DueLabelShortUpper"] = labels.DueLabelShortUpper,
            ["Language"] = w.Language,
            ["WordBillTo"] = w.BillTo,
            ["WordSoldTo"] = w.SoldTo,
            ["WordIssueDate"] = w.IssueDate,
            ["WordDate"] = w.Date,
            ["WordIssued"] = w.Issued,
            ["WordDue"] = w.Due,
            ["WordReceiptDate"] = w.ReceiptDate,
            ["WordOverdue"] = w.Overdue,
            ["WordOverdueUpper"] = w.Overdue.ToUpperInvariant(),
            ["WordDescription"] = w.Description,
            ["WordDescriptionUpper"] = w.Description.ToUpperInvariant(),
            ["WordQuantity"] = w.Quantity,
            ["WordQuantityUpper"] = w.Quantity.ToUpperInvariant(),
            ["WordPrice"] = w.Price,
            ["WordRate"] = w.Rate,
            ["WordRateUpper"] = w.Rate.ToUpperInvariant(),
            ["WordUnitPrice"] = w.UnitPrice,
            ["WordAmount"] = w.Amount,
            ["WordAmountUpper"] = w.Amount.ToUpperInvariant(),
            ["WordSubtotal"] = w.Subtotal,
            ["WordShipping"] = w.Shipping,
            ["WordSecurityDeposit"] = w.SecurityDeposit,
            ["WordDiscount"] = w.Discount,
            ["WordAmountPaid"] = w.AmountPaid,
            ["WordPaid"] = w.Paid,
            ["WordCredit"] = w.Credit,
            ["WordWrittenOff"] = w.WrittenOff,
            ["WordTotal"] = w.Total,
            ["WordTotalUpper"] = w.Total.ToUpperInvariant(),
            ["WordAmountToPay"] = w.AmountToPay,
            ["WordAmountToPayUpper"] = w.AmountToPay.ToUpperInvariant(),
            ["WordPaymentInstructions"] = w.PaymentInstructions,
            ["WordPaymentInstructionsUpper"] = w.PaymentInstructions.ToUpperInvariant(),
            ["WordTerms"] = w.TermsAndConditions,

            // An Indian document swaps in its own header, details, lines and totals, on wider paper.
            ["IsIndia"] = false,
            ["PaperWidth"] = "600",

            // Template styling
            ["FontFamily"] = template.FontFamily,
            ["PrimaryColor"] = template.PrimaryColor,
            ["SecondaryColor"] = template.SecondaryColor,
            ["AccentColor"] = template.AccentColor,
            ["HeaderColor"] = !string.IsNullOrEmpty(template.HeaderColor) ? template.HeaderColor : template.PrimaryColor,
            ["TextColor"] = template.TextColor,
            ["BackgroundColor"] = template.BackgroundColor,

            // Template settings
            ["HeaderText"] = labels.HeaderText ?? extras.Title ?? template.HeaderText,
            ["FooterText"] = template.FooterText,
            ["PaymentInstructions"] = template.PaymentInstructions,
            // Per-invoice overrides win over the template setting when present (invoice.X ?? template.X).
            // "Show company address" hides the whole company location line (address + city/state/country).
            ["ShowLogo"] = !string.IsNullOrEmpty(logo),
            ["ShowCompanyAddress"] = invoice.ShowCompanyAddress ?? template.ShowCompanyAddress,
            ["ShowCompanyPhone"] = invoice.ShowCompanyPhone ?? template.ShowCompanyPhone,
            ["ShowCompanyCity"] = invoice.ShowCompanyAddress ?? template.ShowCompanyCity,
            ["ShowCompanyProvinceState"] = invoice.ShowCompanyAddress ?? template.ShowCompanyProvinceState,
            ["ShowCompanyCountry"] = invoice.ShowCompanyAddress ?? template.ShowCompanyCountry,
            ["ShowTaxBreakdown"] = template.ShowTaxBreakdown && invoice.TaxAmount > 0,
            ["ShowItemDescriptions"] = template.ShowItemDescriptions,
            ["ShowPaymentInstructions"] = !labels.HidePaymentDetails && template.ShowPaymentInstructions && !string.IsNullOrWhiteSpace(template.PaymentInstructions),
            ["ShowDueDateProminent"] = invoice.ShowDueDateProminent ?? template.ShowDueDateProminent,

            // Logo
            ["LogoSrc"] = !string.IsNullOrEmpty(logo) ? $"data:image/png;base64,{logo}" : "",
            ["LogoWidth"] = template.LogoWidth.ToString(),
            ["LockAspectRatio"] = lockAspectRatio,

            // Company info
            ["CompanyName"] = companySettings.Company.Name,
            ["CompanyAddress"] = FormatAddress(companySettings.Company.Address),
            ["CompanyEmail"] = companySettings.Company.Email,
            ["CompanyPhone"] = companySettings.Company.Phone,
            ["CompanyCity"] = companySettings.Company.City,
            ["CompanyProvinceState"] = companySettings.Company.ProvinceState,
            ["CompanyCountry"] = companySettings.Company.Country,
            ["CompanyTaxNumbers"] = wording.RegistrationNumbers,

            // Customer info Empty (not "Unknown Customer") when no customer is picked yet, so the editable field on the paper reads as a blank, clickable placeholder rather than a bogus name.
            ["CustomerName"] = customer?.Name ?? string.Empty,
            ["CustomerAddress"] = FormatAddress(customer?.Address),
            ["CustomerEmail"] = customer?.Email,
            ["CustomerCompanyName"] = extras.CustomerCompanyName,
            ["CustomerTaxNumberLine"] = extras.CustomerTaxNumberLine,

            // Invoice details
            ["InvoiceNumber"] = invoice.InvoiceNumber,
            ["IssueDate"] = w.FormatDate(invoice.IssueDate),
            ["DueDate"] = w.FormatDate(invoice.DueDate),
            ["IsOverdue"] = isOverdue,
            ["ShowSupplyDate"] = extras.ShowSupplyDate,
            ["SupplyDateLabel"] = t.Translate("Date of supply"),
            ["SupplyDate"] = extras.SupplyDate,
            ["SupplyDateIso"] = extras.SupplyDateIso,
            ["ShowLineRates"] = extras.ShowLineRates,
            ["LineRateHeader"] = extras.LineRateHeader,

            // Financial
            ["Subtotal"] = Cash(NonNegative(invoice.Subtotal)),
            ["TaxRate"] = Raw(invoice.TaxRate),
            ["TaxLabel"] = taxLabel,
            // The "(13%)" suffix on the tax label only makes sense in percent mode, and a coded document names each part's rate instead.
            ["TaxRateLabel"] = invoice.TaxIsFixed || coded ? "" : w.Numbers == null ? $" ({Raw(invoice.TaxRate)}%)" : $" ({w.Percent(invoice.TaxRate)})",
            ["TaxPartRows"] = taxPartRows,
            ["TaxAmount"] = Cash(NonNegative(invoice.TaxAmount)),
            // The tax row is always shown in the editor so it can be edited, even if the template
            // normally hides the breakdown.
            ["ShowTaxRow"] = editable || (template.ShowTaxBreakdown && (!coded || (chargedParts.Count == 0 && invoice.TaxAmount != 0))),
            ["ShowTaxNotes"] = taxNotes.Count > 0 || taxIncluded || taxDetailsHtml != null,
            ["TaxDetailsHtml"] = taxDetailsHtml,
            ["TaxNotes"] = taxNotes,
            ["ShowPricesIncludeTax"] = taxIncluded,
            ["PricesIncludeTaxNote"] = w.PricesIncludeTax,
            ["IncludedTaxRows"] = includedTaxRows,
            ["ShowSecurityDeposit"] = invoice.SecurityDeposit > 0,
            ["SecurityDeposit"] = Cash(invoice.SecurityDeposit),
            ["ShowShipping"] = invoice.ShippingAmount > 0 || editable,
            ["ShippingAmount"] = Cash(invoice.ShippingAmount),
            // The custom fee carries a user-defined label, so only surface it once one is actually set
            // (it stays editable on the paper when present); tax/shipping/discount are always editable.
            ["ShowCustomFee"] = invoice.CustomFeeAmount > 0,
            ["CustomFeeLabel"] = BuildFeeLabel(invoice, w),
            ["CustomFeeAmount"] = Cash(CalculateCustomFee(invoice)),
            ["ShowDiscount"] = invoice.DiscountAmount > 0 || editable,
            ["DiscountAmount"] = "-" + Cash(CalculateDiscount(invoice)),
            // Raw values + modes for the on-paper totals editors (the editing script builds the
            // input + %/fixed swap from these; the customer view just shows the computed amounts above).
            ["Editable"] = editable,
            ["CurrencySymbol"] = currencySymbol,
            ["TaxRateRaw"] = coded ? Raw(invoice.TaxAmount) : Raw(invoice.TaxRate),
            ["TaxModeRaw"] = coded ? "amount" : invoice.TaxIsFixed ? "fixed" : "percent",
            ["ShippingRaw"] = Raw(invoice.ShippingAmount),
            ["CustomFeeRaw"] = Raw(invoice.CustomFeeAmount),
            ["FeeModeRaw"] = invoice.CustomFeeIsPercent ? "percent" : "fixed",
            ["DiscountRaw"] = Raw(invoice.DiscountAmount),
            ["DiscountModeRaw"] = invoice.DiscountIsPercent ? "percent" : "fixed",
            ["Total"] = Cash(NonNegative(invoice.Total)) + w.CodeSuffix(invoice.OriginalCurrency),
            // Already gross: portal payments are stored at the amount the customer was actually charged, fee included (see PaymentPortalService). Adding the fee again here double-counts it.
            ["AmountPaid"] = invoice.AmountPaid > 0 ? Cash(invoice.AmountPaid) : null,
            // What credit notes for returned goods took off what is owed.
            ["AmountCredited"] = invoice.AmountCredited > 0 ? Cash(invoice.AmountCredited) : null,
            // What was written off as bad debt, which the balance and the amount to pay already leave out.
            ["AmountWrittenOff"] = invoice.AmountWrittenOff > 0 ? Cash(invoice.AmountWrittenOff) : null,
            ["Balance"] = Cash(NonNegative(invoice.Balance)) + w.CodeSuffix(invoice.OriginalCurrency),

            // Every fee touching this invoice: already charged, plus the estimate on what is still owed.
            ["ShowProcessingFee"] = showProcessingFeeRow,
            ["ProcessingFeeLabel"] = BuildProcessingFeeLabel(companySettings, w),
            ["ProcessingFeeAmount"] = showProcessingFeeRow
                ? Cash(displayProcessingFee)
                : "",
            // One headline figure at the foot of the document, never both. An invoice asks
            // for money, so it shows what is left to pay; a quote asks for none, so it shows
            // what the work comes to.
            ["ShowAmountToPay"] = !labels.HidePaymentDetails,
            ["ShowTotal"] = labels.HidePaymentDetails,
            ["AmountToPay"] = Cash(NonNegative(invoice.Balance) + estimatedProcessingFee) + w.CodeSuffix(invoice.OriginalCurrency),

            // The footer is where the customer message lives: the invoice's Notes, falling back to the
            // template's default footer text when the user hasn't set notes. Editable on the paper.
            ["FooterOrNotes"] = !string.IsNullOrEmpty(invoice.Notes) ? invoice.Notes : (template.FooterText),
            // ISO dates so the paper's date editor (an <input type=date>) can pre-fill.
            ["IssueDateIso"] = invoice.IssueDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            ["DueDateIso"] = invoice.DueDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),

            // Line items (as a list of dictionaries). Index drives the editor's data-line-index so
            // an edit on the paper can be routed back to the right row.
            ["LineItems"] = invoice.LineItems.Select((item, i) => new Dictionary<string, object?>
            {
                ["Index"] = i,
                ["Description"] = item.Description,
                ["ItemDescription"] = null, // Can be extended for product descriptions
                ["Quantity"] = Quantity(item.Quantity, w.Numbers),
                ["QuantityUnit"] = w.Unit(UnitLabel(item.Unit)),
                ["UnitPrice"] = Cash(item.UnitPrice),
                // LineItem.Subtotal, which is quantity x price LESS the discount and is what the invoice Subtotal is summed from.
                ["Amount"] = Cash(item.Subtotal),
                // Carried onto the paper so the browser's live recompute can subtract it too; it has
                // no editor of its own, and without it an edit anywhere restated the line at full price.
                ["LineDiscountRaw"] = Raw(item.Discount),
                ["LineRate"] = i < extras.LineRates.Count ? extras.LineRates[i] : string.Empty
            }).ToList(),

            ["ShowEInvoiceMarks"] = marks != null,
            ["EInvoiceMarksHtml"] = marks?.Html(template.TextColor)
        };

        return context;
    }

    private string ProcessTemplate(string template, Dictionary<string, object?> context)
    {
        var result = template;

        // Process sections ({{#Section}}...{{/Section}} and {{^Section}}...{{/Section}})
        result = ProcessSections(result, context);

        // Process loops ({{#ListName}}...{{/ListName}})
        result = ProcessLoops(result, context);

        // Process simple variables ({{VariableName}})
        result = ProcessVariables(result, context);

        return result;
    }

    private string ProcessSections(string template, Dictionary<string, object?> context)
    {
        var positiveSectionRegex = PositiveSectionRegex();
        var negativeSectionRegex = NegativeSectionRegex();

        // Process sections in a loop to handle nested sections
        string previous;
        do
        {
            previous = template;

            // Process positive sections {{#Name}}content{{/Name}}
            template = positiveSectionRegex.Replace(template, match =>
            {
                var name = match.Groups[1].Value;
                var content = match.Groups[2].Value;

                if (context.TryGetValue(name, out var value))
                {
                    // If it's a list, skip here (handled by ProcessLoops)
                    if (value is IEnumerable<Dictionary<string, object?>>)
                        return match.Value;

                    // If it's a truthy value, include the content
                    if (IsTruthy(value))
                        return content;
                }

                return string.Empty;
            });

            // Process negative sections {{^Name}}content{{/Name}}
            template = negativeSectionRegex.Replace(template, match =>
            {
                var name = match.Groups[1].Value;
                var content = match.Groups[2].Value;

                if (context.TryGetValue(name, out var value))
                {
                    // If it's a falsy value, include the content
                    if (!IsTruthy(value))
                        return content;
                }
                else
                {
                    // Variable not found, treat as falsy
                    return content;
                }

                return string.Empty;
            });
        }
        while (template != previous); // Continue until no more changes

        return template;
    }

    private string ProcessLoops(string template, Dictionary<string, object?> context)
    {
        var loopRegex = LoopRegex();

        return loopRegex.Replace(template, match =>
        {
            var name = match.Groups[1].Value;
            var itemTemplate = match.Groups[2].Value;

            if (context.TryGetValue(name, out var value) &&
                value is IEnumerable<Dictionary<string, object?>> items)
            {
                var sb = new StringBuilder();
                foreach (var item in items)
                {
                    // Merge item context with parent context
                    var itemContext = new Dictionary<string, object?>(context);
                    foreach (var kvp in item)
                    {
                        itemContext[kvp.Key] = kvp.Value;
                    }

                    var processedItem = ProcessSections(itemTemplate, itemContext);
                    processedItem = ProcessVariables(processedItem, itemContext);
                    sb.Append(processedItem);
                }
                return sb.ToString();
            }

            return string.Empty;
        });
    }

    // Fields whose values already contain safe HTML (e.g. <br> from FormatAddress)
    private static readonly HashSet<string> RawHtmlFields = new(StringComparer.Ordinal)
    {
        "CustomerAddress", "CompanyAddress", "TaxDetailsHtml",
        "IndiaHeaderHtml", "IndiaInfoHtml", "IndiaLinesHtml", "IndiaTotalsHtml", "EInvoiceMarksHtml", "TopMarksHtml"
    };

    private static string ProcessVariables(string template, Dictionary<string, object?> context)
    {
        var variableRegex = VariableRegex();

        return variableRegex.Replace(template, match =>
        {
            var name = match.Groups[1].Value;

            if (context.TryGetValue(name, out var value) && value != null)
            {
                // Skip encoding for fields that already contain safe HTML (e.g. <br> tags)
                if (RawHtmlFields.Contains(name))
                    return value.ToString() ?? string.Empty;

                // HTML-encode all other values to prevent XSS when rendering in browser
                return WebUtility.HtmlEncode(value.ToString()) ?? string.Empty;
            }

            return string.Empty;
        });
    }

    private static bool IsTruthy(object? value)
    {
        return value switch
        {
            null => false,
            bool b => b,
            string s => !string.IsNullOrWhiteSpace(s),
            int i => i != 0,
            decimal d => d != 0,
            IEnumerable<object> list => list.Any(),
            _ => true
        };
    }

    private static string? FormatAddress(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
            return null;

        // Encode each line individually then join with <br> for HTML
        return string.Join("<br>", address.Replace("\r", "").Split('\n')
            .Select(WebUtility.HtmlEncode));
    }

    private static string? FormatAddress(Models.Common.Address? address)
    {
        if (address == null)
            return null;

        var formatted = address.ToString();
        if (string.IsNullOrWhiteSpace(formatted))
            return null;

        // Encode each part individually then join with <br> for HTML display
        return string.Join("<br>", formatted.Split(", ")
            .Select(WebUtility.HtmlEncode));
    }

    private static decimal CalculateCustomFee(Invoice invoice) =>
        InvoiceMath.CustomFee(NonNegative(invoice.Subtotal), invoice.CustomFeeAmount, invoice.CustomFeeIsPercent);

    // Capped at the subtotal it comes off, so the rows the customer adds up can't come to less than nothing.
    private static decimal CalculateDiscount(Invoice invoice) =>
        InvoiceMath.Discount(NonNegative(invoice.Subtotal), invoice.DiscountAmount, invoice.DiscountIsPercent);

    private static string BuildFeeLabel(Invoice invoice, DocumentWording? w = null)
    {
        var label = !string.IsNullOrWhiteSpace(invoice.CustomFeeLabel) ? invoice.CustomFeeLabel : w?.Fee ?? "Fee";
        if (!invoice.CustomFeeIsPercent)
            return label;
        return w?.Numbers == null ? $"{label} ({invoice.CustomFeeAmount}%)" : $"{label} ({w.Percent(invoice.CustomFeeAmount)})";
    }

    private static string BuildProcessingFeeLabel(CompanySettings companySettings, DocumentWording w)
    {
        var providers = new List<string>();
        var accounts = companySettings.PaymentPortal.ConnectedAccounts;
        if (accounts.StripeConnected) providers.Add("Stripe");
        if (accounts.PaypalConnected) providers.Add("PayPal");
        if (accounts.SquareConnected) providers.Add("Square");
        if (accounts.RazorpayConnected) providers.Add("Razorpay");

        return providers.Count > 0 ? string.Format(w.ProcessingFee, string.Join(" / ", providers)) : w.PaymentProcessingFee;
    }

    /// <summary>
    /// True when at least one online payment provider is connected, i.e.
    /// the customer can actually pay through the portal, which is when a
    /// processing fee would be charged on top of the invoice balance.
    /// </summary>
    private static bool IsPortalConfigured(CompanySettings companySettings)
    {
        var accounts = companySettings.PaymentPortal.ConnectedAccounts;
        return accounts.StripeConnected || accounts.PaypalConnected || accounts.SquareConnected || accounts.RazorpayConnected;
    }

    [GeneratedRegex(@"\{\{#(\w+)\}\}([\s\S]*?)\{\{/\1\}\}", RegexOptions.Compiled)]
    private static partial Regex PositiveSectionRegex();

    [GeneratedRegex(@"\{\{\^(\w+)\}\}([\s\S]*?)\{\{/\1\}\}", RegexOptions.Compiled)]
    private static partial Regex NegativeSectionRegex();

    [GeneratedRegex(@"\{\{#(\w+)\}\}([\s\S]*?)\{\{/\1\}\}", RegexOptions.Compiled)]
    private static partial Regex LoopRegex();

    [GeneratedRegex(@"\{\{(\w+)\}\}", RegexOptions.Compiled)]
    private static partial Regex VariableRegex();
}
