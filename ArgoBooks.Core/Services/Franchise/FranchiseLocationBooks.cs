using System.Security.Cryptography;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Franchise;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.Franchise;

/// <summary>A location's side of the system: what sending a month's report does to its books, the lock on a month once sent, and the corrected report.</summary>
public static class FranchiseLocationBooks
{
    /// <summary>The month's report as it stands in the books now, numbered as a correction when an earlier one went to head office.</summary>
    public static MonthlyReport ReportToSend(CompanyData data, FranchiseLink link, DateTime month)
    {
        var report = MonthlyReportBuilder.Build(data, link, month);
        if (SentFor(link, month) is { } earlier)
            report.Correction = earlier.Correction + 1;
        return report;
    }

    public static SentReport? SentFor(FranchiseLink link, DateTime month) =>
        link.Sent.FirstOrDefault(s => s.Month.Year == month.Year && s.Month.Month == month.Month);

    /// <summary>Whether the date falls in a month whose report has gone to head office and has not been opened for a correction.</summary>
    public static bool IsLocked(FranchiseLink? link, DateTime date) =>
        link != null && SentFor(link, date) is { Reopened: false };

    /// <summary>A hash of the figures a report carries, so a change to the month's records after it is sent can be told apart.</summary>
    public static string Fingerprint(MonthlyReport report)
    {
        var text = new StringBuilder();
        foreach (var line in report.Sales.Concat(report.ProfitAndLoss))
            text.Append(line.Account).Append('=').Append(line.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
        text.Append("refunds=").Append(report.Refunds.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    /// <summary>Each locked month's fingerprint as the books stand now, for the guard that keeps them as they were sent.</summary>
    public static Dictionary<DateTime, string> LockedFingerprints(CompanyData data)
    {
        var result = new Dictionary<DateTime, string>();
        if (data.Settings.Company.Franchise is not { } link)
            return result;
        foreach (var sent in link.Sent.Where(s => !s.Reopened))
            result[sent.Month] = Fingerprint(AsSent(data, link, sent));
        return result;
    }

    /// <summary>Whether a sent month's records no longer give the figures that went to head office.</summary>
    public static bool NeedsCorrection(CompanyData data, FranchiseLink link, SentReport sent) =>
        sent.Fingerprint.Length > 0 && Fingerprint(AsSent(data, link, sent)) != sent.Fingerprint;

    // A newer template can add accounts or change rates, so a sent month is rebuilt under the version it went with.
    private static MonthlyReport AsSent(CompanyData data, FranchiseLink link, SentReport sent) =>
        MonthlyReportBuilder.Build(data, link, link.TermsFor(sent.TemplateVersion), sent.Month);

    /// <summary>Opens a sent month so its records can be changed, ahead of a corrected report.</summary>
    public static void Reopen(FranchiseLink link, DateTime month)
    {
        if (SentFor(link, month) is { } sent)
            sent.Reopened = true;
    }

    /// <summary>Records that the report went: the month locks, and the fee payment is booked as an expense to head office on the payment date, replacing the one for an earlier report of the same month.</summary>
    public static SentReport RecordSent(CompanyData data, FranchiseLink link, MonthlyReport report, ReportDelivery delivery, DateTime now)
    {
        var earlier = SentFor(link, report.Month);
        if (earlier?.ExpenseId != null)
            data.Expenses.RemoveAll(e => e.Id == earlier.ExpenseId);
        link.Sent.RemoveAll(s => s.Month.Year == report.Month.Year && s.Month.Month == report.Month.Month);
        report.SentAt ??= now;
        var expense = FeeExpense(data, link, report);
        var sent = new SentReport
        {
            Month = report.Month, SentAt = now, Delivery = delivery, Total = report.Total, GrossSales = report.GrossSales,
            ExpenseId = expense?.Id, Fingerprint = Fingerprint(report), Correction = report.Correction, TemplateVersion = report.TemplateVersion
        };
        link.Sent.Add(sent);
        data.InvalidateLookupCaches();
        return sent;
    }

    /// <summary>The month's fees as one purchase from head office, a line on each fee's account, with the GST, HST or GST and QST the statement shows so it can be claimed back.</summary>
    public static Expense? FeeExpense(CompanyData data, FranchiseLink link, MonthlyReport report)
    {
        var fees = report.Fees.Where(f => f.Amount != 0m).ToList();
        if (fees.Count == 0)
            return null;
        var supplier = HeadOfficeSupplier(data, link.Template.HeadOffice);
        var date = report.PaymentDate;
        var currency = string.IsNullOrEmpty(data.Settings.Localization.Currency) ? "CAD" : data.Settings.Localization.Currency;
        var code = HeadOfficeBooks.FeeCodeFor(link.Province, report.Month);
        var catalog = new TaxCodeCatalog(data);
        var resolved = catalog.Resolve(code, report.Month);
        var description = $"{link.Template.SystemName} franchise fees, {report.Month:MMMM yyyy}";
        var expense = TransactionFactory.CreateExpense(data, new TransactionDraft(date, description, report.FeesBeforeTax, supplier.Id, null, currency));
        expense.LineItems = fees.Select(f => new LineItem
        {
            ProductId = FeeItem(data, f).Id, Description = f.Name, Quantity = 1, UnitPrice = f.Amount,
            TaxCodeId = f.SalesTaxApplies ? code : "CA:none"
        }).ToList();
        expense.SupplyPlace = new SupplyPlace { Country = "CA", Region = link.Province };
        expense.TaxCodeId = resolved == null ? null : code;
        var taxed = fees.Where(f => f.SalesTaxApplies).Sum(f => f.Amount);
        expense.TaxParts = resolved == null ? [] : MatchStatement(TaxPartMath.Compute(resolved, taxed, false), report);
        expense.TaxAmount = TaxPartMath.Tax(expense.TaxParts);
        expense.TaxRate = taxed == 0m ? 0m : Math.Round(expense.TaxAmount / taxed * 100m, 4);
        expense.Total = report.FeesBeforeTax + expense.TaxAmount;
        expense.DueDate = date;
        expense.PaidDate = date;
        expense.PaymentMethod = link.Agreement.Collection == FeeCollection.PreAuthorizedDebit ? PaymentMethod.BankTransfer : PaymentMethod.Other;
        expense.ReferenceNumber = $"Report {report.Location}-{report.Month:yyyy-MM}";
        expense.Notes = link.Agreement.Collection == FeeCollection.PreAuthorizedDebit
            ? $"Pre-authorized debit{(link.Agreement.AccountEnding is { } ending ? " from the account ending " + ending : string.Empty)}"
            : "Paid by transfer";
        UsdConversion.Apply(data, expense, UsdConversion.CachedRate(currency, date));
        data.Expenses.Add(expense);
        return expense;
    }

    // Each part takes the statement's own amount for it, so the purchase's tax is the same cent for cent as what was debited.
    private static List<RecordedTaxPart> MatchStatement(List<RecordedTaxPart> parts, MonthlyReport report)
    {
        if (report.Taxes.Count == parts.Count)
        {
            for (var i = 0; i < parts.Count; i++)
                parts[i].Amount = report.Taxes[i].Amount;
        }
        else if (parts.Count > 0)
        {
            return TaxPartMath.ScaleTo(parts, report.SalesTax);
        }
        return parts;
    }

    /// <summary>Head office as a supplier in the location's books, added the first time.</summary>
    public static Supplier HeadOfficeSupplier(CompanyData data, FranchiseHeadOffice office)
    {
        var supplier = data.Suppliers.FirstOrDefault(s => string.Equals(s.Name, office.LegalName, StringComparison.OrdinalIgnoreCase));
        if (supplier != null)
            return supplier;
        supplier = new Supplier
        {
            Id = new IdGenerator(data).NextSupplierId(),
            Name = office.LegalName,
            Email = office.ReportsEmail,
            Phone = office.Phone ?? string.Empty,
            Address = new Address { Street = office.Address.FirstOrDefault() ?? string.Empty, Country = "CA" },
            TaxNumber = office.GstNumber ?? string.Empty,
            Notes = "Franchise head office"
        };
        data.Suppliers.Add(supplier);
        return supplier;
    }

    private static Product FeeItem(CompanyData data, FeeLine fee)
    {
        var category = data.Categories.FirstOrDefault(c => c.FranchiseAccount == fee.Account);
        var product = data.Products.FirstOrDefault(p => p.Type == CategoryType.Expense && p.CategoryId == category?.Id && p.Name == fee.Name);
        if (product != null)
            return product;
        product = new Product { Id = new IdGenerator(data).NextProductId(), Name = fee.Name, CategoryId = category?.Id, Type = CategoryType.Expense, ItemType = "Service" };
        data.Products.Add(product);
        return product;
    }
}
