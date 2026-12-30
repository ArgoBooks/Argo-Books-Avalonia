using ArgoBooks.Core.Data;

namespace ArgoBooks.Core.Services.India;

/// <summary>Why a record sits on a GSTR-3B line, when the line alone doesn't say.</summary>
public enum Gstr3bSourceNote
{
    None,

    /// <summary>The books give less tax than GSTR-2B, so the books' figure is claimed.</summary>
    BooksLower,

    /// <summary>Section 17(5) blocks the credit, such as on food and drink.</summary>
    Blocked,

    /// <summary>The supplier wasn't paid within 180 days of the invoice, so its credit is taken back.</summary>
    Unpaid180Days,

    /// <summary>The supplier was paid after its credit was taken back, so the credit is claimed again.</summary>
    PaidAfterReversal,

    /// <summary>A credit note from the supplier, which takes credit away.</summary>
    CreditNote,

    /// <summary>GSTR-2B gives no credit on it, for the place of supply or because the time limit of section 16(4) has passed.</summary>
    NotAvailable,

    /// <summary>An earlier GSTR-2B listed it while the books didn't have it, and its month was filed before the purchase was added.</summary>
    EarlierGstr2b
}

/// <summary>A record behind a GSTR-3B line, such as a self-invoice in 3.1(d) or a GSTR-2B document in 4A(5), in rupees.</summary>
/// <param name="Number">The document's number, or empty when it has none.</param>
/// <param name="Party">The supplier, or what the purchase was for when it has no supplier.</param>
public sealed record Gstr3bSource(string Number, string Party, DateTime Date, decimal Taxable, GstHeads Tax)
{
    public decimal Cess { get; init; }

    public string? Gstin { get; init; }

    /// <summary>What the purchase was for, as the books describe it.</summary>
    public string Description { get; init; } = string.Empty;

    public Gstr3bSourceNote Note { get; init; }

    /// <summary>The purchase in the books, when the record is one.</summary>
    public string? ExpenseId { get; init; }
}

/// <summary>One line of a GSTR-3B table in rupees: its value, its tax by head and cess, and the records behind it.</summary>
public sealed record Gstr3bRow(decimal Taxable, GstHeads Tax, decimal Cess, IReadOnlyList<Gstr3bSource> Sources)
{
    public static Gstr3bRow Empty { get; } = new(0m, default, 0m, []);

    public decimal TaxTotal => Tax.Total + Cess;

    public bool IsEmpty => Taxable == 0 && TaxTotal == 0;
}

/// <summary>A place of supply in table 3.2, with the value and IGST of the inter-state sales made there.</summary>
public sealed record Gstr3bPlaceRow(GstState Place, decimal Taxable, decimal Igst);

/// <summary>A purchase whose credit a GSTR-3B claims; no later GSTR-3B claims it again.</summary>
public sealed record Gstr3bClaim(string ExpenseId, string Label, decimal Amount);

/// <summary>A GSTR-2B document whose credit is claimed at the books' lower figure, with the difference left out.</summary>
public sealed record Gstr3bDifference(string Number, decimal Amount);

/// <summary>Where a GSTR-3B's credit on purchases comes from.</summary>
public enum Gstr3bCreditSource
{
    /// <summary>The period's imported GSTR-2B, as matched against the books.</summary>
    Gstr2b,

    /// <summary>The purchases in the books, while the period's GSTR-2B isn't imported.</summary>
    Books
}

/// <summary>A GSTR-3B worked out from the books, table by table as the portal lays it out, with the payment it makes. Amounts are in rupees.</summary>
public sealed record Gstr3bReturn
{
    public required string Gstin { get; init; }

    public required DateTime PeriodStart { get; init; }

    public required DateTime PeriodEnd { get; init; }

    /// <summary>3.1(a): taxable sales other than zero-rated, nil-rated and exempt ones.</summary>
    public Gstr3bRow Outward { get; init; } = Gstr3bRow.Empty;

    /// <summary>3.1(b): exports and sales to SEZ units.</summary>
    public Gstr3bRow ZeroRated { get; init; } = Gstr3bRow.Empty;

    /// <summary>3.1(c): nil-rated and exempt sales.</summary>
    public Gstr3bRow NilExempt { get; init; } = Gstr3bRow.Empty;

    /// <summary>3.1(d): purchases on which the business pays the GST itself, by their tax point.</summary>
    public Gstr3bRow ReverseCharge { get; init; } = Gstr3bRow.Empty;

    /// <summary>3.1(e): sales outside GST.</summary>
    public Gstr3bRow NonGst { get; init; } = Gstr3bRow.Empty;

    /// <summary>3.2: inter-state sales to consumers and others without a GSTIN, by place of supply.</summary>
    public IReadOnlyList<Gstr3bPlaceRow> ToUnregistered { get; init; } = [];

    /// <summary>3.2: inter-state sales to composition dealers, by place of supply.</summary>
    public IReadOnlyList<Gstr3bPlaceRow> ToComposition { get; init; } = [];

    /// <summary>3.2: inter-state sales to UIN holders such as embassies, which the books don't record.</summary>
    public IReadOnlyList<Gstr3bPlaceRow> ToUin { get; init; } = [];

    /// <summary>4A(1): IGST paid on imported goods.</summary>
    public Gstr3bRow ImportGoods { get; init; } = Gstr3bRow.Empty;

    /// <summary>4A(2): reverse charge on services from abroad.</summary>
    public Gstr3bRow ImportServices { get; init; } = Gstr3bRow.Empty;

    /// <summary>4A(3): the other reverse-charge purchases of 3.1(d).</summary>
    public Gstr3bRow ReverseChargeCredit { get; init; } = Gstr3bRow.Empty;

    /// <summary>4A(4): credit passed on by an input service distributor.</summary>
    public Gstr3bRow FromIsd { get; init; } = Gstr3bRow.Empty;

    /// <summary>4A(5): all other credit.</summary>
    public Gstr3bRow OtherCredit { get; init; } = Gstr3bRow.Empty;

    /// <summary>4B(1): credit taken back under rules 38, 42 and 43 and section 17(5).</summary>
    public Gstr3bRow Blocked { get; init; } = Gstr3bRow.Empty;

    /// <summary>4B(2): other credit taken back: supplier credit notes, and bills unpaid 180 days after their date.</summary>
    public Gstr3bRow OtherReversed { get; init; } = Gstr3bRow.Empty;

    /// <summary>4D(1): credit taken back in 4B(2) in an earlier period and claimed again in 4A(5) now.</summary>
    public Gstr3bRow Reclaimed { get; init; } = Gstr3bRow.Empty;

    /// <summary>4D(2): credit GSTR-2B gives none on, under section 16(4) or the place of supply rules.</summary>
    public Gstr3bRow Ineligible { get; init; } = Gstr3bRow.Empty;

    /// <summary>Table 5: exempt and nil-rated purchases, and purchases from composition dealers, from other states.</summary>
    public decimal ExemptInterState { get; init; }

    public decimal ExemptIntraState { get; init; }

    /// <summary>Table 5: purchases outside GST, such as fuel, from other states.</summary>
    public decimal NonGstInterState { get; init; }

    public decimal NonGstIntraState { get; init; }

    public Gstr3bCreditSource CreditFrom { get; init; }

    /// <summary>The credit the period's GSTR-2B offers, or null while it isn't imported.</summary>
    public decimal? Offered { get; init; }

    /// <summary>GSTR-2B documents that give credit but aren't in the books yet, so none is claimed on them.</summary>
    public int NotInBooks { get; init; }

    public IReadOnlyList<Gstr3bDifference> Differences { get; init; } = [];

    /// <summary>GSTR-2B documents whose purchase an earlier GSTR-3B already claimed.</summary>
    public int ClaimedEarlier { get; init; }

    /// <summary>GSTR-2B documents marked Reject in IMS.</summary>
    public int Rejected { get; init; }

    /// <summary>The credit claimed on documents earlier GSTR-2Bs listed, whose purchases were added to the books after their month was filed.</summary>
    public decimal ClaimedLate { get; init; }

    /// <summary>Lines of the purchase matching still waiting for a decision.</summary>
    public int ToCheck { get; init; }

    /// <summary>The tax on sales in 3.1(a) and (b), which credit can pay.</summary>
    public GstHeads Owed { get; init; }

    /// <summary>Credit taken back beyond what the period claims, which table 4C leaves below zero and which is paid as tax.</summary>
    public GstHeads OwedOnCredit { get; init; }

    /// <summary>Credit an earlier GSTR-3B left unused, which this one can spend.</summary>
    public GstHeads OpeningCredit { get; init; }

    public GstSettlement Settlement { get; init; } = new(default, default, default);

    /// <summary>What PMT-06 payments already deposited for the period: a quarter's own, and any the GSTR-3B before didn't need.</summary>
    public decimal PaidAhead { get; init; }

    public IReadOnlyList<Gstr3bClaim> Claims { get; init; } = [];

    /// <summary>True when an amount is still waiting for its exchange rate, so it counts as 0 for now.</summary>
    public bool Pending { get; init; }

    public bool IsQuarterly => PeriodStart.Month != PeriodEnd.Month || PeriodStart.Year != PeriodEnd.Year;

    public GstHeads Available => ImportGoods.Tax + ImportServices.Tax + ReverseChargeCredit.Tax + FromIsd.Tax + OtherCredit.Tax;

    public decimal AvailableCess => ImportGoods.Cess + ImportServices.Cess + ReverseChargeCredit.Cess + FromIsd.Cess + OtherCredit.Cess;

    public GstHeads Reversed => Blocked.Tax + OtherReversed.Tax;

    public decimal ReversedCess => Blocked.Cess + OtherReversed.Cess;

    /// <summary>4C: the credit available less the credit taken back.</summary>
    public GstHeads NetCredit => Available - Reversed;

    public decimal NetCess => AvailableCess - ReversedCess;

    /// <summary>The GSTR-2B credit claimed outside reverse charge: 4A(1), (4) and (5).</summary>
    public decimal CreditClaimed => ImportGoods.TaxTotal + FromIsd.TaxTotal + OtherCredit.TaxTotal;

    /// <summary>The tax each head owes: on sales, on credit taken back beyond the period's, and on reverse charge.</summary>
    public GstHeads TotalOwed => Owed + OwedOnCredit + ReverseCharge.Tax;

    /// <summary>What each head pays in cash: what credit leaves of the tax on sales, and all of the reverse charge.</summary>
    public GstHeads Cash => Settlement.Cash + ReverseCharge.Tax;

    public decimal CashTotal => Cash.Total;

    public decimal PaidWithCredit => Settlement.CreditUsed.Total;

    /// <summary>The cash still to pay with the return, after any PMT-06 deposits.</summary>
    public decimal ToPay => Math.Max(0m, Math.Round(CashTotal - PaidAhead, 2, MidpointRounding.AwayFromZero));

    /// <summary>True when the period has no sales, no reverse charge and no credit, so it can be filed as a nil return.</summary>
    public bool IsNil => Outward.IsEmpty && ZeroRated.IsEmpty && NilExempt.IsEmpty && NonGst.IsEmpty && ReverseCharge.IsEmpty
        && Available.Total == 0 && AvailableCess == 0 && Reversed.Total == 0 && ReversedCess == 0;
}
