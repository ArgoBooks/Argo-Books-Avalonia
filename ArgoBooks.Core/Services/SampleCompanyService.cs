using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Services.Mileage;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Rentals;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;
using SkiaSharp;

namespace ArgoBooks.Core.Services;

/// <summary>
/// Service for creating and managing sample company data.
/// The sample is built from an Excel file when the app is built, and copied to a temporary file to open.
/// </summary>
public class SampleCompanyService
{
    private readonly FileService _fileService;
    private readonly SpreadsheetImportService _importService;

    private const string SampleCompanyName = "Sample Company";

    private const string LogoFileName = "logo.png";

    /// <summary>
    /// How many biweekly pay runs the sample company gets.
    ///
    /// Kept low on purpose. Every run posts its wages to the books as real expenses, and they all
    /// land in the newest month, which is the month the dashboard opens on. Two is enough to show
    /// a history, a year-to-date figure that accumulates, and a remittance due.
    ///
    /// The Employees sheet is sized to match: three part-time staff, because the sample sells
    /// about $166,000 a year and no larger payroll fits inside that.
    /// </summary>
    private const int SamplePayPeriods = 2;

    private const string BcPstAgency = "ca-bc";

    /// <summary>
    /// Creates a new SampleCompanyService instance.
    /// </summary>
    public SampleCompanyService(FileService fileService, SpreadsheetImportService importService)
    {
        _fileService = fileService ?? throw new ArgumentNullException(nameof(fileService));
        _importService = importService ?? throw new ArgumentNullException(nameof(importService));
    }

    /// <summary>Builds the sample company file from the sample workbook, run by the app's build through tools/ArgoBooks.SampleCompany so opening the sample only copies a finished file.</summary>
    /// <returns>What stopped the workbook importing cleanly. Empty when the file was written.</returns>
    public async Task<List<string>> BuildAsync(
        string workbookPath,
        string outputPath,
        CancellationToken cancellationToken = default)
    {
        var rules = _importService.SalesTaxRules
                    ?? throw new InvalidOperationException("The sample is built from the importer's sales tax rules, so the importer needs them set.");
        var data = CreateSampleCompanyData(rules);

        var validation = await _importService.ValidateImportAsync(workbookPath, data, cancellationToken);
        var problems = validation.Errors
            .Concat(validation.Issues
                .Where(i => !i.IsAutoFixable)
                .Select(i => $"{i.SheetName} row {i.RowNumber}, {i.ColumnName}: {i.Description}"))
            .ToList();
        if (problems.Count > 0)
            return problems;

        var tempRoot = SecureTempDirectory.Create();
        try
        {
            await _importService.ImportFromExcelAsync(
                workbookPath,
                data,
                new ImportOptions { AutoCreateMissingReferences = true },
                cancellationToken);

            CompleteImportedData(data, rules);

            var logo = DrawLogo();
            await File.WriteAllBytesAsync(Path.Combine(tempRoot, LogoFileName), logo, cancellationToken);
            AddLogo(data, logo);

            var companyDir = Path.Combine(tempRoot, SampleCompanyName);
            Directory.CreateDirectory(companyDir);
            await _fileService.SaveCompanyDataAsync(companyDir, data, cancellationToken);
            Directory.CreateDirectory(Path.Combine(companyDir, "receipts"));

            var outputDir = Path.GetDirectoryName(Path.GetFullPath(outputPath));
            if (!string.IsNullOrEmpty(outputDir))
                Directory.CreateDirectory(outputDir);

            await _fileService.SaveCompanyAsync(outputPath, tempRoot, password: null, cancellationToken);
            return [];
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); }
            catch { /* Best effort */ }
        }
    }

    /// <summary>
    /// Copies the sample company file the build made to where the app opens it from.
    /// </summary>
    public static async Task<string> InstallAsync(Stream builtFile, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(builtFile);

        var path = GetSampleCompanyPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        // Written beside the target first, so a copy cut short is never opened as the sample.
        var partial = AtomicFile.TempPathFor(path);
        try
        {
            await using (var target = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                await builtFile.CopyToAsync(target, cancellationToken);
            }
            await AtomicFile.ReplaceAsync(partial, path, overwrite: true, cancellationToken);
        }
        catch
        {
            AtomicFile.TryDeleteTemp(partial);
            throw;
        }
        return path;
    }

    /// <summary>Turns the imported workbook into the finished sample company, before it is saved.</summary>
    internal static void CompleteImportedData(CompanyData data, SalesTaxRulesService? rules = null)
    {
        rules ??= SalesTaxRulesService.Shared;

        // The spreadsheet importer auto-creates Revenue records for paid invoices, but the XLSX Revenue sheet already contains all the financial data we need.
        RemoveAutoCreatedInvoiceRevenues(data);
        ConvertStockCostsToUsd(data);

        // Patch rental records with financial data from rental items
        // (the XLSX may not include rate/deposit columns)
        PatchRentalRecordFinancials(data);

        // Link invoices to existing revenue records by customer + closest date.
        LinkInvoicesToRevenues(data);
        MatchInvoicesToTheirSales(data);
        ItemizeUnbilledInvoices(data);
        ChargeUnbilledInvoicesLikeTheSales(data, rules);
        RecordReturnRefunds(data);

        // Dated from the data's own max date rather than today, so TimeShiftSampleData moves these along with everything else.
        var maxDate = FindMaxDate(data);
        if (maxDate == DateTime.MinValue)
            maxDate = DateTime.Today;
        AddSampleActiveRentals(data, maxDate);

        // Before payroll, so the pay runs pay these trips.
        AddSampleEmployeeCar(data, maxDate);

        // After the rentals, and off the same reference date, so the pay dates land inside
        // the window the rest of the sample already occupies.
        AddSamplePayroll(data, maxDate);

        // One quote per state, so the Quotes page shows what the feature does instead of an
        // empty table to someone who opened the sample to look around.
        AddSampleQuotes(data, maxDate, rules);

        AddSampleRecurringExpenses(data, maxDate);
        AddSampleOwnerMoney(data, maxDate);
        AddSampleLoans(data, maxDate);
        AddSampleContractors(data, maxDate);
        AddSampleMeal(data, maxDate, rules);
        AddSampleTrips(data, maxDate);
        FitSampleOdometers(data);
        SampleReceipts.Attach(data);

        // Codes what the steps above made without a code, such as wages and loan interest, the way every saved file is given its codes.
        TaxCodeHeal.HealIfNeeded(data, rules);
    }

    /// <summary>Bills an invoice that no sale bills, which the workbook leaves without items, for what its customer was billed last, so it shows what it charges for.</summary>
    internal static void ItemizeUnbilledInvoices(CompanyData data)
    {
        foreach (var invoice in data.Invoices.Where(i => i.LineItems.Count == 0 && i.Subtotal > 0 && data.Revenues.All(r => r.InvoiceId != i.Id)))
        {
            var last = data.Invoices
                .Where(i => i.CustomerId == invoice.CustomerId && i.LineItems.Count > 0)
                .OrderByDescending(i => i.IssueDate)
                .Select(i => i.LineItems[0])
                .FirstOrDefault();
            invoice.LineItems = [new LineItem { ProductId = last?.ProductId, Description = last?.Description ?? "Services", Quantity = 1, UnitPrice = invoice.Subtotal }];
        }
    }

    /// <summary>Gives an invoice no sale bills the code its customer's place takes, keeping its tax, as every sale in the workbook is coded.</summary>
    internal static void ChargeUnbilledInvoicesLikeTheSales(CompanyData data, SalesTaxRulesService rules)
    {
        if (!rules.IsChecked(data.Settings.Company.Country))
            return;

        var tax = new ImportTaxContext(data, rules);
        foreach (var invoice in data.Invoices.Where(i => data.Revenues.All(r => r.InvoiceId != i.Id)))
        {
            invoice.LineItems.ForEach(l => l.TaxCodeId = null);
            ImportedTax.ApplyToInvoice(tax, invoice);
        }
    }

    /// <summary>Adds a client lunch under a meals category, which claims back only half its tax.</summary>
    internal static void AddSampleMeal(CompanyData data, DateTime referenceDate, SalesTaxRulesService? rules = null)
    {
        if (data.Categories.Any(c => c.Type == CategoryType.Expense && c.Name == "Meals and Entertainment")) return;

        rules ??= SalesTaxRulesService.Shared;
        var ids = new IdGenerator(data);
        var category = new Category
        {
            Id = ids.NextCategoryId(CategoryType.Expense),
            Type = CategoryType.Expense,
            Name = "Meals and Entertainment",
            Icon = "🍽️",
            PurchaseKind = "meals"
        };
        data.Categories.Add(category);

        var restaurant = new Supplier
        {
            Id = ids.NextSupplierId(),
            Name = "Harbourfront Bistro",
            Phone = "+1 4165550187",
            Address = new Address { Street = "235 Queens Quay W", City = "Toronto", State = "ON", ZipCode = "M5J 2G8", Country = "Canada" },
            Notes = "Client lunches"
        };
        data.Suppliers.Add(restaurant);

        var date = referenceDate.Date.AddDays(-40);
        var product = new Product
        {
            Id = ids.NextProductId(),
            Name = "Client Lunch",
            ItemType = "Service",
            Type = CategoryType.Expense,
            CategoryId = category.Id,
            SupplierId = restaurant.Id,
            CreatedAt = date,
            UpdatedAt = date
        };
        data.Products.Add(product);

        const decimal price = 180m;
        // The category's kind picks the meals code, as it does for a purchase entered by hand, and with no rules to pick one the lunch carries no tax.
        ImportTaxContext? context = rules.IsChecked(data.Settings.Company.Country) ? new ImportTaxContext(data, rules) : null;
        var code = context?.Catalog.Resolve(context.Chooser.ForPurchase(new PurchaseContext(date, restaurant.Id, product.Id, category.Id, IsService: true)).CodeId, date);
        var rate = code?.Percent ?? 0m;
        var tax = Math.Round(price * rate / 100m, 2, MidpointRounding.AwayFromZero);
        var currency = data.Settings.Localization.Currency;
        var expense = new Expense
        {
            Id = ids.NextExpenseId(date),
            Date = date,
            SupplierId = restaurant.Id,
            Description = "Lunch with Pinnacle Consulting Group",
            Quantity = 1,
            UnitPrice = price,
            Amount = price,
            TaxRate = rate,
            TaxAmount = tax,
            Total = price + tax,
            PaymentMethod = PaymentMethod.CreditCard,
            OriginalCurrency = currency,
            CreatedAt = date,
            UpdatedAt = date,
            LineItems = [new LineItem { ProductId = product.Id, Description = product.Name, Quantity = 1, UnitPrice = price, TaxRate = rate / 100m }]
        };
        data.Expenses.Add(expense);
        UsdConversion.Apply(data, expense, UsdConversion.CachedRate(currency, date));

        if (context != null && code != null)
            ImportedTax.Apply(context, expense, code.Id);
    }

    /// <summary>
    /// Creates the sample company data with default settings.
    /// </summary>
    internal static CompanyData CreateSampleCompanyData(SalesTaxRulesService? rules = null)
    {
        rules ??= SalesTaxRulesService.Shared;
        var companyData = new CompanyData();

        // Set company information
        companyData.Settings.Company = new CompanyInfo
        {
            Name = SampleCompanyName,
            // The sample is run by one owner who draws money from it, which also lets it show the T2125 summary and the Set aside for taxes card.
            BusinessType = CompanyInfo.SoleProprietorship,
            Industry = "Technology",
            Email = "example@samplecompany.com",
            Phone = "+1 5551000000",
            Country = "Canada",
            ProvinceState = "ON"
        };

        // Without the country's rules the registrations would be a stand-in agency, so they are left for the update on open to add.
        if (rules.IsChecked(companyData.Settings.Company.Country))
        {
            foreach (var registration in RegistrationSuggestions.For(companyData.Settings.Company.Country, companyData.Settings.Company.ProvinceState, rules))
            {
                // Quarterly from January, so the sample shows several filed returns in its year.
                registration.Frequency = SalesTaxFrequency.Quarterly;
                registration.YearStartMonth = 1;
                companyData.Settings.Company.SalesTaxRegistrations.Add(registration);
            }

            // The sample sells goods to a customer in British Columbia, so it also collects BC's PST.
            if (rules.For(companyData.Settings.Company.Country) is { } file && file.Agency(BcPstAgency) is { } bc)
            {
                companyData.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Country = file.Country,
                    AgencyId = bc.Id,
                    Frequency = SalesTaxFrequency.Quarterly,
                    YearStartMonth = 1,
                    FilingMethodId = bc.FilingMethods.FirstOrDefault() ?? "regular",
                    IsHome = true
                });
            }
        }

        companyData.Settings.AppVersion = AppInfo.VersionNumber;

        // Set localization defaults
        companyData.Settings.Localization = new LocalizationSettings
        {
            Language = "English",
            Currency = "CAD",
            DateFormat = DateFormats.Default
        };

        return companyData;
    }

    /// <summary>
    /// Gets the path where the sample company file is stored.
    /// </summary>
    public static string GetSampleCompanyPath()
    {
        return Path.Combine(AppPaths.Temp, $"{SampleCompanyName}{FileFormatConstants.CompanyFileExtension}");
    }

    /// <summary>
    /// Cleans up any leftover sample company files.
    /// </summary>
    public static void CleanupSampleCompanyFiles()
    {
        var sampleFilePath = GetSampleCompanyPath();

        if (File.Exists(sampleFilePath))
        {
            try { File.Delete(sampleFilePath); }
            catch { /* Best effort */ }
        }
    }

    /// <summary>
    /// Patches rental records that are missing financial data (RateAmount, SecurityDeposit)
    /// by looking up the associated rental item's rates.
    /// </summary>
    private static void PatchRentalRecordFinancials(CompanyData data)
    {
        foreach (var record in data.Rentals)
        {
            // Patch line items with missing rates/deposits
            foreach (var li in record.LineItems)
            {
                if (li.RateAmount == 0 || li.SecurityDeposit == 0)
                {
                    var liItem = data.RentalInventory.FirstOrDefault(i => i.Id == li.RentalItemId);
                    if (liItem == null) continue;

                    if (li.RateAmount == 0)
                    {
                        li.RateAmount = li.RateType switch
                        {
                            RateType.Weekly => liItem.WeeklyRate,
                            RateType.Monthly => liItem.MonthlyRate,
                            _ => liItem.DailyRate
                        };
                    }
                    if (li.SecurityDeposit == 0)
                        li.SecurityDeposit = liItem.SecurityDeposit;
                }
            }

            // Patch top-level fields
            if (record.RateAmount == 0 || record.SecurityDeposit == 0)
            {
                var item = data.RentalInventory.FirstOrDefault(i => i.Id == record.RentalItemId);
                if (item != null)
                {
                    if (record.RateAmount == 0)
                    {
                        record.RateAmount = record.RateType switch
                        {
                            RateType.Weekly => item.WeeklyRate,
                            RateType.Monthly => item.MonthlyRate,
                            _ => item.DailyRate
                        };
                    }

                    if (record.SecurityDeposit == 0)
                    {
                        record.SecurityDeposit = item.SecurityDeposit;
                    }
                }
            }

            // Mark returned rentals as paid and set deposit refunded
            if (record.Status == RentalStatus.Returned)
            {
                record.Paid = true;
                record.DepositRefunded ??= record.SecurityDeposit;
            }
        }
    }

    /// <summary>
    /// Removes Revenue records that were auto-created by SpreadsheetImportService.ImportInvoices().
    /// The XLSX Revenue sheet already contains the authoritative financial data; the auto-created
    /// records are duplicates that inflate chart totals.
    /// </summary>
    private static void RemoveAutoCreatedInvoiceRevenues(CompanyData data)
    {
        foreach (var revenue in data.Revenues.Where(r => r.Notes.Contains("Auto-created from imported invoice")).ToList())
        {
            data.Revenues.Remove(revenue);

            // A queue entry left behind would be converted on every open, which marks the sample as edited.
            UsdConversion.Set(data, UsdConversion.KeyOf(revenue), null);
        }
    }

    /// <summary>
    /// The sample sheet gives its stock costs in Canadian dollars, while a stock record keeps its cost
    /// in USD, so each is converted at its record's date or waits for that rate.
    /// </summary>
    internal static void ConvertStockCostsToUsd(CompanyData data)
    {
        foreach (var item in data.Inventory)
            InventoryStockService.SetCostInCompanyCurrency(data, item, item.UnitCost, item.LastUpdated);
    }

    /// <summary>
    /// Links finalized invoices to existing revenue records by matching customer + closest date.
    /// Does NOT create new revenue records: the Revenue sheet is the single source of truth.
    /// </summary>
    private static void LinkInvoicesToRevenues(CompanyData data)
    {
        var finalizedStatuses = new[]
        {
            InvoiceStatus.Sent, InvoiceStatus.Paid, InvoiceStatus.Partial, InvoiceStatus.Pending
        };

        var matchedRevenueIds = new HashSet<string>();

        foreach (var invoice in data.Invoices.Where(i => finalizedStatuses.Contains(i.Status)))
        {
            // Skip if this invoice already has a linked revenue
            if (data.Revenues.Any(r => r.InvoiceId == invoice.Id))
                continue;

            // Find the closest unlinked revenue for the same customer by date
            var matchingRevenue = data.Revenues
                .Where(r =>
                    r.InvoiceId == null &&
                    !matchedRevenueIds.Contains(r.Id) &&
                    r.CustomerId == invoice.CustomerId)
                .OrderBy(r => Math.Abs((r.Date - invoice.IssueDate).TotalDays))
                .FirstOrDefault();

            if (matchingRevenue != null)
            {
                matchingRevenue.InvoiceId = invoice.Id;
                matchedRevenueIds.Add(matchingRevenue.Id);
            }
            // If no match found, skip, don't create duplicate revenues
        }
    }

    /// <summary>
    /// Makes each linked invoice bill exactly the sale it is linked to, on the invoice's date, since the
    /// spreadsheet's invoices are far larger than its sales. Its payments keep the share of the invoice they
    /// paid, so the cash the reports count matches the revenue, and the sale counts as collected only once the invoice is paid.
    /// </summary>
    internal static void MatchInvoicesToTheirSales(CompanyData data)
    {
        foreach (var invoice in data.Invoices)
        {
            var sale = data.Revenues.FirstOrDefault(r => r.InvoiceId == invoice.Id);
            if (sale == null || invoice.Total <= 0)
                continue;

            var scale = sale.Total / invoice.Total;
            var invoiceRate = invoice.TotalUSD / invoice.Total;
            var paidInFull = invoice.IsPaidInFull;

            invoice.LineItems = sale.LineItems.Select(li => new LineItem
            {
                ProductId = li.ProductId,
                Description = li.Description,
                Quantity = li.Quantity,
                Unit = li.Unit,
                UnitCode = li.UnitCode,
                UnitPrice = li.UnitPrice,
                TaxRate = li.TaxRate,
                TaxCodeId = li.TaxCodeId ?? sale.TaxCodeId,
                Discount = li.Discount
            }).ToList();
            invoice.TaxParts = sale.TaxParts.Select(p => p.Clone()).ToList();
            invoice.SupplyPlace = sale.SupplyPlace;
            invoice.PricesIncludeTax = sale.PricesIncludeTax;
            invoice.Subtotal = invoice.LineItems.Sum(li => li.Subtotal);
            invoice.DiscountAmount = sale.Discount;
            invoice.DiscountIsPercent = false;
            invoice.CustomFeeAmount = sale.Fee;
            invoice.CustomFeeIsPercent = false;
            invoice.ShippingAmount = sale.ShippingCost;
            invoice.SecurityDeposit = 0m;
            invoice.TaxRate = sale.TaxRate;
            invoice.TaxIsFixed = false;
            invoice.TaxAmount = sale.TaxAmount;
            invoice.Total = sale.Total;
            invoice.TotalUSD = sale.Total * invoiceRate;
            invoice.OriginalCurrency = sale.OriginalCurrency;

            // An invoice's revenue is dated on its issue date, as the app dates the revenue it records for an invoice.
            sale.Date = invoice.IssueDate;

            var payments = data.Payments.Where(p => p.InvoiceId == invoice.Id).ToList();
            foreach (var payment in payments)
            {
                var amount = Math.Round(payment.Amount * scale, 2, MidpointRounding.AwayFromZero);
                payment.AmountUSD = payment.Amount == 0 ? 0m : payment.AmountUSD * amount / payment.Amount;
                payment.Amount = amount;
            }

            // Rounding each payment can leave a cent over or under, which would turn a paid invoice into a part-paid one.
            var lastPayment = payments.LastOrDefault(p => !p.IsRefund);
            if (paidInFull && lastPayment != null)
            {
                var correction = invoice.Total - payments.Where(p => !p.IsRefund).Sum(p => p.Amount);
                var corrected = lastPayment.Amount + correction;
                lastPayment.AmountUSD = lastPayment.Amount == 0 ? 0m : lastPayment.AmountUSD * corrected / lastPayment.Amount;
                lastPayment.Amount = corrected;
            }

            InvoiceTotalsService.Recalculate(invoice, data.Payments);
            InvoiceTotalsService.SyncLinkedRevenueStatus(invoice, data.Revenues);
        }
    }

    /// <summary>
    /// Records the refund for each completed return in the sheet, as marking a sale or purchase returned
    /// does, so the money paid back reaches the books. A return never refunds more than its sale's items and tax.
    /// </summary>
    internal static void RecordReturnRefunds(CompanyData data)
    {
        foreach (var returnRecord in data.Returns.Where(r => r.Status == ReturnStatus.Completed && string.IsNullOrEmpty(r.RefundRecordId)))
        {
            if (data.Revenues.FirstOrDefault(s => s.Id == returnRecord.OriginalTransactionId) is { } sale)
                returnRecord.RefundAmount = Math.Min(returnRecord.RefundAmount, ReturnLossAmounts.RefundFor(sale, ReturnRefunds.SaleItems(sale)));
            ReturnRefunds.Record(data, returnRecord);
        }
    }

    /// <summary>
    /// Adds additional active rental records to the sample company for richer demo data.
    /// </summary>
    /// <summary>
    /// Adds one quote in each state a quote can be in: waiting on the customer, accepted,
    /// declined, already turned into an invoice, and one still being written.
    /// </summary>
    private static void AddSampleQuotes(CompanyData data, DateTime referenceDate, SalesTaxRulesService rules)
    {
        var customers = data.Customers;
        var products = data.Products;
        if (customers.Count == 0 || products.Count == 0) return;

        var ids = new IdGenerator(data);
        var tax = rules.IsChecked(data.Settings.Company.Country) ? new ImportTaxContext(data, rules) : null;

        Quote Build(int customerIndex, int[] productIndexes, decimal[] quantities, DateTime issued, int validForDays)
        {
            var quote = new Quote
            {
                Id = ids.NextQuoteId(),
                QuoteNumber = ids.NextQuoteNumber(),
                CustomerId = customers[customerIndex % customers.Count].Id,
                IssueDate = issued,
                ValidUntil = issued.AddDays(validForDays),
                TaxRate = 8m,
                OriginalCurrency = "USD",
                Status = QuoteStatus.Draft,
                CreatedAt = issued,
                UpdatedAt = issued,
                LineItems = [.. productIndexes.Select((pi, n) =>
                {
                    var product = products[pi % products.Count];
                    return new LineItem
                    {
                        ProductId = product.Id,
                        Description = string.IsNullOrWhiteSpace(product.Description) ? product.Name : product.Description,
                        Quantity = quantities[n],
                        UnitPrice = product.UnitPrice
                    };
                })]
            };

            quote.Subtotal = InvoiceMath.Subtotal(quote.LineItems);
            var taxableBase = InvoiceMath.TaxableBase(quote.Subtotal, discount: 0m, customFee: 0m, shipping: 0m);
            if (tax != null)
            {
                foreach (var line in quote.LineItems)
                {
                    var product = data.GetProduct(line.ProductId!);
                    line.TaxCodeId = tax.Chooser.ForSale(new SaleContext(issued, quote.CustomerId, product?.Id, product?.ItemType == "Service")).CodeId;
                }
                quote.TaxParts = InvoiceMath.TaxParts(quote.LineItems, 0m, 0m, 0m, id => tax.Catalog.Resolve(id, issued), pricesIncludeTax: false);
                quote.TaxRate = tax.Catalog.Resolve(quote.LineItems[0].TaxCodeId, issued)?.Percent ?? 0m;
                quote.TaxAmount = TaxPartMath.Tax(quote.TaxParts);
            }
            else
            {
                quote.TaxAmount = InvoiceMath.Tax(taxableBase, quote.TaxRate, quote.TaxIsFixed);
            }
            quote.Total = InvoiceMath.Total(taxableBase, quote.TaxAmount, securityDeposit: 0m);
            quote.History.Add(new InvoiceHistoryEntry { Action = "Created", Timestamp = issued });
            return quote;
        }

        // Still being written, so it has no send date and nothing the customer could answer.
        var draft = Build(3, [2], [1m], referenceDate.AddDays(-1), 30);

        // Out with the customer, answer still to come. Valid for long enough to still be open and
        // short enough to land in the "expiring soon" count, so that card is not always zero.
        var waiting = Build(0, [0, 1], [2m, 1m], referenceDate.AddDays(-4), 8);
        waiting.Status = QuoteStatus.Sent;
        waiting.SentAt = waiting.IssueDate;
        waiting.History.Add(new InvoiceHistoryEntry { Action = "Sent", Timestamp = waiting.IssueDate });

        var accepted = Build(1, [1, 3], [1m, 3m], referenceDate.AddDays(-12), 30);
        accepted.Status = QuoteStatus.Accepted;
        accepted.SentAt = accepted.IssueDate;
        accepted.RespondedAt = accepted.IssueDate.AddDays(3);
        accepted.ResponseNote = "Looks good, please go ahead.";
        accepted.History.Add(new InvoiceHistoryEntry { Action = "Sent", Timestamp = accepted.IssueDate });
        accepted.History.Add(new InvoiceHistoryEntry { Action = "Accepted", Timestamp = accepted.RespondedAt.Value });

        var declined = Build(2, [0], [5m], referenceDate.AddDays(-20), 21);
        declined.Status = QuoteStatus.Declined;
        declined.SentAt = declined.IssueDate;
        declined.RespondedAt = declined.IssueDate.AddDays(2);
        declined.ResponseNote = "Going with another supplier this time.";
        declined.History.Add(new InvoiceHistoryEntry { Action = "Sent", Timestamp = declined.IssueDate });
        declined.History.Add(new InvoiceHistoryEntry { Action = "Declined", Timestamp = declined.RespondedAt.Value });

        var quotes = new List<Quote> { draft, waiting, accepted, declined };

        // Only when there is an invoice to point at: a converted quote whose invoice is missing
        // reads as one that can be converted again.
        var invoice = data.Invoices.FirstOrDefault();
        if (invoice != null)
        {
            var converted = Build(0, [1], [2m], referenceDate.AddDays(-35), 30);
            converted.Status = QuoteStatus.Converted;
            converted.SentAt = converted.IssueDate;
            converted.RespondedAt = converted.IssueDate.AddDays(4);
            converted.ConvertedInvoiceId = invoice.Id;
            converted.History.Add(new InvoiceHistoryEntry { Action = "Sent", Timestamp = converted.IssueDate });
            converted.History.Add(new InvoiceHistoryEntry { Action = "Accepted", Timestamp = converted.RespondedAt.Value });
            converted.History.Add(new InvoiceHistoryEntry
            {
                Action = "Converted",
                Details = $"Converted to invoice {invoice.Id}",
                Timestamp = converted.RespondedAt.Value.AddDays(1)
            });
            quotes.Add(converted);
        }

        data.Quotes.AddRange(quotes);
    }

    /// <summary>Adds rent and a software subscription as monthly recurring expenses, paid every month the sample covers.</summary>
    internal static void AddSampleRecurringExpenses(CompanyData data, DateTime referenceDate)
    {
        var dates = data.Revenues.Select(r => r.Date).Concat(data.Expenses.Select(e => e.Date)).ToList();
        if (dates.Count == 0 || data.RecurringTransactions.Count > 0) return;

        var ids = new IdGenerator(data);

        var landlord = new Supplier
        {
            Id = ids.NextSupplierId(),
            Name = "Lakeshore Property Management",
            Phone = "+1 4165550142",
            Address = new Address { Street = "2200 Lake Shore Blvd W", City = "Toronto", State = "ON", ZipCode = "M8V 1A4", Country = "Canada" },
            Notes = "Office and warehouse lease"
        };
        data.Suppliers.Add(landlord);

        var rentCategory = new Category { Id = ids.NextCategoryId(CategoryType.Expense), Type = CategoryType.Expense, Name = "Rent", Icon = "🏢" };
        data.Categories.Add(rentCategory);

        var software = data.Categories.FirstOrDefault(c => c.Type == CategoryType.Expense && c.Name == "Software Subscriptions");
        var softwareSupplier = data.Suppliers.FirstOrDefault(s => s.Name == "CloudSoft Inc");

        var first = dates.Min();
        var start = new DateTime(first.Year, first.Month, 1);
        AddMonthly("Office and Warehouse Rent", rentCategory.Id, landlord.Id, 1850m);
        AddMonthly("Cloud Backup", software?.Id, softwareSupplier?.Id, 59m);

        foreach (var entry in RecurringTransactionService.GenerateDue(data, referenceDate))
        {
            entry.NeedsReview = false;
            entry.CreatedAt = entry.Date;
            entry.UpdatedAt = entry.Date;
        }

        foreach (var schedule in data.RecurringTransactions)
            schedule.LastGeneratedAt = data.Expenses.Where(e => e.RecurringScheduleId == schedule.Id).Max(e => (DateTime?)e.Date);

        void AddMonthly(string name, string? categoryId, string? supplierId, decimal price)
        {
            var product = new Product
            {
                Id = ids.NextProductId(),
                Name = name,
                ItemType = "Service",
                Type = CategoryType.Expense,
                CategoryId = categoryId,
                SupplierId = supplierId,
                CreatedAt = start,
                UpdatedAt = start
            };
            data.Products.Add(product);

            var tax = Math.Round(price * 0.13m, 2, MidpointRounding.AwayFromZero);
            data.RecurringTransactions.Add(new RecurringTransaction
            {
                Id = ids.NextRecurringTransactionId(),
                Type = CategoryType.Expense,
                Frequency = Frequency.Monthly,
                StartDate = start,
                NextDate = start,
                CreatedAt = start,
                ExpenseTemplate = new Expense
                {
                    SupplierId = supplierId,
                    Description = name,
                    Quantity = 1,
                    UnitPrice = price,
                    Amount = price,
                    TaxRate = 13m,
                    TaxAmount = tax,
                    Total = price + tax,
                    PaymentMethod = PaymentMethod.BankTransfer,
                    OriginalCurrency = data.Settings.Localization.Currency,
                    LineItems = [new LineItem { ProductId = product.Id, Description = name, Quantity = 1, UnitPrice = price, TaxRate = 0.13m }]
                }
            });
        }
    }

    /// <summary>Adds a freelance designer paid per job and an IT firm paid monthly, so the contractor slips have something to show.</summary>
    internal static void AddSampleContractors(CompanyData data, DateTime referenceDate)
    {
        if (data.Suppliers.Any(s => s.Name == "Jordan Lee Design")) return;

        var ids = new IdGenerator(data);
        var category = data.Categories.FirstOrDefault(c => c.Type == CategoryType.Expense && c.Name == "Contract Services");
        if (category == null)
        {
            category = new Category { Id = ids.NextCategoryId(CategoryType.Expense), Type = CategoryType.Expense, Name = "Contract Services", Icon = "🧾" };
            data.Categories.Add(category);
        }

        var designer = new Supplier
        {
            Id = ids.NextSupplierId(),
            Name = "Jordan Lee Design",
            Address = new Address { Street = "88 Queen St E", City = "Toronto", State = "ON", ZipCode = "M5C 1S6", Country = "Canada" },
            IsContractor = true,
            ContractorKind = ContractorKind.Person,
            TaxGivenName = "Jordan",
            TaxSurname = "Lee",
            TaxNumber = "046454286",
            Notes = "Freelance graphic designer"
        };
        data.Suppliers.Add(designer);
        foreach (var daysAgo in new[] { 210, 120, 30 })
            AddPayment(designer, "Design work", referenceDate.Date.AddDays(-daysAgo), 650m, 0m, PaymentMethod.BankTransfer);

        var itFirm = new Supplier
        {
            Id = ids.NextSupplierId(),
            Name = "Northline IT Services",
            Address = new Address { Street = "3030 Hurontario St", City = "Mississauga", State = "ON", ZipCode = "L5B 4N5", Country = "Canada" },
            IsContractor = true,
            ContractorKind = ContractorKind.Business,
            TaxLegalName = "Northline IT Services Inc.",
            TaxNumber = "987654321RT0001",
            Notes = "Managed IT support"
        };
        data.Suppliers.Add(itFirm);
        for (var months = 12; months >= 1; months--)
            AddPayment(itFirm, "Monthly IT support", referenceDate.Date.AddMonths(-months), 300m, 39m, PaymentMethod.Check);

        void AddPayment(Supplier supplier, string description, DateTime date, decimal amount, decimal tax, PaymentMethod method)
        {
            var currency = data.Settings.Localization.Currency;
            var expense = new Expense
            {
                Id = ids.NextExpenseId(date),
                Date = date,
                SupplierId = supplier.Id,
                Description = description,
                Quantity = 1,
                UnitPrice = amount,
                Amount = amount,
                TaxRate = tax > 0m ? 13m : 0m,
                TaxAmount = tax,
                Total = amount + tax,
                PaymentMethod = method,
                OriginalCurrency = currency,
                CreatedAt = date,
                UpdatedAt = date,
                LineItems = [new LineItem { Description = description, Quantity = 1, UnitPrice = amount, TaxRate = tax > 0m ? 0.13m : 0m }]
            };
            data.Expenses.Add(expense);
            UsdConversion.Apply(data, expense, UsdConversion.CachedRate(currency, date));
        }
    }

    /// <summary>Adds the owner's opening investment on the sample's first day and a draw at the end of every quarter it has finished.</summary>
    internal static void AddSampleOwnerMoney(CompanyData data, DateTime referenceDate)
    {
        var dates = data.Revenues.Select(r => r.Date).Concat(data.Expenses.Select(e => e.Date)).ToList();
        if (dates.Count == 0 || data.OwnerMoney.Count > 0) return;

        var ids = new IdGenerator(data);
        var first = dates.Min().Date;
        Add(first, OwnerMoneyDirection.In, 25000m, "Owner's opening investment");
        for (var end = QuarterEnd(first); end <= referenceDate.Date; end = QuarterEnd(end.AddDays(1)))
            Add(end, OwnerMoneyDirection.Out, 3000m, "Owner's draw");

        static DateTime QuarterEnd(DateTime date) =>
            new DateTime(date.Year, (date.Month - 1) / 3 * 3 + 1, 1).AddMonths(3).AddDays(-1);

        void Add(DateTime date, OwnerMoneyDirection direction, decimal amount, string description) =>
            data.OwnerMoney.Add(new OwnerMoneyEntry
            {
                Id = ids.NextOwnerMoneyId(),
                Date = date,
                Direction = direction,
                Amount = amount,
                Currency = data.Settings.Localization.Currency,
                Description = description,
                CreatedAt = date
            });
    }

    /// <summary>Adds two business cars and 40 trips split between them, spread over the year before the reference date and the part of its own year up to it.</summary>
    internal static void AddSampleTrips(CompanyData data, DateTime referenceDate)
    {
        if (data.Cars.Any(c => c.Kind == CarKind.Business)) return;

        (string WhereTo, string Purpose, decimal Distance)[] stops =
        [
            ("Mississauga", "Client meeting", 52.4m),
            ("Hamilton", "Deliver an order", 138.6m),
            ("Oakville", "Pick up supplies", 74.2m),
            ("Markham", "Client meeting", 61.8m),
            ("Vaughan", "Visit a supplier", 58.0m),
            ("Brampton", "Deliver an order", 66.5m),
            ("Pickering", "Site visit", 88.3m),
            ("Downtown Toronto", "Bank and post office", 21.7m),
        ];

        const int count = 40;
        var ids = new IdGenerator(data);
        var start = new DateTime(referenceDate.Year - 1, 1, 1);
        var span = (referenceDate.Date - start).Days;
        var ford = new Car { Id = ids.NextCarId(), Name = "Ford F-150", Kind = CarKind.Business, CreatedAt = start };
        var rav4 = new Car { Id = ids.NextCarId(), Name = "Toyota RAV4", Kind = CarKind.Business, CreatedAt = start };
        data.Cars.Add(ford);
        data.Cars.Add(rav4);
        for (var i = 0; i < count; i++)
        {
            var date = start.AddDays(i * span / count);
            var stop = stops[i % stops.Length];
            data.Trips.Add(new Trip
            {
                Id = ids.NextTripId(),
                CarId = i % 3 == 2 ? rav4.Id : ford.Id,
                Date = date,
                WhereTo = stop.WhereTo,
                Purpose = stop.Purpose,
                Distance = stop.Distance,
                CreatedAt = date
            });
        }

        if (data.Cars.FirstOrDefault(c => c.Name == EmployeeCarName) is { } civic)
            AddSampleMileagePayback(data, civic, referenceDate);
    }

    private const string EmployeeCarName = "Honda Civic";

    /// <summary>Adds an employee's own car with four older trips, which the sample pay runs pay back.</summary>
    internal static void AddSampleEmployeeCar(CompanyData data, DateTime referenceDate)
    {
        var owner = data.Employees.FirstOrDefault(e => !e.IsArchived);
        if (owner == null || data.Cars.Any(c => c.Name == EmployeeCarName)) return;

        var ids = new IdGenerator(data);
        var car = new Car
        {
            Id = ids.NextCarId(),
            Name = EmployeeCarName,
            Kind = CarKind.Personal,
            OwnerEmployeeId = owner.Id,
            OwnerName = owner.Name,
            CreatedAt = referenceDate.AddDays(-100)
        };
        data.Cars.Add(car);

        // All on or before the first sample pay run's period end, so that run pays them.
        AddCarTrip(data, car, referenceDate.AddDays(-95), "Mississauga", "Client meeting", 52.4m);
        AddCarTrip(data, car, referenceDate.AddDays(-75), "Oakville", "Pick up supplies", 74.2m);
        AddCarTrip(data, car, referenceDate.AddDays(-55), "Markham", "Client meeting", 61.8m);
        AddCarTrip(data, car, referenceDate.AddDays(-35), "Downtown Toronto", "Bank and post office", 21.7m);
    }

    /// <summary>Adds trips logged after the last pay run, pays the older ones back with one expense and leaves the latest owed.</summary>
    private static void AddSampleMileagePayback(CompanyData data, Car car, DateTime referenceDate)
    {
        AddCarTrip(data, car, referenceDate.AddDays(-24), "Brampton", "Deliver an order", 66.5m);
        AddCarTrip(data, car, referenceDate.AddDays(-20), "Vaughan", "Visit a supplier", 58.0m);
        AddCarTrip(data, car, referenceDate.AddDays(-16), "Pickering", "Site visit", 88.3m);
        AddCarTrip(data, car, referenceDate.AddDays(-5), "Hamilton", "Deliver an order", 138.6m);
        AddCarTrip(data, car, referenceDate.AddDays(-3), "Oakville", "Pick up supplies", 74.2m);
        AddCarTrip(data, car, referenceDate.AddDays(-1), "Markham", "Client meeting", 61.8m);

        if (car.OwnerEmployeeId != null
            && MileagePayback.OwedTo(data, car.OwnerEmployeeId, referenceDate.AddDays(-8)) is { } owed
            && owed.Trips.Count > 0)
            MileagePayback.RecordPayment(data, owed, referenceDate.AddDays(-7));
    }

    private static void AddCarTrip(CompanyData data, Car car, DateTime date, string whereTo, string purpose, decimal distance) =>
        data.Trips.Add(new Trip
        {
            Id = new IdGenerator(data).NextTripId(),
            CarId = car.Id,
            Date = date,
            WhereTo = whereTo,
            Purpose = purpose,
            Distance = distance,
            CreatedAt = date
        });

    /// <summary>Sets one odometer row per business car and year with trips so business use comes to about 70%, each year starting where the last ended.</summary>
    internal static void FitSampleOdometers(CompanyData data)
    {
        data.MileageYears.Clear();

        foreach (var car in data.Cars.Where(c => c.Kind == CarKind.Business))
        {
            var trips = data.Trips.Where(t => t.CarId == car.Id).ToList();
            var reading = 41800m;
            foreach (var year in trips.Select(t => t.Date.Year).Distinct().Order())
            {
                var business = trips.Where(t => t.Date.Year == year).Sum(t => t.Distance);
                var end = reading + Math.Round(business / 0.7m, 0, MidpointRounding.AwayFromZero);
                data.MileageYears.Add(new MileageYear
                {
                    Year = year,
                    CarId = car.Id,
                    OdometerStart = reading,
                    OdometerEnd = end
                });
                reading = end;
            }
        }
    }

    /// <summary>Adds a five-year equipment loan from the sample's first day and a line of credit drawn four months in, each with monthly payments up to the reference date.</summary>
    internal static void AddSampleLoans(CompanyData data, DateTime referenceDate)
    {
        var dates = data.Revenues.Select(r => r.Date).Concat(data.Expenses.Select(e => e.Date)).ToList();
        if (dates.Count == 0 || data.Loans.Count > 0) return;

        var first = dates.Min().Date;
        const decimal termRate = 7.5m;
        const decimal termAmount = 30000m;
        var monthly = termRate / 100m / 12m;
        var termPayment = Math.Round(termAmount * monthly / (1m - (decimal)Math.Pow(1d + (double)monthly, -60)), 2, MidpointRounding.AwayFromZero);
        AddLoan("Equipment loan", termRate, first, termAmount, (_, _) => termPayment);

        // The line of credit pays back $500 of what it owes each month, plus that month's interest.
        AddLoan("Business line of credit", 9.95m, first.AddMonths(4), 6000m, (owed, interest) => Math.Min(owed, 500m) + interest);

        void AddLoan(string name, decimal rate, DateTime borrowedOn, decimal amount, Func<decimal, decimal, decimal> payment)
        {
            if (borrowedOn > referenceDate.Date) return;

            var loan = new Loan
            {
                Name = name,
                Lender = "Northgate Community Bank",
                AnnualRatePercent = rate,
                Currency = data.Settings.Localization.Currency,
                CreatedAt = borrowedOn
            };
            LoanBook.CreateLoan(data, loan, new LoanEntry
            {
                Date = borrowedOn,
                Kind = LoanEntryKind.Borrowed,
                Amount = amount,
                Description = "Borrowed",
                CreatedAt = borrowedOn
            });

            var owed = amount;
            for (var date = borrowedOn.AddMonths(1); date <= referenceDate.Date && owed > 0m; date = date.AddMonths(1))
            {
                var interest = Math.Round(owed * rate / 100m / 12m, 2, MidpointRounding.AwayFromZero);
                var paid = Math.Min(payment(owed, interest), owed + interest);
                var entry = new LoanEntry
                {
                    LoanId = loan.Id,
                    Date = date,
                    Kind = LoanEntryKind.Payment,
                    Amount = paid,
                    Interest = interest,
                    Description = "Monthly payment",
                    CreatedAt = date
                };
                LoanBook.AddEntry(data, entry);
                owed -= entry.Principal;

                if (data.Expenses.FirstOrDefault(e => e.Id == entry.InterestExpenseId) is { } expense)
                {
                    expense.CreatedAt = date;
                    expense.UpdatedAt = date;
                }
            }
        }
    }

    /// <summary>Makes the drawn logo the company's, and puts it on the invoice templates so the sample's invoices carry it too.</summary>
    internal static void AddLogo(CompanyData data, byte[] logo)
    {
        data.Settings.Company.LogoFileName = LogoFileName;
        foreach (var template in InvoiceTemplateFactory.CreateDefaultTemplates())
        {
            template.LogoBase64 = Convert.ToBase64String(logo);
            data.InvoiceTemplates.Add(template);
        }
    }

    /// <summary>The sample company's logo: its initials on a rounded square, as a PNG.</summary>
    internal static byte[] DrawLogo()
    {
        const int size = 512;
        using var surface = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);

        using var fill = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateLinearGradient(
                new SKPoint(0, 0), new SKPoint(size, size),
                [new SKColor(0x14, 0xB8, 0xA6), new SKColor(0x0F, 0x5E, 0x59)],
                SKShaderTileMode.Clamp)
        };
        canvas.DrawRoundRect(new SKRect(0, 0, size, size), 112, 112, fill);

        using var font = new SKFont(PlatformTypefaces.Bold, 236f);
        using var ink = new SKPaint { Color = SKColors.White, IsAntialias = true };
        var baseline = size / 2f - (font.Metrics.Ascent + font.Metrics.Descent) / 2f;
        canvas.DrawText("SC", size / 2f, baseline, SKTextAlign.Center, font, ink);

        using var image = surface.Snapshot();
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    /// <summary>Files the sample's sales tax for every period past its due date, replacing earlier filings, with what the Sales Tax page works out for each registration.</summary>
    /// <returns>Whether any return was filed.</returns>
    public static bool FileSampleReturns(CompanyData data, DateTime today, string currency, Func<decimal, DateTime, decimal?> toCurrency,
        SalesTaxRulesService? rules = null)
    {
        rules ??= SalesTaxRulesService.Shared;
        data.SalesTaxFilings.Clear();
        var ids = new IdGenerator(data);

        var registrations = SalesTaxRegistrations.Of(data);
        if (registrations.Count == 0)
        {
            FileCompanyWideReturns(data, today, currency, toCurrency, ids, rules);
            return data.SalesTaxFilings.Count > 0;
        }

        foreach (var reg in registrations)
        {
            foreach (var row in SalesTaxPeriods.Rows(data, reg, today, rules)
                         .Where(r => r.Filing == null && !r.Pending && r.Period.DueDate < today.Date)
                         .OrderBy(r => r.Period.Start))
            {
                var filing = SalesTaxReturns.NewFiling(data, reg, row.Period, rules);
                if (filing.Amount == 0) continue;

                var paid = row.Period.DueDate!.Value.AddDays(-6);
                filing.Id = ids.NextSalesTaxFilingId();
                filing.PaidDate = paid;
                filing.PaymentMethod = "Bank transfer";
                filing.CreatedAt = paid;
                // Someone exploring the sample should be able to edit any of its records.
                filing.Unlocked = true;
                data.SalesTaxFilings.Add(filing);
            }
        }

        return data.SalesTaxFilings.Count > 0;
    }

    /// <summary>Files one company-wide return per quarter for a sample with no registrations, which a build without its country's rules makes.</summary>
    private static void FileCompanyWideReturns(CompanyData data, DateTime today, string currency, Func<decimal, DateTime, decimal?> toCurrency,
        IdGenerator ids, SalesTaxRulesService rules)
    {
        const SalesTaxFrequency frequency = SalesTaxFrequency.Quarterly;
        var standIn = SalesTaxPeriods.CompanyWide(data, frequency, rules);
        foreach (var row in SalesTaxPeriods.Rows(data, standIn, today, rules).Where(r => r.Period.DueDate < today.Date).OrderBy(r => r.Period.Start))
        {
            var missing = false;
            var amounts = SalesTaxPeriods.For(data, row.Period, (usd, date) =>
            {
                if (toCurrency(usd, date) is { } amount) return amount;
                missing |= usd != 0;
                return 0m;
            });
            if (missing || amounts.Net == 0 || SalesTaxPeriods.IsWaitingForRate(data, row.Period)) continue;

            var paid = row.Period.DueDate!.Value.AddDays(-6);
            data.SalesTaxFilings.Add(new SalesTaxFiling
            {
                Id = ids.NextSalesTaxFilingId(),
                Frequency = frequency,
                PeriodStart = row.Period.Start,
                PeriodEnd = row.Period.End,
                DueDate = row.Period.DueDate,
                PaidDate = paid,
                Currency = currency,
                Collected = amounts.Collected,
                Refunded = amounts.Refunded,
                ClaimedBack = amounts.ClaimedBack,
                PaymentMethod = "Bank transfer",
                CreatedAt = paid,
                Unlocked = true
            });
        }
    }

    private static void AddSampleActiveRentals(CompanyData data, DateTime referenceDate)
    {
        var items = data.RentalInventory;
        var customers = data.Customers;
        if (items.Count == 0 || customers.Count == 0) return;

        var today = referenceDate;
        var ids = new IdGenerator(data);

        var newRentals = new List<RentalRecord>();

        // Pick items and customers for new rentals
        var item0 = items[0];
        var item1 = items.Count > 1 ? items[1] : items[0];
        var item2 = items.Count > 2 ? items[2] : items[0];

        var cust0 = customers[0];
        var cust1 = customers.Count > 1 ? customers[1] : customers[0];
        var cust2 = customers.Count > 2 ? customers[2] : customers[0];
        var cust3 = customers.Count > 3 ? customers[3] : customers[0];

        // Active rental 1 - started 5 days ago, due in 9 days, daily rate (single item)
        newRentals.Add(new RentalRecord
        {
            Id = ids.NextRentalId(),
            RentalItemId = item0.Id,
            CustomerId = cust0.Id,
            Quantity = 1,
            RateType = RateType.Daily,
            RateAmount = item0.DailyRate,
            SecurityDeposit = item0.SecurityDeposit,
            LineItems = [new RentalLineItem { RentalItemId = item0.Id, Quantity = 1, RateType = RateType.Daily, RateAmount = item0.DailyRate, SecurityDeposit = item0.SecurityDeposit }],
            StartDate = today.AddDays(-5),
            DueDate = today.AddDays(9),
            Status = RentalStatus.Active,
            Paid = false,
            CreatedAt = referenceDate,
            UpdatedAt = referenceDate
        });

        // Active rental 2 - started 2 days ago, due in 5 days, multi-item (2 different items)
        var multiQty = 1 + 1;
        var multiDeposit = item0.SecurityDeposit + item1.SecurityDeposit;
        newRentals.Add(new RentalRecord
        {
            Id = ids.NextRentalId(),
            RentalItemId = item0.Id,
            CustomerId = cust1.Id,
            Quantity = multiQty,
            RateType = RateType.Daily,
            RateAmount = item0.DailyRate,
            SecurityDeposit = multiDeposit,
            LineItems =
            [
                new RentalLineItem { RentalItemId = item0.Id, Quantity = 1, RateType = RateType.Daily, RateAmount = item0.DailyRate, SecurityDeposit = item0.SecurityDeposit },
                new RentalLineItem { RentalItemId = item1.Id, Quantity = 1, RateType = RateType.Daily, RateAmount = item1.DailyRate, SecurityDeposit = item1.SecurityDeposit }
            ],
            StartDate = today.AddDays(-2),
            DueDate = today.AddDays(5),
            Status = RentalStatus.Active,
            Paid = false,
            CreatedAt = referenceDate,
            UpdatedAt = referenceDate
        });

        // Active rental 3 - started 10 days ago, due in 4 days, weekly rate (single item)
        newRentals.Add(new RentalRecord
        {
            Id = ids.NextRentalId(),
            RentalItemId = item2.Id,
            CustomerId = cust2.Id,
            Quantity = 1,
            RateType = RateType.Weekly,
            RateAmount = item2.WeeklyRate,
            SecurityDeposit = item2.SecurityDeposit,
            LineItems = [new RentalLineItem { RentalItemId = item2.Id, Quantity = 1, RateType = RateType.Weekly, RateAmount = item2.WeeklyRate, SecurityDeposit = item2.SecurityDeposit }],
            StartDate = today.AddDays(-10),
            DueDate = today.AddDays(4),
            Status = RentalStatus.Active,
            Paid = false,
            CreatedAt = referenceDate,
            UpdatedAt = referenceDate
        });

        // Active rental 4 - overdue, started 20 days ago, due 3 days ago (single item)
        newRentals.Add(new RentalRecord
        {
            Id = ids.NextRentalId(),
            RentalItemId = item0.Id,
            CustomerId = cust3.Id,
            Quantity = 1,
            RateType = RateType.Weekly,
            RateAmount = item0.WeeklyRate,
            SecurityDeposit = item0.SecurityDeposit,
            LineItems = [new RentalLineItem { RentalItemId = item0.Id, Quantity = 1, RateType = RateType.Weekly, RateAmount = item0.WeeklyRate, SecurityDeposit = item0.SecurityDeposit }],
            StartDate = today.AddDays(-20),
            DueDate = today.AddDays(-3),
            Status = RentalStatus.Active,
            Paid = false,
            CreatedAt = referenceDate,
            UpdatedAt = referenceDate
        });

        // Reserved - starts in 3 days, due in 6 days, so its stock is still on the shelf
        newRentals.Add(new RentalRecord
        {
            Id = ids.NextRentalId(),
            RentalItemId = item1.Id,
            CustomerId = cust2.Id,
            Quantity = 1,
            RateType = RateType.Daily,
            RateAmount = item1.DailyRate,
            SecurityDeposit = item1.SecurityDeposit,
            LineItems = [new RentalLineItem { RentalItemId = item1.Id, Quantity = 1, RateType = RateType.Daily, RateAmount = item1.DailyRate, SecurityDeposit = item1.SecurityDeposit }],
            StartDate = today.AddDays(3),
            DueDate = today.AddDays(6),
            Status = RentalStatus.Reserved,
            Paid = false,
            CreatedAt = referenceDate,
            UpdatedAt = referenceDate
        });

        foreach (var rental in newRentals)
        {
            data.Rentals.Add(rental);
        }
    }

    /// <summary>
    /// Gives the sample company a payroll history.
    ///
    /// Employees come from the workbook's own Employees sheet, which carries names, salaries and
    /// hire dates but nothing payroll-specific, so those are topped up here. Nobody is invented:
    /// staff written here would sit alongside the imported ones as a second set that no user sees.
    ///
    /// The runs are built through <see cref="PayrollService"/> rather than written out by hand,
    /// so every figure is real CRA arithmetic: the year-to-date totals accumulate, the CPP and EI
    /// ceilings apply, and the four cards on the Pay runs page add up to what the pay stubs say.
    /// Hand-written figures would have to be redone every time the rates changed, and would be
    /// wrong in exactly the way a sample is never inspected closely enough to catch.
    ///
    /// A run is skipped when no rate edition covers its pay date. That happens when the app is
    /// run long after these editions shipped, and the sensible answer is a sample company with
    /// employees and no pay runs rather than a crash or invented numbers.
    /// </summary>
    internal static void AddSamplePayroll(CompanyData data, DateTime referenceDate)
    {
        // Keyed on pay runs, not employees: the workbook's Employees sheet means there are always
        // employees, so they say nothing about whether payroll has been set up.
        if (data.PayRuns.Count > 0)
        {
            return;
        }

        // The workbook's Employees sheet is what puts people here. Without them there is nobody to
        // pay, and running anyway would add pay runs with no lines on them.
        if (data.Employees.Count == 0)
        {
            return;
        }

        var company = data.Settings.Company;

        // Format-valid and plainly not real, so year end and the T4 export run end to end
        // instead of stopping at the account number validation.
        company.PayrollAccountNumber = "123456789RP0001";
        company.PayrollContactName = "Alex Morgan";
        company.PayrollContactPhone = "5551000000";
        company.PayrollContactEmail = "payroll@samplecompany.com";
        company.RemitterType = RemitterType.Regular;

        CompletePayrollDetails(data.Employees, referenceDate.AddYears(-2));

        var payroll = new PayrollService();

        // Oldest first, because each run's deductions depend on the year-to-date the ones before it produced.
        for (int period = SamplePayPeriods - 1; period >= 0; period--)
        {
            DateTime payDate = referenceDate.AddDays(-14 * period);

            PayRun? run = payroll.CreateDraft(data, payDate, payDate.AddDays(-13), payDate);
            if (run == null)
            {
                continue;
            }

            // An hourly employee's pay comes from hours entered on the run, so a draft leaves
            // them at nil until the hours are filled in.
            foreach (PayRunLine line in run.Lines)
            {
                Employee? employee = data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId);

                // Part-time, matching what the Employees sheet says they are.
                if (employee?.PayType == PayType.Hourly)
                {
                    line.HoursWorked = 40m;
                }
            }

            payroll.Recalculate(data, run);

            // In the list before it is approved, so the next run's year-to-date can see it.
            data.PayRuns.Add(run);
            payroll.ApproveAndRecord(data, run);
        }
    }

    /// <summary>
    /// Fills in what a pay run needs and the Employees sheet does not carry.
    ///
    /// The sheet has names, salaries, frequencies and hire dates, but no province, social
    /// insurance number or address. Province decides which tax table applies, so without it a
    /// pay run cannot be calculated at all, and the other two are what a T4 is filed on.
    ///
    /// Only blanks are filled, so anything the spreadsheet did supply wins.
    /// </summary>
    private static void CompletePayrollDetails(List<Employee> employees, DateTime fallbackHireDate)
    {
        // Cycled rather than all one province, so the sample exercises more than a single tax table.
        (string Province, string Street, string City, string PostalCode)[] places =
        [
            ("ON", "118 Bay Street", "Toronto", "M5J2N8"),
            ("BC", "900 Granville Street", "Vancouver", "V6Z1K3"),
            ("AB", "222 5 Avenue SW", "Calgary", "T2P0L4"),
        ];

        for (int i = 0; i < employees.Count; i++)
        {
            Employee employee = employees[i];
            (string province, string street, string city, string postalCode) = places[i % places.Length];

            if (string.IsNullOrWhiteSpace(employee.Province) || employee.Province == "AB")
            {
                employee.Province = province;
            }

            // Patterned so it reads as a placeholder at a glance, and nine digits so year end
            // does not warn about every employee in the sample.
            if (string.IsNullOrWhiteSpace(employee.Sin))
            {
                char digit = (char)('1' + (i % 9));
                employee.Sin = new string(digit, 9);
            }

            if (string.IsNullOrWhiteSpace(employee.Address.City))
            {
                employee.Address = new Address
                {
                    Street = street,
                    City = city,
                    State = province,
                    ZipCode = postalCode,
                    Country = "Canada",
                };
            }

            // Only for the record of employment, and only meaningful for salaried staff, whose
            // pay runs record no hours because none are entered.
            if (employee.PayType == PayType.Salary && employee.StandardHoursPerWeek is null or 0m)
            {
                employee.StandardHoursPerWeek = 37.5m;
            }

            employee.StartDate ??= fallbackHireDate;
        }
    }

    /// <summary>
    /// Time-shifts all dates in the sample data so that the most recent transaction
    /// appears as if it happened recently (within the last few days).
    /// This ensures the dashboard shows meaningful data regardless of when the sample was created.
    /// Should be called every time the sample company is opened.
    /// </summary>
    /// <param name="data">The company data to time-shift.</param>
    /// <returns>True if data was shifted, false if already current.</returns>
    public static bool TimeShiftSampleData(CompanyData data)
    {
        var maxDate = FindMaxDate(data);
        if (maxDate == DateTime.MinValue)
            return false;

        var targetDate = DateTime.Today.AddDays(-1);
        var offset = targetDate - maxDate.Date;

        if (Math.Abs(offset.TotalDays) <= 1)
            return false;

        ApplyDateOffset(data, offset);

        // The shift can move trips into other years, and the readings are kept to the trips' years.
        FitSampleOdometers(data);
        return true;
    }

    /// <summary>
    /// Stores every USD amount again at the rate for its moved date. They were worked out at the
    /// spreadsheet's dates, and the reports convert them back at the new ones, so without this a
    /// $1,287.12 sale would show as another amount. A record whose rate is not held yet waits in
    /// the conversion queue. Money tied to an invoice converts at the invoice's rate (Rule 4).
    /// </summary>
    public static void ConvertAtShiftedDates(CompanyData data, UsdRateSource? rates = null)
    {
        foreach (var invoice in data.Invoices)
            UsdConversion.Apply(data, invoice, UsdConversion.CachedRate(invoice.OriginalCurrency, invoice.IssueDate, rates));

        var invoices = data.Invoices.ToDictionary(i => i.Id);
        foreach (var revenue in data.Revenues)
        {
            if (revenue.InvoiceId is { } invoiceId && invoices.TryGetValue(invoiceId, out var invoice))
                UsdConversion.Apply(data, revenue, UsdConversion.InvoiceRate(invoice, rates), invoice.IssueDate);
            else
                UsdConversion.Apply(data, revenue, UsdConversion.CachedRate(revenue.OriginalCurrency, revenue.Date, rates));
        }

        foreach (var expense in data.Expenses)
            UsdConversion.Apply(data, expense, UsdConversion.CachedRate(expense.OriginalCurrency, expense.Date, rates));

        foreach (var payment in data.Payments)
        {
            if (payment.Source == PaymentSource.Online && payment.InvoiceId is { } invoiceId && invoices.TryGetValue(invoiceId, out var invoice))
                UsdConversion.Apply(data, payment, UsdConversion.InvoiceRate(invoice, rates), invoice.IssueDate);
            else
                UsdConversion.Apply(data, payment, UsdConversion.CachedRate(payment.OriginalCurrency, payment.Date, rates));
        }

        foreach (var order in data.PurchaseOrders)
            UsdConversion.Apply(data, order, UsdConversion.CachedRate(order.OriginalCurrency, order.OrderDate, rates));

        // The build has no rates, so the stock costs arrive waiting in the queue.
        foreach (var entry in data.PendingConversions.Where(e => e.TransactionType == PendingConversionType.InventoryItem).ToList())
        {
            if (UsdConversion.CachedRate(entry.OriginalCurrency, entry.TransactionDate, rates) is not { } rate)
                continue;

            InventoryStockService.ApplyConvertedCost(data, entry, rate);
            UsdConversion.Set(data, entry.Key, null);
        }
    }

    private static DateTime FindMaxDate(CompanyData data)
    {
        var dates = new List<DateTime>();

        // Consider all date-bearing records so the time-shift offset ensures
        // no records end up with future dates (which would be excluded by filters)
        dates.AddRange(data.Revenues.Select(s => s.Date));
        dates.AddRange(data.Expenses.Select(p => p.Date));
        dates.AddRange(data.Returns.Select(r => r.ReturnDate));
        dates.AddRange(data.LostDamaged.Select(ld => ld.DateDiscovered));
        dates.AddRange(data.Invoices.Select(i => i.IssueDate));
        dates.AddRange(data.Payments.Select(p => p.Date));
        dates.AddRange(data.Rentals.Select(r => r.StartDate));
        dates.AddRange(data.PurchaseOrders.Select(po => po.OrderDate));
        dates.AddRange(data.OwnerMoney.Select(o => o.Date));
        dates.AddRange(data.LoanEntries.Select(e => e.Date));
        dates.AddRange(data.Trips.Select(t => t.Date));

        return dates.Count > 0 ? dates.Max() : DateTime.MinValue;
    }

    private static void ApplyDateOffset(CompanyData data, TimeSpan offset)
    {
        DateTime Shift(DateTime dt)
        {
            if (dt == DateTime.MinValue || dt.Year < 1900)
                return dt;
            try { return dt.Add(offset); }
            catch (ArgumentOutOfRangeException) { return dt; }
        }

        DateTime? ShiftNullable(DateTime? dt)
        {
            if (!dt.HasValue || dt.Value == DateTime.MinValue || dt.Value.Year < 1900)
                return dt;
            try { return dt.Value.Add(offset); }
            catch (ArgumentOutOfRangeException) { return dt; }
        }

        foreach (var revenue in data.Revenues)
        {
            revenue.Date = Shift(revenue.Date);
            revenue.CreatedAt = Shift(revenue.CreatedAt);
            revenue.UpdatedAt = Shift(revenue.UpdatedAt);
        }

        foreach (var expense in data.Expenses)
        {
            expense.Date = Shift(expense.Date);
            expense.OccurrenceDate = ShiftNullable(expense.OccurrenceDate);
            expense.CreatedAt = Shift(expense.CreatedAt);
            expense.UpdatedAt = Shift(expense.UpdatedAt);
        }

        foreach (var schedule in data.RecurringTransactions)
        {
            schedule.StartDate = Shift(schedule.StartDate);
            schedule.EndDate = ShiftNullable(schedule.EndDate);
            schedule.NextDate = Shift(schedule.NextDate);
            schedule.LastGeneratedAt = ShiftNullable(schedule.LastGeneratedAt);
            schedule.CreatedAt = Shift(schedule.CreatedAt);
            schedule.SkippedDates = [.. schedule.SkippedDates.Select(Shift)];
        }

        foreach (var invoice in data.Invoices)
        {
            invoice.IssueDate = Shift(invoice.IssueDate);
            invoice.DueDate = Shift(invoice.DueDate);
            invoice.CreatedAt = Shift(invoice.CreatedAt);
            invoice.UpdatedAt = Shift(invoice.UpdatedAt);
        }

        foreach (var payment in data.Payments)
        {
            payment.Date = Shift(payment.Date);
            payment.CreatedAt = Shift(payment.CreatedAt);
        }

        foreach (var quote in data.Quotes)
        {
            quote.IssueDate = Shift(quote.IssueDate);
            quote.ValidUntil = Shift(quote.ValidUntil);
            quote.SentAt = ShiftNullable(quote.SentAt);
            quote.RespondedAt = ShiftNullable(quote.RespondedAt);
            quote.CreatedAt = Shift(quote.CreatedAt);
            quote.UpdatedAt = Shift(quote.UpdatedAt);
        }

        foreach (var rental in data.Rentals)
        {
            rental.StartDate = Shift(rental.StartDate);
            rental.DueDate = Shift(rental.DueDate);
            rental.ReturnDate = ShiftNullable(rental.ReturnDate);
            rental.CreatedAt = Shift(rental.CreatedAt);
            rental.UpdatedAt = Shift(rental.UpdatedAt);
        }

        foreach (var ret in data.Returns)
        {
            ret.ReturnDate = Shift(ret.ReturnDate);
            ret.CreatedAt = Shift(ret.CreatedAt);
        }

        foreach (var receipt in data.Receipts)
        {
            receipt.Date = Shift(receipt.Date);
            receipt.CreatedAt = Shift(receipt.CreatedAt);
        }

        foreach (var ld in data.LostDamaged)
        {
            ld.DateDiscovered = Shift(ld.DateDiscovered);
            ld.CreatedAt = Shift(ld.CreatedAt);
        }

        foreach (var sa in data.StockAdjustments)
            sa.Timestamp = Shift(sa.Timestamp);

        foreach (var st in data.StockTransfers)
        {
            st.TransferDate = Shift(st.TransferDate);
            st.CreatedAt = Shift(st.CreatedAt);
            st.CompletedAt = ShiftNullable(st.CompletedAt);
        }

        foreach (var po in data.PurchaseOrders)
        {
            po.OrderDate = Shift(po.OrderDate);
            po.ExpectedDeliveryDate = Shift(po.ExpectedDeliveryDate);
            po.CreatedAt = Shift(po.CreatedAt);
            po.UpdatedAt = Shift(po.UpdatedAt);
        }

        foreach (var ri in data.RecurringInvoices)
        {
            ri.StartDate = Shift(ri.StartDate);
            ri.EndDate = ShiftNullable(ri.EndDate);
            ri.NextInvoiceDate = Shift(ri.NextInvoiceDate);
            ri.CreatedAt = Shift(ri.CreatedAt);
            ri.LastGeneratedAt = ShiftNullable(ri.LastGeneratedAt);
        }

        foreach (var customer in data.Customers)
            customer.LastTransactionDate = ShiftNullable(customer.LastTransactionDate);

        foreach (var item in data.RentalInventory)
        {
            item.CreatedAt = Shift(item.CreatedAt);
            item.UpdatedAt = Shift(item.UpdatedAt);
        }

        foreach (var product in data.Products)
        {
            product.CreatedAt = Shift(product.CreatedAt);
            product.UpdatedAt = Shift(product.UpdatedAt);
        }

        foreach (var item in data.Inventory)
            item.LastUpdated = Shift(item.LastUpdated);

        foreach (var employee in data.Employees)
        {
            employee.StartDate = ShiftNullable(employee.StartDate);
            employee.EndDate = ShiftNullable(employee.EndDate);
            employee.CreatedAt = Shift(employee.CreatedAt);
            employee.UpdatedAt = Shift(employee.UpdatedAt);
        }

        // A CRA first-year share depends on the purchase date, so a moved asset takes the one for its new date.
        var ccaRates = CcaRateService.BuiltIn();
        foreach (var asset in data.Assets)
        {
            asset.PurchaseDate = Shift(asset.PurchaseDate);
            asset.DisposedDate = ShiftNullable(asset.DisposedDate);
            asset.TrackedFrom = ShiftNullable(asset.TrackedFrom);
            asset.CreatedAt = Shift(asset.CreatedAt);
            asset.UpdatedAt = Shift(asset.UpdatedAt);
            if (asset.FollowsCca && ccaRates != null)
                asset.FirstYearFactor = ccaRates.FirstYearFactorOn(asset.CcaClass!, asset.PurchaseDate);
        }

        // The wage expenses these produced were shifted above, so the runs move by the same offset or a run and its expense land on different days.
        foreach (var run in data.PayRuns)
        {
            run.PayDate = Shift(run.PayDate);
            run.PeriodStart = Shift(run.PeriodStart);
            run.PeriodEnd = Shift(run.PeriodEnd);
            run.CreatedAt = Shift(run.CreatedAt);
            run.ApprovedAt = ShiftNullable(run.ApprovedAt);
        }

        foreach (var entry in data.OwnerMoney)
        {
            entry.Date = Shift(entry.Date);
            entry.CreatedAt = Shift(entry.CreatedAt);
            entry.UpdatedAt = ShiftNullable(entry.UpdatedAt);
        }

        foreach (var loan in data.Loans)
        {
            loan.CreatedAt = Shift(loan.CreatedAt);
            loan.UpdatedAt = ShiftNullable(loan.UpdatedAt);
        }

        // Each payment's interest expense was shifted with the other expenses, so the entry moves by the same offset.
        foreach (var entry in data.LoanEntries)
        {
            entry.Date = Shift(entry.Date);
            entry.CreatedAt = Shift(entry.CreatedAt);
            entry.UpdatedAt = ShiftNullable(entry.UpdatedAt);
        }

        foreach (var trip in data.Trips)
        {
            trip.Date = Shift(trip.Date);
            trip.CreatedAt = Shift(trip.CreatedAt);
            trip.UpdatedAt = ShiftNullable(trip.UpdatedAt);
        }

        // A queued conversion waits for its record's rate, so it moves with the record.
        foreach (var entry in data.PendingConversions)
            entry.TransactionDate = Shift(entry.TransactionDate);
    }
}
