using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>A government sales tax return the app can lay a period out on.</summary>
public enum SalesTaxFormKind
{
    CanadaGstHst,
    QuebecGstHstQst,
    AustraliaBas,
    NewZealandGst
}

/// <summary>What one amount behind a form line is, so the app can name it in the user's language.</summary>
public enum SalesTaxFormSourceKind
{
    Sales,
    Refunds,
    BadDebts,
    Purchases,
    NotClaimable,
    ReverseCharge,
    ReverseChargeClaimed,
    WithoutCode,
    QuickMethodAmount,
    QuickMethodCredit,
    QuickMethodRateCredit,
    Instalments
}

/// <summary>One amount behind a form line; Name is the tax code it was recorded with, empty when it has none or the kind needs no name.</summary>
public sealed record SalesTaxFormSource(SalesTaxFormSourceKind Kind, string Name, decimal Amount);

/// <summary>One line of a government return: its number, the government's own wording and the amount to copy across.</summary>
public sealed record SalesTaxFormLine(string Number, string Label, decimal Amount)
{
    public IReadOnlyList<SalesTaxFormSource> Sources { get; init; } = [];

    /// <summary>How the form works the line out from other lines, such as "103 + 104", for a line that is a total.</summary>
    public string? Formula { get; init; }

    /// <summary>True when the government asks for whole dollars on this line.</summary>
    public bool WholeDollars { get; init; }

    /// <summary>The box to tick on a question line, such as "Yes", shown in place of an amount.</summary>
    public string? Answer { get; init; }

    public bool IsTotal => Formula != null;
}

/// <summary>A part of a return under the government's own heading, which may be empty.</summary>
public sealed record SalesTaxFormSection(string Title, IReadOnlyList<SalesTaxFormLine> Lines);

/// <summary>A filing period laid out like the government's return; Result is what the business owes, negative for a refund.</summary>
public sealed record SalesTaxForm(SalesTaxFormKind Kind, string Currency, IReadOnlyList<SalesTaxFormSection> Sections, decimal Result, bool Pending)
{
    public bool QuickMethod { get; init; }
}

/// <summary>Lays a registration's period out on the government's sales tax return, for the countries whose return the app knows.</summary>
public static class SalesTaxForms
{
    /// <summary>The return a registration files, or null when the app has no layout for it.</summary>
    public static SalesTaxFormKind? KindFor(TaxRegistration reg) => reg.IsOss
        ? null
        : reg.AgencyId switch
        {
            "ca-cra" => SalesTaxFormKind.CanadaGstHst,
            "ca-rq" => SalesTaxFormKind.QuebecGstHstQst,
            "au-ato" => SalesTaxFormKind.AustraliaBas,
            "nz-ird" => SalesTaxFormKind.NewZealandGst,
            _ => null
        };

    public static SalesTaxForm? For(CompanyData data, TaxRegistration reg, SalesTaxPeriods.Period period, SalesTaxRulesService? rules = null)
    {
        if (KindFor(reg) is not { } kind)
        {
            return null;
        }

        rules ??= SalesTaxRulesService.Shared;
        SalesTaxFormBooks books = SalesTaxFormBooks.For(data, reg, period, rules);
        return kind switch
        {
            SalesTaxFormKind.CanadaGstHst => Canada(data, reg, period, rules, books, quebec: false),
            SalesTaxFormKind.QuebecGstHstQst => Canada(data, reg, period, rules, books, quebec: true),
            SalesTaxFormKind.AustraliaBas => Australia(books),
            _ => NewZealand(books)
        };
    }

    private const string GstPool = "ca-cra";
    private const string QstPool = "ca-rq";

    private static SalesTaxForm Canada(CompanyData data, TaxRegistration reg, SalesTaxPeriods.Period period, SalesTaxRulesService rules,
        SalesTaxFormBooks books, bool quebec)
    {
        SalesTaxRules? file = SalesTaxRegistrations.RulesOf(reg, rules);
        string PoolOf(PartAmounts part) => file?.Part(part.PartId)?.AgencyId ?? part.AgencyId;
        FilingMethodRule? method = SalesTaxSchemes.MethodOf(reg, rules);
        Dictionary<string, SalesTaxSchemes.SchemePool>? schemes = method is { Kind: FilingMethodKind.PercentOfSales }
            ? SalesTaxSchemes.Pools(data, reg, method, rules, period)
            : null;
        bool pending = books.Pending || (schemes?.Values.Any(p => p.Pending) ?? false);

        CanadaTax Pool(string pool, bool takesLoose)
        {
            List<PartAmounts> parts = books.Returns.Parts.Where(p => PoolOf(p) == pool).ToList();
            List<FormTax> taxes = books.Taxes.Where(t => t.Pool == pool).ToList();
            WithoutPartsAmounts loose = takesLoose ? books.Loose : new WithoutPartsAmounts(0m, 0m, 0m);
            return new CanadaTax(parts, taxes, loose, schemes?.GetValueOrDefault(pool));
        }

        CanadaTax gst = Pool(GstPool, takesLoose: true);
        decimal sales = schemes == null
            ? books.Amounts.Where(a => a.Kind == FormRecordKind.Sale).Sum(a => a.BeforeTax)
              - books.Amounts.Where(a => a.Kind == FormRecordKind.Refund).Sum(a => a.BeforeTax)
            : gst.Scheme?.Base ?? 0m;
        List<SalesTaxFormSource> salesSources = schemes == null
            ? [..BySales(books.Amounts, a => a.BeforeTax, _ => true)]
            : [..BySales(books.Amounts, a => a.BeforeTax + a.Tax, a => a.HasParts && a.Tax != 0)];
        var revenue = new SalesTaxFormLine("101", "Total sales and other revenues", Dollars(sales)) { Sources = salesSources, WholeDollars = true };

        decimal advance = books.Returns.Advance;
        List<SalesTaxFormSection> sections;
        decimal result;
        if (!quebec)
        {
            CanadaLines lines = gst.Lines("10", reverseOnAdjustment: false, advance);
            var credits = new List<SalesTaxFormLine> { lines.Instalments, lines.Rebates, lines.Balance };
            sections = [new SalesTaxFormSection(string.Empty, [revenue]), new SalesTaxFormSection("Net tax calculation", lines.NetTax),
                new SalesTaxFormSection("Other credits if applicable", credits)];
            result = lines.Balance.Amount;
            if (gst.ReverseCharge != 0)
            {
                var selfAssessed = new SalesTaxFormLine("405", "Other GST/HST to be self-assessed", gst.ReverseCharge)
                    { Sources = ByCode(gst.Taxes.Where(t => t.ReverseCharge != 0), t => t.ReverseCharge, SalesTaxFormSourceKind.ReverseCharge) };
                var debits = new SalesTaxFormLine("113 B", "Total other debits", selfAssessed.Amount) { Formula = "205 + 405" };
                result = lines.Balance.Amount + debits.Amount;
                sections.Add(new SalesTaxFormSection("Other debits if applicable",
                    [selfAssessed, debits, new SalesTaxFormLine("113 C", "Balance", result) { Formula = "113 A + 113 B" }]));
            }

            string from = gst.ReverseCharge != 0 ? "113 C" : "113 A";
            sections.Add(new SalesTaxFormSection(string.Empty,
            [
                new SalesTaxFormLine("114", "Refund claimed", result < 0 ? -result : 0m) { Formula = from },
                new SalesTaxFormLine("115", "Amount owing", result > 0 ? result : 0m) { Formula = from }
            ]));
        }
        else
        {
            // Revenu Québec's return has no line for self-assessed tax, so tax the business charges itself is an adjustment that adds to the net tax.
            CanadaLines gstLines = gst.Lines("10", reverseOnAdjustment: true, advance);
            CanadaLines qstLines = Pool(QstPool, takesLoose: false).Lines("20", reverseOnAdjustment: true, 0m);
            sections =
            [
                new SalesTaxFormSection("GST/HST", [revenue, ..gstLines.NetTax, gstLines.Instalments, gstLines.Rebates, gstLines.Balance]),
                new SalesTaxFormSection("QST", [..qstLines.NetTax, qstLines.Instalments, qstLines.Rebates, qstLines.Balance])
            ];
            result = gstLines.Balance.Amount + qstLines.Balance.Amount;
        }

        SalesTaxFormKind kind = quebec ? SalesTaxFormKind.QuebecGstHstQst : SalesTaxFormKind.CanadaGstHst;
        return new SalesTaxForm(kind, books.Currency, sections, result, pending) { QuickMethod = schemes != null };
    }

    /// <summary>One Canadian tax's figures for a period: GST with HST, or Quebec's QST, each with its own run of lines.</summary>
    private sealed class CanadaTax(List<PartAmounts> parts, List<FormTax> taxes, WithoutPartsAmounts loose, SalesTaxSchemes.SchemePool? scheme)
    {
        public List<FormTax> Taxes { get; } = taxes;

        public SalesTaxSchemes.SchemePool? Scheme { get; } = scheme;

        public decimal ReverseCharge { get; } = Cents(parts.Sum(p => p.ReverseCharge));

        // A bad debt written off goes back to the government as an adjustment, so it comes out of the refunds that lower the tax collected.
        private decimal BadDebt => Scheme == null ? Cents(Taxes.Where(t => t.Kind == FormRecordKind.BadDebt).Sum(t => t.Tax)) : 0m;

        public CanadaLines Lines(string prefix, bool reverseOnAdjustment, decimal advance)
        {
            bool qst = prefix == "20";
            decimal collected;
            List<SalesTaxFormSource> collectedSources;
            decimal claimed = Cents(parts.Sum(p => p.ClaimedBack) + loose.ClaimedBack);
            List<SalesTaxFormSource> claimedSources = ByCode(Taxes, t => t.Claimed + t.ReverseClaimed, SalesTaxFormSourceKind.Purchases);
            claimedSources.AddRange(Loose(loose.ClaimedBack));
            decimal deducted = BadDebt;
            List<SalesTaxFormSource> deductedSources = deducted != 0 ? [new SalesTaxFormSource(SalesTaxFormSourceKind.BadDebts, string.Empty, deducted)] : [];
            if (Scheme is { } scheme)
            {
                collected = Cents(scheme.Remittance + loose.Collected - loose.Refunded);
                collectedSources = [new SalesTaxFormSource(SalesTaxFormSourceKind.QuickMethodAmount, string.Empty, Cents(scheme.Remittance)),
                    ..Loose(loose.Collected - loose.Refunded)];
                decimal rateCredit = Cents(scheme.Credit - scheme.MethodCredit);
                claimed += rateCredit;
                if (rateCredit != 0)
                {
                    claimedSources.Add(new SalesTaxFormSource(SalesTaxFormSourceKind.QuickMethodRateCredit, string.Empty, rateCredit));
                }

                deducted = Cents(scheme.MethodCredit);
                deductedSources = deducted != 0 ? [new SalesTaxFormSource(SalesTaxFormSourceKind.QuickMethodCredit, string.Empty, deducted)] : [];
            }
            else
            {
                collected = Cents(parts.Sum(p => p.Collected - p.Refunded) + BadDebt + loose.Collected - loose.Refunded);
                collectedSources =
                [
                    ..ByCode(Taxes.Where(t => t.Kind == FormRecordKind.Sale), t => t.Tax, SalesTaxFormSourceKind.Sales),
                    ..ByCode(Taxes.Where(t => t.Kind == FormRecordKind.Refund), t => -t.Tax, SalesTaxFormSourceKind.Refunds),
                    ..Loose(loose.Collected - loose.Refunded)
                ];
            }

            decimal added = reverseOnAdjustment ? ReverseCharge : 0m;
            List<SalesTaxFormSource> addedSources = reverseOnAdjustment
                ? ByCode(Taxes.Where(t => t.ReverseCharge != 0), t => t.ReverseCharge, SalesTaxFormSourceKind.ReverseCharge)
                : [];
            decimal totalTax = collected + added;
            decimal totalCredits = claimed + deducted;
            decimal net = totalTax - totalCredits;
            decimal balance = net - advance;
            List<SalesTaxFormSource> advanceSources = advance != 0 ? [new SalesTaxFormSource(SalesTaxFormSourceKind.Instalments, string.Empty, advance)] : [];

            List<SalesTaxFormLine> netTax = qst
                ?
                [
                    new("203", "QST amounts collected or that became collectible", collected) { Sources = collectedSources },
                    new("204", "Adjustments increasing net tax", added) { Sources = addedSources },
                    new("205", "Total QST and adjustments for the period", totalTax) { Formula = "203 + 204" },
                    new("206", "Input tax refunds (ITRs)", claimed) { Sources = claimedSources },
                    new("207", "Adjustments decreasing net tax", deducted) { Sources = deductedSources },
                    new("208", "Total ITRs and adjustments", totalCredits) { Formula = "206 + 207" },
                    new("209", "Net QST", net) { Formula = "205 - 208" }
                ]
                :
                [
                    new("103", "GST/HST collected or collectible", collected) { Sources = collectedSources },
                    new("104", "Adjustments to be added to the net tax", added) { Sources = addedSources },
                    new("105", "Total GST/HST and adjustments for the period", totalTax) { Formula = "103 + 104" },
                    new("106", "GST/HST paid or payable (ITCs)", claimed) { Sources = claimedSources },
                    new("107", "Adjustments to be deducted when determining the net tax", deducted) { Sources = deductedSources },
                    new("108", "Total ITCs and adjustments", totalCredits) { Formula = "106 + 107" },
                    new("109", "Net tax", net) { Formula = "105 - 108" }
                ];
            return qst
                ? new CanadaLines(netTax, new SalesTaxFormLine("210", "QST instalment payments", advance) { Sources = advanceSources },
                    new SalesTaxFormLine("211", "QST rebates", 0m), new SalesTaxFormLine("213 A", "QST balance", balance) { Formula = "209 - 210 - 211" })
                : new CanadaLines(netTax, new SalesTaxFormLine("110", "Instalment and other annual filer payments", advance) { Sources = advanceSources },
                    new SalesTaxFormLine("111", "Rebates", 0m), new SalesTaxFormLine("113 A", "Balance", balance) { Formula = "109 - 110 - 111" });
        }
    }

    private sealed record CanadaLines(List<SalesTaxFormLine> NetTax, SalesTaxFormLine Instalments, SalesTaxFormLine Rebates, SalesTaxFormLine Balance);

    private static SalesTaxForm Australia(SalesTaxFormBooks books)
    {
        RegistrationAmounts returns = books.Returns;
        WithoutPartsAmounts loose = books.Loose;
        decimal badDebt = books.Taxes.Where(t => t.Kind == FormRecordKind.BadDebt).Sum(t => t.Tax);
        decimal onSales = returns.Parts.Sum(p => p.Collected - p.Refunded + p.ReverseCharge) + badDebt + loose.Collected - loose.Refunded;
        decimal onPurchases = returns.Parts.Sum(p => p.ClaimedBack) + badDebt + loose.ClaimedBack;
        // The BAS takes no negative figures, so refunds larger than the period's sales lower the GST on purchases instead.
        if (onSales < 0)
        {
            onPurchases -= onSales;
            onSales = 0m;
        }

        bool Sold(FormAmount a) => a.Treatment != TaxTreatment.OutOfScope;
        decimal total = books.Amounts.Where(a => a.Kind == FormRecordKind.Sale && Sold(a)).Sum(a => a.BeforeTax + a.Tax)
                        - books.Amounts.Where(a => a.Kind == FormRecordKind.Refund && Sold(a)).Sum(a => a.BeforeTax + a.Tax);
        var g1 = new SalesTaxFormLine("G1", "Total sales", WholeDown(total))
            { WholeDollars = true, Sources = BySales(books.Amounts, a => a.BeforeTax + a.Tax, Sold) };
        var question = new SalesTaxFormLine(string.Empty, "Does the amount shown at G1 include GST?", 0m) { Answer = "Yes" };
        var gstOnSales = new SalesTaxFormLine("1A", "GST on sales", WholeDown(onSales))
        {
            WholeDollars = true,
            Sources =
            [
                ..ByCode(books.Taxes.Where(t => t.Kind == FormRecordKind.Sale), t => t.Tax, SalesTaxFormSourceKind.Sales),
                ..ByCode(books.Taxes.Where(t => t.Kind == FormRecordKind.Refund), t => -t.Tax, SalesTaxFormSourceKind.Refunds),
                ..ByCode(books.Taxes.Where(t => t.ReverseCharge != 0), t => t.ReverseCharge, SalesTaxFormSourceKind.ReverseCharge),
                ..Loose(loose.Collected - loose.Refunded)
            ]
        };
        var gstOnPurchases = new SalesTaxFormLine("1B", "GST on purchases", WholeDown(onPurchases))
        {
            WholeDollars = true,
            Sources =
            [
                ..ByCode(books.Taxes, t => t.Claimed + t.ReverseClaimed, SalesTaxFormSourceKind.Purchases),
                ..(badDebt != 0 ? [new SalesTaxFormSource(SalesTaxFormSourceKind.BadDebts, string.Empty, Cents(badDebt))] : Array.Empty<SalesTaxFormSource>()),
                ..Loose(loose.ClaimedBack)
            ]
        };
        return new SalesTaxForm(SalesTaxFormKind.AustraliaBas, books.Currency,
        [
            new SalesTaxFormSection("Goods and services tax (GST)", [g1, question]),
            new SalesTaxFormSection("Summary", [gstOnSales, gstOnPurchases])
        ], gstOnSales.Amount - gstOnPurchases.Amount, books.Pending);
    }

    private static SalesTaxForm NewZealand(SalesTaxFormBooks books)
    {
        RegistrationAmounts returns = books.Returns;
        bool Sold(FormAmount a) => a.Treatment is not (TaxTreatment.Exempt or TaxTreatment.OutOfScope);
        bool ZeroRated(FormAmount a) => a.Treatment == TaxTreatment.ZeroRated;
        decimal Total(Func<FormAmount, bool> counts) =>
            books.Amounts.Where(a => a.Kind == FormRecordKind.Sale && counts(a)).Sum(a => a.BeforeTax + a.Tax)
            - books.Amounts.Where(a => a.Kind == FormRecordKind.Refund && counts(a)).Sum(a => a.BeforeTax + a.Tax);

        decimal box5 = Cents(Total(Sold));
        decimal box6 = Cents(Total(a => Sold(a) && ZeroRated(a)));
        decimal box7 = box5 - box6;
        decimal box8 = Cents(box7 * 3m / 23m);
        // GST101A puts what the purchases boxes can't show on the calculation sheet: tax charged on imported services, and the part of a purchase's GST that can't be claimed.
        List<FormAmount> claimedPurchases = books.Amounts.Where(a => a.Kind == FormRecordKind.Purchase && a.Claimed != 0).ToList();
        decimal notClaimable = claimedPurchases.Sum(a => a.Tax - a.Claimed);
        decimal reverse = returns.Parts.Sum(p => p.ReverseCharge);
        decimal box9 = Cents(reverse + notClaimable);
        decimal box10 = box8 + box9;
        decimal box11 = Cents(claimedPurchases.Sum(a => a.BeforeTax + a.Tax));
        decimal box12 = Cents(box11 * 3m / 23m);
        decimal badDebt = books.Taxes.Where(t => t.Kind == FormRecordKind.BadDebt).Sum(t => t.Tax);
        decimal reverseClaimed = books.Taxes.Sum(t => t.ReverseClaimed);
        decimal box13 = Cents(reverseClaimed + badDebt);
        decimal box14 = box12 + box13;
        decimal box15 = box10 - box14;

        List<SalesTaxFormSection> sections =
        [
            new("Goods and services tax on your sales and income",
            [
                new("5", "Total sales and income for the period (including GST and any zero-rated supplies)", box5)
                    { Sources = BySales(books.Amounts, a => a.BeforeTax + a.Tax, Sold) },
                new("6", "Zero-rated supplies included in Box 5", box6) { Sources = BySales(books.Amounts, a => a.BeforeTax + a.Tax, a => Sold(a) && ZeroRated(a)) },
                new("7", "Subtract Box 6 from Box 5 and enter the difference here", box7) { Formula = "5 - 6" },
                new("8", "Multiply the amount in Box 7 by three (3) and then divide by twenty-three (23)", box8) { Formula = "7 × 3 ÷ 23" },
                new("9", "Adjustments from your calculation sheet", box9)
                {
                    Sources =
                    [
                        ..ByCode(books.Taxes.Where(t => t.ReverseCharge != 0), t => t.ReverseCharge, SalesTaxFormSourceKind.ReverseCharge),
                        ..ByCode(claimedPurchases, a => a.Code, a => a.Tax - a.Claimed, SalesTaxFormSourceKind.NotClaimable)
                    ]
                },
                new("10", "Add Box 8 and Box 9. This is your total GST collected on sales and income", box10) { Formula = "8 + 9" }
            ]),
            new("Goods and services tax on your purchases and expenses",
            [
                new("11", "Total purchases and expenses (including GST) – excluding any imported goods. Keep the records required to support your claims.", box11)
                    { Sources = ByCode(claimedPurchases, a => a.Code, a => a.BeforeTax + a.Tax, SalesTaxFormSourceKind.Purchases) },
                new("12", "Multiply the amount in Box 11 by three (3) and then divide by twenty-three (23)", box12) { Formula = "11 × 3 ÷ 23" },
                new("13", "Credit adjustments from your calculation sheet", box13)
                {
                    Sources =
                    [
                        ..ByCode(books.Taxes.Where(t => t.ReverseClaimed != 0), t => t.ReverseClaimed, SalesTaxFormSourceKind.ReverseChargeClaimed),
                        ..(badDebt != 0 ? [new SalesTaxFormSource(SalesTaxFormSourceKind.BadDebts, string.Empty, Cents(badDebt))] : Array.Empty<SalesTaxFormSource>())
                    ]
                },
                new("14", "Add Box 12 and Box 13. This is your total GST credit for purchases and expenses", box14) { Formula = "12 + 13" }
            ]),
            new(string.Empty, [new("15", "Print the difference between Box 10 and Box 14 here", Math.Abs(box15)) { Formula = "10 - 14" }])
        ];
        return new SalesTaxForm(SalesTaxFormKind.NewZealandGst, books.Currency, sections, box15, books.Pending);
    }

    /// <summary>Sales and refunds by tax code, refunds taken off, counting only the records <paramref name="counts"/> keeps.</summary>
    private static List<SalesTaxFormSource> BySales(IEnumerable<FormAmount> amounts, Func<FormAmount, decimal> value, Func<FormAmount, bool> counts)
    {
        List<FormAmount> kept = amounts.Where(counts).ToList();
        return
        [
            ..ByCode(kept.Where(a => a.Kind == FormRecordKind.Sale), a => a.Code, value, SalesTaxFormSourceKind.Sales),
            ..ByCode(kept.Where(a => a.Kind == FormRecordKind.Refund), a => a.Code, a => -value(a), SalesTaxFormSourceKind.Refunds)
        ];
    }

    private static List<SalesTaxFormSource> ByCode(IEnumerable<FormTax> taxes, Func<FormTax, decimal> amount, SalesTaxFormSourceKind kind) =>
        ByCode(taxes, t => t.Code, amount, kind);

    private static List<SalesTaxFormSource> ByCode<T>(IEnumerable<T> items, Func<T, string> code, Func<T, decimal> amount, SalesTaxFormSourceKind kind) =>
        items.GroupBy(code)
            .Select(g => new SalesTaxFormSource(kind, g.Key, Cents(g.Sum(amount))))
            .Where(s => s.Amount != 0)
            .OrderByDescending(s => Math.Abs(s.Amount))
            .ThenBy(s => s.Name, StringComparer.Ordinal)
            .ToList();

    private static IEnumerable<SalesTaxFormSource> Loose(decimal amount) =>
        Cents(amount) is var cents and not 0 ? [new SalesTaxFormSource(SalesTaxFormSourceKind.WithoutCode, string.Empty, cents)] : [];

    private static decimal Cents(decimal amount) => TaxPartMath.Round(amount);

    private static decimal Dollars(decimal amount) => Math.Round(amount, 0, MidpointRounding.AwayFromZero);

    private static decimal WholeDown(decimal amount) => Math.Floor(amount);
}
