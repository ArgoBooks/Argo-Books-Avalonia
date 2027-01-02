using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Inventory;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.Spain;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services;

/// <summary>A line of the invoice a note corrects, with how much of it earlier credit notes have left.</summary>
/// <param name="UnitTaxable">One unit's price before GST.</param>
public sealed record CorrectionNoteSource(
    int Index, string Description, string? ProductId, string Hsn, string? GstUnit, decimal GstRate, string? TaxCodeId,
    bool IsGoods, decimal Sold, decimal UnitTaxable, decimal Taxable, decimal QuantityLeft, decimal TaxableLeft);

/// <summary>What a note changes in what the customer owes on its invoice.</summary>
public sealed record CorrectionNoteEffect(decimal OwedBefore, decimal OwedAfter, decimal AlreadyPaid);

/// <summary>Credit and debit notes: India's GST notes (CGST Act section 34), where a credit note takes part of a sent tax invoice back and a debit note adds to it, each numbered from its own series, and the corrective documents of the e-invoicing countries.</summary>
public static partial class CorrectionNotes
{
    /// <summary>Every note the company has made.</summary>
    public static IEnumerable<CorrectionNote> All(CompanyData data) => data.CorrectionNotes ?? [];

    /// <summary>The notes made against an invoice.</summary>
    public static IEnumerable<CorrectionNote> For(CompanyData data, string invoiceId) => All(data).Where(n => n.InvoiceId == invoiceId);

    /// <summary>Whether a credit or debit note can be made against the invoice: a sent tax invoice in the line-by-line Indian layout.</summary>
    public static bool CanCorrect(CompanyData data, Invoice invoice) =>
        IndiaCompany.Is(data) && invoice.Series != null && invoice.India?.Kind == DocumentKind.TaxInvoice
        && invoice.Status is not (InvoiceStatus.Draft or InvoiceStatus.Cancelled)
        && !IndiaInvoices.HasWholeInvoiceCharges(invoice);

    /// <summary>The invoice's lines, with what issued credit notes other than <paramref name="leaveOut"/> have left of each.</summary>
    public static List<CorrectionNoteSource> Lines(CompanyData data, Invoice invoice, string? leaveOut = null)
    {
        var credited = For(data, invoice.Id)
            .Where(n => n.Kind == DocumentKind.CreditNote && n.Status == CorrectionNoteStatus.Issued && n.Id != leaveOut)
            .SelectMany(n => n.Lines)
            .ToList();
        var lines = invoice.LineItems.Select(line =>
        {
            var product = line.ProductId is { Length: > 0 } id ? data.GetProduct(id) : null;
            return (Line: line, Product: product, Rate: IndiaInvoices.GstRate(line, product));
        }).ToList();
        decimal[] shares = lines.Any(l => l.Line.TaxCodeId?.StartsWith("IN:igst-", StringComparison.Ordinal) == true) ? [1m] : [0.5m, 0.5m];
        // GST comes out of a price only where the line's code charges it, so an export or a reverse-charge sale keeps its whole price.
        var taxables = IndiaInvoices.Taxables(
            lines.Select(l => (l.Line, l.Line.TaxCodeId == null || IndiaInvoices.ChargesGst(l.Line.TaxCodeId) ? l.Rate : 0m)).ToList(),
            invoice.PricesIncludeTax, shares);
        return lines.Select((entry, i) =>
        {
            var (line, product, rate) = entry;
            var taxable = taxables[i];
            var mine = credited.Where(l => l.LineIndex == i).ToList();
            return new CorrectionNoteSource(i, line.Description, line.ProductId, IndiaInvoices.Hsn(line, product), IndiaInvoices.GstUnit(line, product),
                rate, line.TaxCodeId, IndiaInvoices.IsGoods(line, product), line.Quantity,
                line.Quantity > 0 ? taxable / line.Quantity : taxable, taxable,
                Math.Max(0m, line.Quantity - mine.Sum(l => l.Quantity)), Math.Max(0m, taxable - mine.Sum(l => l.Taxable)));
        }).ToList();
    }

    /// <summary>The last day a credit note can reduce an invoice's GST: 30 November after its financial year, or the day that year's annual return was filed if earlier (CGST Act section 34(2)).</summary>
    public static DateTime GstCutOff(CompanyData data, Invoice invoice)
    {
        var year = DocumentNumbering.FinancialYearOf(invoice.IssueDate);
        var cutOff = new DateTime(year + 1, 11, 30);
        var annual = (data.GstFiledReturns ?? [])
            .Where(f => f.ReturnId == "gstr-9" && DocumentNumbering.FinancialYearOf(f.PeriodEnd) == year)
            .Select(f => (DateTime?)f.FiledOn.Date)
            .Min();
        return annual is { } filed && filed < cutOff ? filed : cutOff;
    }

    /// <summary>Whether a credit note dated <paramref name="date"/> can still reduce the GST on the invoice. A debit note always adds it.</summary>
    public static bool ReducesGst(CompanyData data, Invoice invoice, DocumentKind kind, DateTime date) =>
        kind == DocumentKind.DebitNote || date.Date <= GstCutOff(data, invoice);

    /// <summary>The financial year an invoice is in, as "2026-27".</summary>
    public static string YearLabel(Invoice invoice)
    {
        var year = DocumentNumbering.FinancialYearOf(invoice.IssueDate);
        return $"{year}-{(year + 1) % 100:00}";
    }

    /// <summary>A new note against <paramref name="invoice"/> with each of its lines at nothing, dated <paramref name="date"/>.</summary>
    public static CorrectionNote Start(CompanyData data, Invoice invoice, DocumentKind kind, DateTime date) => new()
    {
        Kind = kind,
        Date = date.Date,
        InvoiceId = invoice.Id,
        CustomerId = invoice.CustomerId,
        Reason = kind == DocumentKind.DebitNote ? GstNoteReason.PriceIncreased : GstNoteReason.GoodsReturned,
        WithoutGst = !ReducesGst(data, invoice, kind, date),
        Lines = Lines(data, invoice).Select(l => new CorrectionNoteLine
        {
            LineIndex = l.Index, Description = l.Description, ProductId = l.ProductId, Hsn = l.Hsn, GstUnit = l.GstUnit,
            GstRate = l.GstRate, TaxCodeId = l.TaxCodeId
        }).ToList()
    };

    /// <summary>Works out the note's taxable value, GST for each rate, round-off and total from its lines, as the note prints them; a note without GST has no tax.</summary>
    public static void Figure(CompanyData data, Invoice invoice, CorrectionNote note, bool roundToRupees, SalesTaxRulesService? rules = null)
    {
        var lines = note.Lines.Where(l => l.Taxable != 0).ToList();
        note.Taxable = lines.Sum(l => l.Taxable);
        note.TaxParts = note.WithoutGst ? [] : Parts(data, invoice, lines, rules ?? SalesTaxRulesService.Shared);
        note.Tax = TaxPartMath.Tax(note.TaxParts);
        var billed = note.Taxable + note.Tax;
        note.RoundOff = roundToRupees && MoneyFormat.IsRupees(Currency(invoice)) ? Math.Round(billed, 0, MidpointRounding.AwayFromZero) - billed : 0m;
        note.Total = billed + note.RoundOff;
    }

    // Each code's parts on the note's lines, charged as the invoice charged them, so the note gives back or adds exactly its kind of GST.
    private static List<RecordedTaxPart> Parts(CompanyData data, Invoice invoice, IReadOnlyList<CorrectionNoteLine> lines, SalesTaxRulesService rules)
    {
        var catalog = new TaxCodeCatalog(data, rules);
        var charges = lines.GroupBy(l => l.TaxCodeId)
            .Select(g => (Code: catalog.Resolve(g.Key, invoice.IssueDate), Amount: g.Sum(l => l.Taxable)))
            .Where(c => c.Code != null)
            .Select(c => (c.Code!, c.Amount))
            .ToList();
        return charges.Count == 0 ? [] : TaxPartMath.ComputeAll(charges, amountsIncludeTax: false);
    }

    /// <summary>What the customer owes on the invoice before and after the note, and what they have already paid of it.</summary>
    public static CorrectionNoteEffect Effect(CompanyData data, Invoice invoice, CorrectionNote note)
    {
        var owed = InvoiceTotalsService.Owes(invoice, data.Payments) + OpenDebits(data, invoice, note.Id);
        // A Spanish rectificativa also moves the IRPF the customer withholds, and so what they pay.
        var withheld = owed - note.IrpfChange;
        return note.Kind == DocumentKind.DebitNote
            ? new CorrectionNoteEffect(owed, withheld + note.Total, 0m)
            : new CorrectionNoteEffect(owed, Math.Max(0m, withheld - note.Total), Math.Max(0m, note.Total - withheld));
    }

    // Debit notes not yet paid add to what the customer owes on the invoice.
    private static decimal OpenDebits(CompanyData data, Invoice invoice, string leaveOut) =>
        For(data, invoice.Id)
            .Where(n => n.Kind == DocumentKind.DebitNote && n.Status == CorrectionNoteStatus.Issued && n.Id != leaveOut && n.RevenueId != null)
            .Select(n => data.Revenues.FirstOrDefault(r => r.Id == n.RevenueId))
            .Where(r => r != null && !RevenueAggregator.IsCollected(r))
            .Sum(r => r!.Total);

    /// <summary>Whether the customer paid the invoice through the payment portal, whose refunds are made through the payment provider.</summary>
    public static bool PaidOnline(CompanyData data, Invoice invoice) =>
        data.Payments.Any(p => p.InvoiceId == invoice.Id && p.Source == PaymentSource.Online && !p.IsRefund);

    /// <summary>The next number a note of <paramref name="kind"/> dated <paramref name="date"/> would take.</summary>
    public static string PeekNumber(CompanyData data, DocumentKind kind, DateTime date) =>
        new DocumentNumbering(data).Peek(kind, date);

    /// <summary>Adds a new note to the books under the next number of its series, or keeps the number a draft already has.</summary>
    public static void Number(CompanyData data, CorrectionNote note)
    {
        if (note.Series != null) return;
        var claimed = new DocumentNumbering(data).Claim(note.Kind, note.Date);
        note.Id = claimed.Number;
        note.Number = claimed.Number;
        note.Series = claimed.Series;
    }

    /// <summary>Saves a new note as a draft under its number. A draft changes nothing in the books.</summary>
    public static void AddDraft(CompanyData data, CorrectionNote note)
    {
        Number(data, note);
        note.Status = CorrectionNoteStatus.Draft;
        (data.CorrectionNotes ??= []).Add(note);
    }

    /// <summary>Issues and books a note, numbering it if it is new, and returns what changed so undo and redo can take it out and put it back.</summary>
    public static CorrectionNoteIssue Issue(CompanyData data, Invoice invoice, CorrectionNote note)
    {
        var wasNew = !All(data).Contains(note);
        var before = (note.Status, note.Lines);
        if (wasNew)
            AddDraft(data, note);
        note.Lines = note.Lines.Where(l => l.Taxable != 0 || l.Quantity != 0).ToList();

        var books = note.Kind == DocumentKind.DebitNote ? Debit(data, invoice, note) : Credit(data, invoice, note);
        if (note.Kind == DocumentKind.CreditNote && note.Reason == GstNoteReason.GoodsReturned && note.PutBackInStock)
            books.Returned = PutBackInStock(data, invoice, note);

        note.Status = CorrectionNoteStatus.Issued;
        note.UpdatedAt = DateTime.UtcNow;
        books.Link(note);
        books.Recalculate(data, invoice);
        return new CorrectionNoteIssue(data, invoice, note, books, wasNew, before.Status, before.Lines);
    }

    private static CorrectionNoteBooks Credit(CompanyData data, Invoice invoice, CorrectionNote note)
    {
        var owed = InvoiceTotalsService.Owes(invoice, data.Payments) - note.IrpfChange;
        var credit = Math.Min(note.Total, owed);
        var paidPart = note.Total - credit;
        var refundNow = note.Settlement == CorrectionNoteSettlement.RefundNow && paidPart > 0;
        if (!refundNow)
            credit = note.Total;

        var ids = new IdGenerator(data);
        var books = new CorrectionNoteBooks();
        if (credit > 0)
            books.CreditPayment = Payment(ids, invoice, note, credit, isCreditNote: true);
        // A portal payment is paid back through its provider from the refund window, and the refund arrives with the payment sync.
        if (refundNow && !PaidOnline(data, invoice))
            books.RefundPayment = Payment(ids, invoice, note, paidPart, isCreditNote: false);
        books.PutIn(data);
        return books;
    }

    private static Payment Payment(IdGenerator ids, Invoice invoice, CorrectionNote note, decimal amount, bool isCreditNote)
    {
        var payment = new Payment
        {
            Id = ids.NextPaymentId(),
            InvoiceId = invoice.Id,
            CustomerId = invoice.CustomerId,
            Date = note.Date,
            Amount = -amount,
            PaymentMethod = PaymentMethod.Other,
            ReferenceNumber = note.Number,
            Notes = isCreditNote ? $"Credit note {note.Number} against {invoice.InvoiceNumber}." : $"Refund for credit note {note.Number} against {invoice.InvoiceNumber}.",
            IsRefund = true,
            IsCreditNote = isCreditNote,
            OriginalCurrency = Currency(invoice),
            RefundTaxAmount = note.Total == 0 ? 0m : Math.Round(note.Tax * amount / note.Total, 2, MidpointRounding.AwayFromZero),
            CreatedAt = DateTime.UtcNow
        };
        UsdConversion.Write(payment, UsdConversion.EntryFor(payment), UsdConversion.CachedRate(payment.OriginalCurrency, payment.Date));
        return payment;
    }

    private static CorrectionNoteBooks Debit(CompanyData data, Invoice invoice, CorrectionNote note)
    {
        var lines = note.Lines.Where(l => l.Taxable != 0).Select(l => new LineItem
        {
            Description = l.Description,
            Quantity = l.Quantity > 0 ? l.Quantity : 1,
            UnitPrice = l.Quantity > 0 ? Math.Round(l.Taxable / l.Quantity, 2, MidpointRounding.AwayFromZero) : l.Taxable,
            TaxCodeId = l.TaxCodeId,
            HsnCode = l.Hsn,
            GstUnit = l.GstUnit,
            GstRate = l.GstRate
        }).ToList();
        var sale = new Revenue
        {
            Id = new IdGenerator(data).NextRevenueId(note.Date),
            Date = note.Date,
            CustomerId = invoice.CustomerId,
            Description = $"Debit note {note.Number} against {invoice.InvoiceNumber}",
            LineItems = lines,
            TaxCodeId = lines.Select(l => l.TaxCodeId).FirstOrDefault(id => id != null),
            TaxParts = [.. note.TaxParts.Select(p => p.Clone())],
            SupplyPlace = invoice.SupplyPlace == null ? null : new SupplyPlace { Country = invoice.SupplyPlace.Country, Region = invoice.SupplyPlace.Region },
            Quantity = 1,
            UnitPrice = note.Taxable,
            Subtotal = note.Taxable,
            Amount = note.Taxable,
            TaxAmount = note.Tax,
            Total = note.Total,
            PaymentMethod = PaymentMethod.Other,
            PaymentStatus = RevenuePaymentStatus.Unpaid,
            ReferenceNumber = note.Number,
            Notes = $"Debit note {note.Number} against invoice {invoice.InvoiceNumber}.",
            OriginalCurrency = Currency(invoice),
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        UsdConversion.SetAmounts(sale, UsdConversion.CachedRate(sale.OriginalCurrency, sale.Date));
        var books = new CorrectionNoteBooks { Sale = sale };
        books.PutIn(data);
        return books;
    }

    // Recorded as a return against the invoice's sale, so the Returns page lists it and the same goods can't come back twice.
    private static CorrectionNoteBooks.StockReturn? PutBackInStock(CompanyData data, Invoice invoice, CorrectionNote note)
    {
        var sale = data.Revenues.FirstOrDefault(r => r.InvoiceId == invoice.Id && !r.IsKeptDeposit);
        if (sale == null) return null;
        var lines = note.Lines
            .Where(l => l.Quantity > 0 && l.LineIndex >= 0 && l.LineIndex < sale.LineItems.Count
                        && InventoryStockService.TracksStock(data, sale.LineItems[l.LineIndex]))
            .ToList();
        if (lines.Count == 0) return null;

        var record = new Return
        {
            Id = new IdGenerator(data).NextReturnId(),
            OriginalTransactionId = sale.Id,
            ReturnType = "Customer",
            CustomerId = invoice.CustomerId,
            ReturnDate = note.Date,
            Items = lines.Select(l => new ReturnItem
            {
                ProductId = l.ProductId ?? "",
                Quantity = l.Quantity,
                Reason = "Goods returned",
                LineIndex = l.LineIndex
            }).ToList(),
            RefundAmount = 0m,
            RefundTax = 0m,
            Status = ReturnStatus.Completed,
            Notes = $"Credit note {note.Number}.",
            CreatedAt = DateTime.UtcNow
        };
        data.Returns.Add(record);
        InventoryStockService.ApplyReturn(data, lines.Select(l => (sale.LineItems[l.LineIndex], l.Quantity)), toSupplier: false, record.Id);
        record.Restocked = true;
        record.CostOfGoodsReturnedUSD = TransactionReturns.ReturnedCostUSD(data, sale, record);
        return new CorrectionNoteBooks.StockReturn(record);
    }

    // The reasons are constants because the windows translate them when they show them, and the translation tool reads constants.
    public const string PaidDebitNote = "This debit note has been paid, so it can no longer be cancelled.";
    public const string RefundedCreditNote = "Money was paid back for this credit note, so it can no longer be cancelled.";

    /// <summary>Why the note can't be cancelled, or null when it can.</summary>
    public static string? CannotCancel(CompanyData data, CorrectionNote note)
    {
        if (note.Status != CorrectionNoteStatus.Issued) return null;
        if (note.RevenueId != null && data.Revenues.FirstOrDefault(r => r.Id == note.RevenueId) is { } sale && RevenueAggregator.IsCollected(sale))
            return PaidDebitNote;
        if (note.RefundPaymentId != null && data.Payments.Any(p => p.Id == note.RefundPaymentId))
            return RefundedCreditNote;
        return null;
    }

    /// <summary>Cancels a note but keeps it and its number so the series has no gap, takes what it booked back out, and returns the action that puts it back.</summary>
    public static Action Cancel(CompanyData data, CorrectionNote note)
    {
        var status = note.Status;
        var updated = note.UpdatedAt;
        var invoice = data.Invoices.FirstOrDefault(i => i.Id == note.InvoiceId);
        var books = status == CorrectionNoteStatus.Issued ? CorrectionNoteBooks.Find(data, note) : null;
        books?.TakeOut(data);
        note.Status = CorrectionNoteStatus.Cancelled;
        note.UpdatedAt = DateTime.UtcNow;
        if (invoice != null) books?.Recalculate(data, invoice);

        return () =>
        {
            books?.PutBack(data);
            note.Status = status;
            note.UpdatedAt = updated;
            if (invoice != null) books?.Recalculate(data, invoice);
        };
    }

    /// <summary>Takes a draft out, giving its number back when it is the last its series gave out and otherwise keeping it cancelled so the series has no gap.</summary>
    public static Action DeleteDraft(CompanyData data, CorrectionNote note)
    {
        var numbering = new DocumentNumbering(data);
        data.CorrectionNotes?.Remove(note);
        if (note.Series != null)
        {
            numbering.Release(note.Series);
            if (numbering.Peek(note.Kind, note.Date) != note.Number)
            {
                (data.CorrectionNotes ??= []).Add(note);
                return Cancel(data, note);
            }
        }
        return () => (data.CorrectionNotes ??= []).Add(note);
    }

    /// <summary>The words printed for the note's reason.</summary>
    public static string ReasonText(CorrectionNote note) => note.Reason switch
    {
        GstNoteReason.GoodsReturned => "Goods returned",
        GstNoteReason.PriceReduced => "Price reduced after the sale",
        GstNoteReason.Mistake => "Mistake on the invoice",
        GstNoteReason.ServiceNotGiven => "Service not given as agreed",
        GstNoteReason.PriceIncreased => "Price increased after the sale",
        _ => string.IsNullOrWhiteSpace(note.OtherReason) ? "Other" : note.OtherReason.Trim()
    };

    /// <summary>The note as the templates print it: the editor's copy has every invoice line with what each has left, the issued copy only the lines the note changes.</summary>
    public static (Invoice Invoice, IndiaInvoiceDetails India)? Document(CompanyData data, CorrectionNote note, bool editing,
        SalesTaxRulesService? rules = null, Func<string, string, DateTime, decimal?>? rate = null)
    {
        var invoice = data.Invoices.FirstOrDefault(i => i.Id == note.InvoiceId);
        if (invoice == null
            || IndiaInvoices.Details(invoice, data, rules ?? SalesTaxRulesService.Shared, rate ?? ((_, _, _) => null)) is not { } original)
            return null;

        var sources = Lines(data, invoice, note.Id);
        var lines = editing ? note.Lines : note.Lines.Where(l => l.Taxable != 0 || l.Quantity != 0).ToList();
        var items = new List<LineItem>();
        var details = new List<IndiaLineDetails>();
        foreach (var line in lines)
        {
            var source = line.LineIndex >= 0 && line.LineIndex < sources.Count ? sources[line.LineIndex] : null;
            var amountOnly = editing ? source is not { IsGoods: true } : line.Quantity == 0;
            var quantity = amountOnly && !editing ? 1m : line.Quantity;
            var unit = quantity == 0 ? source?.UnitTaxable ?? 0m : Math.Round(line.Taxable / quantity, 2, MidpointRounding.AwayFromZero);
            items.Add(new LineItem
            {
                ProductId = line.ProductId,
                Description = line.Description,
                Quantity = quantity,
                UnitPrice = unit,
                // The amount is what the owner typed, so a rate rounded to the paisa still prints it exactly.
                Discount = quantity * unit - line.Taxable,
                TaxCodeId = line.TaxCodeId,
                HsnCode = line.Hsn,
                GstUnit = line.GstUnit,
                GstRate = line.GstRate
            });
            details.Add(new IndiaLineDetails(line.Hsn, line.GstUnit, line.GstRate, amountOnly,
                editing && note.Kind == DocumentKind.CreditNote && !amountOnly ? source?.QuantityLeft : null));
        }

        var document = new Invoice
        {
            Id = note.Id,
            InvoiceNumber = note.Number,
            CustomerId = invoice.CustomerId,
            IssueDate = note.Date,
            DueDate = note.Date,
            LineItems = items,
            Subtotal = note.Taxable,
            TaxAmount = note.Tax,
            Total = note.Total,
            Balance = note.Kind == DocumentKind.DebitNote ? note.Total : 0m,
            PricesIncludeTax = false,
            SupplyPlace = invoice.SupplyPlace,
            OriginalCurrency = Currency(invoice),
            TemplateId = invoice.TemplateId,
            Status = InvoiceStatus.Sent
        };
        return (document, original with
        {
            Kind = note.Kind,
            Lines = details,
            OriginalNumber = invoice.InvoiceNumber,
            OriginalDate = invoice.IssueDate,
            Reason = ReasonText(note),
            WithoutGst = note.WithoutGst,
            EwayBillNumber = null,
            VehicleNumber = null,
            ShipTo = null
        });
    }

    /// <summary>The note editor's script, which works out each line's amount and the totals as the owner types, the same way <see cref="Figure"/> does.</summary>
    public static string EditorScript(CompanyData data, Invoice invoice, CorrectionNote note, bool roundToRupees)
    {
        var sources = Lines(data, invoice, note.Id);
        var home = IndiaInvoices.HomeState(data);
        var place = home == null ? null : IndiaInvoices.PlaceOfSupply(invoice, data.GetCustomer(invoice.CustomerId), home);
        var reverse = invoice.India?.ReverseCharge == true;
        var shares = note.WithoutGst || place == null || place.Code == GstStates.OtherCountryCode ? ""
            : place.Code == home!.Code ? "0.5,0.5" : "1";
        string Raw(decimal value) => value.ToString("0.########", CultureInfo.InvariantCulture);
        var units = string.Join(",", note.Lines.Select(l => l.LineIndex >= 0 && l.LineIndex < sources.Count ? Raw(sources[l.LineIndex].UnitTaxable) : "0"));
        var rates = string.Join(",", note.Lines.Select(l => Raw(l.GstRate)));
        var currency = Currency(invoice);
        var decimals = CurrencyInfo.GetByCode(currency).DecimalPlaces.ToString(CultureInfo.InvariantCulture);
        var symbol = JsonSerializer.Serialize(CurrencyInfo.GetSymbol(currency));
        var round = roundToRupees && MoneyFormat.IsRupees(currency) ? "true" : "false";
        // The footer comes from the invoice, so it is unmarked before the paper's editing script makes it typeable.
        return "<style>[data-editor-chrome]{display:none !important;}</style><script>(function(){"
               + $"var cfg={{units:[{units}],rates:[{rates}],cols:[{shares}],round:{round},rc:{(reverse ? "true" : "false")},locale:'{(MoneyFormat.IsRupees(currency) ? "en-IN" : "en-US")}',dec:{decimals},sym:{symbol}}};"
               + """
                 document.querySelectorAll('[data-field="notes"]').forEach(function(el){el.removeAttribute('data-field');});
                 function num(el){return el?(parseFloat((el.textContent||'').replace(/[^0-9.\-]/g,''))||0):0;}
                 function r2(a){return Math.round(a*100)/100;}
                 function fmt(a){return a.toLocaleString(cfg.locale,{minimumFractionDigits:cfg.dec,maximumFractionDigits:cfg.dec});}
                 function set(key,text){document.querySelectorAll('[data-india-out="'+key+'"]').forEach(function(o){o.textContent=text;});}
                 function field(name,i){return document.querySelector('[data-field="'+name+'"][data-line-index="'+i+'"]');}
                 function run(){
                   var taxable=0,byRate={};
                   cfg.rates.forEach(function(rate,i){
                     var a=num(field('amount',i));
                     taxable+=a;byRate[rate]=(byRate[rate]||0)+a;
                   });
                   var tax=0;
                   Object.keys(byRate).forEach(function(rate){cfg.cols.forEach(function(share,ci){var t=r2(byRate[rate]*parseFloat(rate)*share/100);tax+=t;set('tax-'+ci+'-'+rate,fmt(t));});});
                   var billed=r2(taxable+(cfg.rc?0:tax));
                   var round=cfg.round?r2(Math.round(billed)-billed):0;
                   set('taxable',fmt(r2(taxable)));
                   set('roundOff',(round>0?'+':'')+fmt(round));
                   set('total',(cfg.sym||'')+fmt(r2(billed+round)));
                 }
                 document.addEventListener('input',function(e){
                   var el=e.target&&e.target.closest?e.target.closest('[data-field="quantity"]'):null;
                   if(el){var i=parseInt(el.dataset.lineIndex,10);var out=field('amount',i);if(out)out.textContent=fmt(r2(num(el)*(cfg.units[i]||0)));}
                   setTimeout(run,0);
                 });
                 })();</script>
                 """;
    }

    private static string Currency(Invoice invoice) => string.IsNullOrEmpty(invoice.OriginalCurrency) ? "INR" : invoice.OriginalCurrency;
}

/// <summary>An issued note, with what undoing and redoing the issue changes.</summary>
public sealed class CorrectionNoteIssue
{
    private readonly CompanyData _data;
    private readonly Invoice _invoice;
    private readonly bool _wasNew;
    private readonly CorrectionNoteStatus _statusBefore;
    private readonly List<CorrectionNoteLine> _linesBefore;
    private readonly List<CorrectionNoteLine> _linesAfter;

    internal CorrectionNoteIssue(CompanyData data, Invoice invoice, CorrectionNote note, CorrectionNoteBooks books, bool wasNew, CorrectionNoteStatus statusBefore, List<CorrectionNoteLine> linesBefore)
    {
        _data = data;
        _invoice = invoice;
        Note = note;
        Books = books;
        _wasNew = wasNew;
        _statusBefore = statusBefore;
        _linesBefore = linesBefore;
        _linesAfter = note.Lines;
    }

    public CorrectionNote Note { get; }

    public CorrectionNoteBooks Books { get; }

    /// <summary>Takes the note's books out, and the note too when issuing added it. Its number stays used, since an issued note may already be with the customer.</summary>
    public void Undo()
    {
        Books.TakeOut(_data);
        Note.Status = _statusBefore;
        Note.Lines = _linesBefore;
        if (_wasNew)
            _data.CorrectionNotes?.Remove(Note);
        Books.Recalculate(_data, _invoice);
    }

    /// <summary>Issues the note again, or returns false when its number has gone to another note since.</summary>
    public bool Redo()
    {
        if (_wasNew)
        {
            if (CorrectionNotes.All(_data).Any(n => n.Number == Note.Number))
                return false;
            (_data.CorrectionNotes ??= []).Add(Note);
        }
        Note.Lines = _linesAfter;
        Books.PutBack(_data);
        Note.Status = CorrectionNoteStatus.Issued;
        Books.Recalculate(_data, _invoice);
        return true;
    }
}

/// <summary>What issuing a note booked: its credit note and refund payments, the sale a debit note adds and the goods it put back in stock.</summary>
public sealed class CorrectionNoteBooks
{
    public Payment? CreditPayment { get; internal set; }
    public Payment? RefundPayment { get; internal set; }
    public Revenue? Sale { get; internal set; }
    internal StockReturn? Returned { get; set; }

    internal sealed class StockReturn(Return record)
    {
        public Return Record { get; } = record;
        public List<(InventoryItem, StockAdjustment)>? Removed { get; set; }
    }

    internal static CorrectionNoteBooks Find(CompanyData data, CorrectionNote note) => new()
    {
        CreditPayment = data.Payments.FirstOrDefault(p => p.Id == note.CreditPaymentId),
        RefundPayment = data.Payments.FirstOrDefault(p => p.Id == note.RefundPaymentId),
        Sale = data.Revenues.FirstOrDefault(r => r.Id == note.RevenueId),
        Returned = data.Returns.FirstOrDefault(r => r.Id == note.ReturnId) is { } record ? new StockReturn(record) : null
    };

    internal void Link(CorrectionNote note)
    {
        note.CreditPaymentId = CreditPayment?.Id;
        note.RefundPaymentId = RefundPayment?.Id;
        note.RevenueId = Sale?.Id;
        note.ReturnId = Returned?.Record.Id;
    }

    internal void PutIn(CompanyData data)
    {
        foreach (var payment in new[] { CreditPayment, RefundPayment }.OfType<Payment>())
        {
            data.Payments.RestoreRecord(payment);
            UsdConversion.Requeue(data, payment);
        }
        if (Sale != null)
        {
            data.Revenues.RestoreRecord(Sale);
            UsdConversion.Requeue(data, Sale);
        }
    }

    /// <summary>Takes everything the note booked out of the books.</summary>
    public void TakeOut(CompanyData data)
    {
        foreach (var payment in new[] { CreditPayment, RefundPayment }.OfType<Payment>())
        {
            data.Payments.RemoveRecord(payment);
            UsdConversion.Set(data, UsdConversion.KeyOf(payment), null);
        }
        if (Sale != null)
        {
            data.Revenues.RemoveRecord(Sale);
            UsdConversion.Set(data, UsdConversion.KeyOf(Sale), null);
        }
        if (Returned != null)
        {
            data.Returns.RemoveRecord(Returned.Record);
            Returned.Removed = InventoryStockService.RemoveMoves(data, Returned.Record.Id);
        }
    }

    /// <summary>Puts back what <see cref="TakeOut"/> took out.</summary>
    public void PutBack(CompanyData data)
    {
        PutIn(data);
        if (Returned != null)
        {
            data.Returns.RestoreRecord(Returned.Record);
            if (Returned.Removed != null)
                InventoryStockService.RestoreMoves(data, Returned.Removed);
            Returned.Removed = null;
        }
    }

    /// <summary>Works the invoice's paid, credited and owed figures out again from its payments.</summary>
    public void Recalculate(CompanyData data, Invoice invoice)
    {
        SpainCompany.RefreshWithholding(data, invoice);
        InvoiceTotalsService.Recalculate(invoice, data.Payments);
        InvoiceTotalsService.SyncLinkedRevenueStatus(invoice, data.Revenues);
    }
}
