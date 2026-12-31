using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Assets;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Inventory;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Rentals;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.ViewModels;

namespace ArgoBooks.Services;

public static partial class HistoryFields
{
    private static readonly HistoryFields<LineItem> TransactionLine = new HistoryFields<LineItem>()
        .Text("Item", l => l.Description)
        .Text("Product", l => Product(l.ProductId))
        .Number("Qty", l => l.Quantity)
        .Money("Price", l => l.UnitPrice)
        .Text("Location", l => Location(l.LocationId));

    private static readonly HistoryFields<LineItem> DocumentLine = new HistoryFields<LineItem>()
        .Text("Description", l => l.Description)
        .Text("Product", l => Product(l.ProductId))
        .Number("Qty", l => l.Quantity)
        .Money("Unit Price", l => l.UnitPrice)
        .Text("Tax code", l => TaxCode(l.TaxCodeId))
        .Text("HSN", l => l.HsnCode);

    public static readonly HistoryFields<Expense> Expense = new HistoryFields<Expense>(e => e.OriginalCurrency)
        .Text("ID", e => e.Id)
        .Date("Date", e => e.Date)
        .Text("Supplier", e => Supplier(e.SupplierId))
        .Text("Supplier's invoice no.", e => e.Gst?.SupplierInvoiceNumber)
        .Text("Payment Method", e => e.PaymentMethod.GetDisplayName())
        .Lines("Line Items", e => e.LineItems, LineName, TransactionLine)
        .Text("Tax code", e => TaxCode(e.TaxCodeId))
        .Money("Tax", e => e.TaxAmount)
        .YesNo("Prices include tax", e => e.PricesIncludeTax)
        .Money("Shipping", e => e.ShippingCost)
        .Money("Discount", e => e.Discount)
        .Money("Fee", e => e.Fee)
        .Text("Currency", e => e.OriginalCurrency)
        .Date("Due date", e => e.DueDate)
        .Date("Paid on", e => e.PaidDate)
        .Text("Documents", e => Documents(e.Id))
        .Text("Notes", e => e.Notes);

    public static readonly HistoryFields<Revenue> Revenue = new HistoryFields<Revenue>(r => r.OriginalCurrency)
        .Text("ID", r => r.Id)
        .Date("Date", r => r.Date)
        .Text("Customer", r => Customer(r.CustomerId))
        .Text("Payment Method", r => r.PaymentMethod.GetDisplayName())
        .Lines("Line Items", r => r.LineItems, LineName, TransactionLine)
        .Text("Tax code", r => TaxCode(r.TaxCodeId))
        .Money("Tax", r => r.TaxAmount)
        .YesNo("Prices include tax", r => r.PricesIncludeTax)
        .Money("Shipping", r => r.ShippingCost)
        .Money("Discount", r => r.Discount)
        .Money("Fee", r => r.Fee)
        .Text("Currency", r => r.OriginalCurrency)
        .Text("Status", r => Words(r.PaymentStatus))
        .Text("Documents", r => Documents(r.Id))
        .Text("Notes", r => r.Notes);

    public static readonly HistoryFields<Invoice> Invoice = new HistoryFields<Invoice>(i => i.OriginalCurrency)
        .Text("Invoice #", i => i.InvoiceNumber)
        .Text("Customer", i => Customer(i.CustomerId))
        .Date("Issue Date", i => i.IssueDate)
        .Date("Due Date", i => i.DueDate)
        .Lines("Line Items", i => i.LineItems, LineName, DocumentLine)
        .Field("Tax", (i, c) => DocumentTax(i.LineItems, i.TaxIsFixed, i.TaxRate, c))
        .YesNo("Prices include tax", i => i.PricesIncludeTax)
        .Money("Shipping", i => i.ShippingAmount)
        .Field("Discount", (i, c) => PercentOrMoney(i.DiscountAmount, i.DiscountIsPercent, c))
        .Field("Fee", (i, c) => Fee(i.CustomFeeLabel, i.CustomFeeAmount, i.CustomFeeIsPercent, c))
        .Text("Currency", i => i.OriginalCurrency)
        .Text("Template", i => Template(i.TemplateId))
        .YesNo("Pass processing fee to customer", i => i.PassProcessingFee ?? true)
        .YesNo("Show company address", i => i.ShowCompanyAddress ?? TemplateOf(i)?.ShowCompanyAddress ?? true)
        .YesNo("Show company phone", i => i.ShowCompanyPhone ?? TemplateOf(i)?.ShowCompanyPhone ?? true)
        .YesNo("Show prominent due date", i => i.ShowDueDateProminent ?? TemplateOf(i)?.ShowDueDateProminent ?? true)
        .YesNo("Make recurring", i => i.RecurringInvoiceId != null)
        .Text("Ship to a different address", i => i.India?.ShipTo?.ToString())
        .Text("Status", i => i.Status.ToDisplayText())
        .Text("Notes", i => i.Notes);

    public static readonly HistoryFields<Quote> Quote = new HistoryFields<Quote>(q => q.OriginalCurrency)
        .Text("Quote #", q => q.QuoteNumber)
        .Text("Customer", q => Customer(q.CustomerId))
        .Date("Issue Date", q => q.IssueDate)
        .Date("Valid Until", q => q.ValidUntil)
        .Lines("Line Items", q => q.LineItems, LineName, DocumentLine)
        .Field("Tax", (q, c) => DocumentTax(q.LineItems, q.TaxIsFixed, q.TaxRate, c))
        .YesNo("Prices include tax", q => q.PricesIncludeTax)
        .Money("Shipping", q => q.ShippingAmount)
        .Field("Discount", (q, c) => PercentOrMoney(q.DiscountAmount, q.DiscountIsPercent, c))
        .Field("Fee", (q, c) => Fee(q.CustomFeeLabel, q.CustomFeeAmount, q.CustomFeeIsPercent, c))
        .Text("Currency", q => q.OriginalCurrency)
        .Text("Template", q => Template(q.TemplateId))
        .Text("Status", q => Words(q.Status))
        .Text("Notes", q => q.Notes);

    public static readonly HistoryFields<PurchaseOrder> PurchaseOrder = new HistoryFields<PurchaseOrder>(o => o.OriginalCurrency)
        .Text("PO #", o => o.PoNumber)
        .Text("Supplier", o => Supplier(o.SupplierId))
        .Date("Order Date", o => o.OrderDate)
        .Date("Expected Delivery", o => o.ExpectedDeliveryDate)
        .Lines("Line Items", o => o.LineItems, l => Product(l.ProductId), new HistoryFields<PurchaseOrderLineItem>()
            .Number("Qty", l => l.Quantity)
            .Money("Unit Cost", l => l.UnitCost)
            .Number("Received", l => l.QuantityReceived))
        .Money("Shipping Cost", o => o.ShippingCost)
        .Text("Status", o => o.Status.GetDisplayName())
        .Text("Notes", o => o.Notes);

    public static readonly HistoryFields<FixedAsset> Asset = new HistoryFields<FixedAsset>(a => a.Currency)
        .Text("Asset name", a => a.Name)
        .Text("Type", a => a.CcaClass == null ? a.Type.ToDisplayName() : $"{a.Type.ToDisplayName()} (Class {a.CcaClass})")
        .Date("Purchase date", a => a.PurchaseDate)
        .Money("Cost", a => a.Cost)
        .Text("Method", a => a.Method == DepreciationMethod.DecliningBalance ? AssetOptions.DecliningBalance : AssetOptions.StraightLine)
        .Number("Useful life (years)", a => a.UsefulLifeYears)
        .Number("Rate per year (%)", a => a.RatePercent)
        .Money("Value at end", a => a.EndValue)
        .Money("Depreciation already claimed", a => a.PriorDepreciation)
        .Text("What happened to it?", a => a.DisposalKind is { } kind ? Words(kind) : null)
        .Date("Date", a => a.DisposedDate)
        .Money("Sale price", a => a.SalePrice)
        .Text("Notes", a => a.Notes);

    public static readonly HistoryFields<RentalRecord> Rental = new HistoryFields<RentalRecord>()
        .Text("Customer", r => Customer(r.CustomerId))
        .Date("Start Date", r => r.StartDate)
        .Date("Due Date", r => r.DueDate)
        .Lines("Rental Items", r => r.EffectiveLineItems(), l => RentalItem(l.RentalItemId), new HistoryFields<RentalLineItem>()
            .Number("Qty", l => l.Quantity)
            .Field("Rate", (l, c) => $"{Money(l.RateAmount, c)} {Words(l.RateType)}")
            .Money("Security Deposit", l => l.SecurityDeposit))
        .Text("Status", r => Words(r.Status))
        .YesNo("Paid", r => r.Paid)
        .Date("Return Date", r => r.ReturnDate)
        .Money("Extra Charges", r => r.ExtraCharges)
        .Text("Notes", r => r.Notes);

    public static readonly HistoryFields<InventoryItem> StockLevel = new HistoryFields<InventoryItem>()
        .Text("Location", i => Location(i.LocationId))
        .Text("SKU", i => i.Sku)
        .Number("In Stock", i => i.InStock)
        .Number("Reorder Point", i => i.ReorderPoint)
        .Number("Overstock Threshold", i => i.OverstockThreshold);

    public static readonly HistoryFields<Receipt> Receipt = new HistoryFields<Receipt>()
        .Text("Type", r => r.TransactionType)
        .Text("Transaction", r => r.TransactionId);

    public static readonly HistoryFields<CompanySettings> Company = new HistoryFields<CompanySettings>()
        .Text("Company Name", s => s.Company.Name)
        .Text("Business Type", s => s.Company.BusinessType)
        .Text("Financial year starts", s => FinancialYear.Stored(s.Company) is { } set ? $"{set.Month:00}-{set.Day:00}" : "Country's usual")
        .Text("Industry", s => s.Company.Industry)
        .Text("Phone Number", s => s.Company.Phone)
        .Text("Email", s => s.Company.Email)
        .Text("Country", s => s.Company.Country)
        .Text("Province / State", s => s.Company.ProvinceState)
        .Text("City", s => s.Company.City)
        .Text("Address", s => s.Company.Address)
        .Text("Opening bank balance", s => OpeningBalanceInput.Describe(s.OpeningBalance))
        .Lines("Sales tax registration", s => s.Company.SalesTaxRegistrations, RegistrationName, RegistrationFields())
        .Text("TAN", s => s.Company.India?.Tan)
        .YesNo("Business is a profession", s => s.Company.India?.IsProfession == true)
        .Field("Turnover last year", (s, c) => s.Company.India?.TurnoverLastYear is { } turnover ? Money(turnover, c) : null)
        .Text("UPI ID", s => s.Company.India?.UpiId)
        .YesNo("Sells goods with TCS", s => s.Company.India?.SellsTcsGoods == true)
        .Text("IČO", s => s.Company.Czech?.Ico)
        .Text("Register entry", s => s.Company.Czech?.RegisterEntry)
        .Text("Bank account", s => s.Company.Czech?.BankAccount);

    private static string LineName(LineItem line) =>
        string.IsNullOrWhiteSpace(line.Description) ? Product(line.ProductId) : line.Description;

    // An invoice that never set an option shows its template's, as the invoice form does.
    private static InvoiceTemplate? TemplateOf(Invoice invoice) =>
        string.IsNullOrEmpty(invoice.TemplateId) ? null : Data?.GetInvoiceTemplate(invoice.TemplateId);

    private static string Documents(string transactionId) =>
        string.Join(", ", Data?.Receipts.Where(r => r.TransactionId == transactionId).Select(r => r.FileName) ?? []);

    private static string PercentOrMoney(decimal amount, bool isPercent, string currency) =>
        isPercent ? Percent(amount) : Money(amount, currency);

    private static string Fee(string label, decimal amount, bool isPercent, string currency) =>
        string.IsNullOrWhiteSpace(label) ? PercentOrMoney(amount, isPercent, currency) : $"{label.Trim()} {PercentOrMoney(amount, isPercent, currency)}";

    // With tax codes on its lines, a document's tax rate is worked out from them, so only a rate typed on the paper is the user's.
    private static string DocumentTax(List<LineItem> lines, bool isFixed, decimal rate, string currency) =>
        InvoiceMath.HasTaxCodes(lines) ? string.Empty : PercentOrMoney(rate, !isFixed, currency);
}
