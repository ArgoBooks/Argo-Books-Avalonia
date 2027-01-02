using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Franchise;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.Franchise;

/// <summary>What happened to a report head office received, for the notice it is shown.</summary>
public enum ReceiveOutcome
{
    Added,
    Replaced,
    AlreadyHeld,
    Older
}

/// <summary>Head office's side of the system: starting its franchise books, taking in each location's report, and the invoice and payment each report becomes.</summary>
public static class HeadOfficeBooks
{
    /// <summary>The revenue category head office's fee invoices are booked to.</summary>
    public const string FeesCategoryName = "Franchise fees";

    /// <summary>Makes the company head office: a starter template on the first time, or its earlier franchise books back again.</summary>
    public static FranchiseBooks Start(CompanyData data, DateTime today)
    {
        if (data.Franchise is { } books)
        {
            books.Off = false;
            FillHeadOffice(books.Template, data);
            return books;
        }

        books = new FranchiseBooks { Template = StarterTemplate(data, today) };
        data.Franchise = books;
        return books;
    }

    /// <summary>Hides the franchise pages again, keeping every location, report and the template for when it is turned back on.</summary>
    public static void Stop(CompanyData data)
    {
        if (data.Franchise != null)
            data.Franchise.Off = true;
    }

    /// <summary>A template to build on: the usual accounts, a standard code, a no-tax code for gift cards and the franchise fees code for every province, the three usual fees and a short report.</summary>
    public static FranchiseTemplate StarterTemplate(CompanyData data, DateTime today)
    {
        var template = new FranchiseTemplate
        {
            Id = Guid.NewGuid().ToString("N"),
            SystemName = data.Settings.Company.Name,
            Version = 1,
            UpdatedAt = today,
            Accounts =
            [
                new FranchiseAccount { Number = "4000", Name = "Sales", Kind = FranchiseAccountKind.Sales, CountsTowardGrossSales = true, TaxCode = FranchiseTaxCodes.Sales, Icon = "🛒" },
                new FranchiseAccount { Number = "4100", Name = "Catering", Kind = FranchiseAccountKind.Sales, CountsTowardGrossSales = true, TaxCode = FranchiseTaxCodes.Sales, Icon = "🍱" },
                new FranchiseAccount { Number = "4800", Name = "Tips", Kind = FranchiseAccountKind.Sales, LeftOutBecause = "Tips belong to staff", Icon = "🤝" },
                new FranchiseAccount { Number = "4850", Name = "Gift cards sold", Kind = FranchiseAccountKind.Sales, LeftOutBecause = "Counted when the card is spent", TaxCode = FranchiseTaxCodes.GiftCards, Icon = "🎁" },
                new FranchiseAccount { Number = "5000", Name = "Cost of sales", Kind = FranchiseAccountKind.CostOfSales, TaxCode = FranchiseTaxCodes.Sales, Icon = "📦" },
                new FranchiseAccount { Number = "6000", Name = "Wages", Kind = FranchiseAccountKind.Expense, Icon = "👥" },
                new FranchiseAccount { Number = "6100", Name = "Rent", Kind = FranchiseAccountKind.Expense, TaxCode = FranchiseTaxCodes.Sales, Icon = "🏠" },
                new FranchiseAccount { Number = "6500", Name = "Royalties", Kind = FranchiseAccountKind.Expense, TaxCode = FranchiseTaxCodes.Fees, Icon = "👑" },
                new FranchiseAccount { Number = "6510", Name = "Brand fund", Kind = FranchiseAccountKind.Expense, TaxCode = FranchiseTaxCodes.Fees, Icon = "📣" },
                new FranchiseAccount { Number = "6520", Name = "Technology fee", Kind = FranchiseAccountKind.Expense, TaxCode = FranchiseTaxCodes.Fees, Icon = "💻" },
                new FranchiseAccount { Number = "6900", Name = "Other expenses", Kind = FranchiseAccountKind.Expense, TaxCode = FranchiseTaxCodes.Sales, Icon = "🧾" }
            ],
            TaxCodes =
            [
                new FranchiseTaxCode { Key = FranchiseTaxCodes.Sales, Name = "Standard rate", UsedFor = "Sales and most purchases", Rates = RatesFor(p => FranchiseTax.StandardRate(p, today)) },
                new FranchiseTaxCode { Key = FranchiseTaxCodes.GiftCards, Name = "Gift card sales", UsedFor = "Taxed when the card is spent", Rates = RatesFor(_ => 0m) },
                new FranchiseTaxCode { Key = FranchiseTaxCodes.Fees, Name = "Franchise fees", UsedFor = "GST or HST where the location is", Rates = RatesFor(p => FranchiseTax.FeeRate(p, today)) }
            ],
            ReportLayout =
            [
                new FranchiseReportLine { Title = "Sales", Accounts = ["4000", "4100"] },
                new FranchiseReportLine { Title = "Refunds", Accounts = [ReportLayoutFigures.Refunds] },
                new FranchiseReportLine { Title = "Net sales", TotalOf = ["Sales", "Refunds"], IsTotal = true },
                new FranchiseReportLine { Title = "Cost of sales", Accounts = ["5000"], ShowShare = true },
                new FranchiseReportLine { Title = "Labour", Accounts = ["6000"], ShowShare = true },
                new FranchiseReportLine { Title = "Occupancy", Accounts = ["6100"], ShowShare = true },
                new FranchiseReportLine { Title = "Franchise fees", Accounts = ["6500", "6510", "6520"], ShowShare = true },
                new FranchiseReportLine { Title = "Other expenses", Accounts = ["6900"], ShowShare = true },
                new FranchiseReportLine
                {
                    Title = "Location profit", TotalOf = ["Net sales", "-Cost of sales", "-Labour", "-Occupancy", "-Franchise fees", "-Other expenses"],
                    IsTotal = true, ShowShare = true
                }
            ],
            Fees =
            [
                new FranchiseFee { Key = FranchiseFeeKeys.Royalty, Name = "Royalty", Basis = FeeBasis.PercentOfGrossSales, Rate = 6m, AccountNumber = "6500", Purpose = "For the use of the brand and the system" },
                new FranchiseFee { Key = FranchiseFeeKeys.AdFund, Name = "Brand fund", Basis = FeeBasis.PercentOfGrossSales, Rate = 2m, AccountNumber = "6510", Purpose = "Advertising for every location; head office reports its spending each year" },
                new FranchiseFee { Key = FranchiseFeeKeys.Technology, Name = "Technology fee", Basis = FeeBasis.Monthly, Rate = 150m, AccountNumber = "6520", Purpose = "The till, online ordering and the app" }
            ]
        };
        FillHeadOffice(template, data);
        return template;
    }

    private static Dictionary<string, decimal> RatesFor(Func<string, decimal> rate) =>
        FranchiseTax.Provinces.ToDictionary(p => p, rate);

    /// <summary>Copies head office's name, address, phone, company number and GST/HST number from the company into the template, keeping a reports address already set.</summary>
    public static void FillHeadOffice(FranchiseTemplate template, CompanyData data)
    {
        var company = data.Settings.Company;
        var office = template.HeadOffice;
        office.LegalName = company.Name;
        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(company.Address))
            lines.Add(company.Address.Trim());
        var place = string.Join(" ", new[] { company.City, ProvinceCode(company.ProvinceState), company.PostalCode }.Where(s => !string.IsNullOrWhiteSpace(s)));
        if (place.Length > 0)
            lines.Add(place);
        office.Address = lines;
        office.Phone = string.IsNullOrWhiteSpace(company.Phone) ? office.Phone : company.Phone;
        if (string.IsNullOrWhiteSpace(office.ReportsEmail) && !string.IsNullOrWhiteSpace(company.Email))
            office.ReportsEmail = company.Email.Trim();
        office.CompanyId = Accountants.CompanyIdentity.Ensure(data.Settings);
        var registered = company.SalesTaxRegistrations.FirstOrDefault(r => r.Country == "CA" && !string.IsNullOrWhiteSpace(r.Number))?.Number;
        if (string.IsNullOrWhiteSpace(office.GstNumber) && registered != null)
            office.GstNumber = FranchiseTax.FormatGstNumber(registered);
    }

    private static string? ProvinceCode(string? province) =>
        province == null ? null : FranchiseTax.CodeOf(province) ?? province;

    /// <summary>Adds a location's report, or a corrected one over the earlier; a report already held, or older than the one held, changes nothing.</summary>
    public static ReceiveOutcome Receive(CompanyData data, FranchiseBooks books, MonthlyReport report, ReportDelivery delivery, DateTime now, string? transferId = null)
    {
        if (books.Locations.All(l => l.Number != report.Location))
            throw new FranchiseFileException("This report is from a location head office doesn't have.");
        if (report.TemplateId.Length > 0 && report.TemplateId != books.Template.Id)
            throw new FranchiseFileException("This report is from another franchise system.");

        var held = books.ReportFor(report.Location, report.Month);
        if (held != null && (held.TransferId != null && held.TransferId == transferId || held.Report.Correction == report.Correction && held.Report.Total == report.Total))
            return ReceiveOutcome.AlreadyHeld;
        if (held != null && report.Correction < held.Report.Correction)
            return ReceiveOutcome.Older;

        var received = new ReceivedReport { Report = report, ReceivedAt = now, Delivery = delivery, TransferId = transferId };
        if (held != null)
        {
            books.Reports.Remove(held);
            received.InvoiceId = held.InvoiceId;
            received.AdjustmentInvoiceIds = held.AdjustmentInvoiceIds;
            received.Payment = held.Payment;
            received.PaymentDate = held.PaymentDate;
            received.PaymentId = held.PaymentId;
        }
        books.Reports.Add(received);
        Invoice(data, books, received, now);
        return held == null ? ReceiveOutcome.Added : ReceiveOutcome.Replaced;
    }

    /// <summary>The fees head office works out itself for the report, at the rates in that location's agreement.</summary>
    public static MonthlyReport Recomputed(FranchiseBooks books, MonthlyReport report)
    {
        var location = books.Locations.First(l => l.Number == report.Location);
        var copy = new MonthlyReport
        {
            Location = report.Location, Province = location.Province, Month = report.Month, Sales = report.Sales, Refunds = report.Refunds
        };
        RoyaltyCalculator.Work(copy, books.Template, location.Agreement);
        return copy;
    }

    /// <summary>Issues the invoice for a received report to the franchisee at head office's own figures, or brings an unpaid one up to a corrected report; a paid month gets a second invoice for whatever the correction adds.</summary>
    public static Invoice? Invoice(CompanyData data, FranchiseBooks books, ReceivedReport received, DateTime now)
    {
        var location = books.Locations.First(l => l.Number == received.Report.Location);
        var figures = Recomputed(books, received.Report);
        var existing = received.InvoiceId == null ? null : data.GetInvoice(received.InvoiceId);
        var paid = existing == null ? 0m : InvoicePaid(data, existing);

        if (existing != null && paid == 0m)
        {
            RemoveInvoice(data, existing);
            existing = null;
        }

        var owed = figures.Total - paid;
        if (existing != null && owed <= 0m)
            return existing;

        var customer = CustomerFor(data, location);
        var issued = now.Date;
        var ids = new IdGenerator(data);
        var invoice = new Invoice
        {
            Id = ids.NextInvoiceId(issueDate: issued),
            InvoiceNumber = ids.NextInvoiceNumber(),
            Series = ids.LastInvoiceSeries,
            CustomerId = customer.Id,
            IssueDate = issued,
            DueDate = figures.PaymentDate < issued ? issued : figures.PaymentDate,
            SupplyPlace = new SupplyPlace { Country = "CA", Region = location.Province },
            OriginalCurrency = string.IsNullOrEmpty(data.Settings.Localization.Currency) ? "CAD" : data.Settings.Localization.Currency,
            TemplateId = InvoiceTemplateFactory.DefaultFor(data)?.Id ?? string.Empty,
            Notes = existing == null
                ? $"Fees for {received.Report.Month:MMMM yyyy}, from location {location.Number}'s monthly report."
                : $"Added fees for {received.Report.Month:MMMM yyyy}, from location {location.Number}'s corrected report.",
            Status = InvoiceStatus.Sent,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        var code = FeeCodeFor(location.Province, received.Report.Month);
        var category = FeesCategory(data);
        var lines = figures.Fees.Where(f => f.Amount != 0m).ToList();
        if (existing != null)
        {
            // A correction to a paid month bills only what it adds, as one line for each fee that went up.
            var billed = new[] { existing.Id }.Concat(received.AdjustmentInvoiceIds).Select(data.GetInvoice).OfType<Invoice>()
                .SelectMany(i => i.LineItems)
                .GroupBy(l => l.ProductId == null ? string.Empty : data.GetProduct(l.ProductId)?.Name ?? string.Empty)
                .ToDictionary(g => g.Key, g => g.Sum(l => l.UnitPrice * l.Quantity));
            lines = figures.Fees.Select(f => new FeeLine { Key = f.Key, Name = f.Name, Amount = f.Amount - billed.GetValueOrDefault(f.Name), SalesTaxApplies = f.SalesTaxApplies })
                .Where(f => f.Amount > 0m).ToList();
        }
        foreach (var fee in lines)
        {
            invoice.LineItems.Add(new LineItem
            {
                ProductId = FeeProduct(data, category, fee.Name).Id,
                Description = $"{fee.Name}, {received.Report.Month:MMMM yyyy}",
                Quantity = 1,
                UnitPrice = fee.Amount,
                TaxCodeId = fee.SalesTaxApplies ? code : "CA:none"
            });
        }
        if (invoice.LineItems.Count == 0)
            return existing;

        invoice.Subtotal = invoice.LineItems.Sum(l => l.Quantity * l.UnitPrice);
        InvoiceMath.RecomputeCodedTax(invoice, new TaxCodeCatalog(data), received.Report.Month);
        invoice.Balance = invoice.Total;
        invoice.History.Add(new InvoiceHistoryEntry { Action = "Created", Details = $"From location {location.Number}'s report", Timestamp = DateTime.UtcNow });
        UsdConversion.Apply(data, invoice, UsdConversion.CachedRate(invoice.OriginalCurrency, invoice.IssueDate));
        data.Invoices.Add(invoice);
        InvoiceSendService.BookRevenue(invoice, data);
        data.InvalidateLookupCaches();

        if (existing != null)
        {
            received.AdjustmentInvoiceIds.Add(invoice.Id);
        }
        else
        {
            received.InvoiceId = invoice.Id;
            received.Payment = ReportPayment.Invoiced;
            received.PaymentDate = null;
            received.PaymentId = null;
        }
        return invoice;
    }

    private static decimal InvoicePaid(CompanyData data, Invoice invoice) =>
        data.Payments.Where(p => p.InvoiceId == invoice.Id && !p.IsRefund).Sum(p => p.Amount);

    private static void RemoveInvoice(CompanyData data, Invoice invoice)
    {
        data.Revenues.RemoveAll(r => r.InvoiceId == invoice.Id);
        data.Payments.RemoveAll(p => p.InvoiceId == invoice.Id);
        data.Invoices.Remove(invoice);
    }

    /// <summary>The GST, HST or GST and QST code franchise fees are charged at where the location is.</summary>
    public static string FeeCodeFor(string province, DateTime date) =>
        FranchiseTax.BuiltInCodeFor(province, FranchiseTax.FeeRate(province, date), date) ?? "CA:gst";

    /// <summary>The franchisee as a customer in head office's books, added the first time.</summary>
    public static Customer CustomerFor(CompanyData data, FranchiseLocation location)
    {
        if (location.CustomerId != null && data.GetCustomer(location.CustomerId) is { } known)
            return known;
        var customer = data.Customers.FirstOrDefault(c => string.Equals(c.CompanyName ?? c.Name, location.LegalName, StringComparison.OrdinalIgnoreCase));
        if (customer == null)
        {
            customer = new Customer
            {
                Id = new IdGenerator(data).NextCustomerId(),
                Name = location.Owner.Length > 0 ? location.Owner : location.LegalName,
                CompanyName = location.LegalName,
                Email = location.Email,
                Phone = location.Phone ?? string.Empty,
                Address = new Address { Street = location.Address, City = location.City, State = location.Province, Country = "CA" },
                Notes = $"Franchise location {location.Title}"
            };
            data.Customers.Add(customer);
        }
        location.CustomerId = customer.Id;
        return customer;
    }

    private static Category FeesCategory(CompanyData data)
    {
        var category = data.Categories.FirstOrDefault(c => c.Type == CategoryType.Revenue && c.Name == FeesCategoryName);
        if (category != null)
            return category;
        category = new Category { Id = new IdGenerator(data).NextCategoryId(CategoryType.Revenue), Type = CategoryType.Revenue, Name = FeesCategoryName, Icon = "👑" };
        data.Categories.Add(category);
        return category;
    }

    private static Product FeeProduct(CompanyData data, Category category, string name)
    {
        var product = data.Products.FirstOrDefault(p => p.CategoryId == category.Id && p.Name == name);
        if (product != null)
            return product;
        product = new Product { Id = new IdGenerator(data).NextProductId(), Name = name, CategoryId = category.Id, Type = CategoryType.Revenue, ItemType = "Service" };
        data.Products.Add(product);
        return product;
    }

    /// <summary>Records the fee debit as the payment of the report's invoice.</summary>
    public static Payment RecordDebit(CompanyData data, ReceivedReport received, DateTime date)
    {
        var invoice = received.InvoiceId == null ? null : data.GetInvoice(received.InvoiceId);
        if (invoice == null)
            throw new InvalidOperationException("The report has no invoice to pay.");
        var payment = new Payment
        {
            Id = new IdGenerator(data).NextPaymentId(),
            InvoiceId = invoice.Id,
            RevenueId = data.Revenues.FirstOrDefault(r => r.InvoiceId == invoice.Id)?.Id ?? string.Empty,
            CustomerId = invoice.CustomerId,
            Date = date.Date,
            Amount = invoice.Balance,
            PaymentMethod = PaymentMethod.BankTransfer,
            ReferenceNumber = $"Pre-authorized debit {received.Report.Month:yyyy-MM}",
            Notes = "Fee debit",
            OriginalCurrency = invoice.OriginalCurrency,
            CreatedAt = DateTime.UtcNow
        };
        UsdConversion.Apply(data, payment, UsdConversion.CachedRate(payment.OriginalCurrency, payment.Date));
        data.Payments.Add(payment);
        Settle(data, invoice);
        received.Payment = ReportPayment.Paid;
        received.PaymentDate = date.Date;
        received.PaymentId = payment.Id;
        return payment;
    }

    /// <summary>Marks a debit the bank sent back: its payment comes off, the invoice is owed again and the month shows the debit as returned.</summary>
    public static void MarkReturned(CompanyData data, ReceivedReport received, DateTime date)
    {
        if (received.PaymentId != null)
            data.Payments.RemoveAll(p => p.Id == received.PaymentId);
        if (received.InvoiceId != null && data.GetInvoice(received.InvoiceId) is { } invoice)
        {
            Settle(data, invoice);
        }
        received.Payment = ReportPayment.Returned;
        received.PaymentDate = date.Date;
        received.PaymentId = null;
    }

    private static void Settle(CompanyData data, Invoice invoice)
    {
        data.InvalidateLookupCaches();
        InvoiceTotalsService.Recalculate(invoice, data.Payments);
        InvoiceTotalsService.SyncLinkedRevenueStatus(invoice, data.Revenues);
        invoice.UpdatedAt = DateTime.UtcNow;
    }
}
