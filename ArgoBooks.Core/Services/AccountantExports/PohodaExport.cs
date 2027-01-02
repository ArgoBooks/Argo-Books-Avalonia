using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Services.Czech;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.AccountantExports;

/// <summary>The kinds of record a POHODA file can carry.</summary>
[Flags]
public enum PohodaParts
{
    None = 0,
    IssuedInvoices = 1,
    ReceivedInvoices = 2,
    Bank = 4,
    Contacts = 8,
    All = IssuedInvoices | ReceivedInvoices | Bank | Contacts
}

/// <summary>A customer or supplier as POHODA's address book and a document's partner read it.</summary>
public sealed record PohodaContact(
    string Id,
    string Company,
    string? Name,
    string? Street,
    string? City,
    string? Zip,
    string? Country,
    string? Ico,
    string? Dic,
    string? Phone,
    string? Email,
    string? Web,
    bool IsCustomer,
    bool IsSupplier);

/// <summary>A line of a POHODA invoice, in the document's currency: the price without VAT and the VAT, which together make the line's total.</summary>
public sealed record PohodaItem(
    string Text,
    decimal Quantity,
    string? Unit,
    decimal UnitPrice,
    bool PricesIncludeVat,
    decimal Percent,
    decimal Price,
    decimal Vat,
    bool ReverseCharge,
    bool LeftOutOfVat,
    string? Note)
{
    public decimal Total => Price + Vat;
}

/// <summary>An issued or received invoice as POHODA imports it into Vydané faktury or Přijaté faktury.</summary>
public sealed record PohodaInvoice(
    string Id,
    bool Issued,
    string? Number,
    string? OriginalDocument,
    string? VariableSymbol,
    DateTime Date,
    DateTime TaxDate,
    DateTime? DueDate,
    string Text,
    PohodaContact? Partner,
    string PaymentType,
    string? ForeignCurrency,
    decimal Rate,
    IReadOnlyList<PohodaItem> Items,
    string? Note)
{
    public decimal Total => Items.Sum(i => i.Total);

    public decimal Vat => Items.Sum(i => i.Vat);
}

/// <summary>Money into or out of the bank account, in Czech crowns, as POHODA imports it into Banka.</summary>
public sealed record PohodaMovement(
    string Id,
    bool MoneyIn,
    DateTime Date,
    decimal Amount,
    string? VariableSymbol,
    string Text,
    PohodaContact? Partner,
    string? Note);

/// <summary>A period's records for POHODA, ready to write.</summary>
public sealed record PohodaExport(
    IReadOnlyList<PohodaInvoice> Issued,
    IReadOnlyList<PohodaInvoice> Received,
    IReadOnlyList<PohodaMovement> Movements,
    IReadOnlyList<PohodaContact> Contacts,
    bool VatPayer,
    int WaitingForRates)
{
    /// <summary>How many records the file holds when it carries these parts.</summary>
    public int Count(PohodaParts parts) =>
        (parts.HasFlag(PohodaParts.IssuedInvoices) ? Issued.Count : 0)
        + (parts.HasFlag(PohodaParts.ReceivedInvoices) ? Received.Count : 0)
        + (parts.HasFlag(PohodaParts.Bank) ? Movements.Count : 0)
        + (parts.HasFlag(PohodaParts.Contacts) ? Contacts.Count : 0);
}

/// <summary>The parts of a financial year a Czech VAT payer can export on their own: the months or quarters of its VAT returns.</summary>
public static class PohodaPeriods
{
    /// <summary>The VAT return periods inside the year, oldest first, with the frequency that names them; none for a business that is not a VAT payer.</summary>
    public static (SalesTaxFrequency Frequency, IReadOnlyList<SalesTaxPeriods.Period> Periods) ReturnPeriods(CompanyData data, DateTime yearStart, DateTime yearEnd)
    {
        var registration = SalesTaxRegistrations.Of(data).FirstOrDefault(r => r.IsHome && !r.IsOss && r.AgencyId == CzechIds.VatAgencyId);
        if (registration is not { Frequency: SalesTaxFrequency.Monthly or SalesTaxFrequency.Quarterly })
            return (SalesTaxFrequency.Yearly, []);

        var periods = SalesTaxPeriods.Between(yearStart.Date, yearEnd.Date, registration.Frequency, registration.YearStartMonth)
            .Select(p => p with { Start = p.Start < yearStart.Date ? yearStart.Date : p.Start, End = p.End > yearEnd.Date ? yearEnd.Date : p.End })
            .OrderBy(p => p.Start)
            .ToList();
        return (registration.Frequency, periods);
    }
}
