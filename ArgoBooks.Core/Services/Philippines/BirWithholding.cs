using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Philippines;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Philippines;

/// <summary>One payment a Philippine company kept expanded withholding tax back from.</summary>
public sealed record BirWithheldPayment(DateTime Date, string Reference, string SupplierId, string Atc, decimal Rate, decimal Base, decimal Tax, decimal Total)
{
    /// <summary>What the supplier is paid: the bill less the tax kept back for the BIR.</summary>
    public decimal Net => Total - Tax;
}

/// <summary>A payee as the 2307 and the alphalist name it: a registered name for a corporation, or last, first and middle name for a person.</summary>
public sealed record BirPayee(string SupplierId, string Tin, string Branch, string RegisteredName, string LastName, string FirstName, string MiddleName, string Address, string Zip)
{
    public bool IsIndividual => LastName.Length > 0;

    public string Name => IsIndividual ? string.Join(" ", new[] { $"{LastName},", FirstName, MiddleName }.Where(p => p.Length > 0)) : RegisteredName;

    public bool HasTin => Tin.Length == 9;

    /// <summary>The TIN as the 2307 prints it, with the branch code: 002-318-774-00000.</summary>
    public string TinText => HasTin ? BirBooks.FormatTin(Tin, Branch) : string.Empty;
}

/// <summary>One ATC on a payee's certificate: the income paid in each month of the quarter and the tax withheld.</summary>
public sealed record BirPayeeIncome(string Atc, string Nature, decimal Rate, decimal Month1, decimal Month2, decimal Month3, decimal Tax)
{
    public decimal Total => Month1 + Month2 + Month3;

    public decimal InMonth(int month) => month switch { 0 => Month1, 1 => Month2, _ => Month3 };
}

/// <summary>What a payee was paid in the quarter and the tax withheld, as its BIR Form 2307 shows.</summary>
public sealed record BirPayeeQuarter(BirPayee Payee, IReadOnlyList<BirPayeeIncome> Lines)
{
    public decimal Total => Lines.Sum(l => l.Total);

    public decimal Tax => Lines.Sum(l => l.Tax);
}

/// <summary>One ATC line of the 1601-EQ: the quarter's tax base, the rate and the tax withheld.</summary>
public sealed record BirAtcQuarter(string Atc, decimal Rate, decimal Base, decimal Tax);

/// <summary>The expanded withholding tax a Philippine company keeps back from what it pays its suppliers, under RR 2-98 Sec. 2.57.2 as amended.</summary>
public static class BirWithholding
{
    /// <summary>Whether the business keeps tax back from this supplier, with a code BIR lists.</summary>
    public static bool Withholds(Supplier? supplier) => supplier?.Philippines is { Withholds: true } ph && BirAtcs.Find(ph.Atc) != null;

    /// <summary>Whether the business withholds from any supplier, which makes it a withholding agent with monthly and quarterly returns.</summary>
    public static bool IsWithholdingAgent(CompanyData? data) =>
        BirPack.IsOn(data) && (data!.Suppliers.Any(Withholds) || data.Expenses.Any(e => e.BirEwt != null));

    // BIR takes the tax on the amount net of VAT: https://bir-cdn.bir.gov.ph/BIR/pdf/33892rmc%20no.%2023-2007.pdf
    /// <summary>The tax to keep back from a payment: the rate on the amount before VAT, to the centavo.</summary>
    public static BirExpenseWithholding Work(BirAtc atc, decimal total, decimal vat)
    {
        decimal amount = Cents((total - vat) * atc.BaseShare);
        return new BirExpenseWithholding { Atc = atc.Code, Rate = atc.Rate, Base = amount, Tax = Cents(amount * atc.Rate / 100m) };
    }

    /// <summary>The withholding to record on a payment as it is saved, or null when the company or supplier withholds none.</summary>
    public static BirExpenseWithholding? On(CompanyData data, Expense expense)
    {
        if (!BirPack.IsOn(data) || data.GetSupplier(expense.SupplierId ?? string.Empty) is not { } supplier || !Withholds(supplier))
            return null;
        BirExpenseWithholding work = Work(BirAtcs.Find(supplier.Philippines!.Atc)!, expense.Total, expense.TaxAmount);
        return work.Base > 0 ? work : null;
    }

    /// <summary>The creditable tax the customer withholds from an invoice, worked out from how the customer withholds, or null when it withholds none.</summary>
    public static BirSaleWithholding? Sale(CompanyData data, Invoice invoice)
    {
        if (data.Settings.Company.Philippines?.WithholdingCustomers.FirstOrDefault(w => w.CustomerId == invoice.CustomerId) is not { Percent: > 0 } customer)
            return null;
        decimal amount = Cents(invoice.Total - invoice.TaxAmount);
        return amount > 0 ? new BirSaleWithholding { Atc = customer.Atc ?? string.Empty, Rate = customer.Percent, Base = amount, Tax = Cents(amount * customer.Percent / 100m) } : null;
    }

    /// <summary>Fixes the customer's withholding on an invoice as it is saved, for a company that keeps BIR books.</summary>
    public static void StampSale(CompanyData data, Invoice invoice)
    {
        if (BirPack.IsOn(data))
            invoice.BirCwt = Sale(data, invoice);
    }

    /// <summary>Every payment with tax withheld from it between the two dates, oldest first, in pesos.</summary>
    public static IReadOnlyList<BirWithheldPayment> Payments(CompanyData data, DateTime from, DateTime to)
    {
        var pesos = new BirPesos();
        return
        [
            .. data.Expenses
                .Where(e => e.BirEwt is { Tax: > 0 } && e.Date.Date >= from.Date && e.Date.Date <= to.Date)
                .OrderBy(e => e.Date).ThenBy(e => e.ReferenceNumber, StringComparer.Ordinal)
                .Select(e => new BirWithheldPayment(e.Date.Date, string.IsNullOrWhiteSpace(e.ReferenceNumber) ? e.Id : e.ReferenceNumber, e.SupplierId ?? string.Empty,
                    e.BirEwt!.Atc, e.BirEwt.Rate, pesos.Of(e, e.BirEwt.Base), pesos.Of(e, e.BirEwt.Tax), pesos.Of(e, e.Total))),
        ];
    }

    public static BirPayee PayeeOf(CompanyData data, string supplierId)
    {
        Supplier? supplier = data.GetSupplier(supplierId);
        string digits = new((supplier?.TaxNumber ?? string.Empty).Where(char.IsAsciiDigit).ToArray());
        string tin = digits.Length >= 9 ? digits[..9] : string.Empty;
        string branch = digits.Length > 9 ? digits[9..] : "00000";
        SupplierPhilippines? ph = supplier?.Philippines;
        string last = ph?.LastName?.Trim() ?? string.Empty;
        string street = supplier?.Address.Street?.Trim() ?? string.Empty;
        string city = supplier?.Address.City?.Trim() ?? string.Empty;
        return new BirPayee(supplierId, tin, branch, last.Length > 0 ? string.Empty : supplier?.Name.Trim() ?? string.Empty,
            last, last.Length > 0 ? ph?.FirstName?.Trim() ?? string.Empty : string.Empty, last.Length > 0 ? ph?.MiddleName?.Trim() ?? string.Empty : string.Empty,
            string.Join(", ", new[] { street, city }.Where(p => p.Length > 0)), supplier?.Address.ZipCode?.Trim() ?? string.Empty);
    }

    /// <summary>The first day of the calendar quarter holding the date.</summary>
    public static DateTime QuarterOf(DateTime date) => new(date.Year, ((date.Month - 1) / 3 * 3) + 1, 1);

    public static decimal Cents(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}

/// <summary>A quarter of expanded withholding: each payee's certificate, the 1601-EQ's ATC lines and the tax withheld in each month.</summary>
public sealed class BirWithholdingQuarter
{
    public BirWithholdingQuarter(CompanyData data, DateTime quarterStart)
    {
        From = BirWithholding.QuarterOf(quarterStart);
        To = From.AddMonths(3).AddDays(-1);
        Payments = BirWithholding.Payments(data, From, To);
        Payees =
        [
            .. Payments.GroupBy(p => p.SupplierId)
                .Select(g => new BirPayeeQuarter(BirWithholding.PayeeOf(data, g.Key),
                [
                    .. g.GroupBy(p => (p.Atc, p.Rate)).OrderBy(a => a.Key.Atc, StringComparer.Ordinal).Select(a => new BirPayeeIncome(a.Key.Atc,
                        BirAtcs.Find(a.Key.Atc)?.Nature ?? a.Key.Atc, a.Key.Rate, InMonth(a, 0), InMonth(a, 1), InMonth(a, 2), a.Sum(p => p.Tax))),
                ]))
                .OrderBy(p => p.Payee.Name, StringComparer.OrdinalIgnoreCase),
        ];
        Atcs =
        [
            .. Payments.GroupBy(p => (p.Atc, p.Rate)).OrderBy(g => g.Key.Atc, StringComparer.Ordinal)
                .Select(g => new BirAtcQuarter(g.Key.Atc, g.Key.Rate, g.Sum(p => p.Base), g.Sum(p => p.Tax))),
        ];
    }

    public DateTime From { get; }
    public DateTime To { get; }
    public IReadOnlyList<BirWithheldPayment> Payments { get; }
    public IReadOnlyList<BirPayeeQuarter> Payees { get; }
    public IReadOnlyList<BirAtcQuarter> Atcs { get; }

    public decimal Tax => Payments.Sum(p => p.Tax);

    /// <summary>The first day of the quarter's month, counting from 0.</summary>
    public DateTime Month(int month) => From.AddMonths(month);

    /// <summary>The tax withheld in one month of the quarter, counting from 0, which that month's 0619-E pays for the first two.</summary>
    public decimal TaxIn(int month) => Payments.Where(p => p.Date.Month == Month(month).Month).Sum(p => p.Tax);

    private decimal InMonth(IEnumerable<BirWithheldPayment> payments, int month) => payments.Where(p => p.Date.Month == Month(month).Month).Sum(p => p.Base);
}
