using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Inventory;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.MadeWithScreens;

/// <summary>Wren &amp; Finch Print Studio in Peterborough, Ontario, on the free plan: its customers, a supplier and the documents the screens print.</summary>
internal static class SampleStudio
{
    public const string CompanyName = "Wren & Finch Print Studio";
    public const string CompanyEmail = "hello@wrenfinchprint.ca";

    public const string CafeId = "CUS-WF-001";
    public const string WalkInId = "CUS-WF-002";
    public const string SupplierId = "SUP-WF-001";

    public const string InvoiceId = "INV-2026-00142";
    public const string FullPageInvoiceId = "INV-2026-00141";
    public const string ReceiptId = "INV-2026-00139";
    public const string QuoteId = "QUO-2026-00031";
    public const string OrderId = "PO-2026-00018";

    private static readonly DateTime InvoiceDate = new(2026, 12, 30);
    private static readonly DateTime ReceiptDate = new(2026, 12, 31);
    private static readonly DateTime OrderDate = new(2026, 12, 28);

    public static Invoice Invoice(CompanyData data) => data.GetInvoice(InvoiceId)!;

    public static Invoice FullPageInvoice(CompanyData data) => data.GetInvoice(FullPageInvoiceId)!;

    public static Invoice Receipt(CompanyData data) => data.GetInvoice(ReceiptId)!;

    public static Quote Quote(CompanyData data) => data.Quotes.Single(q => q.Id == QuoteId);

    public static PurchaseOrder Order(CompanyData data) => data.PurchaseOrders.Single(o => o.Id == OrderId);

    public static InvoiceTemplate Template(CompanyData data, InvoiceTemplateType type) => data.InvoiceTemplates.First(t => t.BaseTemplate == type);

    /// <summary>Turns the opened sample company into the studio and adds what the documents show.</summary>
    public static void Apply(CompanyData data)
    {
        var company = data.Settings.Company;
        company.Name = CompanyName;
        company.Country = "Canada";
        company.ProvinceState = "ON";
        company.City = "Peterborough";
        company.Address = "48 Lantern Lane";
        company.PostalCode = "K9J 0B4";
        company.Email = CompanyEmail;
        company.Phone = "(705) 555-0148";

        // The studio sells only in Ontario, so it keeps the Canada Revenue Agency's GST/HST account and drops the sample's British Columbia PST.
        company.SalesTaxRegistrations.RemoveAll(r => r.AgencyId.Equals("ca-bc", StringComparison.OrdinalIgnoreCase));
        foreach (var registration in company.SalesTaxRegistrations)
            registration.Number = "81234 5678 RT0001";

        data.Settings.Localization.Currency = "CAD";
        data.Settings.Localization.DateFormat = "MMM D, YYYY";

        InvoiceTemplateFactory.EnsureDefaults(data);
        foreach (var template in data.InvoiceTemplates)
        {
            template.ShowLogo = false;
            template.PaymentInstructions = "Pay by Interac e-Transfer to hello@wrenfinchprint.ca.";
        }
        // A sales receipt is already paid, so it carries no instructions for paying.
        Template(data, InvoiceTemplateType.Ribbon).PaymentInstructions = string.Empty;

        AddPeople(data);
        AddInvoice(data);
        AddReceipt(data);
        AddQuote(data);
        AddOrder(data);
    }

    private static void AddPeople(CompanyData data)
    {
        data.Customers.Add(new Customer
        {
            Id = CafeId,
            Name = "Priya Raman",
            CompanyName = "Northbound Coffee Roasters",
            Email = "accounts@northboundcoffee.ca",
            Phone = "(705) 555-0192",
            Address = new Address { Street = "117 Cedar Row", City = "Peterborough", State = "ON", ZipCode = "K9H 2L1", Country = "Canada" }
        });
        data.Customers.Add(new Customer
        {
            Id = WalkInId,
            Name = "Marcus Lee",
            Email = "marcus.lee@example.ca",
            Address = new Address()
        });
        data.Suppliers.Add(new Supplier
        {
            Id = SupplierId,
            Name = "Great Lakes Paper Supply",
            ContactPerson = "Dana Kowalski",
            Email = "orders@greatlakespaper.ca",
            Phone = "(905) 555-0163",
            Address = new Address { Street = "2250 Foundry Road", City = "Oshawa", State = "ON", ZipCode = "L1H 7K4", Country = "Canada" },
            PaymentTerms = "Net 30"
        });
    }

    private static LineItem Line(string description, decimal quantity, decimal unitPrice, string? productId = null) =>
        new() { Description = description, Quantity = quantity, UnitPrice = unitPrice, ProductId = productId };

    /// <summary>An invoice built the way the invoice window builds one, so its HST comes from the studio's own tax codes.</summary>
    private static Invoice Build(CompanyData data, string customerId, DateTime issued, DateTime due, InvoiceTemplateType template, params LineItem[] lines)
    {
        var invoice = InvoiceSendService.BuildNew(data, SalesTaxRulesService.Shared, new NewInvoiceRequest(customerId, issued, due, lines, Notes: null));
        invoice.TemplateId = Template(data, template).Id;
        invoice.Balance = invoice.Total;
        return invoice;
    }

    private static void AddInvoice(CompanyData data)
    {
        AddSent(data, InvoiceId, InvoiceDate,
            Line("Menu boards", 3, 85.00m),
            Line("Bag labels", 4, 42.50m),
            Line("Design hours", 2.5m, 60.00m));
        // One line longer, so its content reaches the foot of the page and leaves the line no room under it.
        AddSent(data, FullPageInvoiceId, InvoiceDate.AddDays(-1),
            Line("Menu boards", 3, 85.00m),
            Line("Bag labels", 4, 42.50m),
            Line("Loyalty cards", 2, 38.00m),
            Line("Window decals", 5, 12.00m),
            Line("Design hours", 2.5m, 60.00m));
    }

    private static void AddSent(CompanyData data, string id, DateTime issued, params LineItem[] lines)
    {
        var invoice = Build(data, CafeId, issued, issued.AddDays(30), InvoiceTemplateType.Professional, lines);
        invoice.Id = id;
        invoice.InvoiceNumber = "#" + id;
        invoice.Status = InvoiceStatus.Sent;
        invoice.PassProcessingFee = false;
        data.Invoices.Add(invoice);
    }

    /// <summary>A walk-in sale paid by card at the counter, printed on the studio's sales receipt template.</summary>
    private static void AddReceipt(CompanyData data)
    {
        var receipt = Build(data, WalkInId, ReceiptDate, ReceiptDate, InvoiceTemplateType.Ribbon,
            Line("Wedding invitations, 50", 2, 65.00m),
            Line("RSVP cards, 50", 2, 28.00m),
            Line("Kraft envelopes, 50", 2, 12.00m));
        receipt.Id = ReceiptId;
        receipt.InvoiceNumber = "#" + ReceiptId;
        receipt.Status = InvoiceStatus.Paid;
        receipt.AmountPaid = receipt.Total;
        receipt.Balance = 0m;
        receipt.PassProcessingFee = false;
        receipt.ShowDueDateProminent = false;
        data.Invoices.Add(receipt);
        data.Payments.Add(new Payment
        {
            Id = "PAY-WF-001",
            InvoiceId = ReceiptId,
            CustomerId = WalkInId,
            Date = ReceiptDate,
            Amount = receipt.Total,
            PaymentMethod = PaymentMethod.CreditCard,
            OriginalCurrency = "CAD"
        });
    }

    private static void AddQuote(CompanyData data)
    {
        var priced = Build(data, CafeId, InvoiceDate, InvoiceDate.AddDays(30), InvoiceTemplateType.Professional,
            Line("Window vinyl", 2, 180.00m),
            Line("Installation", 1, 120.00m),
            Line("Design hours", 3, 60.00m));
        data.Quotes.Add(new Quote
        {
            Id = QuoteId,
            QuoteNumber = "#" + QuoteId,
            CustomerId = CafeId,
            IssueDate = InvoiceDate,
            ValidUntil = InvoiceDate.AddDays(30),
            LineItems = priced.LineItems,
            Subtotal = priced.Subtotal,
            TaxRate = priced.TaxRate,
            TaxAmount = priced.TaxAmount,
            TaxParts = priced.TaxParts,
            PricesIncludeTax = priced.PricesIncludeTax,
            SupplyPlace = priced.SupplyPlace,
            Total = priced.Total,
            TemplateId = priced.TemplateId,
            Notes = "Installation fits your closed Monday mornings; allow two hours.",
            OriginalCurrency = "CAD"
        });
    }

    private static void AddOrder(CompanyData data)
    {
        var cardstock = new Product { Id = "PRD-WF-001", Name = "Cardstock, 14 pt matte, 250 sheets", Sku = "CS14-1218", ItemType = "Product", Type = CategoryType.Expense, CostPrice = 46.00m, SupplierId = SupplierId };
        var labels = new Product { Id = "PRD-WF-002", Name = "Label stock, white gloss", Sku = "LB-3GW", ItemType = "Product", Type = CategoryType.Expense, CostPrice = 58.50m, SupplierId = SupplierId };
        var foam = new Product { Id = "PRD-WF-003", Name = "Foam core board, box of 10", Sku = "FC-2436", ItemType = "Product", Type = CategoryType.Expense, CostPrice = 39.00m, SupplierId = SupplierId };
        data.Products.AddRange([cardstock, labels, foam]);

        List<PurchaseOrderLineItem> lines =
        [
            new() { ProductId = cardstock.Id, Quantity = 4, UnitCost = cardstock.CostPrice },
            new() { ProductId = labels.Id, Quantity = 3, UnitCost = labels.CostPrice },
            new() { ProductId = foam.Id, Quantity = 2, UnitCost = foam.CostPrice }
        ];
        var subtotal = lines.Sum(l => l.Total);
        data.PurchaseOrders.Add(new PurchaseOrder
        {
            Id = OrderId,
            PoNumber = OrderId,
            SupplierId = SupplierId,
            OrderDate = OrderDate,
            ExpectedDeliveryDate = OrderDate.AddDays(9),
            LineItems = lines,
            Subtotal = subtotal,
            ShippingCost = 25.00m,
            Total = subtotal + 25.00m,
            Status = PurchaseOrderStatus.Approved,
            Notes = "Please deliver to the back door on Lantern Lane.",
            OriginalCurrency = "CAD"
        });
    }
}
