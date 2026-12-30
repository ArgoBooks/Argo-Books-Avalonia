namespace ArgoBooks.Core.Services.India;

/// <summary>A GSTR-9 figure in rupees: the value before tax and the tax by head.</summary>
public readonly record struct Gstr9Amounts(decimal Taxable, GstHeads Tax)
{
    public static Gstr9Amounts operator +(Gstr9Amounts a, Gstr9Amounts b) => new(a.Taxable + b.Taxable, a.Tax + b.Tax);

    public static Gstr9Amounts operator -(Gstr9Amounts a, Gstr9Amounts b) => new(a.Taxable - b.Taxable, a.Tax - b.Tax);

    /// <summary>True when every amount rounds to no rupees.</summary>
    public bool IsEmpty => Rupees(Taxable) == 0 && Rupees(Tax.Igst) == 0 && Rupees(Tax.Cgst) == 0 && Rupees(Tax.Sgst) == 0;

    /// <summary>True when the two give the same amounts to the rupee.</summary>
    public bool SameAs(Gstr9Amounts other) => (this - other).IsEmpty;

    /// <summary>Above zero when the value grows, or with no value when the tax does.</summary>
    public bool IsIncrease => Taxable > 0 || (Taxable == 0 && Tax.Total > 0);

    public Gstr9Amounts Rounded() => new(Round(Taxable), new GstHeads(Round(Tax.Igst), Round(Tax.Cgst), Round(Tax.Sgst)));

    private static decimal Rupees(decimal amount) => Math.Round(amount, 0, MidpointRounding.AwayFromZero);

    private static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}

/// <summary>A row of GSTR-9 as the year's filed returns give it, and as the books give it now.</summary>
/// <param name="Id">The form's number for the row, such as 4A, with the kind of credit after a colon in table 6, such as 6B:inputs.</param>
public sealed record Gstr9Row(string Id, Gstr9Amounts Filed, Gstr9Amounts Books)
{
    public bool Differs => !Filed.SameAs(Books);

    public bool IsEmpty => Filed.IsEmpty && Books.IsEmpty;
}

/// <summary>A head of tax in table 9: what it owed, what was paid in cash, and what each head's credit paid of it.</summary>
public readonly record struct Gstr9Payment(decimal Payable, decimal Cash, decimal FromIgst, decimal FromCgst, decimal FromSgst)
{
    public decimal FromCredit => FromIgst + FromCgst + FromSgst;

    public static Gstr9Payment operator +(Gstr9Payment a, Gstr9Payment b) =>
        new(a.Payable + b.Payable, a.Cash + b.Cash, a.FromIgst + b.FromIgst, a.FromCgst + b.FromCgst, a.FromSgst + b.FromSgst);

    public bool SameAs(Gstr9Payment other) =>
        Rupees(Payable) == Rupees(other.Payable) && Rupees(Cash) == Rupees(other.Cash) && Rupees(FromIgst) == Rupees(other.FromIgst)
        && Rupees(FromCgst) == Rupees(other.FromCgst) && Rupees(FromSgst) == Rupees(other.FromSgst);

    private static decimal Rupees(decimal amount) => Math.Round(amount, 0, MidpointRounding.AwayFromZero);
}

/// <summary>Table 9: the tax of the year and how it was paid, for IGST, CGST and SGST.</summary>
public readonly record struct Gstr9TaxPaid(Gstr9Payment Igst, Gstr9Payment Cgst, Gstr9Payment Sgst)
{
    public static Gstr9TaxPaid operator +(Gstr9TaxPaid a, Gstr9TaxPaid b) => new(a.Igst + b.Igst, a.Cgst + b.Cgst, a.Sgst + b.Sgst);

    public bool SameAs(Gstr9TaxPaid other) => Igst.SameAs(other.Igst) && Cgst.SameAs(other.Cgst) && Sgst.SameAs(other.Sgst);
}

/// <summary>GSTR-9 for a financial year, table by table, from the year's filed GSTR-1 and GSTR-3B copies and from the books. Amounts are in rupees.</summary>
public sealed record Gstr9Return
{
    public required string Gstin { get; init; }

    public required DateTime YearStart { get; init; }

    public required DateTime YearEnd { get; init; }

    /// <summary>Every row by its id, such as 4A or 6B:inputs; rows not listed are empty.</summary>
    public required IReadOnlyDictionary<string, Gstr9Row> Rows { get; init; }

    /// <summary>Table 9 as the filed GSTR-3Bs give it.</summary>
    public Gstr9TaxPaid Paid { get; init; }

    /// <summary>Table 9 as the books give it now.</summary>
    public Gstr9TaxPaid PaidInBooks { get; init; }

    /// <summary>Table 17: the year's sales by HSN code, unit and rate, from the books.</summary>
    public IReadOnlyList<Gstr1HsnRow> Hsn { get; init; } = [];

    /// <summary>True when a period or a document wasn't marked as filed in Argo Books, so its figures come from the books.</summary>
    public bool UsesBooks { get; init; }

    /// <summary>True when an amount is still waiting for its exchange rate, so it counts as 0 for now.</summary>
    public bool Pending { get; init; }

    /// <summary>The GSTR-9 filed for the year, when its figures replace what the returns give.</summary>
    public DateTime? FiledOn { get; init; }

    public Gstr9Row Row(string id) => Rows.TryGetValue(id, out var row) ? row : new Gstr9Row(id, default, default);

    /// <summary>5N: the year's turnover, as filed.</summary>
    public decimal Turnover => Row("5N").Filed.Taxable;

    /// <summary>True when there is nothing to report: no sales, no credit and no tax paid.</summary>
    public bool IsNil => Rows.Values.All(r => r.IsEmpty) && Paid.SameAs(default) && Hsn.Count == 0;
}
