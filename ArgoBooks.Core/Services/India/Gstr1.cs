using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Validation;

namespace ArgoBooks.Core.Services.India;

/// <summary>
/// Works out GSTR-1 and the IFF from the books: every sale, credit note and debit note of the period
/// by table, table 7's and table 8's totals, the HSN summary, the documents issued, and what to fix before filing.
/// </summary>
public static class Gstr1
{
    public const string ReturnId = "gstr-1";

    public const string IffId = "iff";

    /// <summary>The most characters a document number in the return may have.</summary>
    public const int MaxNumberLength = DocumentNumbering.MaxLength;

    /// <summary>Rule 59 as amended by notification 12/2024-CT: table 5's limit fell from ₹2.5 lakh to ₹1 lakh on this day.</summary>
    public static readonly DateTime LowerB2clLimitFrom = new(2024, 8, 1);

    /// <summary>Every table in the form's order.</summary>
    public static IReadOnlyList<Gstr1Table> TableOrder { get; } =
    [
        Gstr1Table.B2b, Gstr1Table.B2bReverseCharge, Gstr1Table.B2cl, Gstr1Table.Exports, Gstr1Table.Sez,
        Gstr1Table.B2cs, Gstr1Table.NilExempt, Gstr1Table.NotesRegistered, Gstr1Table.NotesUnregistered
    ];

    /// <summary>The tables the IFF has: sales to registered businesses and their notes.</summary>
    public static IReadOnlyList<Gstr1Table> IffTables { get; } =
        [Gstr1Table.B2b, Gstr1Table.B2bReverseCharge, Gstr1Table.Sez, Gstr1Table.NotesRegistered];

    /// <summary>The value with tax over which a sale to a consumer in another state goes in table 5 rather than table 7.</summary>
    public static decimal B2clLimit(DateTime date) => date.Date >= LowerB2clLimitFrom ? 1_00_000m : 2_50_000m;

    public static string NumberOf(Gstr1Table table) => table switch
    {
        Gstr1Table.B2b => "4A",
        Gstr1Table.B2bReverseCharge => "4B",
        Gstr1Table.B2cl => "5",
        Gstr1Table.Exports => "6A",
        Gstr1Table.Sez => "6B",
        Gstr1Table.B2cs => "7",
        Gstr1Table.NilExempt => "8",
        _ => "9B"
    };

    /// <summary>The serial number table 13 gives a series' kind of document, or 0 for one it doesn't report.</summary>
    public static int NatureOf(DocumentKind kind) => kind switch
    {
        DocumentKind.TaxInvoice or DocumentKind.BillOfSupply or DocumentKind.Invoice => 1,
        DocumentKind.SelfInvoice => 2,
        DocumentKind.DebitNote => 4,
        DocumentKind.CreditNote => 5,
        DocumentKind.PaymentVoucher => 7,
        _ => 0
    };

    /// <summary>The return a query asks for: the IFF when its rule is the IFF's, with the rule's value limit.</summary>
    public static Gstr1Return Build(GstReturnQuery query) => Build(query, Gstr1Detail.All);

    private static Gstr1Return Build(GstReturnQuery query, Gstr1Detail detail)
    {
        bool iff = query.Return.Rule.Id == IffId;
        decimal? limit = query.Return.Rule.ValueLimit;
        DateTime start = query.Return.PeriodStart, end = query.Return.PeriodEnd;
        Gstr1Return New() => new Builder(query.Data, query.Registration, start.Date, end.Date, iff, query.Rules, limit, detail, query.Work).Build();
        return query.Work is { } work ? work.Gstr1For(query.Data, query.Registration, start, end, iff, limit, query.Rules, detail, New) : New();
    }

    /// <summary>The GSTR-1, or the IFF when <paramref name="iff"/> is set, of a registration for the period; a registration other than the company's GST registration, or one under the composition scheme, has nothing to report.</summary>
    public static Gstr1Return Build(CompanyData data, TaxRegistration registration, DateTime start, DateTime end, bool iff = false,
        SalesTaxRulesService? rules = null, decimal? iffLimit = null) =>
        new Builder(data, registration, start.Date, end.Date, iff, rules ?? SalesTaxRulesService.Shared, iffLimit, Gstr1Detail.All).Build();

    /// <summary>A period's GSTR-1 as GSTR-3B and GSTR-9 read it: its documents and what to fix, without the HSN summary or table 13.</summary>
    internal static Gstr1Return Sales(CompanyData data, TaxRegistration registration, DateTime start, DateTime end, SalesTaxRulesService rules, GstReturnWork work) =>
        work.Gstr1For(data, registration, start, end, iff: false, iffLimit: null, rules, Gstr1Detail.Figures,
            () => new Builder(data, registration, start.Date, end.Date, iff: false, rules, iffLimit: null, Gstr1Detail.Figures, work).Build());

    /// <summary>A year's documents, with those its IFFs filed after them, in the order one GSTR-1 of the whole year lists them; and whether any is waiting for an exchange rate.</summary>
    internal static (IReadOnlyList<Gstr1Document> Documents, bool WaitingForRate) YearOf(CompanyData data, TaxRegistration registration, DateTime start, DateTime end,
        SalesTaxRulesService rules, GstReturnWork work)
    {
        // Without an IFF each document falls in the GSTR-1 period of its date, so the periods the page has already built make up the year.
        bool iffs = GstFilings.Of(data, registration).Any(f => f.ReturnId == IffId && f.PeriodStart.Date >= start.Date && f.PeriodEnd.Date <= end.Date);
        var parts = new List<Gstr1Return>();
        if (iffs)
        {
            parts.Add(Sales(data, registration, start, end, rules, work));
        }
        else
        {
            for (DateTime from = start.Date, to; from <= end.Date; from = to.AddDays(1))
            {
                to = Gstr2bMatching.PeriodFor(registration, from).End.Date;
                to = to > end.Date ? end.Date : to;
                parts.Add(Sales(data, registration, from, to, rules, work));
            }
        }

        var documents = parts.SelectMany(p => p.Documents)
            .OrderBy(d => TableOrder.ToList().IndexOf(d.Table)).ThenBy(d => d.Date).ThenBy(d => d.Number, StringComparer.Ordinal);
        return ([.. documents, .. parts.SelectMany(p => p.InIff)], parts.Any(p => p.Problems.Any(q => q.Kind == Gstr1ProblemKind.WaitingForRate)));
    }

    /// <summary>The figures the GST Returns page and filing keep: the totals, and a line for each document with what it was reported as.</summary>
    public static GstReturnFigures Figures(GstReturnQuery query) => FiguresOf(Build(query, Gstr1Detail.Figures));

    public static GstReturnFigures FiguresOf(Gstr1Return ret)
    {
        decimal untaxed = Round(ret.Documents.Concat(ret.InIff).Sum(d => d.Untaxed.Total));
        GstHeads tax = ret.TaxHeads;
        var lines = new List<GstReturnLine> { new GstReturnLine("sales.taxable", "Sales before tax", Round(ret.Documents.Concat(ret.InIff).Sum(d => d.Taxable))) };
        if (untaxed != 0)
        {
            lines.Add(new GstReturnLine("sales.untaxed", "Nil-rated, exempt and non-GST sales", untaxed));
        }

        if (!ret.IsIff)
        {
            lines.Add(new GstReturnLine("sales.igst", "IGST on sales", Round(tax.Igst)));
            lines.Add(new GstReturnLine("sales.cgst", "CGST on sales", Round(tax.Cgst)));
            lines.Add(new GstReturnLine("sales.sgst", "SGST on sales", Round(tax.Sgst)));
        }

        lines.AddRange(ret.Documents.Select(d => new GstReturnLine(d.Key, d.Number, Round(d.Tax.Total))
        {
            Taxable = Round(d.Taxable + d.Untaxed.Total), IsDocument = true, Facts = FactsOf(d)
        }));
        return new GstReturnFigures
        {
            Lines = lines,
            Amount = Round(ret.TaxOnSales),
            AmountKind = GstAmountKind.OnSales,
            IsNil = ret.IsNil,
            Problems = ret.Problems.Select(p => p.Text).ToList()
        };
    }

    /// <summary>What a document was reported as, to keep with the filed return.</summary>
    public static GstDocumentFacts FactsOf(Gstr1Document doc) =>
        new(NumberOf(doc.Table), doc.Gstin, doc.PlaceOfSupply.Code, doc.ReverseCharge,
            doc.Hsn.Select(h => new GstDocumentFactLine(h.Hsn, h.Rate, h.Taxable, h.Tax)).ToList(), doc.Number, doc.Date.Date);

    private static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    private enum LineKind
    {
        Taxed,
        ZeroRated,
        ReverseCharge,
        Nil,
        Exempt,
        NonGst
    }

    /// <summary>A line of a document as it was recorded, before GSTR-1 sorts it.</summary>
    private sealed record SourceLine(int Number, string? CodeId, decimal KeptRate, decimal Amount, string Hsn, string? Unit, decimal Quantity, bool IsGoods);

    /// <summary>A sorted line: its kind and rate, and its value before tax and tax in the record's currency.</summary>
    private sealed class SortedLine(SourceLine source, LineKind kind, decimal rate, bool igst, decimal taxable)
    {
        public SourceLine Source { get; } = source;

        public LineKind Kind { get; } = kind;

        public decimal Rate { get; } = rate;

        public bool Igst { get; } = igst;

        public decimal Taxable { get; set; } = taxable;

        public GstHeads Tax { get; set; }
    }

    /// <summary>A record GSTR-1 reports, gathered from an invoice, a sale or a note.</summary>
    private sealed record DocumentInput(
        string Id, string Number, DateTime Date, Gstr1Source Source, Customer? Customer, GstState Place, bool PlaceKnown,
        IReadOnlyList<SourceLine> Lines, bool PricesIncludeTax, IReadOnlyList<RecordedTaxPart> Parts, decimal Total, decimal Rupees,
        bool ReverseCharge, Gstr1RecordKind Record)
    {
        public string? PortCode { get; init; }

        public string? ShippingBillNumber { get; init; }

        public DateTime? ShippingBillDate { get; init; }
    }

    private sealed class Builder
    {
        private readonly CompanyData _data;
        private readonly TaxRegistration _reg;
        private readonly DateTime _start;
        private readonly DateTime _end;
        private readonly bool _iff;
        private readonly decimal? _iffLimit;
        private readonly Gstr1Detail _detail;
        private readonly GstReturnWork? _work;
        private readonly TaxCodeCatalog _catalog;
        private readonly GstState? _home;
        private readonly int _hsnDigits;
        private readonly Dictionary<string, Invoice> _invoices;
        private readonly Dictionary<string, Gstr1Document?> _invoiceDocs = [];
        private readonly Dictionary<string, List<Gstr1Problem>> _docProblems = [];
        private readonly List<Gstr1Problem> _problems = [];
        private readonly HashSet<string> _customerChecked = [];
        private readonly List<string> _cancelled = [];
        private readonly List<string> _drafts = [];
        private readonly List<string> _withoutGst = [];
        private readonly List<string> _noHsnForConsumers = [];

        public Builder(CompanyData data, TaxRegistration reg, DateTime start, DateTime end, bool iff, SalesTaxRulesService rules, decimal? iffLimit, Gstr1Detail detail,
            GstReturnWork? work = null)
        {
            _data = data;
            _reg = reg;
            _start = start;
            _end = end;
            _iff = iff;
            _iffLimit = iffLimit;
            _detail = detail;
            _work = work;
            _catalog = new TaxCodeCatalog(data, rules).Remembering();
            _home = GstStates.ForGstin(IndianIds.Clean(reg.Number)) ?? IndiaInvoices.HomeState(data);
            _hsnDigits = IndiaCompany.HsnDigits(data.Settings.Company);
            _invoices = work?.InvoicesOf(data, () => InvoicesById(data)) ?? InvoicesById(data);
        }

        private static Dictionary<string, Invoice> InvoicesById(CompanyData data)
        {
            var invoices = new Dictionary<string, Invoice>(data.Invoices.Count);
            foreach (var invoice in data.Invoices)
                invoices.TryAdd(invoice.Id, invoice);
            return invoices;
        }

        private bool InPeriod(DateTime date) => date.Date >= _start && date.Date <= _end;

        public Gstr1Return Build()
        {
            string gstin = IndianIds.Clean(_reg.Number);
            bool reports = _home != null && _reg.AgencyId == DocumentNumbering.GstAgencyId && !IndiaCompany.IsComposition(_reg)
                           && IndiaCompany.GstRegistration(_data)?.Id == _reg.Id;
            if (!reports)
            {
                return Assemble(gstin, [], [], []);
            }

            var documents = new List<Gstr1Document>();
            foreach (Invoice invoice in _data.Invoices.Where(i => InPeriod(i.IssueDate)))
            {
                switch (invoice.Status)
                {
                    case InvoiceStatus.Draft:
                        if (invoice.Series != null) _drafts.Add(InvoiceNumberOf(invoice));
                        continue;
                    case InvoiceStatus.Cancelled:
                        _cancelled.Add(InvoiceNumberOf(invoice));
                        continue;
                }

                if (InvoiceDocument(invoice) is { } doc)
                {
                    documents.Add(doc);
                }
            }

            documents.AddRange(Sales());
            foreach (CorrectionNote note in (_data.CorrectionNotes ?? []).Where(n => n.Status == CorrectionNoteStatus.Issued && InPeriod(n.Date)))
            {
                if (note.WithoutGst)
                {
                    _withoutGst.Add(note.Number);
                }
                else if (NoteDocument(note) is { } doc)
                {
                    documents.Add(doc);
                }
            }

            var inIff = new List<Gstr1Document>();
            if (_iff)
            {
                documents = documents.Where(d => IffTables.Contains(d.Table)).Select(d => d with { Untaxed = default }).ToList();
            }
            else if (FiledInIff() is { Count: > 0 } filed)
            {
                inIff = documents.Where(d => IffTables.Contains(d.Table) && filed.Contains(d.Key)).ToList();
                documents = documents.Except(inIff).ToList();
            }

            documents = documents.OrderBy(d => TableOrder.ToList().IndexOf(d.Table)).ThenBy(d => d.Date).ThenBy(d => d.Number, StringComparer.Ordinal).ToList();
            var problems = new List<Gstr1Problem>(_problems);
            foreach (Gstr1Document doc in documents)
            {
                if (_docProblems.TryGetValue(doc.Key, out var own))
                {
                    problems.AddRange(own.Where(p => !problems.Contains(p)));
                }
            }

            problems.AddRange(NumbersUsedTwice(documents));
            if (_iff && _iffLimit is { } limit)
            {
                decimal value = documents.Where(d => d.Table is Gstr1Table.B2b or Gstr1Table.B2bReverseCharge or Gstr1Table.Sez or Gstr1Table.NotesRegistered)
                    .Sum(d => Math.Abs(d.Taxable));
                if (value > limit)
                {
                    problems.Add(new Gstr1Problem(Gstr1ProblemKind.OverIffLimit,
                        new DueText("Invoices to businesses come to more than {0}, so they go on the quarter's GSTR-1 instead.", MoneyFormat.Format(limit, "INR", "₹", 0))));
                }
            }

            return Assemble(gstin, documents, problems, inIff);
        }

        private Gstr1Return Assemble(string gstin, List<Gstr1Document> documents, List<Gstr1Problem> problems, List<Gstr1Document> inIff)
        {
            // The IFF has no table 8 or HSN summary, so the quarter's GSTR-1 still reports those parts of the invoices the IFF filed.
            var summarised = documents.Concat(inIff).ToList();
            var untaxedInIff = inIff.Where(d => !d.Untaxed.IsEmpty).ToList();
            var tables = (_iff ? IffTables : TableOrder).Select(t =>
            {
                var docs = (t == Gstr1Table.NilExempt ? summarised.Where(d => !d.Untaxed.IsEmpty) : documents.Where(d => d.Table == t)).ToList();
                return t == Gstr1Table.NilExempt
                    ? new Gstr1TableTotal(t, docs.Count, Round(docs.Sum(d => d.Untaxed.Total)), default)
                    : new Gstr1TableTotal(t, docs.Count, Round(docs.Sum(d => d.Taxable)), Sum(docs.Select(d => d.Tax)));
            }).ToList();
            var total = new Gstr1TableTotal(Gstr1Table.B2b, documents.Count + untaxedInIff.Count,
                Round(documents.Sum(d => d.Taxable + d.Untaxed.Total) + untaxedInIff.Sum(d => d.Untaxed.Total)), Sum(documents.Select(d => d.Tax)));
            var hsnLines = _iff || _detail < Gstr1Detail.All ? [] : summarised.SelectMany(d => d.Hsn.Select(h => (d.ToBusiness, Line: h))).ToList<(bool ToBusiness, Gstr1HsnLine Line)>();

            return new Gstr1Return
            {
                Gstin = gstin,
                PeriodStart = _start,
                PeriodEnd = _end,
                IsIff = _iff,
                Documents = documents,
                Tables = tables,
                Total = total,
                B2cs = B2csRows(documents),
                Nil = _iff ? [] : NilRows(summarised),
                HsnBusinesses = HsnRows(hsnLines.Where(l => l.ToBusiness).Select(l => l.Line)),
                HsnConsumers = HsnRows(hsnLines.Where(l => !l.ToBusiness).Select(l => l.Line)),
                DocumentsIssued = _iff || _detail < Gstr1Detail.All || _home == null ? [] : DocumentsIssued(),
                Problems = problems,
                Notes = Notes(documents, inIff),
                InIff = inIff
            };
        }

        private static GstHeads Sum(IEnumerable<GstHeads> heads) => heads.Aggregate(default(GstHeads), (sum, h) => sum + h);

        private static string InvoiceNumberOf(Invoice invoice) => string.IsNullOrWhiteSpace(invoice.InvoiceNumber) ? invoice.Id : invoice.InvoiceNumber;

        private Customer? CustomerOf(string? id) => string.IsNullOrEmpty(id) ? null : _data.GetCustomer(id);

        private Product? ProductOf(string? id) => string.IsNullOrEmpty(id) ? null : _data.GetProduct(id);

        private static decimal? Rupees(string? currency, bool pending, decimal usdPerUnit, DateTime date) =>
            SalesTaxReturns.InCurrency(1m, string.IsNullOrEmpty(currency) ? "USD" : currency, pending, usdPerUnit, date, "INR");

        // A customer's state, GSTIN or address abroad says where a sale is supplied, as does a place saved on the record.
        private static bool CustomerGivesPlace(Customer? customer) =>
            IndiaInvoices.CustomerState(customer) != null || IndiaInvoices.IsAbroad(customer?.Address);

        private Gstr1Document? InvoiceDocument(Invoice invoice)
        {
            if (_invoiceDocs.TryGetValue(invoice.Id, out var known))
            {
                return known;
            }

            Gstr1Document? doc = null;
            if (invoice.India?.Kind != DocumentKind.Invoice)
            {
                Customer? customer = CustomerOf(invoice.CustomerId);
                decimal? rupees = Rupees(invoice.OriginalCurrency, invoice.IsPendingConversion, SalesTaxReturns.UsdPerUnit(invoice), invoice.IssueDate);
                if (rupees == null)
                {
                    WaitingForRate(InvoiceNumberOf(invoice), Gstr1RecordKind.Invoice, invoice.Id);
                }
                else
                {
                    var lines = invoice.LineItems.Select((l, i) =>
                    {
                        Product? product = ProductOf(l.ProductId);
                        return new SourceLine(i + 1, l.TaxCodeId, IndiaInvoices.GstRate(l, product), l.Subtotal, IndiaInvoices.Hsn(l, product).Trim(),
                            IndiaInvoices.GstUnit(l, product), l.Quantity, IndiaInvoices.IsGoods(l, product));
                    }).ToList();
                    bool placeKnown = invoice.India?.PlaceOfSupply != null || invoice.SupplyPlace is { Country.Length: > 0 }
                                      || invoice.India?.ShipTo != null || CustomerGivesPlace(customer);
                    bool reverseCharge = invoice.India?.ReverseCharge == true
                                         || (lines.Count > 0 && lines.All(l => l.CodeId == IndiaInvoices.CodeId(IndiaInvoices.ReverseChargeCodeId)));
                    doc = Document(new DocumentInput(invoice.Id, InvoiceNumberOf(invoice), invoice.IssueDate, Gstr1Source.Invoice, customer,
                        IndiaInvoices.PlaceOfSupply(invoice, customer, _home!), placeKnown, lines, invoice.PricesIncludeTax, invoice.TaxParts,
                        invoice.Total, rupees.Value, reverseCharge, Gstr1RecordKind.Invoice)
                    {
                        PortCode = Blank(invoice.India?.PortCode),
                        ShippingBillNumber = Blank(invoice.India?.ShippingBillNumber),
                        ShippingBillDate = invoice.India?.ShippingBillDate
                    }, null);
                }
            }

            _invoiceDocs[invoice.Id] = doc;
            return doc;
        }

        /// <summary>Sales recorded without an invoice, such as counter sales, that carry GST.</summary>
        private IEnumerable<Gstr1Document> Sales()
        {
            var noteSales = (_data.CorrectionNotes ?? []).Select(n => n.RevenueId).OfType<string>().ToHashSet();
            foreach (Revenue revenue in _data.Revenues.Where(r => InPeriod(r.Date) && !r.IsKeptDeposit && !noteSales.Contains(r.Id)
                                                                 && (r.InvoiceId == null || !_invoices.ContainsKey(r.InvoiceId))))
            {
                var parts = revenue.TaxParts.Where(p => p.AgencyId == _reg.AgencyId).ToList();
                var lines = revenue.LineItems.Count > 0
                    ? revenue.LineItems.Select((l, i) =>
                    {
                        Product? product = ProductOf(l.ProductId);
                        string? code = l.TaxCodeId ?? revenue.TaxCodeId;
                        decimal kept = IndiaInvoices.RateInCode(code) ?? l.GstRate ?? product?.India?.GstRate ?? 0m;
                        return new SourceLine(i + 1, code, kept, l.Subtotal, IndiaInvoices.Hsn(l, product).Trim(), IndiaInvoices.GstUnit(l, product),
                            l.Quantity, IndiaInvoices.IsGoods(l, product));
                    }).ToList()
                    : [new SourceLine(1, revenue.TaxCodeId, IndiaInvoices.RateInCode(revenue.TaxCodeId) ?? 0m,
                        revenue.Total - revenue.TaxAmount, string.Empty, null, revenue.Quantity, true)];
                bool gst = parts.Count > 0 || lines.Any(l => l.CodeId?.StartsWith("IN:", StringComparison.Ordinal) == true);
                if (!gst)
                {
                    continue;
                }

                string number = string.IsNullOrWhiteSpace(revenue.ReferenceNumber) ? revenue.Id : revenue.ReferenceNumber.Trim();
                decimal? rupees = Rupees(revenue.OriginalCurrency, revenue.IsPendingConversion, SalesTaxReturns.UsdPerUnit(revenue), revenue.Date);
                if (rupees == null)
                {
                    WaitingForRate(number, Gstr1RecordKind.Sale, revenue.Id);
                    continue;
                }

                Customer? customer = CustomerOf(revenue.CustomerId);
                GstState place = revenue.SupplyPlace is { Country.Length: > 0 } supply
                    ? !string.Equals(supply.Country, "IN", StringComparison.OrdinalIgnoreCase) ? IndiaInvoices.ExportPlace
                    : GstStates.ForRegion(supply.Region) ?? IndiaInvoices.DefaultPlaceOfSupply(customer, null, _home!)
                    : IndiaInvoices.DefaultPlaceOfSupply(customer, null, _home!);
                bool placeKnown = revenue.SupplyPlace is { Country.Length: > 0 } || CustomerGivesPlace(customer);
                bool includesTax = revenue.PricesIncludeTax && revenue.LineItems.Count > 0;
                if (Document(new DocumentInput(revenue.Id, number, revenue.Date, Gstr1Source.Sale, customer, place, placeKnown, lines, includesTax,
                        parts, revenue.Total, rupees.Value, false, Gstr1RecordKind.Sale), null) is { } doc)
                {
                    yield return doc;
                }
            }
        }

        private Gstr1Document? NoteDocument(CorrectionNote note)
        {
            if (!_invoices.TryGetValue(note.InvoiceId, out Invoice? invoice) || InvoiceDocument(invoice) is not { } original)
            {
                return null;
            }

            decimal? rupees = Rupees(invoice.OriginalCurrency, invoice.IsPendingConversion, SalesTaxReturns.UsdPerUnit(invoice), invoice.IssueDate);
            if (rupees == null)
            {
                return null;
            }

            var lines = note.Lines.Select((l, i) =>
            {
                string? code = l.TaxCodeId ?? (l.LineIndex >= 0 && l.LineIndex < invoice.LineItems.Count ? invoice.LineItems[l.LineIndex].TaxCodeId : null);
                string hsn = l.Hsn.Trim();
                return new SourceLine(i + 1, code, IndiaInvoices.RateInCode(code) ?? l.GstRate, l.Taxable, hsn, l.GstUnit, l.Quantity,
                    hsn.Length == 0 || !hsn.StartsWith("99", StringComparison.Ordinal));
            }).ToList();
            var source = note.Kind == DocumentKind.DebitNote ? Gstr1Source.DebitNote : Gstr1Source.CreditNote;
            var input = new DocumentInput(note.Id, string.IsNullOrWhiteSpace(note.Number) ? note.Id : note.Number, note.Date, source,
                CustomerOf(invoice.CustomerId), original.PlaceOfSupply, true, lines, false, note.TaxParts, note.Total, rupees.Value,
                original.ReverseCharge, Gstr1RecordKind.Note);
            return Document(input, original);
        }

        private void WaitingForRate(string number, Gstr1RecordKind record, string id) =>
            _problems.Add(new Gstr1Problem(Gstr1ProblemKind.WaitingForRate, new DueText("{0} is waiting for an exchange rate.", number), record, id));

        private (LineKind Kind, decimal Rate, bool? Igst) Sort(SourceLine line, DateTime date)
        {
            string? code = line.CodeId;
            if (code == IndiaInvoices.CodeId(IndiaGstRates.NilRatedCodeId)) return (LineKind.Nil, 0m, null);
            if (code == IndiaInvoices.CodeId(IndiaInvoices.ReverseChargeCodeId)) return (LineKind.ReverseCharge, line.KeptRate, null);
            if (code == IndiaInvoices.CodeId(IndiaInvoices.ExportCodeId)) return (LineKind.ZeroRated, line.KeptRate, null);
            if (_catalog.Resolve(code, date) is not { } resolved) return (LineKind.NonGst, 0m, null);
            switch (resolved.Treatment)
            {
                case TaxTreatment.Exempt:
                    return (LineKind.Exempt, 0m, null);
                case TaxTreatment.OutOfScope:
                    return (LineKind.NonGst, 0m, null);
                case TaxTreatment.ZeroRated:
                    return (LineKind.ZeroRated, line.KeptRate, null);
            }

            var gstParts = resolved.Parts.Where(p => p.AgencyId == _reg.AgencyId).ToList();
            var heads = gstParts.Select(p => GstReturnBooks.HeadOf(p.PartId, p.Name)).ToList();
            decimal rate = IndiaInvoices.RateInCode(code) ?? gstParts.Sum(p => p.Percent);
            bool? igst = heads.Contains("igst") ? true : heads.Contains("cgst") ? false : null;
            return rate > 0 ? (LineKind.Taxed, rate, igst) : (LineKind.Nil, 0m, null);
        }

        private Gstr1Document? Document(DocumentInput input, Gstr1Document? original)
        {
            GstState home = _home!;
            bool interState = input.Place.Code != home.Code;
            decimal sign = input.Source == Gstr1Source.CreditNote ? -1m : 1m;
            decimal factor = input.Rupees * sign;

            var sorted = input.Lines.Select(l =>
            {
                var (kind, rate, igst) = Sort(l, input.Date);
                decimal taxable = kind == LineKind.Taxed && input.PricesIncludeTax
                    ? Math.Round(l.Amount * 100m / (100m + rate), 2, MidpointRounding.AwayFromZero)
                    : l.Amount;
                return new SortedLine(l, kind, rate, igst ?? interState, taxable);
            }).ToList();

            var reported = sorted.Where(l => l.Kind is LineKind.Taxed or LineKind.ZeroRated or LineKind.ReverseCharge).ToList();
            var items = new List<Gstr1Item>();
            var parts = input.Parts.Where(p => p.AgencyId == _reg.AgencyId && !p.ReverseCharge).ToList();
            foreach (var group in reported.GroupBy(l => l.Rate).OrderBy(g => g.Key))
            {
                var lines = group.ToList();
                decimal taxable = lines.Sum(l => l.Taxable);
                GstHeads tax = default;
                var taxedLines = lines.Where(l => l.Kind != LineKind.ZeroRated).ToList();
                if (taxedLines.Count > 0)
                {
                    var ofRate = parts.Where(p => RateOf(p) == group.Key).ToList();
                    if (ofRate.Count > 0 && taxedLines.All(l => l.Kind == LineKind.Taxed))
                    {
                        tax = new GstHeads(HeadSum(ofRate, "igst"), HeadSum(ofRate, "cgst"), HeadSum(ofRate, "sgst"));
                        decimal partsTaxable = ofRate.Where(p => GstReturnBooks.HeadOf(p.PartId, p.Name) is "igst" or "cgst").Sum(p => p.Taxable);
                        if (partsTaxable != 0 && lines.All(l => l.Kind == LineKind.Taxed))
                        {
                            taxable = partsTaxable;
                        }
                    }
                    else
                    {
                        decimal on = taxedLines.Sum(l => l.Taxable);
                        bool igst = taxedLines[0].Igst;
                        tax = igst
                            ? new GstHeads(Round(on * group.Key / 100m), 0m, 0m)
                            : new GstHeads(0m, Round(on * group.Key / 200m), Round(on * group.Key / 200m));
                    }
                }

                Share(lines, taxable, tax);
                items.Add(new Gstr1Item(group.Key, Round(taxable * factor), Scale(tax, factor)));
            }

            var untaxed = new Gstr1Untaxed(
                Round(sorted.Where(l => l.Kind == LineKind.Nil).Sum(l => l.Taxable) * factor),
                Round(sorted.Where(l => l.Kind == LineKind.Exempt).Sum(l => l.Taxable) * factor),
                Round(sorted.Where(l => l.Kind == LineKind.NonGst).Sum(l => l.Taxable) * factor));
            if (items.Count == 0 && untaxed.IsEmpty)
            {
                return null;
            }

            string? gstin = original != null ? original.Gstin : IndiaInvoices.CustomerGstin(input.Customer);
            GstStatus? status = input.Customer?.India?.GstStatus;
            GstHeads docTax = Sum(items.Select(i => i.Tax));
            decimal value = Round(input.Total * factor);
            bool reverseCharge = gstin != null && (input.ReverseCharge || (reported.Count > 0 && reported.All(l => l.Kind == LineKind.ReverseCharge)));

            Gstr1Table table;
            string invoiceType = "R";
            string? exportType = null;
            if (original != null)
            {
                table = original.Table switch
                {
                    Gstr1Table.B2b or Gstr1Table.B2bReverseCharge or Gstr1Table.Sez => Gstr1Table.NotesRegistered,
                    Gstr1Table.B2cl or Gstr1Table.Exports => Gstr1Table.NotesUnregistered,
                    var other => other
                };
                invoiceType = original.InvoiceType;
                exportType = original.ExportType;
                reverseCharge = original.ReverseCharge;
            }
            else if (items.Count == 0)
            {
                table = Gstr1Table.NilExempt;
            }
            else if (input.Place.Code == GstStates.OtherCountryCode)
            {
                table = Gstr1Table.Exports;
                exportType = docTax.Igst > 0 ? "WPAY" : "WOPAY";
            }
            else if (gstin != null && status == GstStatus.Sez)
            {
                table = Gstr1Table.Sez;
                invoiceType = docTax.Igst > 0 ? "SEWP" : "SEWOP";
            }
            else if (gstin != null)
            {
                table = reverseCharge ? Gstr1Table.B2bReverseCharge : Gstr1Table.B2b;
            }
            else
            {
                table = interState && value > B2clLimit(input.Date) ? Gstr1Table.B2cl : Gstr1Table.B2cs;
            }

            var doc = new Gstr1Document
            {
                Id = input.Id,
                Number = input.Number,
                Date = input.Date.Date,
                Source = input.Source,
                Table = table,
                CustomerId = input.Customer?.Id,
                CustomerName = input.Customer?.Name ?? string.Empty,
                Gstin = gstin,
                PlaceOfSupply = input.Place,
                InterState = interState,
                ReverseCharge = reverseCharge,
                InvoiceType = invoiceType,
                ExportType = exportType,
                Value = value,
                Items = items,
                Untaxed = untaxed,
                Hsn = sorted.Select(l => HsnLine(l, factor, sign)).ToList(),
                PortCode = original?.PortCode ?? input.PortCode,
                ShippingBillNumber = original?.ShippingBillNumber ?? input.ShippingBillNumber,
                ShippingBillDate = original?.ShippingBillDate ?? input.ShippingBillDate,
                InvoiceId = original?.Id
            };
            Check(doc, input, sorted);
            return doc;
        }

        private static decimal RateOf(RecordedTaxPart part) =>
            GstReturnBooks.HeadOf(part.PartId, part.Name) == "igst" ? part.Percent : part.Percent * 2m;

        private static decimal HeadSum(IEnumerable<RecordedTaxPart> parts, string head) =>
            parts.Where(p => GstReturnBooks.HeadOf(p.PartId, p.Name) == head).Sum(p => p.Amount);

        private static GstHeads Scale(GstHeads heads, decimal factor) =>
            new(Round(heads.Igst * factor), Round(heads.Cgst * factor), Round(heads.Sgst * factor));

        // Each line takes its share of the rate's value and tax, with what rounding leaves over on the largest line, so the HSN summary adds up to the tables.
        private static void Share(List<SortedLine> lines, decimal taxable, GstHeads tax)
        {
            decimal basis = lines.Sum(l => l.Taxable);
            var largest = lines.MaxBy(l => Math.Abs(l.Taxable))!;
            decimal sharedTaxable = 0m;
            GstHeads sharedTax = default;
            foreach (SortedLine line in lines)
            {
                decimal share = basis == 0 ? (line == largest ? 1m : 0m) : line.Taxable / basis;
                line.Tax = line.Kind == LineKind.ZeroRated ? default : new GstHeads(Round(tax.Igst * share), Round(tax.Cgst * share), Round(tax.Sgst * share));
                line.Taxable = Round(taxable * share);
                sharedTaxable += line.Taxable;
                sharedTax += line.Tax;
            }

            largest.Taxable += taxable - sharedTaxable;
            largest.Tax += tax - sharedTax;
        }

        private static Gstr1HsnLine HsnLine(SortedLine line, decimal factor, decimal sign)
        {
            string hsn = HsnCatalog.Normalize(line.Source.Hsn) ?? line.Source.Hsn;
            bool service = hsn.StartsWith("99", StringComparison.Ordinal) || (hsn.Length == 0 && !line.Source.IsGoods);
            string unit = service ? GstUnits.ForServices : string.IsNullOrWhiteSpace(line.Source.Unit) ? GstUnits.Others : line.Source.Unit.Trim().ToUpperInvariant();
            decimal quantity = service ? 0m : line.Source.Quantity * sign;
            bool untaxed = line.Kind is LineKind.Nil or LineKind.Exempt or LineKind.NonGst;
            return new Gstr1HsnLine(hsn, unit, quantity, untaxed ? 0m : line.Rate, Round(line.Taxable * factor), untaxed ? default : Scale(line.Tax, factor));
        }

        private void Check(Gstr1Document doc, DocumentInput input, List<SortedLine> sorted)
        {
            var problems = new List<Gstr1Problem>();
            Customer? customer = input.Customer;
            if (customer != null && _customerChecked.Add(customer.Id))
            {
                var status = customer.India?.GstStatus;
                string? gstin = IndiaInvoices.CustomerGstin(customer);
                if (gstin == null && status is GstStatus.Registered or GstStatus.Composition or GstStatus.Sez)
                {
                    _problems.Add(new Gstr1Problem(Gstr1ProblemKind.RegisteredWithoutGstin,
                        new DueText("{0} is marked as a registered business but has no GSTIN.", customer.Name), Gstr1RecordKind.Customer, customer.Id));
                }
                else if (gstin != null && !IndianIds.CheckGstin(gstin).IsValid)
                {
                    _problems.Add(new Gstr1Problem(Gstr1ProblemKind.BadGstin,
                        new DueText("{0}'s GSTIN doesn't pass the check. Check for a typing mistake.", customer.Name), Gstr1RecordKind.Customer, customer.Id));
                }
            }

            if (doc.Table is not (Gstr1Table.B2cs or Gstr1Table.NilExempt) && doc.Number.Length > MaxNumberLength)
            {
                problems.Add(new Gstr1Problem(Gstr1ProblemKind.NumberTooLong,
                    new DueText("{0} is {1} characters long. GST allows 16.", doc.Number, doc.Number.Length.ToString(CultureInfo.InvariantCulture)), input.Record, input.Id));
            }

            if (!doc.IsNote && !input.PlaceKnown && doc.Tax.Igst != 0 && doc.PlaceOfSupply.Code == _home!.Code)
            {
                problems.Add(new Gstr1Problem(Gstr1ProblemKind.NoPlaceOfSupply,
                    new DueText("{0} charges IGST but doesn't say which state it's supplied in.", doc.Number), input.Record, input.Id));
            }

            if (!_iff)
            {
                var missing = sorted.FirstOrDefault(l => l.Source.Hsn.Length == 0);
                if (missing != null && doc.ToBusiness)
                {
                    problems.Add(new Gstr1Problem(Gstr1ProblemKind.MissingHsn,
                        new DueText("{0}, line {1}, has no HSN code.", doc.Number, missing.Source.Number.ToString(CultureInfo.InvariantCulture)), input.Record, input.Id));
                }
                else if (missing != null)
                {
                    _noHsnForConsumers.Add(doc.Number);
                }

                var shortCode = sorted.FirstOrDefault(l => l.Source.Hsn.Length > 0 && (HsnCatalog.Normalize(l.Source.Hsn)?.Length ?? 0) < _hsnDigits);
                if (shortCode != null)
                {
                    problems.Add(new Gstr1Problem(Gstr1ProblemKind.ShortHsn,
                        new DueText("{0}, line {1}: the HSN code needs at least {2} digits.", doc.Number,
                            shortCode.Source.Number.ToString(CultureInfo.InvariantCulture), _hsnDigits.ToString(CultureInfo.InvariantCulture)), input.Record, input.Id));
                }
            }

            if (problems.Count > 0)
            {
                _docProblems[doc.Key] = problems;
            }
        }

        // GST wants each number used once in the financial year, so two invoices, or two notes, with the same number can't both be reported.
        private IEnumerable<Gstr1Problem> NumbersUsedTwice(List<Gstr1Document> documents)
        {
            int year = DocumentNumbering.FinancialYearOf(_start);
            var (invoiceNumbers, noteNumbers) = _work?.NumbersUsedTwiceIn(_data, year, () => NumbersUsedTwiceIn(_data, year)) ?? NumbersUsedTwiceIn(_data, year);
            var reported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Gstr1Document doc in documents.Where(d => d.Source != Gstr1Source.Sale))
            {
                bool twice = doc.IsNote ? noteNumbers.Contains(doc.Number) : invoiceNumbers.Contains(doc.Number);
                if (twice && reported.Add(doc.Number))
                {
                    yield return new Gstr1Problem(Gstr1ProblemKind.NumberUsedTwice, new DueText("{0} is used twice this year.", doc.Number),
                        doc.IsNote ? Gstr1RecordKind.Note : Gstr1RecordKind.Invoice, doc.Id);
                }
            }
        }

        private static (HashSet<string> Invoices, HashSet<string> Notes) NumbersUsedTwiceIn(CompanyData data, int year) =>
        (
            data.Invoices
                .Where(i => i.Status != InvoiceStatus.Draft && DocumentNumbering.FinancialYearOf(i.IssueDate) == year)
                .GroupBy(i => InvoiceNumberOf(i), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key)
                .ToHashSet(StringComparer.OrdinalIgnoreCase),
            (data.CorrectionNotes ?? [])
                .Where(n => n.Status != CorrectionNoteStatus.Draft && DocumentNumbering.FinancialYearOf(n.Date) == year)
                .GroupBy(n => n.Number, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key)
                .ToHashSet(StringComparer.OrdinalIgnoreCase)
        );

        private HashSet<string> FiledInIff() =>
            GstFilings.Of(_data, _reg)
                .Where(f => f.ReturnId == IffId && f.PeriodStart >= _start && f.PeriodEnd <= _end)
                .SelectMany(f => f.Lines.Where(l => l.Document).Select(l => l.Key))
                .ToHashSet(StringComparer.Ordinal);

        private static IReadOnlyList<Gstr1B2csRow> B2csRows(List<Gstr1Document> documents) =>
            documents.Where(d => d.Table == Gstr1Table.B2cs)
                .SelectMany(d => d.Items.Select(i => (d.PlaceOfSupply, d.InterState, Item: i)))
                .GroupBy(x => (x.PlaceOfSupply.Code, x.Item.Rate))
                .Select(g => new Gstr1B2csRow(g.First().PlaceOfSupply, g.Key.Rate, g.First().InterState,
                    Round(g.Sum(x => x.Item.Taxable)), Sum(g.Select(x => x.Item.Tax))))
                .Where(r => r.Taxable != 0 || r.Tax.Total != 0)
                .OrderBy(r => r.InterState).ThenBy(r => r.Place.Code, StringComparer.Ordinal).ThenByDescending(r => r.Rate)
                .ToList();

        private static IReadOnlyList<Gstr1NilRow> NilRows(List<Gstr1Document> documents) =>
            documents.Where(d => !d.Untaxed.IsEmpty)
                .GroupBy(d => (d.InterState, d.ToBusiness))
                .Select(g => new Gstr1NilRow(g.Key.InterState, g.Key.ToBusiness, g.Aggregate(default(Gstr1Untaxed), (sum, d) => sum + d.Untaxed)))
                .OrderBy(r => r.InterState ? 0 : 1).ThenBy(r => r.ToBusinesses ? 0 : 1)
                .ToList();

        private static IReadOnlyList<Gstr1HsnRow> HsnRows(IEnumerable<Gstr1HsnLine> lines) =>
            lines.Where(l => l.Hsn.Length > 0)
                .GroupBy(l => (l.Hsn, l.Unit, l.Rate))
                .Select(g => new Gstr1HsnRow(g.Key.Hsn, HsnCatalog.BuiltIn.Find(g.Key.Hsn)?.ReturnDescription ?? string.Empty, g.Key.Unit,
                    g.Sum(l => l.Quantity), g.Key.Rate, Round(g.Sum(l => l.Taxable)), Sum(g.Select(l => l.Tax))))
                .Where(r => r.Taxable != 0 || r.Quantity != 0 || r.Tax.Total != 0)
                .OrderBy(r => r.Hsn, StringComparer.Ordinal).ThenByDescending(r => r.Rate)
                .ToList();

        /// <summary>Table 13: each series' numbers used in the period, from the first to the last, with every number the series skipped counted as cancelled.</summary>
        private IReadOnlyList<Gstr1DocumentRange> DocumentsIssued()
        {
            var numbering = new DocumentNumbering(_data);
            bool restart = numbering.RestartEachApril;
            var drafts = _data.Invoices.Where(i => i.Status == InvoiceStatus.Draft).Select(i => i.Id)
                .Concat((_data.CorrectionNotes ?? []).Where(n => n.Status == CorrectionNoteStatus.Draft).Select(n => n.Id))
                .ToHashSet(StringComparer.Ordinal);
            var all = numbering.NumberedDocuments().ToList();
            var ranges = new List<Gstr1DocumentRange>();
            foreach (DocumentKind kind in DocumentNumbering.SeriesKinds)
            {
                foreach (var series in all.Where(d => d.Series.Kind == kind).GroupBy(d => restart ? d.Series.Year : 0).OrderBy(g => g.Key))
                {
                    var sorted = series.OrderBy(d => d.Series.Number).ToList();
                    var used = sorted.Where(d => InPeriod(d.Date)).ToList();
                    var inPeriod = used.ToHashSet();
                    if (used.Count == 0)
                    {
                        continue;
                    }

                    NumberedDocument first = used[0], top = used[^1];
                    int? next = sorted.FirstOrDefault(d => d.Series.Number > top.Series.Number)?.Series.Number;
                    int lastGiven = _data.Settings.DocumentSeries?.Series.FirstOrDefault(s => s.Kind == kind)?.Last.GetValueOrDefault(series.Key) ?? 0;
                    int to = next is { } n ? n - 1 : Math.Max(top.Series.Number, lastGiven);
                    int elsewhere = sorted.Count(d => !inPeriod.Contains(d) && d.Series.Number >= first.Series.Number && d.Series.Number <= to);
                    int total = to - first.Series.Number + 1 - elsewhere;
                    int issued = used.Where(d => !d.IsCancelled && !drafts.Contains(d.Id)).Select(d => d.Series.Number).Distinct().Count();
                    string toText = to == top.Series.Number ? top.Number : DocumentNumbering.Format(numbering.PatternOf(kind), top.Series.Year, to);
                    ranges.Add(new Gstr1DocumentRange(NatureOf(kind), kind, first.Number, toText, total, total - issued));
                }
            }

            return ranges.OrderBy(r => r.Nature).ToList();
        }

        private IReadOnlyList<DueText> Notes(List<Gstr1Document> documents, List<Gstr1Document> inIff)
        {
            var notes = new List<DueText>();
            if (!_iff)
            {
                notes.AddRange(_cancelled.Count <= 3
                    ? _cancelled.Select(n => new DueText("{0} was cancelled. It's counted under Documents issued only.", n))
                    : [new DueText("{0} invoices were cancelled. They're counted under Documents issued only.", _cancelled.Count.ToString(CultureInfo.InvariantCulture))]);
                notes.AddRange(_drafts.Select(n => new DueText("{0} is still a draft, so Documents issued counts it as cancelled. Send it or delete it before you file.", n)));
            }

            var b2cl = documents.Where(d => d.Table == Gstr1Table.B2cl && !d.IsNote).ToList();
            notes.AddRange(b2cl.Take(3).Select(d =>
            {
                string buyer = d.CustomerName.Length > 0 ? d.CustomerName : d.PlaceOfSupply.Name;
                return d.Date >= LowerB2clLimitFrom
                    ? new DueText("{0} to {1} is over ₹1 lakh and to another state, so it's in table 5.", d.Number, buyer)
                    : new DueText("{0} to {1} is over ₹2.5 lakh and to another state, so it's in table 5.", d.Number, buyer);
            }));
            if (b2cl.Count > 3)
            {
                notes.Add(new DueText("{0} more sales to consumers in other states are in table 5 too.", (b2cl.Count - 3).ToString(CultureInfo.InvariantCulture)));
            }

            if (documents.Any(d => d.ReverseCharge && d.Tax.Total != 0))
            {
                notes.Add(new DueText("Your customers pay the GST in 4B under reverse charge, so it isn't in the tax on your sales."));
            }

            notes.AddRange(_withoutGst.Select(n => new DueText("{0} changes only what the customer owes, so GSTR-1 doesn't report it.", n)));
            notes.AddRange(_noHsnForConsumers.Count <= 3
                ? _noHsnForConsumers.Select(n => new DueText("{0} has no HSN code, so the HSN summary leaves it out.", n))
                : [new DueText("{0} sales to consumers have no HSN code, so the HSN summary leaves them out.", _noHsnForConsumers.Count.ToString(CultureInfo.InvariantCulture))]);
            if (inIff.Count > 0)
            {
                notes.Add(new DueText("Invoices and notes you filed in the IFF aren't repeated here: {0} of them.", inIff.Count.ToString(CultureInfo.InvariantCulture)));
            }

            return notes;
        }

        private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }
}
