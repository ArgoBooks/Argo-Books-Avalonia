using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.InvoiceTemplates;

namespace ArgoBooks.Core.Services.India;

/// <summary>Purchases on which an Indian business pays the GST itself (CGST Act s.9(3) and 9(4)), with the self-invoice (s.31(3)(f), rule 47A) and payment voucher (s.31(3)(g), rule 52) it makes for them.</summary>
public static class ReverseChargePurchases
{
    /// <summary>The SAC heading a reverse-charge supply is classified under, or null when it varies.</summary>
    public static string? SacFor(ReverseChargeSupply supply) => supply switch
    {
        ReverseChargeSupply.ShopRent => "9972",
        ReverseChargeSupply.LegalServices => "9982",
        ReverseChargeSupply.GoodsTransport => "9965",
        ReverseChargeSupply.SecurityServices => "9985",
        _ => null
    };

    /// <summary>Whether a reverse-charge purchase code (its id without the country) is the one for the supply: a goods transport agency's own 5% codes for its freight, the 18% ones for anything else.</summary>
    public static bool CodeFits(ReverseChargeSupply supply, string codeId) =>
        codeId.StartsWith("reverse-charge-gta-", StringComparison.Ordinal) == (supply == ReverseChargeSupply.GoodsTransport);

    /// <summary>Whether a supplier holds a GST registration of its own.</summary>
    public static bool IsRegistered(Supplier? supplier) =>
        supplier?.India is { GstStatus: GstStatus.Registered or GstStatus.Composition or GstStatus.Sez, Gstin.Length: > 0 };

    /// <summary>Whether a supplier is in India: one marked overseas, or with an address in another country, isn't.</summary>
    public static bool IsInIndia(Supplier? supplier) =>
        supplier?.India?.GstStatus != GstStatus.Overseas
        && (string.IsNullOrWhiteSpace(supplier?.Address.Country) || Countries.NormalizeCountry(supplier.Address.Country) == "India");

    /// <summary>What the supplier supplies on which the company pays the GST itself, or null when it pays none.</summary>
    public static ReverseChargeSupply? SupplyFor(CompanyData data, Supplier? supplier)
    {
        if (supplier?.India?.ReverseCharge is not { } supply || !IndiaCompany.Is(data) || !IsInIndia(supplier)
            || IndiaCompany.GstRegistration(data) is not { } registration)
            return null;
        // A registered landlord charges the GST on shop rent, and a composition dealer pays none on it since 16 January 2025 (N 07/2025-CT(R)).
        if (supply == ReverseChargeSupply.ShopRent && (IsRegistered(supplier) || IndiaCompany.IsComposition(registration)))
            return null;
        return supply;
    }

    /// <summary>The GST on the expense that the business pays itself, one part for each tax.</summary>
    public static IReadOnlyList<RecordedTaxPart> GstParts(Expense expense) =>
        expense.TaxParts.Where(p => p.ReverseCharge && p.AgencyId == IndiaCompany.GstAgencyId).ToList();

    public static bool IsReverseCharge(Expense expense) => GstParts(expense).Count > 0;

    /// <summary>The value the reverse-charge GST was worked out on.</summary>
    public static decimal Taxable(Expense expense) =>
        GstParts(expense).Select(p => p.Taxable).DefaultIfEmpty(0m).Max();

    /// <summary>The day a purchase was paid: the day it was recorded, or for a bill the day it was paid.</summary>
    public static DateTime PaidOn(Expense expense) => (expense.PaidDate ?? expense.Date).Date;

    /// <summary>The day the GST falls due (CGST Act s.13(3)): the self-invoice's date, or else payment or 61 days after the supplier's invoice, whichever is first.</summary>
    public static DateTime TaxPoint(CompanyData data, Expense expense)
    {
        if (NeedsSelfInvoice(data, expense))
            return expense.Date.Date;
        var latest = expense.Date.Date.AddDays(61);
        return expense.IsPaid && PaidOn(expense) < latest ? PaidOn(expense) : latest;
    }

    // Union territories without a legislature charge UTGST in place of SGST.
    private static readonly HashSet<string> UtgstStates = ["04", "26", "31", "35", "38"];

    /// <summary>The company's state: the one its GSTIN starts with, or the one in its address.</summary>
    public static GstState? HomeState(CompanyData data) =>
        GstStates.ForGstin(IndiaCompany.Gstin(data)) ?? GstStates.ForRegion(data.Settings.Company.ProvinceState);

    /// <summary>The name a GST part goes by in the company's state: SGST, or UTGST in a union territory without a legislature.</summary>
    public static string PartName(RecordedTaxPart part, GstState? state) =>
        part.Name != "SGST/UTGST" ? part.Name : state != null && UtgstStates.Contains(state.Code) ? "UTGST" : "SGST";

    /// <summary>Whether the purchase needs a self-invoice: reverse charge from a supplier in India with no GST registration of its own, or one already made for it.</summary>
    public static bool NeedsSelfInvoice(CompanyData data, Expense expense) =>
        // A self-invoice once issued stays the GST document for the supply, so the supplier registering later doesn't undo it.
        MakesDocuments(data, expense, out var supplier) && (expense.Gst?.SelfInvoice != null || !IsRegistered(supplier));

    /// <summary>Whether the purchase needs a payment voucher: reverse charge, once it is paid.</summary>
    public static bool NeedsPaymentVoucher(CompanyData data, Expense expense) =>
        MakesDocuments(data, expense, out _) && expense.IsPaid;

    /// <summary>Whether the purchase gets a self-invoice or payment voucher at all: reverse charge from a supplier in India, for a business registered for GST.</summary>
    public static bool MakesDocuments(CompanyData data, Expense expense) => MakesDocuments(data, expense, out _);

    // The documents name the business's GSTIN and the supplier's Indian state, so they are made only with both.
    private static bool MakesDocuments(CompanyData data, Expense expense, out Supplier? supplier)
    {
        supplier = expense.SupplierId is { } id ? data.GetSupplier(id) : null;
        return IndiaCompany.Is(data) && IndiaCompany.GstRegistration(data) != null && IsReverseCharge(expense) && IsInIndia(supplier);
    }

    /// <summary>Gives the expense the self-invoice and payment voucher it needs and drops any it no longer needs, each keeping its number within its financial year.</summary>
    public static void Issue(CompanyData data, Expense expense)
    {
        if (DocumentNumbering.For(data) is not { } numbering)
            return;

        var gst = expense.Gst ?? new ExpenseGst();
        var selfInvoice = Keep(numbering, gst.SelfInvoice, NeedsSelfInvoice(data, expense), IndiaDocumentKind.SelfInvoice, expense.Date.Date);
        var voucher = Keep(numbering, gst.PaymentVoucher, NeedsPaymentVoucher(data, expense), IndiaDocumentKind.PaymentVoucher, PaidOn(expense));
        if (selfInvoice == gst.SelfInvoice && voucher == gst.PaymentVoucher)
            return;

        // A new record rather than a change to the old one, so a copy kept for undo stays as it was.

        var issued = gst with { SelfInvoice = selfInvoice, PaymentVoucher = voucher };
        expense.Gst = issued.IsEmpty ? null : issued;
    }

    private static GstDocument? Keep(DocumentNumbering numbering, GstDocument? current, bool needed, IndiaDocumentKind kind, DateTime date)
    {
        if (!needed)
            return null;
        if (current != null && current.Series.Year == DocumentNumbering.FinancialYearOf(date))
            return current.Date == date ? current : current with { Date = date };

        var claimed = numbering.Claim(kind, date);
        return new GstDocument { Number = claimed.Number, Series = claimed.Series, Date = date };
    }

    /// <summary>Gives the expense back the self-invoice and payment voucher numbers it had in <paramref name="kept"/> wherever it has just been given new ones in the same financial year, as undo and redo of a payment need.</summary>
    public static void PutBack(CompanyData data, Expense expense, ExpenseGst? kept)
    {
        if (DocumentNumbering.For(data) is not { } numbering || expense.Gst is not { } gst)
            return;
        var selfInvoice = Back(numbering, gst.SelfInvoice, kept?.SelfInvoice);
        var voucher = Back(numbering, gst.PaymentVoucher, kept?.PaymentVoucher);
        if (selfInvoice != gst.SelfInvoice || voucher != gst.PaymentVoucher)
            expense.Gst = gst with { SelfInvoice = selfInvoice, PaymentVoucher = voucher };
    }

    private static GstDocument? Back(DocumentNumbering numbering, GstDocument? now, GstDocument? kept)
    {
        if (now == null || kept == null || now.Number == kept.Number || now.Series.Year != kept.Series.Year)
            return now;
        numbering.Release(now.Series);
        return now with { Number = kept.Number, Series = kept.Series };
    }

    /// <summary>The self-invoice and payment voucher <paramref name="after"/> has that <paramref name="before"/> didn't, which the step that issued them gives back when it is undone.</summary>
    public static IReadOnlyList<GstDocument> Issued(ExpenseGst? before, ExpenseGst? after) =>
        new[] { after?.SelfInvoice, after?.PaymentVoucher }.OfType<GstDocument>()
            .Where(d => d.Number != before?.SelfInvoice?.Number && d.Number != before?.PaymentVoucher?.Number)
            .ToList();

    /// <summary>Gives back numbers no document kept, each when it is the last its series gave out, so the next document takes it instead of leaving a gap.</summary>
    public static void Release(CompanyData data, IEnumerable<GstDocument> documents)
    {
        var numbering = new DocumentNumbering(data);
        foreach (var document in documents)
            numbering.Release(document.Series);
    }

    /// <summary>The first number another document has taken since it was given back, or null when none has.</summary>
    public static string? TakenSince(CompanyData data, IEnumerable<GstDocument> documents)
    {
        var numbering = new DocumentNumbering(data);
        return documents.Select(d => d.Number).FirstOrDefault(numbering.IsTaken);
    }

    /// <summary>The number the expense's self-invoice or payment voucher has, or would take if made now, or null when the company has no series.</summary>
    public static string? NumberFor(CompanyData data, Expense expense, IndiaDocumentKind kind, DateTime date)
    {
        var current = kind == IndiaDocumentKind.SelfInvoice ? expense.Gst?.SelfInvoice : expense.Gst?.PaymentVoucher;
        if (current != null && current.Series.Year == DocumentNumbering.FinancialYearOf(date))
            return current.Number;
        return DocumentNumbering.For(data)?.Peek(kind, date);
    }

    /// <summary>The self-invoice or payment voucher as a printable page, or null when the company's state can't be told.</summary>
    public static string? DocumentHtml(CompanyData data, Expense expense, IndiaDocumentKind kind, string number, DateTime date)
    {
        if (DocumentFor(data, expense, kind, number, date) is not { } document)
            return null;

        var template = InvoiceTemplateFactory.TemplateOf(new Invoice(), data);
        var page = new CompanyData { Settings = data.Settings };
        page.Customers.Add(document.Party);
        var currency = document.Invoice.OriginalCurrency;
        var symbol = MoneyFormat.IsRupees(currency) ? "₹" : CurrencyInfo.GetSymbol(currency);
        return new InvoiceHtmlRenderer().RenderInvoice(document.Invoice, template, page, symbol, india: document.India);
    }

    /// <summary>A self-invoice or payment voucher in the shape the invoice renderer prints: the document, the supplier as its party, and its GST details.</summary>
    public sealed record Document(Invoice Invoice, Customer Party, IndiaInvoiceDetails India);

    /// <summary>The self-invoice or payment voucher for the expense, or null when the company's state can't be told.</summary>
    public static Document? DocumentFor(CompanyData data, Expense expense, IndiaDocumentKind kind, string number, DateTime date)
    {
        var gstin = IndiaCompany.Gstin(data);
        if (HomeState(data) is not { } state)
            return null;

        var supplier = expense.SupplierId is { } id ? data.GetSupplier(id) : null;
        var partyState = GstStates.ForGstin(supplier?.India?.Gstin) ?? GstStates.ForRegion(supplier?.Address.State);
        var parts = GstParts(expense);
        var interState = parts.Any(p => p.Name == "IGST");
        var placeOfSupply = GstStates.ForRegion(expense.SupplyPlace?.Region) ?? state;
        // IGST is owed when the supply crosses a state line, so the place of supply is then the supplier's state.
        if (interState && placeOfSupply.Code == state.Code && partyState != null && partyState.Code != state.Code)
            placeOfSupply = partyState;

        var rate = parts.Sum(p => p.Percent);
        var supplyHsn = supplier?.India?.ReverseCharge is { } supply ? SacFor(supply) : null;
        var lines = Lines(expense);
        var details = lines.Select(l => new IndiaLineDetails(
            (l.ProductId is { } productId ? data.GetProduct(productId)?.India?.HsnCode : null) ?? supplyHsn ?? "", null, rate)).ToList();
        var taxable = lines.Sum(l => l.Subtotal);

        var party = new Customer
        {
            Id = "supplier:" + (supplier?.Id ?? expense.Id),
            Name = supplier?.Name ?? string.Empty,
            Address = supplier?.Address is { } address
                ? new Address { Street = address.Street, City = address.City, State = address.State, ZipCode = address.ZipCode, Country = address.Country }
                : new Address()
        };
        var invoice = new Invoice
        {
            Id = number,
            InvoiceNumber = number,
            CustomerId = party.Id,
            IssueDate = date,
            DueDate = date,
            LineItems = lines,
            Subtotal = taxable,
            Total = taxable,
            AmountPaid = kind == IndiaDocumentKind.PaymentVoucher ? taxable : 0m,
            Balance = 0m,
            OriginalCurrency = string.IsNullOrEmpty(expense.OriginalCurrency) ? "INR" : expense.OriginalCurrency
        };
        var india = new IndiaInvoiceDetails
        {
            Kind = kind,
            Gstin = gstin,
            State = state,
            IsComposition = IndiaCompany.GstRegistration(data) is { } registration && IndiaCompany.IsComposition(registration),
            PartyGstin = IsRegistered(supplier) ? supplier!.India!.Gstin : null,
            PartyPan = supplier?.India?.Pan,
            PartyState = partyState ?? state,
            PlaceOfSupply = placeOfSupply,
            ReverseCharge = true,
            Lines = details,
            OriginalNumber = kind == IndiaDocumentKind.PaymentVoucher
                ? expense.Gst?.SelfInvoice?.Number ?? expense.Gst?.SupplierInvoiceNumber
                : null,
            PaymentMethod = kind == IndiaDocumentKind.PaymentVoucher ? expense.PaymentMethod.GetDisplayName() : null
        };
        return new Document(invoice, party, india);
    }

    /// <summary>The expense's lines as the documents print them, with one more for shipping, fees and discount so they add up to the value taxed.</summary>
    private static List<LineItem> Lines(Expense expense)
    {
        var lines = expense.LineItems.Count > 0
            ? expense.LineItems.Select(l => new LineItem
            {
                ProductId = l.ProductId,
                Description = l.Description,
                Quantity = l.Quantity,
                UnitPrice = l.UnitPrice,
                Discount = l.Discount,
                Unit = l.Unit
            }).ToList()
            : [new LineItem { Description = expense.Description, Quantity = expense.Quantity == 0 ? 1 : expense.Quantity, UnitPrice = expense.UnitPrice }];

        var rest = Taxable(expense) - lines.Sum(l => l.Subtotal);
        if (IsReverseCharge(expense) && rest != 0)
            lines.Add(new LineItem { Description = rest > 0 ? "Other charges" : "Discount", Quantity = 1, UnitPrice = rest });
        return lines;
    }
}
