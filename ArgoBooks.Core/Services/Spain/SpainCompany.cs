using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Corrections;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Spain;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Spain;

/// <summary>What a Spanish company's IRPF withholding and returns depend on: its NIF, how it pays income tax and the rate its customers withhold.</summary>
public static class SpainCompany
{
    /// <summary>The rate business customers withhold from a professional's invoices (RIRPF article 95.1).</summary>
    public const decimal StandardIrpfRate = 15m;

    /// <summary>The rate in a new professional's start year and the two after it.</summary>
    public const decimal NewProfessionalIrpfRate = 7m;

    /// <summary>The rate a tenant withholds from the rent of business premises (RIRPF article 100).</summary>
    public const decimal RentIrpfRate = 19m;

    private const string Letters = "TRWAGMYFPDXBNJZSQVHLCKE";

    public static bool Is(CompanyData? data) => Is(data?.Settings.Company.Country);

    public static bool Is(string? country) => Data.Countries.Find(country)?.Code == "ES";

    /// <summary>The company's NIF, kept as its tax registration's number, without the ES an EU VAT number adds.</summary>
    public static string? Nif(CompanyData data)
    {
        var number = EInvoiceSettingsDraft.HomeRegistration(data)?.Number?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(number))
            return null;
        return number.StartsWith("ES", StringComparison.Ordinal) && number.Length == 11 ? number[2..] : number;
    }

    /// <summary>True for an autónomo, who files Modelo 130; false for a company.</summary>
    public static bool IsAutonomo(CompanyData data) => Details(data).IncomeTax != SpainIncomeTax.Company;

    public static CompanySpain Details(CompanyData data) => data.Settings.Company.Spain ?? new CompanySpain();

    /// <summary>The rate customers withhold from an invoice issued on this day, or null when the business is no professional.</summary>
    public static decimal? IrpfRate(CompanyData data, DateTime issueDate)
    {
        var spain = Details(data);
        if (!spain.Professional || spain.IncomeTax == SpainIncomeTax.Company)
            return null;
        return NewRateUntil(spain) is { } until && issueDate.Date <= until ? NewProfessionalIrpfRate : StandardIrpfRate;
    }

    /// <summary>The last day the 7% rate applies: the end of the second year after the start year.</summary>
    public static DateTime? NewRateUntil(CompanySpain spain) =>
        spain.NewProfessional && spain.ActivityStart is { } start ? new DateTime(start.Year + 2, 12, 31) : null;

    /// <summary>The name the AEAT knows a customer by: the company's name for a business, otherwise the person's.</summary>
    public static string PartyName(Customer? customer) =>
        string.IsNullOrWhiteSpace(customer?.CompanyName) ? customer?.Name ?? string.Empty : customer.CompanyName.Trim();

    /// <summary>True when the customer withholds IRPF from the company's invoices.</summary>
    public static bool Withholds(Customer? customer) => customer?.Spain?.WithholdsIrpf == true;

    /// <summary>The IRPF the customer withholds from this invoice, or null when none is withheld.</summary>
    public static InvoiceSpain? Withholding(CompanyData data, Invoice invoice)
    {
        if (!Withholds(data.GetCustomer(invoice.CustomerId)) || IrpfRate(data, invoice.IssueDate) is not { } rate)
            return null;
        var taxBase = NetBase(invoice);
        return new InvoiceSpain { IrpfRate = rate, IrpfBase = taxBase, IrpfAmount = Withheld(taxBase, rate) };
    }

    /// <summary>The invoice's base before IVA, after its discount, fee and shipping, which IRPF and the returns are worked on.</summary>
    public static decimal NetBase(Invoice invoice) => invoice.Total - Math.Max(0m, invoice.SecurityDeposit) - invoice.TaxAmount;

    public static decimal Withheld(decimal taxBase, decimal rate) => Math.Round(taxBase * rate / 100m, 2, MidpointRounding.AwayFromZero);

    /// <summary>What the customer withholds from the invoice without and with the rectificativa: the rate on the base each leaves.</summary>
    public static (decimal Before, decimal After) WithholdingAcross(CompanyData data, Invoice invoice, CorrectionNote note)
    {
        if (invoice.Spain is not { IrpfAmount: > 0 } irpf)
            return (0m, 0m);
        var before = irpf.IrpfAmount + IssuedChanges(data, invoice, leaveOut: note.Id);
        var after = CorrectionFigures.For(data, invoice, note).After.Net;
        return (before, after > 0 ? Withheld(after, irpf.IrpfRate) : 0m);
    }

    /// <summary>How much the rectificativa moves the customer's withholding.</summary>
    public static decimal IrpfChange(CompanyData data, Invoice invoice, CorrectionNote note)
    {
        var (before, after) = WithholdingAcross(data, invoice, note);
        return after - before;
    }

    /// <summary>Writes onto the invoice what its issued rectificativas took off or added to the withholding.</summary>
    public static void RefreshWithholding(CompanyData data, Invoice invoice)
    {
        if (invoice.Spain is { } spain)
            spain.IrpfCorrected = IssuedChanges(data, invoice, leaveOut: null);
    }

    private static decimal IssuedChanges(CompanyData data, Invoice invoice, string? leaveOut) =>
        CorrectionNotes.For(data, invoice.Id).Where(n => n.Status == CorrectionNoteStatus.Issued && n.Id != leaveOut).Sum(n => n.IrpfChange);

    /// <summary>What the customer pays: the invoice total less the IRPF they withhold and pay to the AEAT.</summary>
    public static decimal AmountToPay(Invoice invoice) => invoice.Total - (invoice.Spain?.Withheld ?? 0m);

    /// <summary>True when the text is a Spanish NIF, NIE or CIF whose check character is right.</summary>
    public static bool IsValidNif(string? text)
    {
        var nif = text?.Trim().ToUpperInvariant().Replace("-", "").Replace(" ", "");
        if (nif is not { Length: 9 })
            return false;
        var first = nif[0];
        if (char.IsAsciiDigit(first) || first is 'X' or 'Y' or 'Z')
        {
            var digits = (first switch { 'X' => "0", 'Y' => "1", 'Z' => "2", _ => first.ToString() }) + nif[1..8];
            return digits.All(char.IsAsciiDigit) && Letters[(int)(long.Parse(digits) % 23)] == nif[8];
        }
        if (!nif[1..8].All(char.IsAsciiDigit))
            return false;
        var sum = 0;
        for (var i = 1; i <= 7; i++)
        {
            var digit = nif[i] - '0';
            sum += i % 2 == 1 ? digit * 2 / 10 + digit * 2 % 10 : digit;
        }
        var control = (10 - sum % 10) % 10;
        return nif[8] == (char)('0' + control) || nif[8] == "JABCDEFGHI"[control];
    }

    /// <summary>The two-digit province code of a Spanish address, as Modelo 347 writes it.</summary>
    public static string ProvinceCode(string? postalCode) =>
        postalCode?.Trim() is { Length: 5 } code && code.All(char.IsAsciiDigit) ? code[..2] : "99";
}
