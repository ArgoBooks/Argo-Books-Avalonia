using System.Globalization;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Contractors;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.Contractors;

/// <summary>Something on a contractor's line that the ATO asks for and the supplier form doesn't have yet.</summary>
public enum TaxablePaymentsFlag
{
    NoAbn,
    BadAbn,
    NoAddress,
    NoSurname
}

/// <summary>Builds Australia's taxable payments annual report from the expenses paid to contractors.</summary>
public static class TaxablePaymentsService
{
    private const string Currency = "AUD";

    /// <summary>How the ATO names a financial year, such as 2025-26 for the year ending 30 June 2026.</summary>
    public static string YearLabel(int yearEnding) =>
        string.Create(CultureInfo.InvariantCulture, $"{yearEnding - 1}-{yearEnding % 100:00}");

    /// <summary>1 July to 30 June, whatever financial year the company set for its own books.</summary>
    public static (DateTime Start, DateTime End) Period(int yearEnding) =>
        (new DateTime(yearEnding - 1, 7, 1), new DateTime(yearEnding, 6, 30));

    /// <summary>The calendar year the financial year holding <paramref name="date"/> ends in.</summary>
    public static int YearEndingOf(DateTime date) => date.Month >= 7 ? date.Year + 1 : date.Year;

    /// <summary>The form takes whole dollars with no cents, so the cents are dropped.</summary>
    public static decimal WholeDollars(decimal amount) => Math.Truncate(amount);

    /// <summary>The company's ABN: the one typed for this report, else the number on its GST registration.</summary>
    public static string PayerAbn(CompanyData data)
    {
        var typed = ContractorDetails.NormalizeAbn(data.Settings.Company.Abn);
        return typed.Length > 0
            ? typed
            : ContractorDetails.NormalizeAbn(SalesTaxRegistrations.ForAgency(data, "au-ato")?.Number);
    }

    /// <summary>Assembles the report, with one line for each contractor paid in the financial year.</summary>
    public static TaxablePaymentsReport Build(CompanyData data, int yearEnding)
    {
        ArgumentNullException.ThrowIfNull(data);

        var company = data.Settings.Company;
        var (start, end) = Period(yearEnding);

        var report = new TaxablePaymentsReport
        {
            YearEnding = yearEnding,
            Start = start,
            End = end,
            PayerName = company.Name,
            PayerAbn = PayerAbn(data),
            PayerAddress = new Models.Common.Address
            {
                Street = company.Address ?? string.Empty,
                City = company.City ?? string.Empty,
                State = company.ProvinceState ?? string.Empty,
                ZipCode = company.PostalCode ?? string.Empty,
                Country = company.Country ?? string.Empty,
            },
            ContactName = company.PayrollContactName ?? string.Empty,
            ContactPhone = company.PayrollContactPhone ?? company.Phone ?? string.Empty,
        };

        var contractors = data.Suppliers.Where(s => s.IsContractor).ToList();
        var ids = contractors.Select(s => s.Id).ToHashSet();
        var sums = new Dictionary<string, (decimal Gross, decimal Gst, int Pending)>();

        foreach (var (expense, gross, gst) in Payments(data, ids, InYear(yearEnding)))
        {
            var id = expense.SupplierId!;
            sums.TryGetValue(id, out var sum);
            sums[id] = gross is { } g && gst is { } t
                ? (sum.Gross + g, sum.Gst + t, sum.Pending)
                : (sum.Gross, sum.Gst, sum.Pending + 1);
        }

        foreach (var supplier in contractors)
        {
            if (!sums.TryGetValue(supplier.Id, out var sum)) continue;

            var payee = new TaxablePaymentsPayee
            {
                SupplierId = supplier.Id,
                Kind = supplier.ContractorKind,
                DisplayName = ContractorDetails.DisplayName(supplier),
                Abn = ContractorDetails.NormalizeAbn(supplier.TaxNumber),
                Address = supplier.Address,
                Phone = supplier.Phone,
                GrossPaid = WholeDollars(sum.Gross),
                Gst = WholeDollars(sum.Gst),
                PendingPayments = sum.Pending,
            };

            if (supplier.ContractorKind == ContractorKind.Person)
            {
                payee.GivenName = supplier.TaxGivenName;
                payee.Surname = supplier.TaxSurname;
            }
            else
            {
                payee.BusinessName = ContractorDetails.LegalName(supplier);
            }

            // A refund for work paid in an earlier year can take this year below zero, and the ATO's form has no place for that.
            if (sum.Pending == 0 && payee.GrossPaid < 0)
                report.RefundedMoreThanPaid.Add(payee);
            else if (payee.GrossPaid > 0 || sum.Pending > 0)
                report.Payees.Add(payee);
        }

        report.Payees = report.Payees
            .OrderBy(p => p.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        report.RefundedMoreThanPaid = report.RefundedMoreThanPaid
            .OrderBy(p => p.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        return report;
    }

    /// <summary>The financial years with a payment to a contractor, newest first.</summary>
    public static List<int> Years(CompanyData data)
    {
        var ids = data.Suppliers.Where(s => s.IsContractor).Select(s => s.Id).ToHashSet();

        return ContractorTotals.PaidTo(data, ids, _ => true)
            .Select(e => YearEndingOf(e.CashDate!.Value))
            .Distinct()
            .OrderByDescending(y => y)
            .ToList();
    }

    /// <summary>The distinct dates of contractor payments in the year that wait on an exchange rate.</summary>
    public static List<DateTime> PendingDates(CompanyData data, int yearEnding)
    {
        var ids = data.Suppliers.Where(s => s.IsContractor).Select(s => s.Id).ToHashSet();

        return Payments(data, ids, InYear(yearEnding))
            .Where(p => p.Gross == null || p.Gst == null)
            .Select(p => p.Expense.CashDate!.Value.Date)
            .Distinct()
            .OrderBy(d => d)
            .ToList();
    }

    /// <summary>What the ATO asks for on this contractor's line that is still missing or doesn't look right.</summary>
    public static List<TaxablePaymentsFlag> Flags(TaxablePaymentsPayee payee)
    {
        ArgumentNullException.ThrowIfNull(payee);

        var flags = new List<TaxablePaymentsFlag>();

        switch (ContractorDetails.CheckAbn(payee.Abn))
        {
            case TaxNumberIssue.Missing:
                flags.Add(TaxablePaymentsFlag.NoAbn);
                break;
            case TaxNumberIssue.BadAbn:
                flags.Add(TaxablePaymentsFlag.BadAbn);
                break;
        }

        var a = payee.Address;
        if (string.IsNullOrWhiteSpace(a.Street) || string.IsNullOrWhiteSpace(a.City)
            || string.IsNullOrWhiteSpace(a.State) || string.IsNullOrWhiteSpace(a.ZipCode))
        {
            flags.Add(TaxablePaymentsFlag.NoAddress);
        }

        if (payee.IsPerson && string.IsNullOrWhiteSpace(payee.Surname))
        {
            flags.Add(TaxablePaymentsFlag.NoSurname);
        }

        return flags;
    }

    /// <summary>A person's first given name and any others, split the way the form asks for them.</summary>
    public static (string First, string Others) GivenNames(string givenName)
    {
        var parts = givenName.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length switch
        {
            0 => (string.Empty, string.Empty),
            1 => (parts[0], string.Empty),
            _ => (parts[0], parts[1])
        };
    }

    /// <summary>The business name on a contractor's line, which for a person with no name on the supplier form is their supplier name, so the line still says who was paid.</summary>
    public static string BusinessName(TaxablePaymentsPayee payee)
    {
        ArgumentNullException.ThrowIfNull(payee);

        if (!payee.IsPerson) return payee.BusinessName;
        return string.IsNullOrWhiteSpace(payee.GivenName) && string.IsNullOrWhiteSpace(payee.Surname)
            ? payee.DisplayName
            : string.Empty;
    }

    /// <summary>The report's lines as a spreadsheet, one row per contractor, with amounts in whole dollars.</summary>
    public static string Csv(TaxablePaymentsReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var sb = new StringBuilder();
        sb.AppendLine("ABN,Payee type,Business name,Surname,First given name,Other given names,Street address,Suburb or town,State,Postcode,Phone,Gross amount paid,Total GST,Total tax withheld where ABN not quoted");

        foreach (var p in report.Payees)
        {
            var (first, others) = p.IsPerson ? GivenNames(p.GivenName) : (string.Empty, string.Empty);
            string[] row =
            [
                p.Abn.Length == 11 ? ContractorDetails.FormatAbn(p.Abn) : p.Abn,
                p.IsPerson ? "Individual" : "Business",
                BusinessName(p),
                p.IsPerson ? p.Surname : string.Empty,
                first,
                others,
                p.Address.Street,
                p.Address.City,
                p.Address.State,
                p.Address.ZipCode,
                LocalPhone(p.Phone),
                Whole(p.GrossPaid),
                Whole(p.Gst),
                Whole(p.TaxWithheld),
            ];
            sb.AppendLine(string.Join(",", row.Select(CsvWriter.QuoteField)));
        }

        return sb.ToString();
    }

    /// <summary>The ATO writes a phone number in its Australian form, so +61 becomes a leading 0.</summary>
    public static string LocalPhone(string phone)
    {
        var trimmed = phone.Trim();
        return trimmed.StartsWith("+61", StringComparison.Ordinal) ? "0" + trimmed[3..].TrimStart() : trimmed;
    }

    /// <summary>The name a saved report file gets, such as TPAR-2025-26.pdf.</summary>
    public static string FileName(int yearEnding, string extension) => $"TPAR-{YearLabel(yearEnding)}.{extension}";

    private static string Whole(decimal amount) => amount.ToString("0", CultureInfo.InvariantCulture);

    private static Func<Expense, bool> InYear(int yearEnding)
    {
        var (start, end) = Period(yearEnding);
        return e => e.CashDate!.Value.Date >= start && e.CashDate.Value.Date <= end;
    }

    // An amount is null while a foreign payment has no exchange rate for its day.
    private static IEnumerable<(Expense Expense, decimal? Gross, decimal? Gst)> Payments(
        CompanyData data, HashSet<string> contractorIds, Func<Expense, bool> inScope)
    {
        foreach (var e in ContractorTotals.PaidTo(data, contractorIds, inScope))
        {
            var date = e.CashDate!.Value;
            yield return (e,
                DisplayCurrency.FromNative(e.Total, e.OriginalCurrency, Currency, date),
                DisplayCurrency.FromNative(e.TaxAmount, e.OriginalCurrency, Currency, date));
        }
    }
}
