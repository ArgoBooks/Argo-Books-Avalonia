using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>Drafts the description of errors a GST F7 asks for, in English as IRAS takes it, from the records of the period entered after the return was filed.</summary>
public static class SingaporeErrorDescription
{
    /// <summary>The characters myTax Portal refuses in the description.</summary>
    private static readonly char[] Refused = ['$', '%', ':'];

    public static string Draft(CompanyData data, SalesTaxFiling filing, SalesTaxPeriods.Period period)
    {
        bool Late(Transaction t) => t.Date.Date >= period.Start && t.Date.Date <= period.End && t.CreatedAt > filing.CreatedAt;
        CultureInfo english = CultureInfo.GetCultureInfo("en-SG");
        string Day(DateTime date) => date.ToString("d MMM yyyy", english);
        string Reference(Transaction t) => string.IsNullOrWhiteSpace(t.ReferenceNumber) ? t.Description : t.ReferenceNumber;

        var sentences = new List<string>();
        foreach (Expense purchase in data.Expenses.Where(Late).OrderBy(e => e.Date))
        {
            string supplier = data.Suppliers.FirstOrDefault(s => s.Id == purchase.SupplierId)?.Name ?? purchase.Description;
            sentences.Add($"Purchase invoice {Reference(purchase)} from {supplier} dated {Day(purchase.Date)} was entered in the books after the return was filed, so its input tax was not claimed.");
        }

        foreach (Revenue sale in data.Revenues.Where(Late).OrderBy(r => r.Date))
        {
            string customer = data.Customers.FirstOrDefault(c => c.Id == sale.CustomerId)?.Name ?? sale.Description;
            sentences.Add($"Sales invoice {Reference(sale)} to {customer} dated {Day(sale.Date)} was entered in the books after the return was filed, so its output tax was not reported.");
        }

        string text = string.Join(" ", sentences);
        return new string(text.Where(c => !Refused.Contains(c)).ToArray());
    }
}
