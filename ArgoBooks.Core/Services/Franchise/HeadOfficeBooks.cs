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
            received.BilledFees = held.BilledFees;
            received.Payment = held.Payment;
            received.PaymentDate = held.PaymentDate;
            received.PaymentIds = held.PaymentIds;
        }
        books.Reports.Add(received);
        Invoice(data, books, received, now);
        return held == null ? ReceiveOutcome.Added : ReceiveOutcome.Replaced;
    }

    /// <summary>The fees head office works out itself for the report, at the rates of the template version it was built under and that location's agreement.</summary>
    public static MonthlyReport Recomputed(FranchiseBooks books, MonthlyReport report)
    {
        var location = books.Locations.First(l => l.Number == report.Location);
        var copy = new MonthlyReport
        {
            Location = report.Location, Province = location.Province, Month = report.Month, Sales = report.Sales, Refunds = report.Refunds,
            TemplateVersion = report.TemplateVersion, TemplateId = report.TemplateId
        };
        RoyaltyCalculator.Work(copy, books.TemplateFor(report.TemplateVersion), location.Agreement);
        return copy;
    }

    /// <summary>Saves an edited template: a new version once the current one is in locations' hands, kept for the reports built under it, and each location still on an older version keeps the rates it agreed to.</summary>
    public static void SaveTemplate(FranchiseBooks books, FranchiseTemplate draft, DateTime today)
    {
        var current = books.Template;
        draft.Version = books.Locations.Any(l => l.TemplateVersion == current.Version) ? current.Version + 1 : current.Version;
        if (draft.Version != current.Version && books.EarlierTemplates.All(t => t.Version != current.Version))
            books.EarlierTemplates.Add(current);
        foreach (var location in books.Locations.Where(l => l.TemplateVersion is { } held && held < draft.Version))
        {
            var theirs = books.TemplateFor(location.TemplateVersion!.Value);
            foreach (var fee in draft.Fees)
            {
                if (location.Agreement.Rates.ContainsKey(fee.Key) || theirs.Fees.FirstOrDefault(f => f.Key == fee.Key) is not { } old || old.Rate == fee.Rate)
                    continue;
                location.Agreement.Rates[fee.Key] = old.Rate;
            }
        }
        draft.UpdatedAt = today;
        books.Template = draft;
    }

    /// <summary>What the month's invoices still have owing; without invoices, the report's total unless the month is marked paid.</summary>
    public static decimal Owed(CompanyData data, ReceivedReport received)
    {
        var invoices = received.InvoiceIds.Select(data.GetInvoice).OfType<Invoice>().ToList();
        return invoices.Count > 0 ? invoices.Sum(i => i.Balance) : received.Payment == ReportPayment.Paid ? 0m : received.Report.Total;
    }

    /// <summary>What has been paid on the month's invoices; without invoices, the report's total once the month is marked paid.</summary>
    public static decimal Paid(CompanyData data, ReceivedReport received)
    {
        var invoices = received.InvoiceIds.Select(data.GetInvoice).OfType<Invoice>().ToList();
        return invoices.Count > 0 ? invoices.Sum(i => InvoicePaid(data, i)) : received.Payment == ReportPayment.Paid ? received.Report.Total : 0m;
    }

    /// <summary>Issues the invoice for a received report to the franchisee at head office's own figures, or brings unpaid ones up to a corrected report; a month with anything paid gets another invoice for whatever the correction adds.</summary>
    public static Invoice? Invoice(CompanyData data, FranchiseBooks books, ReceivedReport received, DateTime now)
    {
        var location = books.Locations.First(l => l.Number == received.Report.Location);
        var figures = Recomputed(books, received.Report);
        var existing = received.InvoiceIds.Select(data.GetInvoice).OfType<Invoice>().ToList();

        // Nothing is paid, so the month's invoices are issued again as one at the corrected figures rather than added to.
        if (existing.Count > 0 && existing.All(i => InvoicePaid(data, i) == 0m))
        {
            foreach (var invoice in existing)
                RemoveInvoice(data, invoice);
            existing.Clear();
            received.InvoiceId = null;
            received.AdjustmentInvoiceIds = [];
            received.BilledFees = [];
            received.PaymentIds = [];
        }

        var adding = existing.Count > 0;
        var lines = adding
            ? figures.Fees.Select(f => new FeeLine { Key = f.Key, Name = f.Name, Amount = f.Amount - received.BilledFees.GetValueOrDefault(f.Key), SalesTaxApplies = f.SalesTaxApplies })
                .Where(f => f.Amount > 0m).ToList()
            : figures.Fees.Where(f => f.Amount != 0m).ToList();
        if (lines.Count == 0)
            return existing.FirstOrDefault();

        var customer = CustomerFor(data, location);
        var issued = now.Date;
        var ids = new IdGenerator(data);
        var created = new Invoice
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
            Notes = adding
                ? $"Added fees for {received.Report.Month:MMMM yyyy}, from location {location.Number}'s corrected report."
                : $"Fees for {received.Report.Month:MMMM yyyy}, from location {location.Number}'s monthly report.",
            Status = InvoiceStatus.Sent,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        var code = FeeCodeFor(location.Province, received.Report.Month);
        var category = FeesCategory(data);
        foreach (var fee in lines)
        {
            created.LineItems.Add(new LineItem
            {
                ProductId = FeeProduct(data, category, fee.Name).Id,
                Description = $"{fee.Name}, {received.Report.Month:MMMM yyyy}",
                Quantity = 1,
                UnitPrice = fee.Amount,
                TaxCodeId = fee.SalesTaxApplies ? code : "CA:none"
            });
            received.BilledFees[fee.Key] = received.BilledFees.GetValueOrDefault(fee.Key) + fee.Amount;
        }

        created.Subtotal = created.LineItems.Sum(l => l.Quantity * l.UnitPrice);
        InvoiceMath.RecomputeCodedTax(created, new TaxCodeCatalog(data));
        created.Balance = created.Total;
        created.History.Add(new InvoiceHistoryEntry { Action = "Created", Details = $"From location {location.Number}'s report", Timestamp = DateTime.UtcNow });
        UsdConversion.Apply(data, created, UsdConversion.CachedRate(created.OriginalCurrency, created.IssueDate));
        data.Invoices.Add(created);
        InvoiceSendService.BookRevenue(created, data);
        data.InvalidateLookupCaches();

        if (adding)
        {
            received.AdjustmentInvoiceIds.Add(created.Id);
            // A month whose debit came back owes again, and the added fees are owed with it.
            if (received.Payment == ReportPayment.Paid)
                received.Payment = ReportPayment.Invoiced;
        }
        else
        {
            received.InvoiceId = created.Id;
            received.Payment = ReportPayment.Invoiced;
            received.PaymentDate = null;
        }
        return created;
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

    /// <summary>Records the fee debit as the payment of whatever the month's invoices still owe.</summary>
    public static List<Payment> RecordDebit(CompanyData data, ReceivedReport received, DateTime date)
    {
        var owing = received.InvoiceIds.Select(data.GetInvoice).OfType<Invoice>().Where(i => i.Balance > 0m).ToList();
        if (owing.Count == 0)
            throw new InvalidOperationException("The report has no invoice to pay.");
        var payments = new List<Payment>();
        foreach (var invoice in owing)
        {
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
            data.InvalidateLookupCaches();
            Settle(data, invoice);
            payments.Add(payment);
            received.PaymentIds.Add(payment.Id);
        }
        received.Payment = ReportPayment.Paid;
        received.PaymentDate = date.Date;
        return payments;
    }

    /// <summary>Marks a debit the bank sent back: its payments come off, the month's invoices are owed again and the month shows the debit as returned.</summary>
    public static void MarkReturned(CompanyData data, ReceivedReport received, DateTime date)
    {
        var returned = received.PaymentIds.ToHashSet();
        data.Payments.RemoveAll(p => returned.Contains(p.Id));
        foreach (var invoice in received.InvoiceIds.Select(data.GetInvoice).OfType<Invoice>())
            Settle(data, invoice);
        received.Payment = ReportPayment.Returned;
        received.PaymentDate = date.Date;
        received.PaymentIds = [];
    }

    private static void Settle(CompanyData data, Invoice invoice)
    {
        data.InvalidateLookupCaches();
        InvoiceTotalsService.Recalculate(invoice, data.Payments);
        InvoiceTotalsService.SyncLinkedRevenueStatus(invoice, data.Revenues);
        invoice.UpdatedAt = DateTime.UtcNow;
    }
}
