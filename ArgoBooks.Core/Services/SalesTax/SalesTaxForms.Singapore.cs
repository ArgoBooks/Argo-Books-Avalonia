using ArgoBooks.Core.Models.SalesTax;

namespace ArgoBooks.Core.Services.SalesTax;

public static partial class SalesTaxForms
{
    public const string SingaporeNo = "No";
    public const string SingaporeYes = "Yes";

    /// <summary>The most net GST an error can move and still be corrected in the next GST F5 rather than on a GST F7.</summary>
    public const decimal SingaporeNextReturnLimit = 3000m;

    /// <summary>The share of Box 4 an error in any other box can reach and still be corrected in the next GST F5.</summary>
    public const decimal SingaporeOtherBoxShare = 0.05m;

    /// <summary>Each box's amount by number, as a filed return keeps them; question boxes keep the amount that goes with a Yes.</summary>
    public static Dictionary<string, decimal> Boxes(SalesTaxForm form) =>
        form.Sections.SelectMany(s => s.Lines).ToDictionary(l => l.Number, l => l.Number == "8" ? form.Result : l.Amount, StringComparer.Ordinal);

    /// <summary>Whether a filed GST F5 the books now disagree with needs a GST F7: it does when the net GST moves by more than S$3,000, or the other boxes together by more than 5% of the filed Box 4.</summary>
    public static SingaporeCorrection SingaporeCorrectionFor(SalesTaxForm now, decimal filedOwed, IReadOnlyDictionary<string, decimal>? filedBoxes)
    {
        decimal netError = now.Result - filedOwed;
        Dictionary<string, decimal> changed = filedBoxes == null
            ? []
            : Boxes(now).Where(b => b.Key is not ("6" or "7" or "8" or "10c") && filedBoxes.TryGetValue(b.Key, out decimal filed) && b.Value != filed)
                .ToDictionary(b => b.Key, b => b.Value - filedBoxes[b.Key], StringComparer.Ordinal);
        decimal limit = (filedBoxes?.GetValueOrDefault("4") ?? 0m) * SingaporeOtherBoxShare;
        bool overShare = changed.Values.Sum(Math.Abs) > limit;
        return new SingaporeCorrection(netError, Math.Abs(netError) > SingaporeNextReturnLimit || (changed.Count > 0 && overShare), changed);
    }

    /// <summary>The GST F5 as myTax Portal asks for it: Boxes 6 and 7 in cents, every other value in whole dollars, and a Yes or No on each question box.</summary>
    private static SalesTaxForm Singapore(SalesTaxFormBooks books)
    {
        bool Sale(FormAmount a) => a.Kind is FormRecordKind.Sale or FormRecordKind.Refund;
        bool Standard(FormAmount a) => a.Own && a.Treatment is not (TaxTreatment.ZeroRated or TaxTreatment.Exempt or TaxTreatment.OutOfScope)
                                       && (a.Treatment != null || a.Tax != 0);
        bool ZeroRated(FormAmount a) => a.Own && a.Treatment == TaxTreatment.ZeroRated;
        bool Exempt(FormAmount a) => a.Own && a.Treatment == TaxTreatment.Exempt;
        decimal Value(Func<FormAmount, bool> counts) =>
            books.Amounts.Where(a => a.Kind == FormRecordKind.Sale && counts(a)).Sum(a => a.BeforeTax)
            - books.Amounts.Where(a => a.Kind == FormRecordKind.Refund && counts(a)).Sum(a => a.BeforeTax);

        // IRAS counts imported services under the reverse charge as a supply in Box 1 and a purchase in Box 5 at the same value.
        List<FormAmount> reverse = books.Amounts.Where(a => a.Kind == FormRecordKind.Purchase && a.ReverseCharge != 0).ToList();
        // A purchase goes in Box 5 only when its GST can be claimed or it is zero-rated, so disallowed motor car costs and non-GST suppliers stay out.
        List<FormAmount> taxable = books.Amounts.Where(a => a.Kind == FormRecordKind.Purchase && a.Own && a.ReverseCharge == 0
                                                             && (a.Claimed != 0 || a.Treatment == TaxTreatment.ZeroRated)).ToList();

        decimal box1 = Dollars(Value(Standard) + reverse.Sum(a => a.BeforeTax));
        decimal box2 = Dollars(Value(ZeroRated));
        decimal box3 = Dollars(Math.Abs(Value(Exempt)));
        decimal box4 = box1 + box2 + box3;
        decimal box5 = Dollars(taxable.Sum(a => a.BeforeTax) + reverse.Sum(a => a.BeforeTax));

        decimal outputTax = books.Taxes.Where(t => t.Kind == FormRecordKind.Sale).Sum(t => t.Tax)
                            - books.Taxes.Where(t => t.Kind == FormRecordKind.Refund).Sum(t => t.Tax);
        decimal reverseTax = books.Returns.Parts.Sum(p => p.ReverseCharge);
        decimal claimed = books.Taxes.Where(t => t.Kind == FormRecordKind.Purchase).Sum(t => t.Claimed);
        decimal reverseClaimed = books.Taxes.Sum(t => t.ReverseClaimed);
        decimal badDebt = books.Taxes.Where(t => t.Kind == FormRecordKind.BadDebt).Sum(t => t.Tax);
        decimal box6 = Cents(outputTax) + Cents(reverseTax);
        decimal box7 = Cents(claimed) + Cents(reverseClaimed) + Cents(badDebt);
        // Tax on records without tax parts, and cents the Sales Tax page rounds apart, go on the box they belong to so Box 8 matches the page.
        decimal rest = books.Books.Owed - (box6 - box7);
        SalesTaxFormSource[] rounding = rest != 0 ? [new SalesTaxFormSource(SalesTaxFormSourceKind.Rounding, string.Empty, Math.Abs(rest))] : [];
        if (rest > 0)
        {
            box6 += rest;
        }
        else
        {
            box7 -= rest;
        }

        decimal box8 = box6 - box7;
        decimal box11 = Dollars(Math.Max(0m, Value(a => Sale(a))));

        SalesTaxFormLine Question(string number, string label, bool yes, decimal amount = 0m) =>
            new(number, label, amount) { Answer = yes ? SingaporeYes : SingaporeNo, WholeDollars = true };

        List<SalesTaxFormSection> sections =
        [
            new("Supplies",
            [
                new("1", "Total value of standard-rated supplies", box1)
                {
                    WholeDollars = true,
                    Sources = [..BySales(books.Amounts, a => a.BeforeTax, Standard), ..ByCode(reverse, a => a.Code, a => a.BeforeTax, SalesTaxFormSourceKind.ReverseCharge)]
                },
                new("2", "Total value of zero-rated supplies", box2) { WholeDollars = true, Sources = BySales(books.Amounts, a => a.BeforeTax, ZeroRated) },
                new("3", "Total value of exempt supplies", box3) { WholeDollars = true, Sources = BySales(books.Amounts, a => a.BeforeTax, Exempt) },
                new("4", "Total value of supplies", box4) { WholeDollars = true, Formula = "1 + 2 + 3" }
            ]),
            new("Purchases",
            [
                new("5", "Total value of taxable purchases", box5)
                {
                    WholeDollars = true,
                    Sources = [..ByCode(taxable, a => a.Code, a => a.BeforeTax, SalesTaxFormSourceKind.Purchases), ..ByCode(reverse, a => a.Code, a => a.BeforeTax, SalesTaxFormSourceKind.ReverseCharge)]
                }
            ]),
            new("Taxes",
            [
                new("6", "Total output tax due", box6)
                {
                    Sources =
                    [
                        ..BySales(books.Amounts, a => a.Tax, a => Standard(a) && a.Tax != 0),
                        ..ByCode(books.Taxes.Where(t => t.ReverseCharge != 0), t => t.ReverseCharge, SalesTaxFormSourceKind.ReverseCharge),
                        ..(rest > 0 ? rounding : [])
                    ]
                },
                new("7", "Total input tax and refunds claimed", box7)
                {
                    Sources =
                    [
                        ..ByCode(books.Taxes.Where(t => t.Kind == FormRecordKind.Purchase && t.Claimed != 0), t => t.Claimed, SalesTaxFormSourceKind.Purchases),
                        ..ByCode(books.Taxes.Where(t => t.ReverseClaimed != 0), t => t.ReverseClaimed, SalesTaxFormSourceKind.ReverseChargeClaimed),
                        ..(badDebt != 0 ? [new SalesTaxFormSource(SalesTaxFormSourceKind.BadDebts, string.Empty, Cents(badDebt))] : Array.Empty<SalesTaxFormSource>()),
                        ..(rest < 0 ? rounding : [])
                    ]
                },
                new("8", "Net GST to be paid to or claimed from IRAS", Math.Abs(box8)) { Formula = "6 - 7" }
            ]),
            new("Applicable to businesses under import GST suspension schemes only",
            [
                new("9", "Total value of goods imported under import GST suspension schemes", 0m) { WholeDollars = true }
            ]),
            new("Did you make the following claims in Box 7?",
            [
                Question("10a", "Did you claim for GST you had refunded to tourists?", false),
                Question("10b", "Did you make any bad debt relief claims and/or refund claims for reverse charge transactions?", badDebt != 0, Cents(badDebt)),
                Question("10c", "Did you make any pre-registration claims?", false)
            ]),
            new("Revenue",
            [
                new("11", "Total revenue for the accounting period", box11) { WholeDollars = true, Sources = BySales(books.Amounts, a => a.BeforeTax, Sale) }
            ]),
            new("Reverse charge and low-value goods",
            [
                Question("12", "Did you import services and/or low-value goods subject to GST under reverse charge?", reverse.Count > 0, Dollars(reverse.Sum(a => a.BeforeTax))),
                Question("13a", "Did you operate as an electronic marketplace operator supplying remote services subject to GST on behalf of third-party suppliers?", false),
                Question("13b", "Did you operate as a redeliverer or an electronic marketplace operator supplying imported low-value goods subject to GST on behalf of third-party suppliers?", false),
                Question("14", "Did you make your own supply of imported low-value goods that is subject to GST?", false)
            ])
        ];
        return new SalesTaxForm(SalesTaxFormKind.SingaporeGstF5, books.Currency, sections, box8, books.Pending);
    }
}

/// <summary>How far a filed GST F5 is from the books: the net GST error, whether IRAS asks for a GST F7 rather than a fix in the next return, and how much each other box moved.</summary>
public sealed record SingaporeCorrection(decimal NetError, bool NeedsF7, IReadOnlyDictionary<string, decimal> BoxChanges);
