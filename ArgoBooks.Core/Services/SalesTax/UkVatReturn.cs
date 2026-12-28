using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>Where an amount goes on a UK VAT return: a sale, an ordinary purchase, or VAT the business charges itself.</summary>
public enum UkVatEntryKind
{
    Sale,
    Purchase,
    InternationalReverseCharge,
    DomesticReverseCharge,
    PostponedImportVat
}

/// <summary>One amount for a UK VAT return in pounds: Net is the value before VAT, Vat the VAT on it, and Claimed the VAT reclaimed on a purchase; a refund is negative.</summary>
public sealed record UkVatEntry(UkVatEntryKind Kind, decimal Net, decimal Vat, decimal Claimed = 0m);

/// <summary>A Flat Rate Scheme period: the VAT-inclusive turnover and the VAT the flat rate puts on it.</summary>
public sealed record UkFlatRate(decimal Turnover, decimal Vat);

/// <summary>The nine boxes of a UK VAT return, as Making Tax Digital sends them to HMRC; Box 5 is always positive, and IsRepayment says HMRC owes it.</summary>
public sealed record UkVatReturn(
    decimal Box1,
    decimal Box2,
    decimal Box3,
    decimal Box4,
    decimal Box5,
    decimal Box6,
    decimal Box7,
    decimal Box8,
    decimal Box9,
    bool IsRepayment,
    bool Pending = false)
{
    /// <summary>The nine boxes from a period's amounts (HMRC VAT Notice 700/12); boxes 2, 8 and 9 cover Northern Ireland's trade in goods with the EU, so a business in Great Britain leaves them at 0.</summary>
    public static UkVatReturn Work(IEnumerable<UkVatEntry> entries, UkFlatRate? flatRate = null)
    {
        List<UkVatEntry> all = entries.ToList();
        bool SelfCharged(UkVatEntry e) => e.Kind is UkVatEntryKind.InternationalReverseCharge or UkVatEntryKind.DomesticReverseCharge
            or UkVatEntryKind.PostponedImportVat;

        decimal box1 = TaxPartMath.Round((flatRate?.Vat ?? all.Where(e => e.Kind == UkVatEntryKind.Sale).Sum(e => e.Vat)) + all.Where(SelfCharged).Sum(e => e.Vat));
        decimal box2 = 0m;
        decimal box3 = box1 + box2;
        decimal box4 = TaxPartMath.Round(all.Where(e => e.Kind != UkVatEntryKind.Sale).Sum(e => e.Claimed));
        // Services bought from abroad count as both a supply and a purchase, while imported goods and domestic reverse charge count only as purchases.
        decimal box6 = (flatRate?.Turnover ?? all.Where(e => e.Kind == UkVatEntryKind.Sale).Sum(e => e.Net))
                       + all.Where(e => e.Kind == UkVatEntryKind.InternationalReverseCharge).Sum(e => e.Net);
        // A Flat Rate Scheme business only reclaims VAT on some purchases, such as capital goods, and box 7 holds just those.
        decimal box7 = all.Where(e => e.Kind != UkVatEntryKind.Sale && (flatRate == null || e.Claimed != 0)).Sum(e => e.Net);
        return new UkVatReturn(box1, box2, box3, box4, Math.Abs(box3 - box4), Pounds(box6), Pounds(box7), 0m, 0m, box4 > box3);
    }

    /// <summary>A UK registration's period from its books, or null for a registration that isn't with HMRC.</summary>
    public static UkVatReturn? For(CompanyData data, TaxRegistration reg, SalesTaxPeriods.Period period, SalesTaxRulesService? rules = null)
    {
        if (reg.IsOss || reg.AgencyId != "gb-hmrc")
        {
            return null;
        }

        rules ??= SalesTaxRulesService.Shared;
        SalesTaxFormBooks books = SalesTaxFormBooks.For(data, reg, period, rules);
        FilingMethodRule? method = SalesTaxSchemes.MethodOf(reg, rules);
        bool flat = method is { Kind: FilingMethodKind.PercentOfSales };
        WithoutPartsAmounts loose = books.Loose;
        // HMRC's domestic reverse charge is for building work, and the rules name those codes for it.
        bool Domestic(string? codeId) => codeId?[(codeId.IndexOf(':') + 1)..].StartsWith("construction-", StringComparison.Ordinal) == true;
        bool Supplied(FormAmount a) => a.Treatment != TaxTreatment.OutOfScope || Domestic(a.CodeId);

        decimal salesNet = books.Amounts.Where(a => a.Kind == FormRecordKind.Sale && Supplied(a)).Sum(a => a.BeforeTax)
                           - books.Amounts.Where(a => a.Kind == FormRecordKind.Refund && Supplied(a)).Sum(a => a.BeforeTax);
        decimal badDebt = flat ? 0m : books.Taxes.Where(t => t.Kind == FormRecordKind.BadDebt).Sum(t => t.Tax);
        decimal salesVat = books.Returns.Parts.Sum(p => p.Collected - p.Refunded) + badDebt + loose.Collected - loose.Refunded;
        var entries = new List<UkVatEntry> { new(UkVatEntryKind.Sale, salesNet, salesVat) };
        foreach (FormAmount purchase in books.Amounts.Where(a => a.Kind == FormRecordKind.Purchase && a.Treatment != TaxTreatment.OutOfScope))
        {
            entries.Add(purchase.Treatment == TaxTreatment.ReverseCharge
                ? new UkVatEntry(Domestic(purchase.CodeId) ? UkVatEntryKind.DomesticReverseCharge : UkVatEntryKind.InternationalReverseCharge,
                    purchase.BeforeTax, purchase.ReverseCharge, purchase.ReverseClaimed)
                : new UkVatEntry(UkVatEntryKind.Purchase, purchase.BeforeTax, purchase.Tax, purchase.Claimed));
        }

        // Bad debt relief is reclaimed in box 4 rather than taken off the VAT on sales.
        if (badDebt != 0)
        {
            entries.Add(new UkVatEntry(UkVatEntryKind.Purchase, 0m, badDebt, badDebt));
        }

        UkFlatRate? flatRate = null;
        bool pending = books.Pending;
        if (flat && books.Returns.Scheme is { } scheme)
        {
            SalesTaxSchemes.SchemePool? pool = SalesTaxSchemes.Pools(data, reg, method!, rules, period).GetValueOrDefault(reg.AgencyId);
            pending |= pool?.Pending ?? false;
            flatRate = new UkFlatRate(pool?.Base ?? 0m, scheme.Remittance - scheme.Credit + loose.Collected - loose.Refunded);
        }

        return Work(entries, flatRate) with { Pending = pending };
    }

    private static decimal Pounds(decimal amount) => Math.Truncate(amount);
}
